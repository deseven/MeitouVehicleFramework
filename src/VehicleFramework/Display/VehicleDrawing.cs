using System.Globalization;
using System.Numerics;
using Meitou.Data.World;
using Meitou.Modding;
using Meitou.Simulation.Session;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicles drawn each frame every part, wheel and ramp plate of each vehicle as moving meshes
/// (<see cref="ModContext.Meshes"/>), its pose between the last two snapshots by the frame's alpha; its stowed cargo
/// (<see cref="CargoDrawing"/>) and its seats' turrets (<see cref="TurretSeatDrawing"/>) with it; a broken one's engine burning
/// (<see cref="WreckEffects"/>); dust kicked where a driven wheel spins or pulls away (<see cref="ModContext.GroundEffect"/>); the lit vehicles'
/// lamps (<see cref="ModMeshes.Lamps"/>), their glass glowing at night. Display only.
/// </summary>
sealed class VehicleDrawing(ModContext mod, EngineRevs revs)
{
    /// <summary>
    /// Half a turn about up: a mirrored wheel's mesh faces out.
    /// </summary>
    static readonly Quaternion HalfTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
    /// <summary>
    /// A lamp's glow on its glass the framework's particle system, its size (units) and how long a renewal keeps it.
    /// </summary>
    const string GlowSystem = "vehicle_lamp_glow";
    const float GlowSize = 2.2f, GlowRenewal = 0.25f;
    /// <summary>
    /// How far a glow sits back into its lamp, as a share of its radius, and how far under a glow going out is moved to fade out of sight
    /// (units).
    /// </summary>
    const float GlowSetBack = 0.33f, GlowHide = 200;
    readonly HashSet<(int Vehicle, int Lamp)> _glowing = [];
    /// <summary>
    /// The seconds between two dust kicks of a wheel.
    /// </summary>
    const double KickEvery = 0.15;
    const float KickSeconds = 0.25f;
    /// <summary>
    /// The speed (units/s) under which a vehicle counts as standing, and the seconds after it moves off during which its driven wheels kick dust.
    /// </summary>
    const float StillSpeed = 5;
    const double PullAwaySeconds = 1.2;
    /// <summary>
    /// How fast the ground slides across a wheel (units per second) before it kicks dust, and the share of its grip it must be using: a tyre
    /// at its limit, sliding sideways (a turn taken too fast), not one cornering on its grip.
    /// </summary>
    const float SlideSpeed = 25, SlideGrip = 0.95f;
    /// <summary>
    /// How fast a skid-steered vehicle's turn drags a wheel across the ground (units per second) before it kicks dust: turning on the spot,
    /// the wheels toward its ends do.
    /// </summary>
    const float ScrubSpeed = 5;
    /// <summary>
    /// The ground types a wheel kicks dust from: loose and dry ones (the original's Mud is mostly dry flats, its Snow ash); not grass, a floor,
    /// a vehicle's deck (Metal) or water.
    /// </summary>
    static readonly HashSet<GroundType> Dusty = [GroundType.Sand, GroundType.Dirt, GroundType.Mud, GroundType.Snow];

    /// <summary>
    /// The scale of a piece a wreck no longer has: too small to see, at the vehicle's middle.
    /// </summary>
    const float Gone = 1e-3f;

    readonly record struct Piece(string Mesh, float Scale, Quaternion Turn, Vector3 Origin)
    {
        /// <summary>
        /// Its stretch along its own axes, on top of <see cref="Scale"/> (a ramp's plate made longer, a wheel's mesh made to its size).
        /// </summary>
        public Vector3 Stretch { get; init; } = Vector3.One;
    }

