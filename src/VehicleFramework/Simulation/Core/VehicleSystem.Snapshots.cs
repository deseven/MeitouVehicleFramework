using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The vehicles as the display gets them (<see cref="VehicleSnapshot"/>).
/// </summary>
public sealed partial class VehicleSystem
{
    /// <summary>
    /// The vehicles as drawn now, the snapshot's extra (<see cref="VehicleViews"/>): always there once the world has published a tick, so
    /// a snapshot without it is a world just made or loaded that tells nothing yet (the notice read in its save, for one).
    /// </summary>
    public object? Publish(World world) =>
        _vehicles.Count == 0 && _cheats.Count == 0 && NoticeRead == 0 && !CharacterSpeeds && ClockSpeed == 1 && Shells.Count == 0 && Shells.Bursts().Length == 0
            ? VehicleViews.None
            : new VehicleViews(Views())
            {
                Cheats = new HashSet<VehicleCheat>(_cheats), NoticeRead = NoticeRead, CharacterSpeeds = CharacterSpeeds, ClockSpeed = ClockSpeed,
                Shells = Shells.Views(), Bursts = Shells.Bursts(),
            };

    VehicleSnapshot[] Views()
    {
        var list = new VehicleSnapshot[_vehicles.Count];
        for (int i = 0; i < list.Length; i++) list[i] = SnapshotOf(_world, _vehicles[i]);

        return list;
    }

    /// <summary>
    /// Vehicle <paramref name="id"/> as <see cref="Publish"/> would show it now, or null when there is no such vehicle (for the listeners and
    /// other mods' systems; serial phases).
    /// </summary>
    public VehicleSnapshot? View(World world, VehicleId id)
    {
        ArgumentNullException.ThrowIfNull(world);
        return Find(id) is { } v ? SnapshotOf(world, v) : null;
    }

    /// <summary>
    /// The lamps' night: the game's daylight factor at its night lamps' limit, as the renderer lights them (and the sight map measures it).
    /// </summary>
    static bool Night(World? world) =>
        world is { } w && WorldLights.DaylightFactor((float)(w.GameHours % 24), w.Settings.Sunrise, w.Settings.Sunset) <= WorldLights.NightDaylightLimit;

    static float Daylight(World? world) => world is { } w ? SkyLight((float)(w.GameHours % 24), w.Settings.Sunrise, w.Settings.Sunset) : 1;

    /// <summary>
    /// How light the sky is at <paramref name="hour"/>, 0 to 1: full through the day and a quarter of an hour either side of it, none from an
    /// hour and a half after sunset to as long before sunrise. Not the game's daylight factor, which is none from sunset on with the sky
    /// still light.
    /// </summary>
    internal static float SkyLight(float hour, float sunrise, float sunset)
    {
        if (hour >= sunrise && hour <= sunset) return 1;

        float dark = MathF.Min((hour - sunset + 24) % 24, (sunrise - hour + 24) % 24);
        return Math.Clamp(1 - (dark - 0.25f) / 1.25f, 0, 1);
    }

