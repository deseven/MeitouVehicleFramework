using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The test definitions, without meshes: a small four-wheeled car (on the lines of a scout car), the same as a helicopter's undercarriage with a
/// rotor, and a boat.
/// </summary>
static class TestVehicles
{
    public const string Car = "test-car", Cart = "test-cart", Heli = "test-heli", WeakHeli = "test-weak-heli", Boat = "test-boat",
        Airship = "test-airship", HeavyAirship = "test-heavy-airship", Crawler = "test-crawler", Bike = "test-bike", Walker = "test-walker";

    /// <summary>
    /// The car's wheels: radius 3 at (+-6.3, -3, +-7.6), the rear ones driven, the front ones steering.
    /// </summary>
    public const float WheelRadius = 3, WheelX = 6.3f, WheelY = -3, WheelZ = 7.6f;

    /// <summary>
    /// The car's slots: its engine and its wheels, both needed, and its roof rack.
    /// </summary>
    public const string EngineSlot = "engine", WheelSlot = "wheels", RackSlot = "rack";

    public const float BigWheelX = 10, WeakWatts = 20000, StrongWatts = 60000;

    /// <summary>
    /// The engines: 4 by 4 cells; the strong one is heavier.
    /// </summary>
    public static readonly ComponentDefinition WeakEngine = new("test-engine-weak") { Name = "Weak engine", Kind = "engine", Width = 4, Height = 4, Weight = 50, Watts = WeakWatts };
    public static readonly ComponentDefinition StrongEngine = new("test-engine-strong") { Name = "Strong engine", Kind = "engine", Width = 4, Height = 4, Weight = 80, Watts = StrongWatts };
    /// <summary>
    /// An engine of the same power too big for the car's bay.
    /// </summary>
    public static readonly ComponentDefinition HugeEngine = StrongEngine with { Id = "test-engine-huge", Width = 6 };

    /// <summary>
    /// The sets of wheels: the car's own, ones twice as big set further out, and for the crawler five a side instead of three.
    /// </summary>
    public static readonly ComponentDefinition SmallWheels = new("test-wheels-small") { Name = "Small wheels", Kind = "wheels", Width = 3, Height = 3, Weight = 40 };
    public static readonly ComponentDefinition BigWheels = SmallWheels with
    {
        Id = "test-wheels-big", Name = "Big wheels", Weight = 80,
        Apply = d => d with
        {
            Wheels = [.. d.Wheels.Select(w => w with { Radius = 2 * WheelRadius, Mount = w.Mount with { X = MathF.Sign(w.Mount.X) * BigWheelX } })],
        },
    };
    public static readonly ComponentDefinition MoreWheels = SmallWheels with
    {
        Id = "test-wheels-more", Name = "More wheels",
        Apply = d => d with { Wheels = CrawlerWheels(WheelZ, WheelZ / 2, 0, -WheelZ / 2, -WheelZ) },
    };

    public static readonly ComponentDefinition Rack = new("test-rack") { Name = "Rack", Kind = "rack", Width = 4, Height = 2, Weight = 50 };

    /// <summary>
    /// An engine of the car's bay with two slots of its own for upgrades (1 by 1 cells), the ids of those slots in the car, and the
    /// upgrades: a boost (half again the engine's power, only one to an engine) and a filter (nothing but its weight). A second such
    /// engine takes the same upgrades.
    /// </summary>
    public static readonly ComponentDefinition TunedEngine = WeakEngine with
    {
        Id = "test-engine-tuned", Name = "Tuned engine",
        Slots = [new SlotDefinition("up1") { Kind = "upgrade" }, new SlotDefinition("up2") { Kind = "upgrade" }],
        Tune = (engine, fitted) => engine with
        {
            Watts = engine.Watts * (fitted.Any(f => f.Id == "test-boost") ? 1.5f : 1), Weight = engine.Weight + fitted.Sum(f => f.Weight),
        },
        Refuses = (fitting, others) => others.Any(o => o.Id == fitting.Id) ? "Only one of those." : null,
    };
    public static readonly ComponentDefinition OtherTunedEngine = TunedEngine with { Id = "test-engine-tuned2", Watts = StrongWatts };
    public static readonly string UpgradeSlot1 = SlotDefinition.FittedId(EngineSlot, "up1"), UpgradeSlot2 = SlotDefinition.FittedId(EngineSlot, "up2");
    public static readonly ComponentDefinition Boost = new("test-boost") { Name = "Boost", Kind = "upgrade", Weight = 10 };
    public static readonly ComponentDefinition Filter = new("test-filter") { Name = "Filter", Kind = "upgrade", Weight = 2 };

