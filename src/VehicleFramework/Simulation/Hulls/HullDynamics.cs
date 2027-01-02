using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The forces on a water vehicle's hull, one physics step at a time. Up and down, roll and pitch after Kerner's water interaction model
/// (Just Cause 3): its closed hull (<see cref="HullShape"/>) is clipped at the water's surface each step (the sea's waves at the step's time,
/// <see cref="HullSea.Water"/>), and on each wet piece act: the water's pressure at its depth at its centre of pressure (it floats, rights itself
/// and is pushed along a wave's slope); the pressure of the water it moves into, and the pull of the water it leaves, by the square of its
/// speed across it (what damps its heave, roll and pitch and lifts a bow driven into a wave); the slam of the water a face crossing the surface
/// strikes, harder the flatter the face (an impact stops the hull but never throws it back: what the faces' pressure does in a step is bounded
/// by what stops them); and the waves its bobbing makes (radiation damping, linear: a settled hull stops bobbing). Its motion in the water's
/// plane, along, across and its turn, is not the faces': that is one rigid body's under the forces of its screws, rudders, thrusters and the
/// water's hold, each at its place (<see cref="HullPlane"/>), its way resisted as the water resists it on calm water (<see cref="Resistance"/>,
/// which its top speed is worked out with). The water moves with the waves (their rate of rising), so the hull is carried on them, not held
/// back. The water is taken as dense as floats the design mass at the draft (<see cref="HullShape.Density"/>). The water it moves with it
/// (<see cref="HullInertia.Added"/>) is worked out of its wet part each step. Its screws push and brake by how deep the stern is in the water
/// (<see cref="Immersed"/>): out of it, nothing but the air holds a hull. In the water a screw pushes either way at once: a throttle or a brake
/// against the way it goes is the drive's push against it (on top of the resistance; astern <see cref="WaterHull.Astern"/> of it), so a hull
/// stops under power and goes on the other way with no coasting first (decided by the user: in a fluid there is no braking first). Aground, only the
/// body's collision holds it.
/// <para>
/// Here: the step and its forces, and a hull nothing drives coming to rest. Its screws are in <c>.Screws</c>, what it makes of them in <c>.Handling</c>.
/// </para>
/// </summary>
internal static partial class HullDynamics
{
    /// <summary>
    /// The water's density for what is not the displacement fit (kg a unit³: 1000 kg/m³).
    /// </summary>
    const float Water = 1;
    /// <summary>
    /// The pressure on a face moving into the water and the pull on one leaving it, as shares of the water's dynamic pressure on its speed across
    /// the face (½ρv²).
    /// </summary>
    const float PressureDrag = 1, SuctionDrag = 0.4f;
    /// <summary>
    /// The radiation damping: the pressure on a face moving across at a speed, over ρ √(g T) times that speed (T the design draft).
    /// </summary>
    const float Radiation = 0.5f;
    /// <summary>
    /// The most a face crossing the surface is slammed, as a share of the water's dynamic pressure (a flat bottom's); a face at a deadrise β is
    /// slammed π / (2 tan β) of it (Wagner's wedge).
    /// </summary>
    const float MostSlam = 20;
    /// <summary>
    /// The least draft reckoned with (units).
    /// </summary>
    const float MinDraft = 1;
    /// <summary>
    /// A hull coming to rest on the still water (<see cref="Settle"/>): how much harder than critically its heave, roll and pitch are damped
    /// then, and the most it may still rise or sink (units a second) and roll or pitch (radians a second) to count as lying still on it
    /// (<see cref="Still"/>): a few millimetres and a few hundredths of a degree off where it floats.
    /// </summary>
    const float SettleDamping = 0.5f, SettleRise = 0.1f, SettleRoll = 0.002f;
    /// <summary>
    /// The tilts (degrees) up to which a hull's motion in the water's plane is all the plane's (<see cref="HullPlane"/>) and past which it is
    /// all its faces': a model of a hull under way, its screws, rudders and hold, means nothing to one on its side or on its end, and kept on
    /// one pitchpoled by its anchor it flung it off at twice its speed.
    /// </summary>
    const float UprightTilt = 45, CapsizedTilt = 75;
    [ThreadStatic] static Vector3[]? t_points;
    [ThreadStatic] static float[]? t_depths, t_rates;
    [ThreadStatic] static List<HullShape.WetFace>? t_wet;

