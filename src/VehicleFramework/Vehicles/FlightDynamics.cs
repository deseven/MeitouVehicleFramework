using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The forces on an air vehicle, one physics step at a time. Its wheels hold it up on the ground as a ground
/// vehicle's do, brakes on. While its pilot flies it, the rotor lifts along the body's up: as much as holds its weight and gives the rise
/// the pilot asks, within what its engine's power lifts with that rotor (<see cref="FlightDefinition.Thrust"/>); the body leans toward
/// the way it is to speed up (the lift's flat part is all that moves it over the ground, against the air's drag) and turns its nose to
/// its heading. Without lift (broken, nobody at the controls) it falls, turning about its mast while the rotor runs down. One lifted
/// by gas (<see cref="GasLift"/>) is flown by <see cref="Float"/> instead.
/// </summary>
internal static class FlightDynamics
{
    /// <summary>
    /// How hard the lean answers the speed it lacks over the ground (per second), and the rise it lacks (per second), and the most of
    /// gravity the rise may ask for or give up.
    /// </summary>
    internal const float VelocityGain = 1.2f;
    const float RiseGain = 3, RiseShare = 0.5f;
    /// <summary>
    /// How fast the body turns toward the attitude it wants (per second of the angle off), the fastest it leans over (radians per
    /// second), and how fast its spin follows (per second).
    /// </summary>
    const float AttitudeGain = 3, LeanRate = 1.6f, SpinResponse = 4;
    /// <summary>
    /// The share of its weight the rotor carries from which the body's attitude is the rotor's to set (on its wheels with less lift, the
    /// ground's), and the span over which that comes in.
    /// </summary>
    const float AuthorityFrom = 0.6f, AuthoritySpan = 0.3f;
    /// <summary>
    /// How fast a falling one is turned about its mast by its rotor still running (radians per second squared at full speed).
    /// </summary>
    const float FallSpin = 2.5f;
    /// <summary>
    /// The least of the body's up (its cosine to vertical) the lift is divided by, so a body on its side does not ask for endless lift.
    /// </summary>
    const float MinUpForLift = 0.5f;
    /// <summary>
    /// How much more a body's spin follows its wanted attitude with full steadiness (1 + this).
    /// </summary>
    const float SteadyResponseGain = 3;

