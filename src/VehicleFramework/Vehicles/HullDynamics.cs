using System.Numerics;
using BepuPhysics;
using Meitou.Data.World;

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
/// </summary>
internal static class HullDynamics
{
    /// <summary>
    /// The water's density for what is not the displacement fit (kg a unit³: 1000 kg/m³).
    /// </summary>
    const float Water = 1;
    /// <summary>
    /// The resistance law (<see cref="Resistance"/>): the share of the shaft power the empirical laws give that is the water's resistance
    /// times the speed (a working hull's propulsive efficiency); the Admiralty coefficient of a blunt hull and what a fine entrance adds to it
    /// (Δ^⅔ V³ / P, tonnes, knots, kW); Crouch's constant of a blunt hull and what a fine entrance adds (mph over √(hp / lb)); the hull speed
    /// over the root of the waterline length (knots, metres); and the wall: from <see cref="WallFrom"/> of the hull speed the power a
    /// displacing hull needs grows by <see cref="Wall"/> times the fourth power of the share past it. Calibrated on the stock hulls' targets and
    /// real craft (a 41 m, 600 t trawler on 1,190 kW at 13 kn; a 6 m, 1.7 t runabout on 149 kW at 40 kn; a 15 ft skiff; a 12.8 m, 12.8 t hull on
    /// 110 kW at 7.5 kn, 91% of its hull speed).
    /// </summary>
    const double Propulsive = 0.65, AdmiraltyBlunt = 110, AdmiraltyFine = 400, CrouchBlunt = 100, CrouchFine = 240, HullSpeed = 2.43,
        WallFrom = 0.7, Wall = 1000;
    /// <summary>
    /// Knots and miles an hour in metres a second, pounds in a kilogram and watts in a horsepower.
    /// </summary>
    const double Knot = 0.514444, Mile = 0.44704, Pounds = 2.20462, Horsepower = 745.7;
    /// <summary>
    /// A screw's response by the hull's design mass: the root of its tonnes in seconds, from <see cref="LeastResponse"/> to
    /// <see cref="MostResponse"/>; paddles answer in <see cref="PaddleResponse"/>.
    /// </summary>
    const float LeastResponse = 1, MostResponse = 15, PaddleResponse = 0.5f;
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
    /// The throttle from which the screw's wash turns the hull in full, and the share of that wash going astern (the screw then pulls the water
    /// off the rudder).
    /// </summary>
    const float WashThrottle = 0.04f, AsternWash = 0.35f;
    /// <summary>
    /// The speed (units per second) above which the hull's way is its motion's direction, not its throttle's.
    /// </summary>
    const float MovingSpeed = 1;
    /// <summary>
    /// The least <see cref="WaterHull.TurnLengths"/> the turn rate is worked out with.
    /// </summary>
    const float MinTurnLengths = 0.1f;
    /// <summary>
    /// How deep the stern's bottom must be in the water for its screw to push fully, as a share of the draft, and the least (units).
    /// </summary>
    const float ScrewShare = 0.5f, MinScrew = 0.5f;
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
    /// How far off the middle line two screws must be (a share of the beam) to turn the hull one ahead and one astern.
    /// </summary>
    const float ApartShare = 0.1f;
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
        var wet = Wet(shape, pose, origin, water);
        // The water moved with the hull is carried by the water's own motion: with it, the hull rides a long wave as the water does.
        var moved = WaterMotion(shape, t_rates!);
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
    /// The wet pieces of <paramref name="shape"/> where the body stands in <paramref name="water"/>, in the world.
    /// </summary>
    static List<HullShape.WetFace> Wet(HullShape shape, RigidPose pose, Vector3 origin, HullSea.Water water)
    {
        int count = shape.Vertices.Length;
        if (t_points is null || t_points.Length < count) (t_points, t_depths, t_rates) = (new Vector3[count], new float[count], new float[count]);
        t_wet ??= [];
        var (points, depths, rates) = (t_points, t_depths!, t_rates!);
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
    /// How deep the screw of <paramref name="d"/> lies in the water (units; below 0 out of it).
    /// </summary>
    static float ScrewDepth(VehicleDefinition d, RigidPose pose, Vector3 origin, HullSea.Water water)
    {
        var point = origin + Vector3.Transform(HullScrew.Position(d), pose.Orientation);
        return water.At(point.X, point.Z).Height - point.Y;
    }

    /// <summary>
    /// Moves screw <paramref name="i"/> of hull <paramref name="v"/> (0: its main one, <see cref="Vehicle.ScrewShare"/>; the others
    /// <see cref="Vehicle.MoreScrewShares"/>) for one step toward <paramref name="asked"/> at its response's rate (<see cref="ResponseOf"/>):
    /// to go the other way it first comes back to idle, where its gear is shifted. With the engine stopped it runs down to idle. Its share
    /// now, signed: ahead or astern.
    /// </summary>
    internal static float Follow(Vehicle v, VehicleDefinition d, int i, float asked, float dt)
    {
        if (!(v.EngineRuns || d.Power.Source == PowerSource.Manual)) asked = 0;
        float now = i == 0 ? v.ScrewShare : v.MoreScrewShares[i - 1], step = dt / ResponseOf(d);
        float toward = now * asked < 0 ? 0 : asked;
        now = now < toward ? MathF.Min(toward, now + step) : MathF.Max(toward, now - step);
        if (i == 0) v.ScrewShare = now;
        else v.MoreScrewShares[i - 1] = now;
        return now;
    }

    /// <summary>
    /// Whether any of hull <paramref name="v"/>'s screws still turns: held so, one stopped hard by its anchor's chain kept its screws turning.
    /// </summary>
    internal static bool Turning(Vehicle v)
    {
        if (v.ScrewShare != 0) return true;

        foreach (float share in v.MoreScrewShares)
            if (share != 0) return true;

        return false;
    }

    /// <summary>
    /// What a driver's <paramref name="input"/> asks of the screws of hull <paramref name="v"/> going <paramref name="along"/>: its throttle,
    /// else its brake as the screws turned against its way. A hull that is <paramref name="moored"/> (nothing drives it,
    /// <see cref="Idle"/>, or it lies at anchor) idles its screws: nobody commands them (braked by them against every
    /// surge of the waves, a parked hull's engine worked to and fro with them).
    /// </summary>
    internal static float Asked(Vehicle v, VehicleDefinition d, DriveInput input, float along, bool moored)
    {
        if (input.Throttle != 0) return Math.Clamp(input.Throttle, -1, 1);

        return input.Brake > 0 && !moored && MathF.Abs(along) > MovingSpeed ? -MathF.Sign(along) * MathF.Min(1, input.Brake) : 0;
    }

    /// <summary>
    /// The push of screw <paramref name="i"/> of <paramref name="d"/> at <paramref name="share"/> of it (<see cref="HullScrew"/>; astern
    /// <see cref="WaterHull.Astern"/> of it), whichever way the hull goes <paramref name="along"/> (against its way, its push from rest), a force
    /// in the world's units along the hull. Nothing holds it to the top speed: the water does. Paddlers keep the pace given them (a paddled hull's
    /// <see cref="VehicleDefinition.TopSpeed"/>, and <see cref="TopSpeeds.Astern"/> astern).
    /// </summary>
    internal static float Drive(VehicleDefinition d, WaterHull hull, int i, float share, float along, float watts)
    {
        if (share == 0) return 0;
        float scale = share * (share < 0 ? hull.Astern : 1);
        if (along * share < 0) return scale * HullScrew.Thrust(d, i, watts, 0);
        if (d.Power.Source == PowerSource.Manual && MathF.Abs(along) > (share < 0 ? TopSpeeds.Astern(d) : d.TopSpeed)) return 0;

        return scale * HullScrew.Thrust(d, i, watts, MathF.Abs(along));
    }

    /// <summary>
    /// Whether <paramref name="d"/> has screws off its middle line on both sides (<see cref="ApartShare"/> of its beam): its helmsman turns it
    /// with one ahead and one astern.
    /// </summary>
    internal static bool ScrewsApart(VehicleDefinition d)
    {
        bool left = false, right = false;
        float apart = ApartShare * d.Size.X;
        for (int i = 0; i < HullScrew.Count(d); i++)
        {
            float x = HullScrew.Of(d, i).Position.X - d.CentreOfMass.X;
            (left, right) = (left || x < -apart, right || x > apart);
        }

        return left && right && d.Power.Source != PowerSource.Manual;
    }

    /// <summary>
    /// Whether <paramref name="d"/> goes sideways (side thrusters fitted).
    /// </summary>
    internal static bool Strafes(VehicleDefinition d) => d.Medium == VehicleMedium.Water && HullThrust.Fitted(d);

    /// <summary>
    /// The steady sideways speed (units a second) of a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms on calm water
    /// with its thrusters full across, its heading held (0: it does not go sideways).
    /// </summary>
    internal static float StrafeSpeed(VehicleDefinition d, float mass) => Strafes(d) ? HullPlane.Strafe(d, mass) : 0;

    /// <summary>
    /// Whether <paramref name="d"/> turns lying still with no way on: by its thrusters, or its screws apart.
    /// </summary>
    internal static bool TurnsOnSpot(VehicleDefinition d) => d.Medium == VehicleMedium.Water && (HullThrust.Fitted(d) || ScrewsApart(d));

    /// <summary>
    /// The steady turn (radians a second) of a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms on
    /// <paramref name="watts"/> lying still (0: it does not turn so), no faster than its helmsman asks.
    /// </summary>
    internal static float SpotTurn(VehicleDefinition d, float mass, float watts)
    {
        if (!TurnsOnSpot(d)) return 0;
        var hull = d.Hull ?? new WaterHull();
        return MathF.Min(hull.TurnRate * hull.Wash, HullPlane.Spot(d, mass, watts));
    }

    /// <summary>
    /// The screws' share of their full push now, signed by the way they push the hull on the whole (1: full ahead, -1: full astern;
    /// <see cref="Vehicle.ScrewShare"/>, following its driver at its response's rate): their mean. What its sound goes by.
    /// </summary>
    public static float Screw(Vehicle v)
    {
        float sum = v.ScrewShare;
        foreach (var share in v.MoreScrewShares) sum += share;
        return sum / (1 + v.MoreScrewShares.Length);
    }

    /// <summary>
    /// How hard the screws work now, ahead or astern (0 to 1): their shares' mean size. What its engine burns by.
    /// </summary>
    public static float Work(Vehicle v)
    {
        float sum = MathF.Abs(v.ScrewShare);
        foreach (var share in v.MoreScrewShares) sum += MathF.Abs(share);
        return sum / (1 + v.MoreScrewShares.Length);
    }

    /// <summary>
    /// The turn rate (radians a second, unsigned) a hull of <paramref name="d"/> is described with going <paramref name="along"/> on
    /// <paramref name="throttle"/>: its way through the water turns it on an arc <see cref="WaterHull.TurnLengths"/> of its lengths wide, the
    /// screw's wash on its rudder by <see cref="WaterHull.Wash"/> of its <see cref="WaterHull.TurnRate"/> (a third of that astern), and as much
    /// lying still where it turns on the spot (<see cref="TurnsOnSpot"/>), whichever is more, and never faster than its turn rate. What its
    /// helmsman asks of the rudder, not what the rudder makes (<see cref="SteadyTurn"/>).
    /// </summary>
    internal static float Described(VehicleDefinition d, WaterHull hull, float along, float throttle)
    {
        float flow = MathF.Min(hull.TurnRate, MathF.Abs(along) / (MathF.Max(hull.TurnLengths, MinTurnLengths) * d.Size.Z));
        float wash = hull.TurnRate * hull.Wash * MathF.Min(1, MathF.Abs(throttle) / WashThrottle) * (throttle < 0 ? AsternWash : 1);
        float spot = TurnsOnSpot(d) ? hull.TurnRate * hull.Wash : 0;
        return MathF.Max(flow, MathF.Max(wash, spot));
    }

    /// <summary>
    /// How long <paramref name="d"/>'s screw takes from idle to full (seconds): its <see cref="WaterHull.Response"/>, else by its size, the root
    /// of its design mass in tonnes (a skiff's second, a 600 t ship's fifteen); paddles answer at once.
    /// </summary>
    public static float ResponseOf(VehicleDefinition d)
    {
        if (d.Hull?.Response is { } response) return response;
        if (d.Power.Source == PowerSource.Manual) return PaddleResponse;

        return Math.Clamp(MathF.Sqrt(d.DesignMass / 1000), LeastResponse, MostResponse);
    }

    /// <summary>
    /// The water's resistance to a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms going <paramref name="speed"/> units a
    /// second along its length on calm water (a force in the world's units), from what it is: its displacement, its waterline length and its
    /// form's entrance (<see cref="HullForm.Entrance"/>: a fine bow is the better hull), times its <see cref="WaterHull.Drag"/>. Whichever of two
    /// laws needs the less power: displacing, the Admiralty relation (power as its displacement to the ⅔ and the speed's cube) with a wall
    /// near its hull speed (2.43 √L knots), set by its length; planing, Crouch's (power as its weight and the speed's square), which a light,
    /// powerful hull reaches past the hump between them. Each law gives the shaft power, of which <see cref="Propulsive"/> is the water's.
    /// </summary>
    public static float Resistance(VehicleDefinition d, float speed, float mass)
    {
        if (!(speed > 0 && mass > 0)) return 0;

        var hull = d.Hull ?? new WaterHull();
        double entrance = Math.Clamp((hull.Form ?? new HullForm()).Entrance, 0, 1);
        double metres = speed / 10.0, knots = metres / Knot, length = Math.Max(HullShape.Of(d).Length / 10.0, 0.1);
        double past = Math.Max(0, knots / (HullSpeed * Math.Sqrt(length)) - WallFrom);
        double displacing = Math.Pow(mass / 1000.0, 2.0 / 3) * knots * knots * knots / (AdmiraltyBlunt + AdmiraltyFine * entrance)
            * (1 + Wall * past * past * past * past) * 1000;
        double crouch = metres / Mile / (CrouchBlunt + CrouchFine * entrance), planing = mass * Pounds * crouch * crouch * Horsepower;
        return (float)(Propulsive * Math.Min(displacing, planing) / metres * 10 * hull.Drag);
    }

    /// <summary>
    /// The least deceleration (units per second squared) a hull of <paramref name="mass"/> kilograms on <paramref name="watts"/> stops
    /// from any speed up to its top speed going <paramref name="way"/> (1 ahead, -1 astern) with its brake full on: its screws' push from rest
    /// against that way, with the water it moves along with it, the least at the end of the stop where the resistance is gone; no less than its
    /// <see cref="VehicleDefinition.Braking"/>. Its screws come to it only after <see cref="StopLag"/>. What the drivers plan its stops by.
    /// </summary>
    public static float Stopping(VehicleDefinition d, float mass, float watts, float way)
    {
        var hull = d.Hull ?? new WaterHull();
        if (!(watts > 0 && mass > 0)) return d.Braking;

        return MathF.Max(d.Braking, HullScrew.Thrust(d, watts, 0) * (way > 0 ? hull.Astern : 1) / HullInertia.Along(mass));
    }

    /// <summary>
    /// The seconds a hull of <paramref name="d"/> under way loses to its screw before it stops at <see cref="Stopping"/>: back to idle from full
    /// and on to full the other way, as much as it goes on at its speed (half the second leg's).
    /// </summary>
    public static float StopLag(VehicleDefinition d) => 1.5f * ResponseOf(d);

    /// <summary>
    /// How far (units) a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms on <paramref name="watts"/> going
    /// <paramref name="speed"/> ahead goes on with its screws put full astern: on at its speed while they come round (<see cref="StopLag"/>),
    /// then at its least deceleration (<see cref="Stopping"/>); its resistance shortens it.
    /// </summary>
    internal static float StopDistance(VehicleDefinition d, float mass, float watts, float speed)
    {
        float a = Stopping(d, mass, watts, 1);
        return MathF.Abs(speed) * StopLag(d) + speed * speed / (2 * MathF.Max(a, 1e-3f));
    }

    /// <summary>
    /// The seconds a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms on <paramref name="watts"/> takes to lie stopped from
    /// <paramref name="speed"/> on calm water, at most: its screws coming round (<see cref="StopLag"/>), its least deceleration
    /// (<see cref="Stopping"/>) and its screws back to idle.
    /// </summary>
    internal static float StopSeconds(VehicleDefinition d, float mass, float watts, float speed) =>
        StopLag(d) + MathF.Abs(speed) / MathF.Max(Stopping(d, mass, watts, 1), 1e-3f) + ResponseOf(d);

    /// <summary>
    /// The seconds a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms on <paramref name="watts"/> takes from rest to
    /// <paramref name="speed"/> (units per second) at full throttle, at most: its screws coming up to full, then their push from rest against the
    /// water it moves along with it. What its driver waits before it counts it stuck.
    /// </summary>
    public static float Gathering(VehicleDefinition d, float mass, float watts, float speed)
    {
        float push = watts > 0 && mass > 0 ? HullScrew.Thrust(d, watts, 0) / HullInertia.Along(mass) : 0;
        return ResponseOf(d) + (push > 0 ? speed / push : 0);
    }

    /// <summary>
    /// How much of a screw under a stern <paramref name="depth"/> units deep in the water pushes, for a hull of <paramref name="draft"/>: all of it
    /// from <see cref="ScrewShare"/> of the draft down, none out of the water, in a straight line between.
    /// </summary>
    internal static float Immersed(float depth, float draft) => Math.Clamp(depth / MathF.Max(MinScrew, ScrewShare * draft), 0, 1);

    /// <summary>
    /// How deep a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms floats (units).
    /// </summary>
    internal static float Draft(VehicleDefinition d, WaterHull hull, float mass) => MathF.Max(hull.Draft * mass / MathF.Max(d.DesignMass, 1), MinDraft);

    /// <summary>
    /// The steady turn rate (radians a second) of a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms going
    /// <paramref name="speed"/> (units a second) with its helm hard over and its screws holding that speed, no faster than its helmsman asks
    /// (<see cref="Described"/>): its rudders against the water's hold on its sway and turn (<see cref="HullPlane"/>). What its arcs are planned
    /// with.
    /// </summary>
    public static float SteadyTurn(VehicleDefinition d, float mass, float speed) => HullPlane.Turning(d, mass, speed).Rate;

    /// <summary>
    /// The radius (units) of the steady turn of a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms going
    /// <paramref name="speed"/> (<see cref="SteadyTurn"/>; infinite: it does not turn).
    /// </summary>
    internal static float TurnRadius(VehicleDefinition d, float mass, float speed) =>
        SteadyTurn(d, mass, speed) is var rate && rate > 0 ? speed / rate : float.PositiveInfinity;

    /// <summary>
    /// The seconds a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms going <paramref name="speed"/> (units a second:
    /// what it makes, <see cref="Attainable"/>) takes to come round a half turn with its helm hard over, from a straight run (its turn
    /// growing to its steady one, <see cref="SteadyTurn"/>). What its driver waits before it counts an order astern as getting nowhere.
    /// </summary>
    public static float HalfTurn(VehicleDefinition d, float mass, float speed) => HullPlane.Turning(d, mass, speed).Half;

    /// <summary>
    /// The speed the hull makes at full throttle on <paramref name="watts"/> weighing <paramref name="mass"/> kilograms (units per second): where
    /// its drive meets the water's resistance (<see cref="TopSpeeds.Hull"/>). An engine's top speed is that very speed on its full power with
    /// its design mass; a paddled hull's is the pace given it, which its paddlers may not reach and never pass.
    /// </summary>
    public static float Attainable(VehicleDefinition d, float watts, float mass)
    {
        float makes = TopSpeeds.Hull(d, watts, mass: mass);
        return d.Power.Source == PowerSource.Manual ? MathF.Min(makes, d.TopSpeed) : makes;
    }
}