    VehicleSnapshot SnapshotOf(World? world, Vehicle v)
    {
        bool night = Night(world);
        return new VehicleSnapshot(v.Id, v.Definition, v.Position, v.Rotation, WheelsOf(v), [.. v.Riders])
        {
            Night = night,
            Daylight = Daylight(world),
            Passive = [.. v.Passive],
            Speed = v.Speed,
            Goal = v.Route.Goal,
            PathLeft = Math.Max(0, v.Route.Path.Count - v.Route.Next),
            Column = Columns.Describe(v),
            SpeedCap = v.SpeedCap,
            SpeedLimit = v.SpeedLimit,
            CombatStance = v.CombatStance,
            Ordered = VehicleOrders.Ordered(v),
            Claimed = v.Claim is not null,
            Steered = v.Route.Steering || v.Flight is { DirectLeft: > 0 },
            Course = DirectControl.Course(v),
            Watts = v.Watts,
            FarAhead = v.Route.PlanFor is not null && v.Route.Path.Count > v.Route.Next ? [.. v.Route.Path.Skip(v.Route.Next)] : [],
            PathAhead = v.Route.Path.Count > v.Route.Next ? [.. v.Route.Path.Skip(v.Route.Next)] : [],
            PathStale = v.Route.Stale,
            RouteAhead = v.Route.Goal is null ? [] : Columns.RouteAhead(v),
            Held = v.Held,
            RampLowered = v.RampLowered,
            RampDown = v.RampDown,
            RampFit = v.RampFit,
            Ramps = [.. v.Ramps.Select(r => new RampView(r.Lowered, r.Down, r.Fit))],
            Anchors = [.. Enumerable.Range(0, v.Anchors.Length).Select(i => VehicleAnchors.View(v, i))],
            Anchored = VehicleAnchors.Anchored(v),
            AnchorRefusal = world is { } moored ? VehicleAnchors.NextRefusal(moored, v) : null,
            RampRefusal = world is { } shore && v.Ramps.Any(r => !r.Down) ? VehicleRamps.LowerRefusal(shore, v) : null,
            LightsOff = v.LightsOff,
            Aboard = [.. v.Aboard],
            Health = Math.Clamp(1 - v.Damage / v.Definition.Health, 0, 1),
            Broken = v.Broken,
            Destroyed = v.Destroyed,
            Stranded = world is { } sea && Stranded(sea, v),
            SeaShare = v.SeaShare,
            Roughness = HullSea.Roughness(v),
            TooRough = HullSea.TooRough(v),
            Immersion = v.Immersion,
            Recoverable = world is { } here && Recoverable(here, v),
            Rises = v.Walk is { Fallen: true, Rises: true },
            Afoot = v.Walk is { Fallen: false },
            Down = v.Down,
            Legs = LegsOf(v),
            EngineOn = v.EngineOn,
            EngineAge = v.EngineOn && world is { } now ? (now.Tick - v.EngineStarted) * now.TickSeconds : 0,
            ElectricAsked = v.ElectricAsked,
            ElectricLoad = v.ElectricLoad,
            EngineLoad = v.EngineLoad,
            DeckMakes = v.DeckMakes,
            DeckFlow = v.DeckFlow,
            LampsDead = v.LampsDead,
            DeckDead = v.DeckDead,
            Stations = StationView.Of(world, v, night),
            Burning = v.Destroyed ? (world?.Tick ?? 0) < v.BurnUntil : v.Broken,
            Items = v.Inventories.Sum(i => i.Items.Count),
            AmmoItems = v.AmmoStore?.Items.Count ?? 0,
            AmmoRounds = VehicleAmmo.Rounds(v.AmmoStore),
            AmmoFill = VehicleAmmo.Fill(v),
            Stores = VehicleStores.Of(v, Fuels, _components),
            Load = v.Load,
            Coupling = Couplings.View(v),
            Fuel = v.Fuel,
            FuelCargo = v.FuelCargo,
            FuelUnused = FuelTanks.Of(v).Where(t => t.Pool == FuelPool.Tanks && !t.Tap.Use).Sum(t => FuelTanks.Litres(v, t)),
            Taps = [.. v.Taps],
            Tanks = [.. FuelTanks.Of(v).Select(t => new TankView(t.Slot, t.Pool, t.Capacity, FuelTanks.Litres(v, t), t.Tap))],
            FuelBurn = v.FuelBurn,
            FuelRate = v.FuelRate,
            FuelPer100Km = v.FuelPer100Km,
            Dry = v.Dry,
            Lacking = v.Lacking,
            Feeds = [.. Enumerable.Range(0, v.Definition.Feeds).Select(i => FeedOf(v, i))],
            Boiler = VehicleBoiler.View(v),
            Awaits = v.Awaits,
            BatteryFlow = v.BatteryFlow,
            Charging = world is { } grid ? VehicleCharging.View(grid, this, v) : null,
            FedLoad = v.FedLoad,
            Refuelable = VehicleRefuels.Refuelable(v),
            Refillable = VehicleRefuels.Refillable(v),
            DrawsWater = v.DrawsWater,
            DrawRefusal = world is { } lake ? VehicleWater.Refusal(lake, v) : null,
            // A hull's brake is its screw turned against its way: heard and drawn as its throttle.
            Throttle = v.Definition.Medium == VehicleMedium.Water ? HullDynamics.Screw(v) : v.Input.Throttle,
            Brake = v.Input.Brake,
            Steer = Steered(v),
            Screws = v.Definition.Medium == VehicleMedium.Water ? [v.ScrewShare, .. v.MoreScrewShares] : [],
            Rudder = v.Definition.Medium == VehicleMedium.Water ? Ruddered(v) : 0,
            // A held hull is not stepped: what its thrusters last did is not what they do now.
            BowThruster = v.Definition.Medium == VehicleMedium.Water && !v.Held ? v.BowThrust : 0,
            SternThruster = v.Definition.Medium == VehicleMedium.Water && !v.Held ? v.SternThrust : 0,
            HornTick = v.HornTick,
            BrokeTick = v.BrokeTick,
            BlastTick = v.BlastTick,
            WreckedTick = v.WreckedTick,
            BlastPoint = v.BlastPoint,
            BlastFloor = v.BlastFloor,
            Blown = v.Blown,
            Flight = v.Flight is { } f ? new FlightView(f.Mode, f.Phase, f.Rotor, f.Lift, f.Above) { CruiseHeight = v.CruiseHeight, Thrust = f.Thrust, Turn = f.Turn } : null,
        };
    }