    /// <summary>
    /// The car's mass with its stock engine and wheels (kg).
    /// </summary>
    public const float CarMass = 600;

    static SlotDefinition Engines(ComponentDefinition stock) => new(EngineSlot) { Name = "Engine", Kind = "engine", Width = 4, Height = 4, Required = true, Stock = stock };

    static SlotDefinition WheelSets => new(WheelSlot)
    {
        Name = "Wheels", Kind = "wheels", Width = 3, Height = 3, Required = true, Stock = SmallWheels, Draws = false, Empty = SlotDefinition.NoWheels,
    };

    public static WheelDefinition[] Wheels() =>
    [
        new(new Vector3(WheelX, WheelY, WheelZ), WheelRadius) { Steers = true },
        new(new Vector3(-WheelX, WheelY, WheelZ), WheelRadius) { Steers = true },
        new(new Vector3(WheelX, WheelY, -WheelZ), WheelRadius) { Driven = true },
        new(new Vector3(-WheelX, WheelY, -WheelZ), WheelRadius) { Driven = true },
    ];

    public static VehicleDefinition CarDefinition { get; } = new(Car)
    {
        Name = "Car",
        Size = new Vector3(15, 6, 24),
        Mass = CarMass - WeakEngine.Weight - SmallWheels.Weight,
        Health = 400,
        Power = VehiclePower.Engine(0),
        Wheels = Wheels(),
        Seats =
        [
            new SeatDefinition(new Vector3(-3, -4.5f, -4.5f)) { Name = "Driver", Driver = true, MovingClip = "driving" },
            new SeatDefinition(new Vector3(3, -4.5f, -4.5f)) { Name = "Passenger", Yaw = MathF.PI / 2 },
        ],
        Slots = [Engines(WeakEngine), WheelSets, new SlotDefinition(RackSlot) { Name = "Rack", Kind = "rack", Width = 4, Height = 2 }],
    };

    /// <summary>
    /// The car on three driven wheels a side that do not steer, steered by its sides' drive.
    /// </summary>
    public static VehicleDefinition CrawlerDefinition { get; } = CarDefinition with
    {
        Id = Crawler, Name = "Crawler", Skid = new SkidSteering(), Wheels = CrawlerWheels(WheelZ, 0, -WheelZ),
        Mass = CarMass - SmallWheels.Weight, Power = VehiclePower.Engine(37300),
        // Without its wheels it has no sides to steer by either.
        Slots = [WheelSets],
    };

    static WheelDefinition[] CrawlerWheels(params float[] zs) =>
        [.. zs.SelectMany(z => new[] { WheelX, -WheelX }.Select(x => new WheelDefinition(new Vector3(x, WheelY, z), WheelRadius) { Driven = true }))];

    /// <summary>
    /// A motorcycle: two wheels in line, the rear one driven, kept upright by its rider.
    /// </summary>
    public static VehicleDefinition BikeDefinition { get; } = new(Bike)
    {
        Name = "Bike",
        Size = new Vector3(6, 7, 20),
        Mass = 220,
        Health = 200,
        CentreOfMass = new Vector3(0, -1, 0),
        Power = VehiclePower.Engine(19000),
        Balance = new BalanceDefinition(),
        Wheels =
        [
            new(new Vector3(0, -2, 7.5f), 3.3f) { Steers = true, Travel = 1.5f },
            new(new Vector3(0, -2, -7.5f), 3.3f) { Driven = true, Travel = 1.5f },
        ],
        Seats = [new SeatDefinition(new Vector3(0, 1, -2)) { Name = "Rider", Driver = true, Secured = false }],
        Slots = [new SlotDefinition(SidecarSlot) { Name = "Sidecar", Kind = "sidecar", Width = 6, Height = 6 }],
    };

