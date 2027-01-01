namespace VehicleFramework.Vehicles;

/// <summary>
/// What a vehicle's engine uses of one kind of store it works on (<see cref="EngineFeed"/>), by <see cref="VehicleFuel"/>.
/// </summary>
internal sealed class FeedState
{
    public FuelPool Pool { get; private init; }
    /// <summary>
    /// What was used of it at the last tick (an hour; not saved), and what was used but not yet taken from its stores (under
    /// <see cref="VehicleFuel.Portion"/>; saved and hashed).
    /// </summary>
    public float Burn, Owed;
    /// <summary>
    /// What is used standing, <see cref="Burn"/> averaged to be read (<see cref="VehicleFuel.Tell"/>; negative: it travels, nothing uses any or it
    /// has only just stopped), and the use summed over the window under way. Shown only: not saved or hashed.
    /// </summary>
    public float Rate = -1, RateSum;
    /// <summary>
    /// What its travelling used, the older the fainter: what <see cref="Vehicle.Per100Km"/> is made of. Shown only: not saved or hashed.
    /// </summary>
    public float Trip;

    /// <summary>
    /// The feeds of <paramref name="d"/>, one for each <see cref="VehicleDefinition.Feed"/> (at least one): those of <paramref name="had"/> it
    /// has still, the others new.
    /// </summary>
    public static FeedState[] Refit(FeedState[] had, VehicleDefinition d)
    {
        var feeds = new FeedState[Math.Max(1, d.Feeds)];
        for (int i = 0; i < feeds.Length; i++)
        {
            var pool = i < d.Feeds ? d.Feed(i).Pool : FuelPool.Tanks;
            feeds[i] = Array.Find(had, f => f.Pool == pool) ?? new FeedState { Pool = pool };
        }

        return feeds;
    }
}

/// <summary>
/// What a vehicle's engine uses of the stores it works on (<see cref="VehicleDefinition.Feed"/>: fuel; a steam engine water and carbon; an
/// electric drive its batteries' charge): while it is on, each tick each feed's full use, of which it takes the feed's idle share at rest (a
/// fuel engine's <see cref="IdleShare"/>) and the rest by the share of its rated power in use: what its drive took this tick
/// (<see cref="Drive"/>) and what its generator takes (<see cref="Vehicle.EngineLoad"/>). By the work done, not the throttle: a driver holds
/// full throttle at its gearing's limit too, where a fraction of the power keeps it going. So it runs after the tick's physics steps, once that
/// work is known. The hour is <see cref="SecondsPerHour"/>, the one its speeds go by. By the game clock's, 33 times shorter, a vehicle burnt 33
/// times a real one's fuel on the same way.
/// <para>A boiler that isn't ready uses no water, and one under its working temperature burns all the carbon its fire takes
/// (<see cref="Share"/>). An electric drive has no generator: what is used aboard comes out of its batteries as it is, a kilowatt a unit, also
/// with the drive off.</para>
/// <para>A tick's use is less than a tank's float (and <see cref="FuelTanks.Snap"/>) can tell, so it is owed (<see cref="FeedState.Owed"/>)
/// and taken a <see cref="Portion"/> at a time out of the stores the engine uses, in their order (<see cref="FuelTanks.Burn"/>). One that runs
/// dry of any of them stops (<see cref="Vehicle.Dry"/>, <see cref="VehicleEngines"/>).</para>
/// </summary>
internal static class VehicleFuel
{
    /// <summary>
    /// The share of its full burn a fuel engine burns idling.
    /// </summary>
    public const float IdleShare = 0.1f;
    /// <summary>
    /// The seconds of game time in the hour of a burn and of a speed (km/h).
    /// </summary>
    public const float SecondsPerHour = 3600;
    /// <summary>
    /// What is taken from the stores at a time (litres, kilograms, kilowatt hours).
    /// </summary>
    public const float Portion = 0.01f;
    /// <summary>
    /// The burn shown of one that stands (<see cref="FeedState.Rate"/>): averaged over windows of this many game seconds, each taken into an
    /// exponential average that settles in about <see cref="RateSettle"/> seconds, so a helicopter's hover reads steadily.
    /// </summary>
    public const float RateWindow = 2, RateSettle = 3;
    /// <summary>
    /// The speed over the ground (units per second) from which a vehicle on its way travels: its fuel then goes into its consumption by the
    /// way (<see cref="Vehicle.Per100Km"/>), whose litres and way both fade over about <see cref="TripSettle"/> seconds of travelling, long
    /// enough that a hill or a corner barely shows, and which is told once there are <see cref="TripLeast"/> of those seconds in it.
    /// </summary>
    public const float TravelSpeed = 10, TripSettle = 30, TripLeast = 15;
    /// <summary>
    /// Units in 100 km.
    /// </summary>
    public const float UnitsPer100Km = 1e6f;