    /// <summary>
    /// One step of <paramref name="dt"/> seconds in <paramref name="water"/>: the water's forces on the hull's wet part (its buoyancy
    /// <paramref name="afloat"/> of it: a wreck's hull fills); then, with any of it under the water, its motion in the water's plane by its
    /// screws' immersion (<see cref="Vehicle.Immersion"/>), its rudders, thrusters and the water's hold (<see cref="HullPlane"/>).
    /// </summary>
    public static void Step(Vehicle v, VehiclePhysics physics, DriveInput input, float watts, float dt, float afloat = 1, HullSea.Water water = default)
    {
        var d = v.Definition;
        var hull = d.Hull ?? new WaterHull();
        var shape = HullShape.Of(d);
        var body = physics.Simulation.Bodies[v.Body];
        var pose = body.Pose;
        var origin = pose.Position - Vector3.Transform(d.CentreOfMass, pose.Orientation);
        var wet = Wet(shape, pose, origin, water, out var rates);
        // The water moved with the hull is carried by the water's own motion: with it, the hull rides a long wave as the water does.
        var moved = WaterMotion(shape, rates);
        var carried = v.WaterWas is { } was ? moved - was : Vector3.Zero;
        v.WaterWas = moved;
        v.Immersion = Immersed(ScrewDepth(d, pose, origin, water), Draft(d, hull, v.Mass));
        (v.BowThrust, v.SternThrust) = (0, 0);
        if (wet.Count == 0)
        {
            // Out of the water: nothing holds it but its lines.
            v.Added = default;
            var lines = new Forces();
            Lines(v, body, pose, d, v.Mass, ref lines);
            body.ApplyLinearImpulse(lines.Force * dt);
            body.ApplyAngularImpulse(lines.Torque * dt);
            return;
        }

        var forward = Vector3.Transform(Vector3.UnitZ, pose.Orientation);
        // What moves the hull along its length, across in the water's plane and turns it about the up is the plane's (HullPlane), not the
        // faces'. Its way is taken along its own length, as tilted: a hull pitched on its way drives its bottom into the water, which lifts it
        // (taken level, a planing skiff no longer hopped off a crest).
        var beside = Vector3.Normalize(new Vector3(forward.Z, 0, -forward.X) + new Vector3(1e-6f, 0, 0));
        var velocity = body.Velocity.Linear;
        var spin = body.Velocity.Angular;
        float along = Vector3.Dot(velocity, forward);
        // Capsized or pitched on end, the plane's model of a hull under way no longer holds: the faces take the water's forces in its stead.
        float upright = Upright(pose.Orientation);
        var plane = (forward * along + beside * Vector3.Dot(velocity, beside)) * upright;
        var turning = new Vector3(0, spin.Y * upright, 0);
        float density = shape.Density, mass = v.Mass;
        var under = HullShape.Under(wet, origin, pose.Orientation);

        // The most pressure a face may take in a step: what stops its share of the hull's mass, by its share of the hull's surface facing its
        // motion (half of it), never more (Kerner's stopping force): an impact stops the hull but never throws it back.
        float stops = 2 * mass / (dt * shape.Surface);
        float radiation = Radiation * density * MathF.Sqrt(VehiclePhysics.Gravity * MathF.Max(hull.Draft, MinDraft));
        var forces = new Forces();
        float buoyancy = 0;
        foreach (var f in wet)
        {
            var vector = f.Area;
            float size = vector.Length();
            if (size < HullShape.LeastArea) continue;

            var normal = vector / size;
            var centre = f.Middle;
            var r = centre - pose.Position;

            // The water's pressure at its depth, at its centre of pressure.
            var lift = -density * VehiclePhysics.Gravity * f.Depth * afloat * vector;
            buoyancy += lift.Y;
            forces.Add(lift, f.Pressure - pose.Position);

            // Its motion across the water, the water rising with the waves, less the hull's motion in the water's plane.
            var moving = velocity + Vector3.Cross(spin, r) - new Vector3(0, f.Rate, 0) - plane - Vector3.Cross(turning, r);
            float into = Vector3.Dot(moving, normal);
            float dynamic = density * into * into / 2;
            float pressure = into > 0 ? PressureDrag * dynamic + (f.Crossing ? Slam(normal) * dynamic : 0) : -SuctionDrag * dynamic;
            pressure = Math.Clamp(pressure + radiation * into, -stops * MathF.Abs(into), stops * MathF.Abs(into));

            // The way lifts a face it drives into the water: a raked bow, a bottom trimmed up.
            float driven = upright * along * Vector3.Dot(forward, normal);
            float planing = driven > 0 ? MathF.Min(PressureDrag * density * driven * driven / 2, stops * driven) : 0;
            forces.Add(-pressure * vector - new Vector3(0, planing * vector.Y, 0), r);
        }

        var inertia = body.LocalInertia.InverseInertiaTensor;
        v.Added = shape.Added(under, buoyancy / VehiclePhysics.Gravity, inertia.ZZ > 0 ? 1 / inertia.ZZ : 0);
        bool anchored = Lines(v, body, pose, d, mass, ref forces);

        HullInertia.Apply(body, forces.Force, forces.Torque, v.Added, dt, carried);
        bool idle = Idle(v);
        HullPlane.Step(v, body, d, hull, input, watts, shape.WetShare(under), dt, idle || anchored, upright);
        if (idle || anchored) Settle(v, body, Draft(d, hull, mass), dt);
    }