    /// <summary>
    /// The bike on long forks, its weight further over its tyres, with an engine strong enough to lift its front wheel.
    /// </summary>
    public const string TallBike = "test-tall-bike";

    public static VehicleDefinition TallBikeDefinition { get; } = BikeDefinition with
    {
        Id = TallBike,
        Name = "Tall bike",
        Power = VehiclePower.Engine(75000),
        Wheels = [.. BikeDefinition.Wheels.Select(w => w with { Travel = 3.5f, Frequency = 1.6f })],
    };

    /// <summary>
    /// The bike's sidecar: a seat in a box on its right with a third wheel under it. With it the bike stands by itself.
    /// </summary>
    public const string SidecarSlot = "sidecar";
    public const float SidecarWheelX = 11;

    public static readonly ComponentDefinition Sidecar = new("test-sidecar")
    {
        Name = "Sidecar",
        Kind = "sidecar",
        Width = 6,
        Height = 6,
        Weight = 90,
        Seats = [new SeatDefinition(new Vector3(8, -1, -2)) { Name = "Sidecar", Side = 1, Exit = new Vector3(20, -5, -2) }],
        Apply = d => d with
        {
            Balance = null,
            MassSize = new Vector3(16, 7, 20),
            CentreOfMass = new Vector3(3.5f, -2, -1),
            Boxes = [.. d.Boxes, new BodyBox(new Vector3(8, -1, -2), new Vector3(8, 5, 16))],
            Wheels =
            [
                .. d.Wheels.Select(w => w with { Share = 1.3f }),
                new WheelDefinition(new Vector3(SidecarWheelX, -2, -5), 3.3f) { Travel = 1.5f, Share = 1, Driven = true },
            ],
        },
    };

    /// <summary>
    /// The car pushed by hand: no engine, so nothing to burn or blow up.
    /// </summary>
    public static VehicleDefinition CartDefinition { get; } = CarDefinition with
    {
        Id = Cart, Name = "Cart", Mass = CarMass, Power = VehiclePower.Manual(), Slots = [],
    };

    /// <summary>
    /// A small helicopter on four short legs: its engine lifts it with a pilot and some to spare.
    /// </summary>
    public static VehicleDefinition HeliDefinition { get; } = new(Heli)
    {
        Name = "Heli",
        Medium = VehicleMedium.Air,
        Size = new Vector3(14, 10, 30),
        Mass = 1000,
        Health = 300,
        Power = VehiclePower.Engine(300000),
        Wheels =
        [
            new(new Vector3(5, -5, 8), 1) { Travel = 1 }, new(new Vector3(-5, -5, 8), 1) { Travel = 1 },
            new(new Vector3(5, -5, -8), 1) { Travel = 1 }, new(new Vector3(-5, -5, -8), 1) { Travel = 1 },
        ],
        Flight = new FlightDefinition(),
        Seats = [new SeatDefinition(new Vector3(0, -4, 4)) { Name = "Pilot", Driver = true }],
    };

    /// <summary>
    /// The helicopter with an engine far too weak to lift it.
    /// </summary>
    public static VehicleDefinition WeakHeliDefinition { get; } = HeliDefinition with { Id = WeakHeli, Power = VehiclePower.Engine(20000) };