    /// <summary>
    /// One step of <paramref name="dt"/> seconds: the wheels and the air's drag, then the rotor's lift and the body's attitude.
    /// </summary>
    public static void Step(Vehicle v, VehiclePhysics physics, VehicleDynamics.Surfaces surfaces, float dt, float time)
    {
        VehicleDynamics.Step(v, physics, surfaces, DriveInput.Hold, 0, dt);
        if (v.Flight is not { } f || v.Definition.Flight is not { } flight) return;

        var body = physics.Simulation.Bodies[v.Body];
        var up = Vector3.Transform(Vector3.UnitY, body.Pose.Orientation);
        f.Lift = 0;
        float mass = v.Mass, weight = mass * VehiclePhysics.Gravity;
        (f.Thrust, f.Turn) = (0, 0);
        if (flight.Gas is { } gas)
        {
            Float(v, body, f, flight, gas, dt, time);
            return;
        }

        float most = flight.Thrust(v.Watts * f.Power) * f.Rotor * f.Rotor;
        if (!f.Flown)
        {
            if (f.Phase == FlightPhase.Falling) Fall(body, up, weight, most, f.Rotor, dt);
            if (f.Lurch is { } way)
            {
                // Its controls let go: a shove that way and a tumble over that side.
                var off = new Vector3(MathF.Sin(way), 0, MathF.Cos(way));
                body.Velocity.Linear += off * LurchPush;
                body.Velocity.Angular += new Vector3(off.Z, 0, -off.X) * LurchTumble;
                f.Lurch = null;
            }

            return;
        }

        var velocity = body.Velocity.Linear;
        var flat = new Vector2(velocity.X, velocity.Z);

        // Its way through the air is resisted beyond the body's drag (its Resistance: the rotor's and the airframe's), and only the power
        // hovering leaves drives it on against that, so its speed is where the two meet (TopSpeeds.Rotor), not a figure.
        var d = v.Definition;
        float extra = d.Resistance > 0 ? TopSpeeds.Along(d) - d.Drag : 0, going = flat.Length();
        if (extra > 0) body.ApplyImpulse(new Vector3(flat.X, 0, flat.Y) * (-MathF.Min(extra * going, mass / dt) * dt), Vector3.Zero);

        // The lean: toward the speed it lacks, and against the drag that holds it back at the speed it has.
        var push = (f.Velocity - flat) * VelocityGain + flat * ((d.Drag * velocity.Length() + extra * going) / mass);
        if (d.Resistance > 0 && going > 1e-3f)
        {
            var ahead = flat / going;
            float on = Vector2.Dot(push, ahead), spare = Spare(v, flight, f, mass) / (MathF.Max(going, SpareSpeed) * mass);
            if (on > spare) push += ahead * (spare - on);
        }

        float reach = VehiclePhysics.Gravity * MathF.Tan(flight.MaxTilt);
        if (push.Length() > reach) push *= reach / push.Length();

        float rise = Math.Clamp((f.Rise - velocity.Y) * RiseGain, -RiseShare * VehiclePhysics.Gravity, RiseShare * VehiclePhysics.Gravity);
        // In an emergency the air it sinks through helps its rotor, as it does a falling one's.
        if (f.Phase == FlightPhase.Emergency) most += weight * MathF.Pow(MathF.Max(0, -velocity.Y) / FallSink, 2);
        float lift = Math.Clamp(mass * (VehiclePhysics.Gravity + rise) / MathF.Max(up.Y, MinUpForLift), 0, most);
        body.ApplyImpulse(up * (lift * dt), Vector3.Zero);
        f.Lift = most > 0 ? lift / flight.Thrust(v.Definition.Power.Watts) : 0;
        v.DriveWork += WayPower(flight, Vector3.Dot(up * lift, velocity)) * dt;

        // A broken one is all loose: thrown about by the air in full, its attitude followed slackly.
        float steady = v.Broken ? 0 : Math.Clamp(flight.Steadiness, 0, 1);
        Gust(v, body, flight, steady, time, dt);
        float authority = Math.Clamp((lift / weight - AuthorityFrom) / AuthoritySpan, 0, 1);
        if (authority > 0) Turn(body, flight, new Vector3(push.X, VehiclePhysics.Gravity, push.Y), f.Yaw, authority, steady, dt);
    }

    /// <summary>
    /// The speed (units per second) under which a rotor's push along its way is taken as at this speed: slower, its spare power over
    /// the speed would be endless and its tilt is the limit.
    /// </summary>
    const float SpareSpeed = 10;

    /// <summary>
    /// The power (world units) a rotor craft's engine has for its way: what it has now (<see cref="Vehicle.Watts"/>, a broken one's
    /// fading share) less what hovering with <paramref name="mass"/> takes, by the rotor's efficiency (as <see cref="TopSpeeds.Rotor"/>).
    /// </summary>
    static float Spare(Vehicle v, FlightDefinition flight, FlightState f, float mass) =>
        MathF.Max(0, flight.Efficiency * (v.Watts * f.Power - flight.HoverPower(mass)) * VehicleDynamics.UnitsPerWatt);

    /// <summary>
    /// The engine's power (watts) for what a rotor's lift does along its way beyond holding the craft up (<paramref name="work"/>: its push
    /// times the speed, world units), by the rotor's efficiency as <see cref="Spare"/> has it: the leaned lift's flat part against the air,
    /// so at the speed its spare power makes it takes all of that, and the weight it climbs with (<see cref="FlightDefinition.Climb"/>). None
    /// while the lift holds it back, slowing or coming down.
    /// </summary>
    static float WayPower(FlightDefinition flight, float work) => MathF.Max(0, work) / (flight.Efficiency * VehicleDynamics.UnitsPerWatt);