    readonly Dictionary<VehicleId, VehicleSnapshot> _before = [];
    /// <summary>
    /// This vehicle's pieces, reused.
    /// </summary>
    readonly List<Piece> _pieces = [];
    /// <summary>
    /// This vehicle's meshes as drawn, reused.
    /// </summary>
    readonly List<ModMesh> _meshes = [];
    /// <summary>
    /// When each wheel may kick again (real seconds).
    /// </summary>
    readonly Dictionary<(int Vehicle, int Wheel), double> _kicks = [];
    /// <summary>
    /// When each vehicle last stood (real seconds).
    /// </summary>
    readonly Dictionary<VehicleId, double> _stillAt = [];
    readonly CargoDrawing _cargo = new(mod);
    readonly TurretSeatDrawing _turrets = new(mod);
    readonly WreckEffects _wrecks = new(mod);
    readonly ExhaustEffects _exhaust = new(mod, revs);
    readonly WakeEffects _wakes = new(mod);
    /// <summary>
    /// This frame's lamps of the lit vehicles, in the world's space.
    /// </summary>
    readonly List<WorldLight> _lamps = [];

    /// <summary>
    /// Once a frame: every vehicle drawn where it is between the last two snapshots.
    /// </summary>
    internal void Draw(ModFrame frame)
    {
        var now = frame.Snapshot.Vehicles;
        _before.Clear();
        foreach (var v in frame.PreviousSnapshot.Vehicles) _before[v.Id] = v;

        double clock = System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
        _seconds = (float)(frame.Seconds * frame.Speed);
        _lamps.Clear();
        HullWakes.Begin();
        foreach (var v in now)
        {
            var (position, rotation) = Pose(v, _before.GetValueOrDefault(v.Id), frame.Alpha);
            Kick(frame, v, clock);
            Wash(frame, v, position, clock);
            Meshes(v);
            _cargo.Draw(frame.Snapshot, v, position, rotation);
            _turrets.Draw(v, position, rotation);
            _wrecks.Burn(v, position, rotation);
            // A wreck only burns: no exhaust, wake, foam or lamps (a sinking hull's foam rows showed through the water).
            if (v.Destroyed) continue;

            _exhaust.Offer(v, position, rotation, frame.CameraEye);
            _wakes.Offer(v, position, rotation, frame.CameraEye);
            HullWakes.Offer(v, position, rotation, frame.CameraTarget);
            Lamps(v, position, rotation);
        }
        mod.Meshes.Lamps(_lamps);
        _exhaust.Show();
        _wakes.Show();

        Forget(now);
        _wrecks.Forget(now);
    }