    /// <summary>
    /// The pulls of <paramref name="v"/>'s anchors' lines added to <paramref name="forces"/>, each taken up no harder than the body as it
    /// moves at the line's point (<see cref="Tether.Pull"/>); whether any holds it.
    /// </summary>
    static bool Lines(Vehicle v, BodyReference body, RigidPose pose, VehicleDefinition d, float mass, ref Forces forces)
    {
        bool any = false;
        for (int i = 0; i < v.Anchors.Length; i++)
        {
            if (VehicleAnchors.TetherOf(v, i) is not { } line) continue;

            var at = line.Point(pose, d.CentreOfMass);
            var (pull, _) = line.Pull(pose, body.Velocity, d.CentreOfMass, mass, Reduced(body, at - pose.Position, line.Direction(at)));
            forces.Add(pull, at - pose.Position);
            any = true;
        }

        return any;
    }

    /// <summary>
    /// The mass <paramref name="body"/> has at <paramref name="offset"/> from its centre of mass against a push along <paramref name="along"/>
    /// (a unit vector): its own and its turn's, the less the further off its middle the push turns it.
    /// </summary>
    static float Reduced(BodyReference body, Vector3 offset, Vector3 along)
    {
        var inertia = body.LocalInertia;
        var turn = body.Pose.Orientation;
        var arm = Vector3.Transform(Vector3.Cross(offset, along), Quaternion.Conjugate(turn));
        var t = inertia.InverseInertiaTensor;
        var spun = new Vector3(t.XX * arm.X + t.YX * arm.Y + t.ZX * arm.Z, t.YX * arm.X + t.YY * arm.Y + t.ZY * arm.Z, t.ZX * arm.X + t.ZY * arm.Y + t.ZZ * arm.Z);
        float inverse = inertia.InverseMass + Vector3.Dot(arm, spun);
        return inverse > 0 ? 1 / inverse : float.PositiveInfinity;
    }