    /// <summary>
    /// A small airship: a decked platform with a ramp on four legs under a gas bag that lifts it with a ton to spare, pushed at 10 m/s.
    /// </summary>
    public static VehicleDefinition AirshipDefinition { get; } = new(Airship)
    {
        Name = "Airship",
        Medium = VehicleMedium.Air,
        Size = new Vector3(40, 6, 100),
        Mass = 3000,
        Health = 600,
        Power = VehiclePower.Engine(60000),
        TopSpeed = 100,
        Drag = 2,
        Wheels =
        [
            new(new Vector3(15, -3, 40), 1) { Travel = 1 }, new(new Vector3(-15, -3, 40), 1) { Travel = 1 },
            new(new Vector3(15, -3, -40), 1) { Travel = 1 }, new(new Vector3(-15, -3, -40), 1) { Travel = 1 },
        ],
        Boxes = [new BodyBox(new Vector3(0, 70, 0), new Vector3(60, 60, 300))],
        Deck = new DeckDefinition(new Vector2(-18, -48), new Vector2(18, 48), 3),
        Ramp = new RampDefinition(new Vector3(0, 3, -50), 20, 20) { Seconds = 1 },
        Flight = new FlightDefinition
        {
            Gas = new GasLift(AirshipLift) { Radius = 150 },
            Hub = new Vector3(0, 40, 0),
            MaxClimb = 10, SinkRate = 30, DescentRate = 30, TurnRate = 0.4f, Gusts = 0, Wander = 0,
        },
        Seats = [new SeatDefinition(new Vector3(0, 3, 40)) { Name = "Pilot", Driver = true }],
    };

    public const float AirshipLift = 4500;

    /// <summary>
    /// The airship weighing more than its gas lifts.
    /// </summary>
    public static VehicleDefinition HeavyAirshipDefinition { get; } = AirshipDefinition with { Id = HeavyAirship, Mass = AirshipLift + 200 };

    /// <summary>
    /// An open boat of 300 kg for one at the helm and three more.
    /// </summary>
    public static VehicleDefinition BoatDefinition { get; } = new(Boat)
    {
        Name = "Boat",
        Medium = VehicleMedium.Water,
        Size = new Vector3(12, 6, 36),
        Mass = 300,
        Health = 300,
        Power = VehiclePower.Engine(20000),
        Hull = new WaterHull { Draft = BoatDraft },
        Seats =
        [
            new SeatDefinition(new Vector3(0, -1, -12)) { Driver = true },
            new SeatDefinition(new Vector3(-3, -1, -4)), new SeatDefinition(new Vector3(3, -1, -4)), new SeatDefinition(new Vector3(0, -1, 4)),
        ],
    };

    public const float BoatDraft = 1.5f;

    /// <summary>
    /// A walker on two legs: a 20 t body 3 m wide on legs of 4 m, the hips 1 m under its middle and 2 m apart.
    /// </summary>
    public static VehicleDefinition WalkerDefinition { get; } = new(Walker)
    {
        Name = "Walker",
        Size = new Vector3(30, 20, 20),
        Mass = 20000,
        Health = 2000,
        Power = VehiclePower.Engine(300000),
        Resistance = 40,
        Braking = 20,
        Walker = new WalkerDefinition
        {
            Legs =
            [
                new LegDefinition(new Vector3(10, -10, 0)) { Sole = new Vector2(8, 14), Group = 0 },
                new LegDefinition(new Vector3(-10, -10, 0)) { Sole = new Vector2(8, 14), Group = 1 },
            ],
            RunFrom = 30,
            RunFull = 50,
            RunSeconds = 0.6f,
            // It lies where it falls: the tests of falling look at it there (one test gives it its getting up back).
            RiseSeconds = 0,
        },
        Seats = [new SeatDefinition(new Vector3(0, 2, 4)) { Name = "Pilot", Driver = true }],
    };

