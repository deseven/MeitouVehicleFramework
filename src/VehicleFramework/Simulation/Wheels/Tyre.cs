using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What one step asks of every tyre: the driver's input, the drive power each driven wheel gets (world units), the vehicle's mass and
/// its brakes.
/// </summary>
internal readonly struct Tyre(VehicleDefinition definition, float mass, DriveInput input, float watts, float dt)
{
    /// <summary>
    /// The share of a wheel's sideways slip its tyre takes out in one step (engine choice: all of it, shared over the wheels, overshoots and shakes).
    /// </summary>
    const float SideShare = 0.5f;
    /// <summary>
    /// How much faster than the ground a driven wheel turns while its drive is more than its grip holds (units per second at the tread; drawn
    /// and burnt for only, the tyre's push is the grip's).
    /// </summary>
    const float SpinSlip = 25;

    /// <summary>
    /// The speed under which its pull is first gear's, and the fastest its drive turns a wheel ahead and back (units per second).
    /// </summary>
    readonly float _pullSpeed = TopSpeeds.PullSpeed(definition), _fastest = TopSpeeds.DriveLimit(definition), _astern = TopSpeeds.Astern(definition);

    /// <summary>
    /// The sum of the wheels' shares of the weight (<see cref="WheelDefinition.Share"/>).
    /// </summary>
    public required float Shares { get; init; }

    /// <summary>
    /// The mass <paramref name="wheel"/> carries (its part of the vehicle's with its load).
    /// </summary>
    float Carried(WheelDefinition wheel) => mass * wheel.Share / Shares;

    /// <summary>
    /// The mass the wheel's brake is made for: its force is the same whatever the load, so a laden vehicle stops later.
    /// </summary>
    float Braked(WheelDefinition wheel) => definition.DesignMass * wheel.Share / Shares;

    readonly GroundResponse _ground = definition.Ground ?? GroundResponse.Default;

    /// <summary>
    /// Every tyre grips as <see cref="VehicleDynamics.MaxGrip"/> on any ground (the cheat).
    /// </summary>
    public bool MaxGrip { get; init; }
    /// <summary>
    /// How the body gives to its tyres' push across (<see cref="SideGive"/>).
    /// </summary>
    public SideGive Give { get; init; } = SideGive.None;
    /// <summary>
    /// The power there is now for a watt of a wheel's own motor (<see cref="WheelDefinition.Watts"/>; world units).
    /// </summary>
    public float Motors { get; init; }
    /// <summary>
    /// A skid-steered vehicle's turning force a driven wheel (<see cref="VehicleDynamics.YawForce"/>).
    /// </summary>
    public float YawForce { get; init; }
    /// <summary>
    /// Where along the body the wheels stand in the middle (their mounts' mean z): what a skid-steered vehicle turns about.
    /// </summary>
    readonly float _middle = definition.Wheels.Count > 0 ? definition.Wheels.Average(w => w.Mount.Z) : 0;

    /// <summary>
    /// The share of its load <paramref name="wheel"/>'s tyre holds at <paramref name="contact"/>.
    /// </summary>
    float Grip(WheelContact contact, WheelDefinition wheel) => MaxGrip ? VehicleDynamics.MaxGrip : _ground[contact.Ground].Grip * wheel.Grip;

    /// <summary>
    /// The tyre's push along the ground: grip across the wheel, and drive, rolling resistance and brake along it, each within the grip, both
    /// shrunk together onto the friction circle when they ask for more. The drive, and the brake of a steering wheel or of any wheel of a
    /// balanced vehicle, take only the grip the cornering leaves (traction control, and an anti-lock): power or braking asking more than
    /// the grip otherwise took half of it from the turn, a fast vehicle ploughed on straight, and a motorcycle's rear wheel stepped out
    /// from under it. The wheel rolls on with the ground's speed under it, faster while it
    /// spins. What it gives is beside the spring's push along the body (<see cref="WheelContact.Load"/>). <paramref name="power"/> is what
    /// the drive's pull takes of the engine (world units; <see cref="Vehicle.DriveWork"/>): the pull the tyre passes on times the
    /// tread's speed, which a spinning wheel's is over the ground's but never past its gearing's. None where the wheel turns against
    /// its drive (a side braked to turn, one rolling back down a slope).
    /// </summary>
    public Vector3 Push(in BodyFrame frame, WheelContact contact, WheelDefinition wheel, ref WheelState state, out float power)
    {
        var turned = Vector3.Transform(frame.Forward, Quaternion.CreateFromAxisAngle(frame.Up, state.Steer));
        var along = Vector3.Normalize(turned - contact.Normal * Vector3.Dot(turned, contact.Normal));
        var across = Vector3.Normalize(Vector3.Cross(contact.Normal, along));
        var velocity = frame.At(contact.Point) - contact.Moving;
        float forward = Vector3.Dot(velocity, along), sideways = Vector3.Dot(velocity, across);

        var grip = _ground[contact.Ground];
        float limit = Grip(contact, wheel) * contact.Load;
        float share = Carried(wheel);
        // A leaning wheel's spring pushes along the leaning body: its part across the ground is the tyre's camber thrust, which
        // grows with the load as a real one's does (so a bump under a leaned wheel does not roll it over) and is the tyre's to
        // hold: it counts in the grip with the rest, and past the grip the tyre gives way (on ice the lean alone turns nothing).
        float camber = definition.Balance is null ? 0 : contact.Load * Vector3.Dot(frame.Up, across);
        float crosswise = Math.Clamp(-Give.Held(sideways) * share / dt * SideShare, -limit - camber, limit - camber) + camber;
        if (definition.Skid is { } skid)
        {
            // The body's own slide across is held with all the grip; what its turn drags the wheel across by, with the scrub's share.
            var middle = frame.World(new Vector3(0, frame.Local(contact.Point).Y, _middle));
            float slide = Vector3.Dot(frame.At(middle) - contact.Moving, across), hold = share / dt * SideShare, scrub = skid.Scrub * limit;
            crosswise = Math.Clamp(Math.Clamp(-slide * hold, -limit, limit) + Math.Clamp(-(sideways - slide) * hold, -scrub, scrub), -limit, limit);
        }

        float spare = MathF.Sqrt(MathF.Max(0, limit * limit - crosswise * crosswise));
        float drive = Drive(wheel, forward);
        float brake = Brake(wheel, forward, along);
        if (wheel.Steers || definition.Balance is not null) brake = Math.Clamp(brake, -spare, spare);

        float pull = Math.Clamp(drive, -spare, spare);
        float lengthwise = Math.Clamp(pull - Opposing(forward, grip.Rolling * contact.Load, share) + brake, -limit, limit);
        float asked = MathF.Sqrt(crosswise * crosswise + lengthwise * lengthwise);
        if (asked > limit)
        {
            float shrink = limit / asked;
            (crosswise, lengthwise) = (crosswise * shrink, lengthwise * shrink);
        }

        crosswise -= camber;

        // The wheel rolls with the ground under it, faster where the drive asks for more than the tyre could hold at all (spinning, drawn
        // and burnt for only), by up to SpinSlip as the excess reaches the grip. Measured against the push along it, the rolling
        // resistance had every driven wheel spin at any speed.
        float excess = MathF.Abs(drive) - limit;
        state.Spinning = excess > 0;
        state.Ground = contact.Ground;
        state.Forces = new WheelForces(contact.Load, limit, drive, lengthwise, crosswise, forward, sideways);
        float slip = state.Spinning ? MathF.Sign(drive) * SpinSlip * MathF.Min(1, excess / MathF.Max(limit, 1)) : 0;
        state.SpinRate = (forward + slip) / wheel.Radius;
        power = MathF.Max(0, pull * Math.Clamp(forward + slip, -_fastest, _fastest));
        state.Spin = (state.Spin + state.SpinRate * dt) % MathF.Tau;

        // The spring pushes along the body, but the ground holds the wheel only along its normal and its grip: the part of the spring's
        // push along the wheel's way is the ground's to take, not the body's. Left in, a body pitched up by its own drive was held back by
        // its weight times its pitch, and fell a few per cent short of the speed its power makes.
        float strut = Vector3.Dot(frame.Up, along) * contact.Load;
        return along * (lengthwise - strut) + across * crosswise;
    }

    /// <summary>
    /// A driven wheel's pull: its share of the power (its own motor's) over the speed, in the throttle's direction (none past its drive's limit that way,
    /// <see cref="TopSpeeds.DriveLimit"/>: the top gear's redline, a puller's pace; never the figure shown; or <see cref="TopSpeeds.Astern"/>),
    /// and a skid-steered one's share of the turn.
    /// </summary>
    float Drive(WheelDefinition wheel, float forward)
    {
        if (!wheel.Driven) return 0;

        // Under the gearing's pull speed the pull is first gear's, the power over it (TopSpeeds.PullSpeed).
        float most = (wheel.Watts > 0 ? wheel.Watts * Motors : watts * wheel.Share) / MathF.Max(MathF.Abs(forward), _pullSpeed);
        float drive = input.Throttle == 0 || forward * MathF.Sign(input.Throttle) > (input.Throttle < 0 ? _astern : _fastest) ? 0 : input.Throttle * most;
        if (YawForce == 0) return drive;

        // A skid-steered side: its drive with the turn's share, within the engine's power the way it rolls (none past its limit) and
        // within that or its brake against it (the inner side of a turn at speed is braked).
        float turning = wheel.Mount.X < definition.CentreOfMass.X ? YawForce : -YawForce, asked = drive + turning;
        // The side that pushes the turn gets the power the other side gives up (both sides' shares at most: all of the engine's). A wheel's
        // own motor has no more than its own.
        if (turning * asked > 0 && !(wheel.Watts > 0)) most *= 2;
        if (asked * forward < 0) most = MathF.Max(most, definition.Braking * Braked(wheel));
        else if (MathF.Abs(forward) > _fastest) most = 0;

        return Math.Clamp(asked, -most, most);
    }

    /// <summary>
    /// The brake's force along the wheel: what would hold it still this step, its speed along taken out and the slope's pull on its share of the
    /// weight held, within the brake's force (as static friction holds; one only against the motion let a stopped vehicle creep down a slope,
    /// gravity putting back each step what the brake took out).
    /// </summary>
    float Brake(WheelDefinition wheel, float forward, Vector3 along)
    {
        float most = input.Brake * definition.Braking * Braked(wheel);
        if (most <= 0) return 0;

        float share = Carried(wheel);
        float hold = -forward * share / dt + share * VehiclePhysics.Gravity * along.Y;
        return Math.Clamp(hold, -most, most);
    }

    /// <summary>
    /// A force of at most <paramref name="force"/> against the motion of a wheel carrying <paramref name="share"/>, never more than
    /// stops it in the step.
    /// </summary>
    float Opposing(float forward, float force, float share) => MathF.Sign(forward) * MathF.Min(force, MathF.Abs(forward) * share / dt);
}