    /// <summary>
    /// How much of a hull at <paramref name="orientation"/> is still upright for the plane's model (<see cref="HullPlane"/>): all of it tilted up
    /// to <see cref="UprightTilt"/>, none past <see cref="CapsizedTilt"/>.
    /// </summary>
    internal static float Upright(Quaternion orientation)
    {
        float up = Vector3.Transform(Vector3.UnitY, orientation).Y;
        float from = MathF.Cos(CapsizedTilt * MathF.PI / 180), to = MathF.Cos(UprightTilt * MathF.PI / 180);
        return up >= to ? 1 : up <= from ? 0 : (up - from) / (to - from);
    }

    /// <summary>
    /// Whether nothing drives hull <paramref name="v"/>: nobody steers it, or no order, tactic or hand of the player's does (an anchor taking
    /// hold ends them, <see cref="VehicleAnchors.Holding"/>). Nothing but its anchors holds such a hull in place (decided by the user, a captain aboard or not): its screws
    /// idle, nothing brakes it (<see cref="HullPlane"/>) and the waves drift it where they will; on still water it settles (<see cref="Settle"/>).
    /// One whose order ended is driven until its screws have stopped it (<see cref="Vehicle.Stops"/>, decided by the user; held at once,
    /// a ship stopped within a second); one that loses its captain or its engine runs on until the water has slowed it. A captain's return to where
    /// it came to rest was tried and taken out: a big hull without thrusters made wide loops to get back.
    /// </summary>
    internal static bool Idle(Vehicle v)
    {
        var route = v.Route;
        // With its screws dead nothing stops it (Stops): its driver's brake would hold it in place.
        bool driven = route.Goal is not null || route.Final is not null || route.Tactic is not null || route.Steering || v.Stops;
        return v.Driver.IsNone || !driven;
    }

    /// <summary>
    /// A hull nothing drives (<see cref="Idle"/>) or at anchor comes to rest on the still water as its share of the waves goes (<see cref="Vehicle.SeaShare"/>):
    /// its heave, roll and pitch are damped critically for its draft's period (√(g/T), a box's), so its buoyancy brings it to its draft, level,
    /// without bobbing, eased as a kneeling vehicle is lowered on its springs; only then it is held (<see cref="Still"/>). Held at the moment
    /// it stood still, a hull in a trough stayed there, a metre deep, and one shoved across froze in its roll. Its turn about its up is the
    /// plane's (<see cref="HullPlane"/>).
    /// </summary>
    static void Settle(Vehicle v, BodyReference body, float draft, float dt)
    {
        float calm = 1 - v.SeaShare;
        if (!(calm > 0)) return;

        float rate = calm * SettleDamping * 2 * MathF.Sqrt(VehiclePhysics.Gravity / MathF.Max(draft, MinDraft)), keep = 1 / (1 + rate * dt);
        var up = Vector3.Transform(Vector3.UnitY, body.Pose.Orientation);
        var spin = body.Velocity.Angular;
        float yaw = Vector3.Dot(spin, up);
        body.Velocity.Angular = up * yaw + (spin - up * yaw) * keep;
        // Its rise as the scene will have it, after gravity's step: damped before it, the hull settled deeper than it floats.
        float fall = VehiclePhysics.Gravity * dt;
        body.Velocity.Linear.Y = (body.Velocity.Linear.Y - fall) * keep + fall;
    }

    /// <summary>
    /// Whether hull <paramref name="v"/> moving at <paramref name="velocity"/> lies still on the water: neither rising nor sinking, rolling nor
    /// pitching more than a settled hull does (<see cref="SettleRise"/>, <see cref="SettleRoll"/>). What it must be before it is held.
    /// </summary>
    internal static bool Still(Vehicle v, BodyVelocity velocity)
    {
        var up = Vector3.Transform(Vector3.UnitY, v.Rotation);
        var spin = velocity.Angular;
        return MathF.Abs(velocity.Linear.Y) < SettleRise && (spin - up * Vector3.Dot(spin, up)).Length() < SettleRoll;
    }

