namespace VehicleFramework.Vehicles;

/// <summary>
/// What a vehicle that needs fuel (<see cref="VehicleDefinition.Fuelled"/>) burns: while its engine is on, each tick its
/// <see cref="VehicleDefinition.Burn"/> times its <see cref="VehicleDefinition.FuelUse"/>, of which it burns
/// <see cref="IdleShare"/> idling and the rest by the share of its rated power in use: what its drive took this tick (<see cref="Drive"/>) and
/// what its generator takes (<see cref="Vehicle.EngineLoad"/>). By the work done, not the throttle: a driver holds full throttle at its
/// gearing's limit too, where a fraction of the power keeps it going. So it runs after the tick's physics steps, once that work is known.
/// The hour is <see cref="SecondsPerHour"/>, the one its speeds go by. By the game clock's, 33 times shorter, a vehicle burnt 33 times a real
/// one's fuel on the same way.
/// <para>A tick's burn is less than a tank's float (and <see cref="FuelTanks.Snap"/>) can tell, so it is owed (<see cref="Vehicle.FuelOwed"/>)
/// and taken a <see cref="Portion"/> at a time out of the tanks the engine uses, in their order (<see cref="FuelTanks.Burn"/>). One that runs
/// dry stops (<see cref="Vehicle.Dry"/>, <see cref="VehicleEngines"/>).</para>
/// </summary>
internal static class VehicleFuel
{
    /// <summary>
    /// The share of its full burn an engine burns idling.
    /// </summary>
    public const float IdleShare = 0.1f;
    /// <summary>
    /// The seconds of game time in the hour of a burn and of a speed (km/h).
    /// </summary>
    public const float SecondsPerHour = 3600;
    /// <summary>
    /// The litres taken from the tanks at a time.
    /// </summary>
    public const float Portion = 0.01f;
    /// <summary>
    /// The burn shown of one that stands (<see cref="Vehicle.FuelRate"/>): averaged over windows of this many game seconds, each taken into an
    /// exponential average that settles in about <see cref="RateSettle"/> seconds, so a helicopter's hover reads steadily.
    /// </summary>
    public const float RateWindow = 2, RateSettle = 3;
    /// <summary>
    /// The speed over the ground (units per second) from which a vehicle on its way travels: its fuel then goes into its consumption by the
    /// way (<see cref="Vehicle.FuelPer100Km"/>), whose litres and way both fade over about <see cref="TripSettle"/> seconds of travelling, long
    /// enough that a hill or a corner barely shows, and which is told once there are <see cref="TripLeast"/> of those seconds in it.
    /// </summary>
    public const float TravelSpeed = 10, TripSettle = 30, TripLeast = 15;
    /// <summary>
    /// Units in 100 km.
    /// </summary>
    public const float UnitsPer100Km = 1e6f;

    /// <summary>
    /// One tick of <paramref name="v"/>'s fuel: what its engine burns now (<see cref="Vehicle.FuelBurn"/>) taken from the tanks it uses.
    /// </summary>
    public static void Step(World world, Vehicle v)
    {
        float work = v.DriveWork;
        v.DriveWork = 0;
        var d = v.Definition;
        if (!d.Fuelled || !v.EngineOn || v.Dry || v.Cheats.Contains(VehicleCheat.FreeFuel))
        {
            v.FuelBurn = 0;
            (v.FuelRate, v.RateSum, v.RateSeconds) = (-1, 0, 0);
            return;
        }

        float rated = d.Power.Watts, used = Drive(v, work / world.TickSeconds) + v.EngineLoad * d.Power.UnitWatts;
        float load = rated > 0 ? Math.Clamp(used / rated, 0, 1) : 0;
        v.FuelBurn = d.Burn * d.FuelUse * (IdleShare + (1 - IdleShare) * load);
        v.FuelOwed += v.FuelBurn * world.TickSeconds / SecondsPerHour;
        if (v.FuelOwed >= Portion)
        {
            v.FuelOwed -= FuelTanks.Burn(v, v.FuelOwed, world.Tick);
            if (v.Dry) v.FuelOwed = 0;
        }

        Tell(v, world.TickSeconds);
    }

    /// <summary>
    /// The burn shown: <paramref name="seconds"/> more of <see cref="Vehicle.FuelBurn"/>, on its way into the consumption by the way, else into
    /// the window, which once <see cref="RateWindow"/> long goes into <see cref="Vehicle.FuelRate"/> (the first since it stopped as it is). A
    /// hull that only bobs on the waves does not travel, however fast they move it.
    /// </summary>
    internal static void Tell(Vehicle v, float seconds)
    {
        if (!v.Held && v.GroundSpeed > TravelSpeed && (v.Route.Goal is not null || v.Flight is { DirectLeft: > 0 }))
        {
            float kept = MathF.Exp(-seconds / TripSettle);
            v.TripLitres = v.TripLitres * kept + v.FuelBurn * seconds / SecondsPerHour;
            v.TripWay = v.TripWay * kept + v.GroundSpeed * seconds;
            v.TripSeconds = v.TripSeconds * kept + seconds;
            (v.FuelRate, v.RateSum, v.RateSeconds) = (-1, 0, 0);
            return;
        }

        v.RateSum += v.FuelBurn * seconds;
        v.RateSeconds += seconds;
        if (v.RateSeconds < RateWindow) return;

        float mean = v.RateSum / v.RateSeconds;
        v.FuelRate = v.FuelRate >= 0 ? v.FuelRate + (mean - v.FuelRate) * (1 - MathF.Exp(-v.RateSeconds / RateSettle)) : mean;
        (v.RateSum, v.RateSeconds) = (0, 0);
    }

    /// <summary>
    /// The power <paramref name="v"/>'s drive takes now (watts): what its wheels or legs did with it (<paramref name="worked"/>), a hull's screw's
    /// share (braking too) and an airship's push (their full throttle is full power whatever the speed), or what a rotor's lift takes (its thrust
    /// grows as the power to the two thirds, so the power as the lift to the three halves; the lift is a share of what the rated power lifts)
    /// and what its way does on top (<paramref name="worked"/>), together no more than the engine has.
    /// </summary>
    static float Drive(Vehicle v, float worked) => (v.Definition.Flight, v.Flight) switch
    {
        ({ Gas: not null }, { } f) => MathF.Min(1, MathF.Abs(f.Thrust)) * v.Watts,
        (not null, { } f) => MathF.Min(MathF.Pow(Math.Clamp(f.Lift, 0, 1), 1.5f) * v.Definition.Power.Watts + worked, v.Watts),
        _ when v.Definition.Medium == VehicleMedium.Water => MathF.Min(1, HullDynamics.Work(v)) * v.Watts,
        _ => worked,
    };
}
