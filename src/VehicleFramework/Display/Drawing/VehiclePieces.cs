using System.Numerics;
using System.Runtime.InteropServices;
using Meitou.Simulation.Session;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// One mesh of a vehicle where it is drawn: its scale, its turn and its origin in the world.
/// </summary>
readonly record struct VehiclePiece(string Mesh, float Scale, Quaternion Turn, Vector3 Origin)
{
    /// <summary>
    /// Its stretch along its own axes, on top of <see cref="Scale"/> (a ramp's plate made longer, a wheel's mesh made to its size).
    /// </summary>
    public Vector3 Stretch { get; init; } = Vector3.One;
}

/// <summary>
/// A vehicle taken apart into its meshes for a frame: its parts, rotors, wheels, belts, legs and ramps, each where it is between the last two
/// snapshots. Display only.
/// </summary>
sealed class VehiclePieces(EngineRevs revs)
{
    /// <summary>
    /// The scale of a piece a wreck no longer has: too small to see, at the vehicle's middle.
    /// </summary>
    const float Gone = 1e-3f;

    /// <summary>
    /// Half a turn about up: a mirrored wheel's mesh faces out.
    /// </summary>
    static readonly Quaternion HalfTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);

    /// <summary>
    /// The shortest rod drawn (units), and the z of a rod's direction under which it points straight back (its turn from z is then half a turn).
    /// </summary>
    const float MinRodLength = 1e-3f, OppositeZ = -0.9999f;

    /// <summary>
    /// How long a wheel takes to fold up or down (<see cref="WheelDefinition.Folds"/>; seconds): as long as a part that moves with
    /// <see cref="PartInput.Coupled"/> at a rate of 1, such as its leg.
    /// </summary>
    const float FoldSeconds = 1;

    readonly PartMotions _motions = new(revs);
    readonly RotorTurns _rotors = new();

    /// <summary>
    /// This vehicle's pieces, reused.
    /// </summary>
    readonly List<VehiclePiece> _pieces = [];

    /// <summary>
    /// The pieces of the vehicle last taken apart, valid until the next.
    /// </summary>
    internal ReadOnlySpan<VehiclePiece> Taken => CollectionsMarshal.AsSpan(_pieces);

    /// <summary>
    /// How far each track unit's belt has run (units) and its wheel's roll when it was last drawn, by vehicle and wheel.
    /// </summary>
    readonly Dictionary<(int Vehicle, int Wheel), (double Travel, float Spin)> _belts = [];

    /// <summary>
    /// How far each wheel that folds was last drawn folded (0 to 1), by vehicle and wheel.
    /// </summary>
    readonly Dictionary<(int Vehicle, int Wheel), float> _folded = [];

    /// <summary>
    /// A track unit's pieces in its wheel's space, reused.
    /// </summary>
    readonly List<(string Mesh, Quaternion Turn, Vector3 At)> _unit = [];

    /// <summary>
    /// A long belt's wheels' centres this frame, reused.
    /// </summary>
    readonly List<Vector2> _centres = [];

    /// <summary>
    /// Where the simulation has the vehicle between the last two snapshots.
    /// </summary>
    internal static (Vector3 Position, Quaternion Rotation) Pose(VehicleSnapshot now, VehicleSnapshot? before, float alpha) =>
        (before is null ? now.Position : Interp.Lerp(before.Position, now.Position, alpha),
            before is null ? now.Rotation : Quaternion.Slerp(before.Rotation, now.Rotation, alpha));

    /// <summary>
    /// Takes the vehicle apart into its pieces (<see cref="Taken"/>) this frame of <paramref name="seconds"/> of game time, its body drawn at
    /// <paramref name="position"/> and <paramref name="rotation"/>.
    /// </summary>
    internal void Take(VehicleSnapshot now, VehicleSnapshot? before, float alpha, float seconds, Vector3 position, Quaternion rotation)
    {
        _pieces.Clear();
        var definition = now.Definition;
        // A wreck is bare: its components, rotors and wheels are gone (BlastDebris throws them). They stay in its list, shrunk to
        // nothing: the engine makes a key's meshes again when its list changes, and what is made again fades in, the whole hull with it.
        var gone = now.Destroyed ? definition.ComponentParts.ToHashSet() : null;
        for (int i = 0; i < definition.Parts.Count; i++)
        {
            var part = definition.Parts[i];
            if (gone?.Contains(part) == true)
            {
                _pieces.Add(new VehiclePiece(part.Mesh, Gone, rotation, position));
                continue;
            }

            if (part.Motion is not { } motion)
            {
                _pieces.Add(new VehiclePiece(part.Mesh, part.Scale, rotation * part.Rotation, position + Vector3.Transform(part.Offset, rotation)));
                continue;
            }

            var (turn, origin) = PartMotions.Moved(part, motion, _motions.Value(now, before, alpha, seconds, motion, (now.Id.Value, i, 0)));
            int depth = 1;
            for (var then = motion.Then; then is not null; then = then.Then, depth++)
                (turn, origin) = PartMotions.Moved(part with { Offset = origin, Rotation = turn }, then, _motions.Value(now, before, alpha, seconds, then, (now.Id.Value, i, depth)));
            _pieces.Add(new VehiclePiece(part.Mesh, part.Scale, rotation * turn, position + Vector3.Transform(origin, rotation)));
        }

        int bare = _pieces.Count;
        _rotors.Draw(now, before, alpha, seconds, position, rotation, _pieces);
        var drivetrain = definition.Drivetrain;
        float axleY = drivetrain?.Height ?? -definition.Size.Y / 2;
        for (int w = 0; w < definition.Wheels.Count; w++)
        {
            var wheel = definition.Wheels[w];
            var view = before is null || before.Wheels.Length <= w ? now.Wheels[w] : Mix(before.Wheels[w], now.Wheels[w], alpha);
            if (wheel.Folds > 0) view = view with { Drop = view.Drop + wheel.Folds * Unfolded((now.Id.Value, w), PartMotions.Towed(now, before, alpha), seconds) };
            var (centre, turn) = WheelPose(definition, wheel, view);
            if (wheel.Track is { } track) Track(now, before, alpha, w, track, view, position, rotation);
            else if (wheel.Mesh is { } mesh)
                _pieces.Add(new VehiclePiece(mesh, 1, rotation * turn, position + Vector3.Transform(centre, rotation)) { Stretch = wheel.MeshScale });
            // No axle to a wheel that is not drawn as one: it stands for something else (a long belt's road wheel, those who pull a cart).
            bool drawn = wheel is { Mesh: not null } or { Track.Long: false };
            if (drivetrain is not null && drawn)
            {
                var half = Vector3.Transform(new Vector3(wheel.Mount.X, 0, 0), AxleTurn(definition, wheel, view.Steer));
                Rod(drivetrain, (centre - half) with { Y = axleY }, centre, position, rotation);
            }
        }

        for (int k = bare; k < _pieces.Count && now.Destroyed; k++) _pieces[k] = new VehiclePiece(_pieces[k].Mesh, Gone, rotation, position);
        if (definition.Walker is { } walker) Legs(walker, now, before, alpha, position, rotation);

        // Each ramp's plate where its slide and tilt have it, a plate that only tilts made as long as its fit, and its gate.
        for (int i = 0; i < definition.Ramps.Count && i < now.Ramps.Count; i++)
        {
            var ramp = definition.Ramps[i];
            float was = before is { } then && i < then.Ramps.Count ? then.Ramps[i].Lowered : now.Ramps[i].Lowered;
            float lowered = was + (now.Ramps[i].Lowered - was) * alpha;
            if (ramp.Mesh is { } plate) Plate(ramp, plate, lowered, now.Ramps[i].Fit, position, rotation);

            if (ramp.Gate is { Mesh: { } gate } && ramp.GateAt(lowered) is { } at)
                _pieces.Add(new VehiclePiece(gate, 1, rotation * ramp.Facing, position + Vector3.Transform(at, rotation)));
        }
    }

    /// <summary>
    /// A ramp's plate at <paramref name="lowered"/>: its mesh whole, a plate that only tilts stretched to its fit; with an extension its outer
    /// section at the free edge and its inner one under it, each where the slide has it (<see cref="RampExtension.Sections"/>).
    /// </summary>
    void Plate(RampDefinition ramp, string mesh, float lowered, float fit, Vector3 position, Quaternion rotation)
    {
        var (origin, turn, length) = ramp.Plate(lowered, fit);
        if (ramp.Extension is not { } extension)
        {
            _pieces.Add(new VehiclePiece(mesh, 1, rotation * turn, position + Vector3.Transform(origin, rotation)) { Stretch = new Vector3(1, 1, length / ramp.Length) });
            return;
        }

        // The plate's origin lies at (extended - length) from the hinge along it; each section is drawn from its own hinge-side end.
        float extended = ramp.Extended(lowered), start = extended - ramp.Length;
        var (outer, inner) = extension.Sections(extended, ramp.Length);
        Section(mesh, outer.From - start, 0);
        Section(extension.Mesh, inner.From - start, extension.Drop);

        void Section(string sectionMesh, float along, float drop)
        {
            var at = origin + Vector3.Transform(new Vector3(0, -drop, -along), turn);
            _pieces.Add(new VehiclePiece(sectionMesh, 1, rotation * turn, position + Vector3.Transform(at, rotation)));
        }
    }

    /// <summary>
    /// A walker's thighs, shins and feet from its hips to its feet between the two snapshots (<see cref="LegDrawing"/>).
    /// </summary>
    void Legs(WalkerDefinition walker, VehicleSnapshot now, VehicleSnapshot? before, float alpha, Vector3 position, Quaternion rotation)
    {
        for (int i = 0; i < walker.Legs.Count; i++)
        {
            var leg = walker.Legs[i];
            var view = now.Legs.Length > i ? now.Legs[i] : LegDrawing.Standing(walker, leg, position, rotation);
            if (before is { } then && then.Legs.Length > i) view = LegDrawing.Mix(then.Legs[i], view, alpha);
            var pose = LegDrawing.Of(leg, view, position, rotation);
            if (leg.ThighMesh is { } thigh) _pieces.Add(new VehiclePiece(thigh, 1, pose.Thigh, pose.Hip));
            if (leg.ShinMesh is { } shin) _pieces.Add(new VehiclePiece(shin, 1, pose.Shin, pose.Knee));
            if (leg.FootMesh is { } foot) _pieces.Add(new VehiclePiece(foot, 1, pose.Foot, pose.Ankle));
        }
    }

    /// <summary>
    /// The share of its fold that wheel <paramref name="key"/> is drawn lower than the simulation has it (negative: higher): there it is up as soon as the
    /// vehicle is <paramref name="towed"/> and down as soon as it isn't.
    /// </summary>
    float Unfolded((int Vehicle, int Wheel) key, float towed, float seconds)
    {
        float folded = PartMotions.Toward(_folded.GetValueOrDefault(key, towed), towed, seconds / FoldSeconds);
        _folded[key] = folded;
        return towed - folded;
    }

    /// <summary>
    /// A track unit in its wheel's place: its frame steered and dropped as the wheel but not rolled, its belt and its wheels run on by
    /// what the wheel rolled since the last frame (the roll is an angle within a turn: its steps are summed here). A long belt
    /// (<see cref="TrackDefinition.Long"/>) is drawn from its wheel's mount in the body's space, each of its riding wheels on its own wheel's hub.
    /// </summary>
    void Track(VehicleSnapshot now, VehicleSnapshot? before, float alpha, int w, TrackDefinition track, WheelView view, Vector3 position,
        Quaternion rotation)
    {
        var wheel = now.Definition.Wheels[w];
        var key = (now.Id.Value, w);
        double travel = 0;
        if (_belts.TryGetValue(key, out var belt)) travel = belt.Travel + Interp.LerpAngle(0, view.Spin - belt.Spin, 1) * wheel.Radius;
        _belts[key] = (travel, view.Spin);
        _unit.Clear();
        if (track.Long)
        {
            _centres.Clear();
            foreach (var round in track.Wheels)
            {
                if (round.Rides is not { } k || k >= now.Wheels.Length)
                {
                    _centres.Add(round.Centre);
                    continue;
                }

                var ridden = now.Definition.Wheels[k].Mount - wheel.Mount;
                float drop = before is null || before.Wheels.Length <= k ? now.Wheels[k].Drop : float.Lerp(before.Wheels[k].Drop, now.Wheels[k].Drop, alpha);
                _centres.Add(round.Centre + new Vector2(ridden.Z, ridden.Y - drop));
            }

            var mount = position + Vector3.Transform(now.Definition.MountOf(wheel, view.Steer), rotation);
            var axle = rotation * AxleTurn(now.Definition, wheel, view.Steer);
            TrackBelt.Pieces(track, travel, false, _unit, _centres);
            foreach (var (mesh, own, at) in _unit) _pieces.Add(new VehiclePiece(mesh, 1, axle * own, mount + Vector3.Transform(at, axle)));
            return;
        }

        var (centre, turn) = WheelPose(now.Definition, wheel, view with { Spin = 0 });
        var hub = position + Vector3.Transform(centre, rotation);
        var facing = rotation * turn;
        // A wheel's mesh size scales its whole unit: the belt is laid out as modelled and drawn at the wheel's scale (y and z alike, so
        // the scale and the turns about the axle commute).
        var stretch = wheel.MeshScale;
        if (wheel.Mesh is { } frame) _pieces.Add(new VehiclePiece(frame, 1, facing, hub) { Stretch = stretch });
        TrackBelt.Pieces(track, travel / stretch.Y, wheel.Mirrored, _unit);
        foreach (var (mesh, own, at) in _unit)
            _pieces.Add(new VehiclePiece(mesh, 1, facing * own, hub + Vector3.Transform(at * stretch, facing)) { Stretch = stretch });
    }

    /// <summary>
    /// A drivetrain rod from <paramref name="from"/> to <paramref name="to"/> (the vehicle's space): its mesh turned from z onto the line and
    /// stretched to its length.
    /// </summary>
    void Rod(DrivetrainDefinition drivetrain, Vector3 from, Vector3 to, Vector3 position, Quaternion rotation)
    {
        var line = to - from;
        float length = line.Length();
        if (length < MinRodLength) return;

        var along = line / length;
        var turn = along.Z < OppositeZ
            ? Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI)
            : Quaternion.Normalize(new Quaternion(Vector3.Cross(Vector3.UnitZ, along), 1 + along.Z));
        _pieces.Add(new VehiclePiece(drivetrain.Mesh, drivetrain.Radius, rotation * turn, position + Vector3.Transform(from, rotation))
        {
            Stretch = new Vector3(1, 1, length / drivetrain.Radius),
        });
    }

    /// <summary>
    /// A wheel's centre and turn in the space of its vehicle, one of <paramref name="d"/>: dropped by its suspension, steered (with its whole axle where a
    /// drawbar steers that), rolled (a mirrored one turned to face out).
    /// </summary>
    internal static (Vector3 Centre, Quaternion Turn) WheelPose(VehicleDefinition d, WheelDefinition wheel, WheelView view)
    {
        var steer = Quaternion.CreateFromAxisAngle(Vector3.UnitY, view.Steer);
        var roll = Quaternion.CreateFromAxisAngle(Vector3.UnitX, view.Spin);
        var turn = wheel.Mirrored ? steer * HalfTurn * Quaternion.Conjugate(roll) : steer * roll;
        return (d.MountOf(wheel, view.Steer) - new Vector3(0, view.Drop, 0), turn);
    }

    /// <summary>
    /// The turn of the axle <paramref name="wheel"/> is on, which is the body's but where a drawbar steers it as a whole
    /// (<see cref="VehicleDefinition.MountOf"/>).
    /// </summary>
    internal static Quaternion AxleTurn(VehicleDefinition d, WheelDefinition wheel, float steer) =>
        d.Drawbar is { Steers: true } && wheel.Steers ? Quaternion.CreateFromAxisAngle(Vector3.UnitY, steer) : Quaternion.Identity;

    static WheelView Mix(WheelView a, WheelView b, float alpha) =>
        new(float.Lerp(a.Steer, b.Steer, alpha), Interp.LerpAngle(a.Spin, b.Spin, alpha), float.Lerp(a.Drop, b.Drop, alpha));

    internal void Forget(IReadOnlySet<int> present)
    {
        _motions.Forget(present);
        _rotors.Forget(present);
        _belts.KeepOnly(present, static k => k.Vehicle);
        _folded.KeepOnly(present, static k => k.Vehicle);
    }
}