    /// <summary>
    /// One lifted by gas: the gas carries its weight and gives the rise asked, within what it lifts; the body is held level and its
    /// nose turned to its heading; a propeller pushes it along its nose toward the speed asked that way, forward or back (turned
    /// the other way at once against its way, backwards <see cref="GasLift.Astern"/> of its push), and the air stops what it drifts across. Adrift (nobody at its controls) the propellers stand. A falling one (destroyed) only has
    /// the air it sinks through.
    /// </summary>
    static void Float(Vehicle v, BepuPhysics.BodyReference body, FlightState f, FlightDefinition flight, GasLift gas, float dt, float time)
    {
        float mass = v.Mass, weight = mass * VehiclePhysics.Gravity;
        var velocity = body.Velocity.Linear;
        if (!f.Flown)
        {
            if (f.Phase == FlightPhase.Falling)
            {
                float sink = MathF.Max(0, -velocity.Y) / FallSink;
                body.ApplyImpulse(Vector3.UnitY * (MathF.Min(weight * sink * sink, FallLiftMost * weight) * dt), Vector3.Zero);
            }

            return;
        }

        float most = flight.Lifts(v.Watts);
        float rise = Math.Clamp((f.Rise - velocity.Y) * RiseGain, -RiseShare * VehiclePhysics.Gravity, RiseShare * VehiclePhysics.Gravity);
        float lift = Math.Clamp(mass * (VehiclePhysics.Gravity + rise), 0, most);
        body.ApplyImpulse(Vector3.UnitY * (lift * dt), Vector3.Zero);
        f.Lift = lift / most;

        var nose = Vector3.Transform(Vector3.UnitZ, body.Pose.Orientation) with { Y = 0 };
        nose = nose.LengthSquared() > 1e-6f ? Vector3.Normalize(nose) : Vector3.UnitZ;
        float along = Vector3.Dot(velocity, nose);
        bool manned = f.Phase != FlightPhase.Adrift;
        if (manned)
        {
            // Toward the speed asked along its nose, and against the drag that holds it back at the speed it has.
            float wanted = Vector2.Dot(f.Velocity, new Vector2(nose.X, nose.Z));
            float push = flight.Push(v.Watts, MathF.Abs(along));
            float force = Math.Clamp(mass * (wanted - along) * VelocityGain + v.Definition.Drag * MathF.Abs(along) * along, -gas.Astern * push, push);
            body.ApplyImpulse(nose * (force * dt), Vector3.Zero);
            f.Thrust = push > 0 ? force / push : 0;
        }

        // Across its length the air holds it.
        var across = (velocity - nose * along) with { Y = 0 };
        body.ApplyImpulse(across * (-mass * (1 - MathF.Exp(-gas.Keel * dt))), Vector3.Zero);

        float steady = v.Broken ? 0 : Math.Clamp(flight.Steadiness, 0, 1);
        Gust(v, body, flight, steady, time, dt);
        float authority = Math.Clamp((lift / weight - AuthorityFrom) / AuthoritySpan, 0, 1);
        if (authority <= 0) return;

        float heading = manned ? f.Yaw : MathF.Atan2(nose.X, nose.Z);
        f.Turn = Turn(body, flight, Vector3.UnitY, heading, authority, steady, dt) / flight.TurnRate;
    }

    /// <summary>
    /// A falling one's rotor: the share of its weight it still carries at most while it runs down, the sink (units per second) at
    /// which the air through a rotor standing still would carry its whole weight, and the share of that a standing rotor does carry.
    /// </summary>
    const float FallLift = 0.8f, FallStill = 0.35f;
    internal const float FallSink = 150;
    /// <summary>
    /// The most of its weight a falling rotor's lift may come to.
    /// </summary>
    const float FallLiftMost = 1.5f;
    /// <summary>
    /// The lurch of one whose controls are let go: the speed it is shoved off at (units per second) and the tumble over that side
    /// (radians per second).
    /// </summary>
    const float LurchPush = 35, LurchTumble = 0.9f;

    /// <summary>
    /// Without power in the air: the rotor still turns and lifts as it runs down, and the air it sinks
    /// through keeps driving it, more the faster it sinks; so it comes down slower than a body falls, and hits hard all the same. The
    /// rotor still running turns the body about its mast, its tail rotor's hold gone.
    /// </summary>
    static void Fall(BepuPhysics.BodyReference body, Vector3 up, float weight, float most, float rotor, float dt)
    {
        float sink = MathF.Max(0, -body.Velocity.Linear.Y) / FallSink;
        float lift = MathF.Min(most, FallLift * weight) + weight * sink * sink * (FallStill + (1 - FallStill) * rotor);
        if (up.Y > 0) body.ApplyImpulse(up * (MathF.Min(lift, FallLiftMost * weight) * dt), Vector3.Zero);
        body.Velocity.Angular += up * (FallSpin * rotor * dt);
    }