    /// <summary>
    /// The vehicle's pieces this frame (its parts, wheels and ramp plate between the two snapshots) and its pose.
    /// </summary>
    (Vector3 Position, Quaternion Rotation) Pose(VehicleSnapshot now, VehicleSnapshot? before, float alpha)
    {
        _pieces.Clear();
        var position = before is null ? now.Position : Interp.Lerp(before.Position, now.Position, alpha);
        var rotation = before is null ? now.Rotation : Quaternion.Slerp(before.Rotation, now.Rotation, alpha);
        var definition = now.Definition;
        // A wreck is bare: its components, rotors and wheels are gone (BlastDebris throws them). They stay in its list, shrunk to
        // nothing: the engine makes a key's meshes again when its list changes, and what is made again fades in, the whole hull with it.
        var gone = now.Destroyed ? definition.ComponentParts.ToHashSet() : null;
        for (int i = 0; i < definition.Parts.Count; i++)
        {
            var part = definition.Parts[i];
            if (gone?.Contains(part) == true)
            {
                _pieces.Add(new Piece(part.Mesh, Gone, rotation, position));
                continue;
            }

            if (part.Motion is not { } motion)
            {
                _pieces.Add(new Piece(part.Mesh, part.Scale, rotation * part.Rotation, position + Vector3.Transform(part.Offset, rotation)));
                continue;
            }

            var (turn, origin) = Moved(part, motion, PartValue(now, before, alpha, motion, i));
            _pieces.Add(new Piece(part.Mesh, part.Scale, rotation * turn, position + Vector3.Transform(origin, rotation)));
        }

        int bare = _pieces.Count;
        Rotors(now, before, alpha, position, rotation);
        var drivetrain = definition.Drivetrain;
        float axleY = drivetrain?.Height ?? -definition.Size.Y / 2;
        for (int w = 0; w < definition.Wheels.Count; w++)
        {
            var view = before is null || before.Wheels.Length <= w ? now.Wheels[w] : Mix(before.Wheels[w], now.Wheels[w], alpha);
            var (centre, turn) = WheelPose(definition.Wheels[w], view);
            if (definition.Wheels[w].Track is { } track) Track(now, before, alpha, w, track, view, position, rotation);
            else if (definition.Wheels[w].Mesh is { } mesh)
                _pieces.Add(new Piece(mesh, 1, rotation * turn, position + Vector3.Transform(centre, rotation)) { Stretch = definition.Wheels[w].MeshScale });
            // No axle to a wheel that is not drawn as one: it stands for something else (a long belt's road wheel, those who pull a cart).
            bool drawn = definition.Wheels[w] is { Mesh: not null } or { Track.Long: false };
            if (drivetrain is not null && drawn) Rod(drivetrain, new Vector3(0, axleY, centre.Z), centre, position, rotation);
        }

        for (int k = bare; k < _pieces.Count && now.Destroyed; k++) _pieces[k] = new Piece(_pieces[k].Mesh, Gone, rotation, position);
        if (definition.Walker is { } walker) Legs(walker, now, before, alpha, position, rotation);

        // The ramp's plate where its slide and tilt have it, a plate that only tilts made as long as its fit, and its gate.
        if (definition.Ramp is { } ramp)
        {
            float lowered = before is null ? now.RampLowered : before.RampLowered + (now.RampLowered - before.RampLowered) * alpha;
            if (ramp.Mesh is { } plate)
            {
                var (origin, turn, length) = ramp.Plate(lowered, now.RampFit);
                _pieces.Add(new Piece(plate, 1, rotation * turn, position + Vector3.Transform(origin, rotation)) { Stretch = new Vector3(1, 1, length / ramp.Length) });
            }

            if (ramp.Gate is { Mesh: { } gate } && ramp.GateAt(lowered) is { } at)
            {
                var facing = ramp.AtFront ? HalfTurn : Quaternion.Identity;
                _pieces.Add(new Piece(gate, 1, rotation * facing, position + Vector3.Transform(at, rotation)));
            }
        }

        return (position, rotation);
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
            if (leg.ThighMesh is { } thigh) _pieces.Add(new Piece(thigh, 1, pose.Thigh, pose.Hip));
            if (leg.ShinMesh is { } shin) _pieces.Add(new Piece(shin, 1, pose.Shin, pose.Knee));
            if (leg.FootMesh is { } foot) _pieces.Add(new Piece(foot, 1, pose.Foot, pose.Ankle));
        }
    }

    /// <summary>
    /// How far each track unit's belt has run (units) and its wheel's roll when it was last drawn, by vehicle and wheel.
    /// </summary>
    readonly Dictionary<(int Vehicle, int Wheel), (double Travel, float Spin)> _belts = [];
    /// <summary>
    /// A track unit's pieces in its wheel's space, reused.
    /// </summary>
    readonly List<(string Mesh, Quaternion Turn, Vector3 At)> _unit = [];
    /// <summary>
    /// A long belt's wheels' centres this frame, reused.
    /// </summary>
    readonly List<Vector2> _centres = [];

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

            var mount = position + Vector3.Transform(wheel.Mount, rotation);
            TrackBelt.Pieces(track, travel, false, _unit, _centres);
            foreach (var (mesh, own, at) in _unit) _pieces.Add(new Piece(mesh, 1, rotation * own, mount + Vector3.Transform(at, rotation)));
            return;
        }

        var (centre, turn) = WheelPose(wheel, view with { Spin = 0 });
        var hub = position + Vector3.Transform(centre, rotation);
        var facing = rotation * turn;
        // A wheel's mesh size scales its whole unit: the belt is laid out as modelled and drawn at the wheel's scale (y and z alike, so
        // the scale and the turns about the axle commute).
        var stretch = wheel.MeshScale;
        if (wheel.Mesh is { } frame) _pieces.Add(new Piece(frame, 1, facing, hub) { Stretch = stretch });
        TrackBelt.Pieces(track, travel / stretch.Y, wheel.Mirrored, _unit);
        foreach (var (mesh, own, at) in _unit)
            _pieces.Add(new Piece(mesh, 1, facing * own, hub + Vector3.Transform(at * stretch, facing)) { Stretch = stretch });
    }

    /// <summary>
    /// The game seconds of this frame.
    /// </summary>
    float _seconds;
    /// <summary>
    /// How far each drawn rotor has turned (radians), by vehicle and rotor.
    /// </summary>
    readonly Dictionary<(int Vehicle, int Rotor), float> _turned = [];
    /// <summary>
    /// The most a rotor is drawn turning in one frame, as a share of the angle between two of its blades: past half of it the blades
    /// seem to stand or turn backwards.
    /// </summary>
    const float RotorStep = 0.38f;

    /// <summary>
    /// An air vehicle's rotors: each turned on about its axis by this frame's share of its speed.
    /// </summary>
    void Rotors(VehicleSnapshot now, VehicleSnapshot? before, float alpha, Vector3 position, Quaternion rotation)
    {
        if (now.Definition.Flight is not { Rotors.Count: > 0 } flight || now.Flight is not { } state) return;

        float Mixed(Func<FlightView, float> of) => before?.Flight is { } was ? float.Lerp(of(was), of(state), alpha) : of(state);
        for (int r = 0; r < flight.Rotors.Count; r++)
        {
            var rotor = flight.Rotors[r];
            float speed = rotor.Drive == RotorDrive.Lift ? Mixed(f => f.Rotor) : Propeller(now.Id.Value, r, Mixed(f => rotor.Drive == RotorDrive.Thrust ? f.Thrust : f.Turn));
            float most = RotorStep * MathF.Tau / Math.Max(1, rotor.Blades);
            float step = Math.Clamp(rotor.Rpm / 60 * MathF.Tau * speed * _seconds, -most, most);
            float angle = (_turned.GetValueOrDefault((now.Id.Value, r)) + step) % MathF.Tau;
            _turned[(now.Id.Value, r)] = angle;
            var turn = Quaternion.CreateFromAxisAngle(Vector3.Normalize(rotor.Axis), angle);
            _pieces.Add(new Piece(rotor.Mesh, 1, rotation * turn, position + Vector3.Transform(rotor.Position, rotation)));
        }
    }

    /// <summary>
    /// A propeller's speed by what is asked of it (<see cref="RotorDrive.Thrust"/>, <see cref="RotorDrive.Turn"/>): it stands
    /// while less than <see cref="PropellerFrom"/> of its most is asked, turns at <see cref="PropellerLeast"/> of its speed at
    /// least once it runs, and takes <see cref="PropellerSeconds"/> to run up, down or over to the other way.
    /// </summary>
    const float PropellerFrom = 0.08f, PropellerLeast = 0.35f, PropellerSeconds = 1.2f;
    readonly Dictionary<(int Vehicle, int Rotor), float> _propellers = [];

    float Propeller(int vehicle, int rotor, float asked)
    {
        float size = MathF.Abs(asked);
        float target = size < PropellerFrom ? 0 : MathF.Sign(asked) * (PropellerLeast + (1 - PropellerLeast) * MathF.Min(1, size));
        float has = _propellers.GetValueOrDefault((vehicle, rotor));
        has += Math.Clamp(target - has, -_seconds / PropellerSeconds, _seconds / PropellerSeconds);
        return _propellers[(vehicle, rotor)] = has;
    }

    /// <summary>
    /// How far each moving part's accumulated input has come (<see cref="PartInput.Travel"/> in units, <see cref="PartInput.Engine"/> in
    /// crank turns), by vehicle and part.
    /// </summary>
    readonly Dictionary<(int Vehicle, int Part), double> _accumulated = [];

    /// <summary>
    /// The value of <paramref name="motion"/>'s input this frame: the snapshots' own values between the two by the alpha, the
    /// travelled way and the engine's crank turns accumulated here (0 for a wreck).
    /// </summary>
    float PartValue(VehicleSnapshot now, VehicleSnapshot? before, float alpha, PartMotion motion, int part)
    {
        if (now.Destroyed) return 0;

        float Mixed(Func<VehicleSnapshot, float> of) => before is null ? of(now) : float.Lerp(of(before), of(now), alpha);
        switch (motion.Input)
        {
            case PartInput.Steer: return Math.Clamp(Mixed(static s => s.Steer), -1, 1);
            case PartInput.Throttle: return Math.Clamp(Mixed(static s => MathF.Abs(s.Throttle)), 0, 1);
            case PartInput.Brake: return Math.Clamp(Mixed(static s => s.Brake), 0, 1);
            case PartInput.Ramp: return Math.Clamp(Mixed(static s => s.RampLowered), 0, 1);
        }

        double step = motion.Input == PartInput.Travel
            ? now.Speed * _seconds
            : revs.Of(now.Id) is { } engine ? engine.Rpm / SecondsPerMinute * _seconds : 0;
        var key = (now.Id.Value, part);
        double value = _accumulated.GetValueOrDefault(key) + step;
        // A pure turn repeats after a whole one: keep the sum small.
        if (motion.Slide == Vector3.Zero && motion.Turn != 0) value %= Math.Tau / Math.Abs(motion.Turn);
        _accumulated[key] = value;
        return (float)value;
    }

    const float SecondsPerMinute = 60;

    /// <summary>
    /// A moving part's turn and origin in the vehicle's space: its own pose turned about the motion's axis through its pivot by
    /// <paramref name="value"/> times the turn and shifted by the slide.
    /// </summary>
    internal static (Quaternion Turn, Vector3 Origin) Moved(VehiclePart part, PartMotion motion, float value)
    {
        var swing = motion.Turn == 0 || motion.Axis == Vector3.Zero
            ? Quaternion.Identity
            : Quaternion.CreateFromAxisAngle(Vector3.Normalize(motion.Axis), motion.Turn * value);
        return (swing * part.Rotation, motion.Pivot + Vector3.Transform(part.Offset - motion.Pivot, swing) + motion.Slide * value);
    }

    /// <summary>
    /// The height (units) under which a turning rotor raises the ground's dust, the seconds between two puffs, and the rotor speed from
    /// which it does.
    /// </summary>
    const float WashHeight = 90, WashSpeed = 0.6f;
    const double WashEvery = 0.12;
    readonly Dictionary<VehicleId, double> _washed = [];
    readonly Random _random = new(7);

    /// <summary>
    /// The rotor's wash: low over loose ground, the ground's own dust at points round under its sweep.
    /// </summary>
    void Wash(ModFrame frame, VehicleSnapshot v, Vector3 position, double clock)
    {
        if (v.Flight is not { Rotor: >= WashSpeed, Above: < WashHeight } state || v.Definition.Flight is not { Gas: null } flight) return;
        if (_washed.TryGetValue(v.Id, out double next) && clock < next) return;

        _washed[v.Id] = clock + WashEvery;
        float angle = (float)(_random.NextDouble() * Math.Tau), far = flight.RotorRadius * (0.5f + 0.5f * (float)_random.NextDouble());
        var under = position + Vector3.Transform(flight.Hub with { Y = 0 }, v.Rotation);
        var foot = new Vector3(under.X + MathF.Cos(angle) * far, position.Y + FlightSpots.Bottom(v.Definition) - state.Above, under.Z + MathF.Sin(angle) * far);
        if (InView(frame, foot) && mod.GroundEffect(foot) is { } dust) mod.PlayEffect(dust, EffectAnchor.At(foot).Lit(), KickSeconds);
    }

    /// <summary>
    /// The shortest rod drawn (units), and the z of a rod's direction under which it points straight back (its turn from z is then half a turn).
    /// </summary>
    const float MinRodLength = 1e-3f, OppositeZ = -0.9999f;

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
        _pieces.Add(new Piece(drivetrain.Mesh, drivetrain.Radius, rotation * turn, position + Vector3.Transform(from, rotation))
        {
            Stretch = new Vector3(1, 1, length / drivetrain.Radius),
        });
    }

    /// <summary>
    /// <paramref name="v"/>'s lamps at its pose this frame, while its lights may shine: spots under the game's night rule, so they light only
    /// when its outdoor lamps do.
    /// </summary>
    void Lamps(VehicleSnapshot v, Vector3 position, Quaternion rotation)
    {
        for (int i = 0; i < v.Definition.Lights.Count; i++)
        {
            var l = v.Definition.Lights[i];
            Glow(v, i, l, position, rotation);
            if (!v.LightsLit) continue;

            _lamps.Add(new WorldLight(position + Vector3.Transform(l.Position, rotation), l.Colour, l.Brightness, l.Radius, WorldLightType.Spot,
                Vector3.Normalize(Vector3.Transform(l.Direction, rotation)), l.Inner, l.Outer, l.Falloff, WorldLightEffect.None,
                WorldLightRule.Night, false, 0, "vehicle light", VehicleFrameworkMod.Id, Key(v.Id)));
        }
    }

    /// <summary>
    /// Lamp <paramref name="lamp"/>'s glow while it shines, set back into the lamp by a third of its radius along the lamp's
    /// facing; renewed each frame, it goes out by itself. A stopped effect's particles stay where it last was, so a glow going out is renewed
    /// once more under the ground (<see cref="GlowHide"/>): its last points follow it there out of sight instead of hanging where a moving
    /// vehicle left them.
    /// </summary>
    void Glow(VehicleSnapshot v, int lamp, VehicleLight l, Vector3 position, Quaternion rotation)
    {
        var key = (v.Id.Value, lamp);
        bool shines = v.LightsShine;
        if (!shines && !_glowing.Remove(key)) return;

        var glass = position + Vector3.Transform(l.Position - Vector3.Normalize(l.Direction) * (GlowSize / 2 * GlowSetBack), rotation);
        if (shines) _glowing.Add(key);
        var anchor = EffectAnchor.Tracked(string.Create(CultureInfo.InvariantCulture, $"lamp glow {v.Id.Value} {lamp}"),
            shines ? glass : glass - Vector3.UnitY * GlowHide);
        mod.KeepEffect(GlowSystem, anchor.Sized(GlowSize), GlowRenewal, l.Colour);
    }

    internal static readonly Vector3 BurntTint = new(0.22f, 0.2f, 0.19f);

    void Meshes(VehicleSnapshot v)
    {
        _meshes.Clear();
        foreach (var p in _pieces)
        {
            var scale = Matrix4x4.CreateScale(p.Scale * p.Stretch);
            _meshes.Add(new ModMesh(p.Mesh, scale * Matrix4x4.CreateFromQuaternion(p.Turn) * Matrix4x4.CreateTranslation(p.Origin)));
        }

        // A destroyed one is burnt: drawn dark.
        mod.Meshes.Draw(Key(v.Id), _meshes, v.Destroyed ? BurntTint : null);
    }

    /// <summary>
    /// Dust where a grounded wheel spins or slides (<see cref="Slides"/>), where a skid-steered vehicle's turn drags it across the ground
    /// (<see cref="ScrubSpeed"/>), or where a driven one pulls the vehicle away from standing, every
    /// <see cref="KickEvery"/> per wheel;
    /// only on loose ground (<see cref="Dusty"/>), the ground's own dust.
    /// </summary>
    void Kick(ModFrame frame, VehicleSnapshot v, double clock)
    {
        var definition = v.Definition;
        bool pulling = PullsAway(v, clock);
        for (int w = 0; w < v.Wheels.Length; w++)
        {
            var view = v.Wheels[w];
            bool scrubs = definition.Skid is not null && MathF.Abs(view.Forces.Sideways) >= ScrubSpeed;
            bool kicks = view.Spinning || Slides(view) || scrubs || pulling && definition.Wheels[w].Driven;
            if (!kicks || !view.Grounded || !Dusty.Contains(view.Ground)) continue;
            if (_kicks.TryGetValue((v.Id.Value, w), out double next) && clock < next) continue;

            _kicks[(v.Id.Value, w)] = clock + KickEvery;
            var wheel = definition.Wheels[w];
            var foot = v.World(wheel.Mount - new Vector3(0, view.Drop + wheel.Radius, 0));
            if (InView(frame, foot) && mod.GroundEffect(foot) is { } dust) mod.PlayEffect(dust, EffectAnchor.At(foot).Lit(), KickSeconds);
        }
    }

    /// <summary>
    /// Whether the wheel slides sideways: the ground crossing it at <see cref="SlideSpeed"/> or more while its push uses
    /// <see cref="SlideGrip"/> of its grip.
    /// </summary>
    static bool Slides(WheelView view)
    {
        var f = view.Forces;
        float used = MathF.Sqrt(f.Along * f.Along + f.Across * f.Across);
        return MathF.Abs(f.Sideways) >= SlideSpeed && f.Limit > 0 && used >= SlideGrip * f.Limit;
    }

    /// <summary>
    /// Whether <paramref name="point"/> is on the screen, or within a quarter of it round it (the dust drifts in).
    /// </summary>
    static bool InView(ModFrame frame, Vector3 point)
    {
        if (frame.Project(point) is not { } pixel) return false;

        var size = frame.ScreenSize;
        return pixel.X > -size.X / 4 && pixel.X < size.X * 1.25f && pixel.Y > -size.Y / 4 && pixel.Y < size.Y * 1.25f;
    }

    /// <summary>
    /// Whether the vehicle moved off from standing within the last <see cref="PullAwaySeconds"/>.
    /// </summary>
    bool PullsAway(VehicleSnapshot v, double clock)
    {
        if (v.Held || MathF.Abs(v.Speed) < StillSpeed)
        {
            _stillAt[v.Id] = clock;
            return false;
        }

        return _stillAt.TryGetValue(v.Id, out double still) && clock - still < PullAwaySeconds;
    }

    void Forget(IReadOnlyList<VehicleSnapshot> now)
    {
        if (_stillAt.Count > now.Count)
            foreach (var id in _stillAt.Keys.Where(id => !now.Any(v => v.Id == id)).ToArray()) _stillAt.Remove(id);
        foreach (var key in _kicks.Keys.Where(k => !now.Any(v => v.Id.Value == k.Vehicle)).ToArray()) _kicks.Remove(key);
        _glowing.RemoveWhere(k => !now.Any(v => v.Id.Value == k.Vehicle));
        foreach (var key in _accumulated.Keys.Where(k => !now.Any(v => v.Id.Value == k.Vehicle)).ToArray()) _accumulated.Remove(key);
        foreach (var key in _belts.Keys.Where(k => !now.Any(v => v.Id.Value == k.Vehicle)).ToArray()) _belts.Remove(key);
        foreach (var key in _turned.Keys.Where(k => !now.Any(v => v.Id.Value == k.Vehicle)).ToArray()) _turned.Remove(key);
        foreach (var key in _propellers.Keys.Where(k => !now.Any(v => v.Id.Value == k.Vehicle)).ToArray()) _propellers.Remove(key);
        foreach (var id in _washed.Keys.Where(id => !now.Any(v => v.Id == id)).ToArray()) _washed.Remove(id);
    }

    static string Key(VehicleId id) => "vehicle " + id.Value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// A wheel's centre and turn in the vehicle's space: dropped by its suspension, steered, rolled (a mirrored one turned to face out).
    /// </summary>
    internal static (Vector3 Centre, Quaternion Turn) WheelPose(WheelDefinition wheel, WheelView view)
    {
        var steer = Quaternion.CreateFromAxisAngle(Vector3.UnitY, view.Steer);
        var roll = Quaternion.CreateFromAxisAngle(Vector3.UnitX, view.Spin);
        var turn = wheel.Mirrored ? steer * HalfTurn * Quaternion.Conjugate(roll) : steer * roll;
        return (wheel.Mount - new Vector3(0, view.Drop, 0), turn);
    }

    static WheelView Mix(WheelView a, WheelView b, float alpha) =>
        new(float.Lerp(a.Steer, b.Steer, alpha), Interp.LerpAngle(a.Spin, b.Spin, alpha), float.Lerp(a.Drop, b.Drop, alpha));
}