    /// <summary>
    /// One tick of what <paramref name="v"/> runs on: what its engine uses now (<see cref="FeedState.Burn"/>) taken from the stores it uses.
    /// With <see cref="VehicleCheat.FreeFuel"/> nothing is, and its boiler's fire burns all the same.
    /// </summary>
    public static void Step(World world, Vehicle v)
    {
        float work = v.DriveWork;
        v.DriveWork = 0;
        v.BatteryFlow = 0;
        var d = v.Definition;
        bool electric = d.Power.Electric is not null;
        if (d.Feeds == 0 || !v.EngineOn && !(electric && v.EngineLoad > 0) || v.Dry)
        {
            foreach (var feed in v.Feeds) feed.Burn = 0;
            if (v.Boiler is { } cold) cold.Fire = 0;
            Untold(v);
            return;
        }

        float rated = d.Power.Watts, used = !v.EngineOn ? 0 : Drive(v, work / world.TickSeconds) + (electric ? 0 : v.EngineLoad * d.Power.UnitWatts);
        float load = rated > 0 ? Math.Clamp(used / rated, 0, 1) : 0;
        bool free = v.Cheats.Contains(VehicleCheat.FreeFuel);
        for (int i = 0; i < d.Feeds; i++)
        {
            var (feed, state) = (d.Feed(i), v.Feeds[i]);
            float share = Share(v, feed, load);
            if (feed.Pool == FuelPool.Carbon && v.Boiler is { } boiler) boiler.Fire = share;
            state.Burn = free ? 0 : feed.Full * share;
            if (feed.Pool == FuelPool.Battery && !free)
            {
                state.Burn += v.EngineLoad;
                v.BatteryFlow = -state.Burn;
            }

            state.Owed += state.Burn * world.TickSeconds / SecondsPerHour;
            if (!(state.Owed >= Portion)) continue;

            state.Owed -= FuelTanks.Burn(v, state.Owed, world.Tick, feed.Pool);
            if (!(FuelTanks.Used(v, feed.Pool) > 0)) state.Owed = 0;
        }

        if (free) Untold(v);
        else Tell(v, world.TickSeconds);
    }

    /// <summary>
    /// The share of its full use <paramref name="v"/>'s engine takes of <paramref name="feed"/>, at <paramref name="load"/> of its rated power.
    /// </summary>
    static float Share(Vehicle v, EngineFeed feed, float load) => (feed.Pool, v.Boiler) switch
    {
        (FuelPool.Water, { Ready: false }) => 0,
        (FuelPool.Carbon, { Temperature: < SteamPlant.Working }) => 1,
        _ => feed.Idle + (1 - feed.Idle) * load,
    };

    /// <summary>
    /// The burn shown: <paramref name="seconds"/> more of each feed's <see cref="FeedState.Burn"/>, on its way into the consumption by the way,
    /// else into the window, which once <see cref="RateWindow"/> long goes into <see cref="FeedState.Rate"/> (the first since it stopped as it
    /// is). A hull that only bobs on the waves does not travel, however fast they move it.
    /// </summary>
    internal static void Tell(Vehicle v, float seconds)
    {
        if (!v.Held && v.GroundSpeed > TravelSpeed && (v.Route.Goal is not null || v.Flight is { DirectLeft: > 0 }))
        {
            float kept = MathF.Exp(-seconds / TripSettle);
            foreach (var feed in v.Feeds) feed.Trip = feed.Trip * kept + feed.Burn * seconds / SecondsPerHour;
            v.TripWay = v.TripWay * kept + v.GroundSpeed * seconds;
            v.TripSeconds = v.TripSeconds * kept + seconds;
            Untold(v);
            return;
        }

        foreach (var feed in v.Feeds) feed.RateSum += feed.Burn * seconds;
        v.RateSeconds += seconds;
        if (v.RateSeconds < RateWindow) return;

        foreach (var feed in v.Feeds)
        {
            float mean = feed.RateSum / v.RateSeconds;
            feed.Rate = feed.Rate >= 0 ? feed.Rate + (mean - feed.Rate) * (1 - MathF.Exp(-v.RateSeconds / RateSettle)) : mean;
            feed.RateSum = 0;
        }

        v.RateSeconds = 0;
    }

    /// <summary>
    /// No burn is shown of it, and the next window starts anew.
    /// </summary>
    static void Untold(Vehicle v)
    {
        foreach (var feed in v.Feeds) (feed.Rate, feed.RateSum) = (-1, 0);
        v.RateSeconds = 0;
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