    /// <summary>
    /// The share of a gust's push that also tips the body (radians per second squared per unit per second squared).
    /// </summary>
    const float GustTip = 0.012f;
    /// <summary>
    /// The phase a gust's waves are shifted by for each vehicle id (radians; about the golden angle, so ids don't line up).
    /// </summary>
    const float GustPhasePerId = 2.399f;
    /// <summary>
    /// The period of the slow wave that makes it blow harder now and then (seconds), the least share of the gust it keeps and the share the wave adds.
    /// </summary>
    const float GustBlowPeriod = 11.3f, GustBlowLeast = 0.35f, GustBlowSwing = 0.65f;

    /// <summary>
    /// The air's knocks: a push that wanders in strength and direction over a few seconds, each vehicle's
    /// its own (waves of periods that never line up, by its id), as a force of the definition's <see cref="FlightDefinition.Gusts"/>
    /// on its design mass, so a lighter load is thrown about more, and tipping the body with it.
    /// </summary>
    static void Gust(Vehicle v, BepuPhysics.BodyReference body, FlightDefinition flight, float steady, float time, float dt)
    {
        float loose = 1 - steady;
        if (flight.Gusts * loose <= 0) return;

        float phase = v.Id.Value * GustPhasePerId;
        static float Wave(float t, float a, float b, float c, float phase) =>
            0.5f * MathF.Sin(MathF.Tau * t / a + phase) + 0.3f * MathF.Sin(MathF.Tau * t / b + 1.7f * phase) + 0.2f * MathF.Sin(MathF.Tau * t / c + 2.9f * phase);

        // Now and then it blows harder: the square of a slow wave.
        float blow = GustBlowLeast + GustBlowSwing * MathF.Pow(0.5f + 0.5f * MathF.Sin(MathF.Tau * time / GustBlowPeriod + phase), 2);
        var push = new Vector3(Wave(time, 2.3f, 3.7f, 0.9f, phase), 0.5f * Wave(time, 1.9f, 4.3f, 0.7f, phase + 1), Wave(time, 2.9f, 3.1f, 1.1f, phase + 2))
            * (flight.Gusts * loose * blow);
        body.ApplyImpulse(push * (v.Definition.DesignMass * dt), Vector3.Zero);
        body.Velocity.Angular += new Vector3(push.Z, 0, -push.X) * (GustTip * dt);
    }

    /// <summary>
    /// Turns the body toward the attitude whose up is along <paramref name="lean"/> and whose nose heads <paramref name="yaw"/>: its
    /// spin follows the one that closes the angle, the turn about up no faster than the definition's, the lean no faster than
    /// <see cref="LeanRate"/>. Returns the turn about up it asked for (radians per second).
    /// </summary>
    static float Turn(BepuPhysics.BodyReference body, FlightDefinition flight, Vector3 lean, float yaw, float authority, float steady, float dt)
    {
        // The lean and the turn about up are closed apart: as one rotation, the lean's part came out turned by half the heading's
        // error, and a machine swinging its nose round leaned across the way it meant to go.
        var up = Vector3.Normalize(lean);
        var has = Vector3.Transform(Vector3.UnitY, body.Pose.Orientation);
        var tip = Vector3.Cross(has, up);
        float sine = tip.Length();
        var over = sine < 1e-5f ? Vector3.Zero : tip / sine * (MathF.Atan2(sine, Vector3.Dot(has, up)) * AttitudeGain);
        if (over.Length() > LeanRate) over *= LeanRate / over.Length();

        var nose = Vector3.Transform(Vector3.UnitZ, body.Pose.Orientation);
        float off = yaw - MathF.Atan2(nose.X, nose.Z);
        off -= MathF.Tau * MathF.Round(off / MathF.Tau);
        float about = Math.Clamp(off * AttitudeGain, -flight.TurnRate, flight.TurnRate);

        var now = body.Velocity.Angular;
        float response = SpinResponse * (1 + SteadyResponseGain * steady);
        body.Velocity.Angular = now + (over + new Vector3(0, about, 0) - now) * (MathF.Min(1, response * dt) * authority);
        return about;
    }
}
