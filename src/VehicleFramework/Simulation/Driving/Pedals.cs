namespace VehicleFramework.Vehicles;

/// <summary>
/// How a driver holds a speed: the throttle and the brake for the speed wanted, and how fast it may be going with so much way left to stop in.
/// </summary>
internal static class Pedals
{
    /// <summary>
    /// How hard the throttle and the brake answer a speed difference (per unit per second).
    /// </summary>
    internal const float SpeedGain = 1 / 20f;

    /// <summary>
    /// How far past what a ground vehicle makes on the level (<see cref="Vehicle.Makes"/>, its figure at least) its driver lets it run
    /// before braking, when it wants all it gives (<see cref="Full"/>): downhill or light it may go faster than its figure, never away.
    /// </summary>
    const float RunawayShare = 1.25f;

    /// <summary>
    /// How fast the throttle grows while the vehicle stands though it wants to go (per second: full after 2 s).
    /// </summary>
    const float StallGain = 0.5f;

    /// <summary>
    /// How hard the driver brakes per unit per second over the speed it wants (full brake 6 over): a brake that only grew over 20 units per second
    /// let gravity outrun it downhill.
    /// </summary>
    internal const float BrakeGain = 1 / 6f;

    /// <summary>
    /// How far under the speed it wants (units per second) the driver already holds a downhill's pull with the brakes.
    /// </summary>
    internal const float SlopeBand = 5;

    /// <summary>
    /// How many times harder than a car's a hull's throttle answers the speed it lacks.
    /// </summary>
    const float HullGain = 5;

    /// <summary>
    /// The share of its brakes a vehicle counts on to stop, and the least share left after a downhill's pull.
    /// </summary>
    internal const float BrakeShare = 0.5f, MinBrakeShare = 0.2f;

    /// <summary>
    /// The speed (units per second) allowed on top of the one that stops at the goal.
    /// </summary>
    internal const float StopLead = 5;

    /// <summary>
    /// The throttle that holds a ground vehicle at <paramref name="wanted"/> on the grade it faces the way it goes: what resists it there (the
    /// grade's pull on its mass, its rolling on dirt and its resistance at that speed, <see cref="TopSpeeds.Along"/>) over the drive's push at
    /// the speed it has (<see cref="TopSpeeds.PullSpeed"/> at least); 0 for any other medium. What resists those it tows is added. On the speed it
    /// lacks alone, a 39 t truck with a 3 m/s pull speed crawled up 5° at 0.5 m/s and stalled at 9°, and with its resistance met it settled far
    /// under any speed asked.
    /// </summary>
    internal static float Holding(Vehicle v, float speed, float wanted, float way)
    {
        var d = v.Definition;
        if (d.Medium != VehicleMedium.Ground || !(v.Watts > 0)) return 0;

        float resisted = Resisted(v, wanted, way);
        for (var towed = v.Towing; towed is not null; towed = towed.Towing) resisted += Resisted(towed, wanted, way);

        float push = v.Watts * VehicleDynamics.UnitsPerWatt / MathF.Max(MathF.Abs(speed), TopSpeeds.PullSpeed(d));
        return Math.Clamp(resisted / push, 0, 1);
    }

    static float Resisted(Vehicle v, float speed, float way)
    {
        var d = v.Definition;
        return v.Mass * VehiclePhysics.Gravity * (v.Forward.Y * way + TopSpeeds.Rolling(d)) + TopSpeeds.Along(d) * speed * speed;
    }

    /// <summary>
    /// The speed a ground vehicle's driver asks for when it wants all the vehicle gives (units per second): it holds full throttle up to it,
    /// and brakes only past it, <see cref="RunawayShare"/> over what it makes on the level now (<see cref="Vehicle.Makes"/>, its figure at least).
    /// Its power and what resists it set how fast it goes under that, not its figure.
    /// </summary>
    internal static float Full(Vehicle v) => RunawayShare * MathF.Max(v.Makes, v.Definition.TopSpeed);

    /// <summary>
    /// How hard the throttle answers the speed it lacks going ahead.
    /// </summary>
    internal static float Gain(bool hull) => hull ? SpeedGain * HullGain : SpeedGain;

    /// <summary>
    /// The <paramref name="throttle"/> of one that stands while it wants to go <paramref name="wanted"/>: more the longer it stands. The
    /// throttle is a share of the speed it lacks, and for a slow turn at full lock that share did not move a hull through water: it stood
    /// for minutes, not even counted as stuck.
    /// </summary>
    internal static float Starting(Vehicle v, VehicleRoute route, float throttle, float wanted, float brake, float dt)
    {
        route.Stall = MathF.Abs(v.Speed) < StuckWatch.StuckSpeed && wanted > StuckWatch.StuckSpeed && brake <= 0 ? route.Stall + dt : 0;
        return MathF.Max(throttle, MathF.Min(1, route.Stall * StallGain));
    }

    /// <summary>
    /// The fastest the vehicle may go <paramref name="way"/> (1 ahead, -1 backing) with <paramref name="left"/> units to the goal and stop there on
    /// half its brakes, less what the slope pulls it on downhill (at least a fifth of its brakes); a hull on half what its screw against its
    /// way stop it with (<see cref="HullDynamics.Stopping"/>), after going on at its speed while its screw comes round
    /// (<see cref="HullDynamics.StopLag"/>).
    /// </summary>
    internal static float StopSpeed(Vehicle v, float left, float way)
    {
        var d = v.Definition;
        if (d.Medium == VehicleMedium.Water)
        {
            float a = HullDynamics.Stopping(d, v.Mass, v.Watts, way) * BrakeShare, lag = a * HullDynamics.StopLag(d);
            return MathF.Sqrt(lag * lag + 2 * a * left) - lag + StopLead;
        }

        float braking = MathF.Max(d.Braking * BrakeShare - Downhill(v, way), d.Braking * MinBrakeShare);
        return MathF.Sqrt(2 * braking * left) + StopLead;
    }

    /// <summary>
    /// The brake for going <paramref name="speed"/> the way <paramref name="way"/> (1 ahead, -1 backing) when it wants <paramref name="wanted"/>:
    /// <see cref="BrakeGain"/> of the excess, and from close under the wanted speed on, what holds the slope's pull downhill
    /// (<paramref name="holds"/>).
    /// </summary>
    internal static float Brake(Vehicle v, float speed, float wanted, float way, bool holds = true)
    {
        float excess = speed - wanted;
        if (excess < -SlopeBand) return 0;

        float hold = holds ? Downhill(v, way) / MathF.Max(v.Definition.Braking, 1) : 0;
        return Math.Clamp(excess * BrakeGain + hold, 0, 1);
    }

    /// <summary>
    /// How hard gravity pulls the vehicle along the way it goes, with those it tows (<paramref name="way"/>: 1 ahead, -1 backing; units per second
    /// squared, 0 uphill).
    /// </summary>
    internal static float Downhill(Vehicle v, float way) => MathF.Max(0, -Grade(v) * way * VehiclePhysics.Gravity);

    /// <summary>
    /// How steeply <paramref name="v"/> points uphill (rise over length), with those it tows by what each weighs: its nose may be down the slope
    /// already while they still come up to the crest behind it.
    /// </summary>
    static float Grade(Vehicle v)
    {
        if (v.Towing is null) return v.Forward.Y;

        float rise = 0, mass = 0;
        foreach (var one in new Train(v)) (rise, mass) = (rise + one.Forward.Y * one.Mass, mass + one.Mass);
        return rise / mass;
    }
}