    /// <summary>
    /// The wet pieces of <paramref name="shape"/> where the body stands in <paramref name="water"/>, in the world, and how fast the water rises under each of
    /// its corners (<paramref name="rates"/>). Both are the thread's own and good until the next hull's.
    /// </summary>
    static List<HullShape.WetFace> Wet(HullShape shape, RigidPose pose, Vector3 origin, HullSea.Water water, out float[] rates)
    {
        int count = shape.Vertices.Length;
        if (t_points is null || t_points.Length < count) (t_points, t_depths, t_rates) = (new Vector3[count], new float[count], new float[count]);
        t_wet ??= [];
        var (points, depths) = (t_points, t_depths!);
        rates = t_rates!;
        for (int i = 0; i < count; i++)
        {
            var point = origin + Vector3.Transform(shape.Vertices[i], pose.Orientation);
            var (surface, rate) = water.At(point.X, point.Z);
            (points[i], depths[i], rates[i]) = (point, surface - point.Y, rate);
        }

        HullShape.Clip(points, shape.Triangles, depths, rates, t_wet);
        return t_wet;
    }

    /// <summary>
    /// How the water under <paramref name="shape"/> moves, from how fast it rises under each of its corners (<paramref name="rates"/>): its
    /// surface's pitch rate about the hull's x, its rise (units a second) and its roll rate about the hull's z (radians a second), the rise's
    /// mean and its slopes along and across the hull fitted by least squares.
    /// </summary>
    static Vector3 WaterMotion(HullShape shape, float[] rates)
    {
        var corners = shape.Vertices;
        int count = corners.Length;
        float rise = 0, x = 0, z = 0;
        for (int i = 0; i < count; i++) (rise, x, z) = (rise + rates[i], x + corners[i].X, z + corners[i].Z);
        (rise, x, z) = (rise / count, x / count, z / count);
        float alongRise = 0, along = 0, acrossRise = 0, across = 0;
        for (int i = 0; i < count; i++)
        {
            float dz = corners[i].Z - z, dx = corners[i].X - x, r = rates[i] - rise;
            (alongRise, along, acrossRise, across) = (alongRise + dz * r, along + dz * dz, acrossRise + dx * r, across + dx * dx);
        }

        // Its bow rising turns it about -x, its +x side rising about +z.
        return new Vector3(along > 0 ? -alongRise / along : 0, rise, across > 0 ? acrossRise / across : 0);
    }

    /// <summary>
    /// How hard a face with outward <paramref name="normal"/> crossing the surface is slammed going into the water, as a share of the water's
    /// dynamic pressure: a face looking down by its deadrise (π / (2 tan β), no more than <see cref="MostSlam"/>); none looking sideways or up.
    /// </summary>
    static float Slam(Vector3 normal)
    {
        if (!(normal.Y < 0)) return 0;

        float flat = -normal.Y, steep = MathF.Sqrt(MathF.Max(0, 1 - flat * flat));
        return steep * MostSlam < MathF.PI / 2 * flat ? MostSlam : MathF.PI / 2 * flat / steep;
    }

    /// <summary>
    /// The water's forces on a hull for one step, summed: the force and its torque about the centre of mass (world axes).
    /// </summary>
    struct Forces
    {
        public Vector3 Force, Torque;

        /// <summary>
        /// <paramref name="force"/> at <paramref name="offset"/> from the centre of mass.
        /// </summary>
        public void Add(Vector3 force, Vector3 offset)
        {
            Force += force;
            Torque += Vector3.Cross(offset, force);
        }
    }

    /// <summary>
    /// How deep a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms floats (units).
    /// </summary>
    internal static float Draft(VehicleDefinition d, WaterHull hull, float mass) => MathF.Max(hull.Draft * mass / MathF.Max(d.DesignMass, 1), MinDraft);
}