    /// <summary>
    /// A car with a generator and lamps that draw (<see cref="PoweredDefinition"/>), and what goes on its rack: two gunners' seats,
    /// each working a mount for the turret in its slot; a turret that draws electricity and one that draws none.
    /// </summary>
    public const string Powered = "test-powered";
    public const float Generated = 4, LampDraw = 1, HarpoonDraw = 3;
    public static readonly ComponentDefinition GeneratorEngine = WeakEngine with { Id = "test-engine-generator", Generates = Generated };
    public static readonly ComponentDefinition Harpoon = new("test-harpoon") { Name = "Harpoon", Kind = "turret", Weight = 60, Weapon = TurretWeapon.Of("harpoon", HarpoonDraw) };
    public static readonly ComponentDefinition Crossbow = new("test-crossbow") { Name = "Crossbow", Kind = "turret", Weight = 30, Weapon = TurretWeapon.Of("crossbow") };
    /// <summary>
    /// A gun of the framework's on a pintle of its own that turns all round, needing no ammunition.
    /// </summary>
    public static readonly ComponentDefinition Rifle = new("test-rifle")
    {
        Name = "Rifle", Kind = "turret", Weight = 20,
        Weapon = GunWeapon.Of(new GunDefinition { Range = 800, Interval = 0.5f, Tolerance = 5 }) with { Carriage = new CarriageDefinition { TurnRate = 3 } },
    };
    public static readonly ComponentDefinition GunRack = new("test-gunrack")
    {
        Name = "Gun rack", Kind = "rack", Width = 4, Height = 2, Weight = 50,
        Slots = [new SlotDefinition("gun-1") { Kind = "turret" }, new SlotDefinition("gun-2") { Kind = "turret" }],
        Seats = [new SeatDefinition(new Vector3(-3, -2, -9)) { Secured = false }, new SeatDefinition(new Vector3(3, -2, -9)) { Secured = false }],
        Weapons =
        [
            WeaponStationDefinition.Mount("gun-1", "gun-1", new Vector3(-3, 2, -11), MathF.PI, WeaponOperator.Seat(0)),
            WeaponStationDefinition.Mount("gun-2", "gun-2", new Vector3(3, 2, -11), MathF.PI, WeaponOperator.Seat(1)),
        ],
    };
    public static readonly string GunSlot1 = SlotDefinition.FittedId(RackSlot, "gun-1"), GunSlot2 = SlotDefinition.FittedId(RackSlot, "gun-2");
    public const int Gunner1 = 2, Gunner2 = 3;
    /// <summary>
    /// The rack's mounts among the powered car's stations.
    /// </summary>
    public const int Mount1 = 0, Mount2 = 1;

    public static VehicleDefinition PoweredDefinition { get; } = CarDefinition with
    {
        Id = Powered, Name = "Powered car",
        Lights = [new VehicleLight(new Vector3(-3, 0, 12), Vector3.UnitZ) { Draw = LampDraw }, new VehicleLight(new Vector3(3, 0, 12), Vector3.UnitZ) { Draw = LampDraw }],
        Slots = [Engines(GeneratorEngine), WheelSets, new SlotDefinition(RackSlot) { Name = "Rack", Kind = "rack", Width = 4, Height = 2 }],
    };

    public static IReadOnlyDictionary<string, VehicleDefinition> All { get; } = new Dictionary<string, VehicleDefinition>
    {
        [Car] = CarDefinition,
        [Cart] = CartDefinition,
        [Crawler] = CrawlerDefinition,
        [Bike] = BikeDefinition,
        [Walker] = WalkerDefinition,
        [Heli] = HeliDefinition,
        [WeakHeli] = WeakHeliDefinition,
        [Boat] = BoatDefinition,
        [Airship] = AirshipDefinition,
        [HeavyAirship] = HeavyAirshipDefinition,
    };

    /// <summary>
    /// The components that are no slot's stock one.
    /// </summary>
    /// <summary>
    /// An item a weapon shoots, made as a component's is so that the test world has its record (<see cref="SimWorld.Records"/>).
    /// </summary>
    public static readonly ComponentDefinition Ammo = new("test-ammo") { Name = "Ammo", Kind = "ammo", Width = 1, Height = 1 };

    public static IReadOnlyDictionary<string, ComponentDefinition> Components { get; } =
        new[] { StrongEngine, HugeEngine, BigWheels, MoreWheels, Rack, Sidecar, TunedEngine, OtherTunedEngine, Boost, Filter, GunRack, Harpoon, Crossbow, Rifle, Ammo }.ToDictionary(c => c.Id);

    /// <summary>
    /// <see cref="All"/> without <paramref name="id"/> (a mod that is no longer there).
    /// </summary>
    public static IReadOnlyDictionary<string, VehicleDefinition> Without(string id) => All.Where(p => p.Key != id).ToDictionary();
}