    static WheelView[] WheelsOf(Vehicle v)
    {
        var wheels = new WheelView[v.Wheels.Length];
        for (int w = 0; w < wheels.Length; w++)
        {
            var state = v.Wheels[w];
            var wheel = v.Definition.Wheels[w];
            wheels[w] = new WheelView(state.Steer, state.Spin, wheel.Travel - state.Compression - (v.Towed ? wheel.Folds : 0))
            {
                Grounded = state.Grounded,
                Spinning = state.Spinning,
                Ground = state.Ground,
                Forces = state.Forces,
            };
        }

        return wheels;
    }

    static LegView[] LegsOf(Vehicle v) => v.Walk is { } walk && v.Definition.Walker is { } walker
        ? [.. walk.Legs.Select((l, i) => i < walker.Legs.Count
            ? WalkerDynamics.View(walker.Legs[i], l, WalkerDynamics.Sunk(v.Definition, walker.Legs[i], l)) : new LegView(l.Foot, l.Yaw, l.Normal, l.Planted))]
        : [];

    /// <summary>
    /// Feed <paramref name="index"/> of <paramref name="v"/>'s engine as it is shown.
    /// </summary>
    static FeedView FeedOf(Vehicle v, int index)
    {
        var feed = v.Feeds[index];
        List<FuelTank> used = [.. FuelTanks.Burnt(v, feed.Pool)];
        return new FeedView(feed.Pool, used.Sum(t => FuelTanks.Litres(v, t)), used.Sum(t => t.Capacity))
        {
            Burn = feed.Burn,
            Rate = feed.Rate,
            Per100Km = v.Per100Km(index),
        };
    }

    /// <summary>
    /// The steering as it is drawn (-1 .. 1): what the driver asks; a balanced vehicle's, what its steering wheels have turned to,
    /// which its lean keeps short of that (<see cref="VehicleBalance.Lock"/>), so its fork turns with its wheel.
    /// </summary>
    static float Steered(Vehicle v)
    {
        var d = v.Definition;
        if (d.Balance is null || !(d.MaxSteer > 0)) return v.Input.Steer;

        for (int w = 0; w < v.Wheels.Length; w++)
            if (d.Wheels[w].Steers) return v.Wheels[w].Steer / d.MaxSteer;

        return v.Input.Steer;
    }

    /// <summary>
    /// A hull's rudder as it is drawn (radians, <see cref="VehicleSnapshot.Rudder"/>): the angle its helmsman puts it at (<see cref="Vehicle.Rudder"/>, <see cref="HullPlane"/>), its
    /// trailing edge toward the side a positive helm swings the nose to going ahead (the same blade turns it the other way going astern).
    /// </summary>
    internal static float Ruddered(Vehicle v) => -v.Rudder;

    /// <summary>
    /// A rudder hard over (radians): a ship's 35 degrees.
    /// </summary>
    internal const float HardOver = 35 * MathF.PI / 180;
}
