using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The test definitions, without meshes: a small four-wheeled car (on the lines of a scout car), the same as a helicopter's undercarriage with a
/// rotor, a boat, and a truck with a closed deck, with and without a hold under it.
/// </summary>
static class TestVehicles
{
    public const string Car = "test-car", Cart = "test-cart", Heli = "test-heli", WeakHeli = "test-weak-heli", Boat = "test-boat",
        Airship = "test-airship", HeavyAirship = "test-heavy-airship", Crawler = "test-crawler", Bike = "test-bike";

    /// <summary>
    /// The car's wheels: radius 3 at (+-6.3, -3, +-7.6), the rear ones driven, the front ones steering.
    /// </summary>
    public const float WheelRadius = 3, WheelX = 6.3f, WheelY = -3, WheelZ = 7.6f;

    /// <summary>
    /// The car's roof rack (its one attachment point) and its option slot of engines.
    /// </summary>
    public const string Rack = "rack", EngineSlot = "engine", WeakEngine = "weak", StrongEngine = "strong";

    /// <summary>
    /// The car's slot of wheels: its own, or ones twice as big set further out.
    /// </summary>
    public const string WheelSlot = "wheels", SmallWheels = "small", BigWheels = "big";
    public const float BigWheelX = 10;

    public static readonly AttachmentDefinition RackAttachment = new(Rack) { Name = "Rack", Mass = 50 };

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
        Mass = 600,
        Health = 400,
        Power = VehiclePower.Engine(37300),
        Wheels = Wheels(),
        Seats =
        [
            new SeatDefinition(new Vector3(-3, -4.5f, -4.5f)) { Name = "Driver", Driver = true, MovingClip = "driving" },
            new SeatDefinition(new Vector3(3, -4.5f, -4.5f)) { Name = "Passenger", Yaw = MathF.PI / 2 },
        ],
        Attachments = [RackAttachment],
        Options =
        [
            new OptionSlot(EngineSlot)
            {
                Choices =
                [
                    new VehicleOption(WeakEngine) { Apply = d => d with { Power = VehiclePower.Engine(20000) } },
                    new VehicleOption(StrongEngine) { Apply = d => d with { Power = VehiclePower.Engine(60000) } },
                ],
            },
            new OptionSlot(WheelSlot)
            {
                Choices =
                [
                    new VehicleOption(SmallWheels),
                    new VehicleOption(BigWheels)
                    {
                        Apply = d => d with
                        {
                            Wheels = [.. d.Wheels.Select(w => w with { Radius = 2 * WheelRadius, Mount = w.Mount with { X = MathF.Sign(w.Mount.X) * BigWheelX } })],
                        },
                    },
                ],
            },
        ],
    };

    /// <summary>
    /// The car on three driven wheels a side that do not steer, steered by its sides' drive.
    /// </summary>
    public static VehicleDefinition CrawlerDefinition { get; } = CarDefinition with
    {
        Id = Crawler, Name = "Crawler", Attachments = [], Skid = new SkidSteering(), Wheels = CrawlerWheels(WheelZ, 0, -WheelZ),
        Options =
        [
            new OptionSlot(WheelSlot)
            {
                Choices =
                [
                    new VehicleOption(SmallWheels),
                    new VehicleOption(MoreWheels) { Apply = d => d with { Wheels = CrawlerWheels(WheelZ, WheelZ / 2, 0, -WheelZ / 2, -WheelZ) } },
                ],
            },
        ],
    };

    /// <summary>
    /// The crawler's choice of five wheels a side instead of three.
    /// </summary>
    public const string MoreWheels = "more";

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
        Attachments = [SidecarAttachment],
    };

    /// <summary>
    /// The bike's sidecar: a seat in a box on its right with a third wheel under it. With it the bike stands by itself.
    /// </summary>
    public const string Sidecar = "sidecar";
    public const float SidecarWheelX = 11;

    static AttachmentDefinition SidecarAttachment => new(Sidecar)
    {
        Name = "Sidecar",
        Mass = 90,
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
        Id = Cart, Name = "Cart", Power = VehiclePower.Manual(), Attachments = [], Options = [],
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

    public const string DeckTruck = "test-deck-truck", HoldTruck = "test-hold-truck", HoldAirship = "test-hold-airship";

    /// <summary>
    /// The deck truck's main deck height (its body's top).
    /// </summary>
    public const float DeckHeight = 7.5f;
    /// <summary>
    /// The hold truck's main deck height (its body's top), its hold's (level -1, a floor's thickness over its body's bottom: the least gap and
    /// one), and the hold's stairs: along z at x 5, 9 wide, from (5, -11) in the hold up to (5, 11) on the deck (45 degrees).
    /// </summary>
    public const float UpperDeck = 12, HoldHeight = -10;
    public const int Hold = -1;
    public static readonly Vector2 StairsBottom = new(5, -11), StairsTop = new(5, 11);

    /// <summary>
    /// A small truck with a closed deck on its top and a ramp at its back, on the car's wheels (a deck of one level, as decks were before levels).
    /// </summary>
    public static VehicleDefinition DeckTruckDefinition { get; } = new(DeckTruck)
    {
        Name = "Deck truck",
        Size = new Vector3(15, 15, 30),
        Mass = 5000,
        Health = 1000,
        Power = VehiclePower.Engine(250000),
        TopSpeed = 30 / 0.36f,
        Wheels = [.. Wheels().Select(w => w with { Mount = w.Mount with { Y = -DeckHeight } })],
        Seats = [new SeatDefinition(new Vector3(-3, DeckHeight, 13.5f)) { Name = "Driver", Driver = true }],
        Ramp = new RampDefinition(new Vector3(0, DeckHeight, -15), 10, 20),
        Deck = new DeckDefinition(new Vector2(-6, -14), new Vector2(6, 12), DeckHeight),
        Parts = [new VehiclePart("test_truck_body.mesh")],
    };

    /// <summary>
    /// A bigger deck truck (its body 24 by 24 by 40) with a hold under its deck (level -1, the body's length and width less a unit each side) and
    /// stairs between them, on the car's wheels set out near the corners of its body's bottom (a body this tall on the car's
    /// short wheelbase rears onto its back wheels pulling away).
    /// </summary>
    public static VehicleDefinition HoldTruckDefinition { get; } = DeckTruckDefinition with
    {
        Id = HoldTruck,
        Name = "Hold truck",
        Size = new Vector3(24, 24, 40),
        Wheels = [.. Wheels().Select(w => w with { Mount = new Vector3(MathF.Sign(w.Mount.X) * 9, -UpperDeck, MathF.Sign(w.Mount.Z) * 15) })],
        Seats = [new SeatDefinition(new Vector3(-3, UpperDeck, 18)) { Name = "Driver", Driver = true }],
        Ramp = new RampDefinition(new Vector3(0, UpperDeck, -20), 10, 30),
        Deck = new DeckDefinition(new Vector2(-11, -19), new Vector2(11, 19), UpperDeck)
        {
            Levels = [new DeckLevel(Hold, HoldHeight) { Areas = [new DeckArea(new Vector2(-11, -19), new Vector2(11, 19))] }],
            Stairs = [new DeckStairs(Hold, StairsBottom, 0, StairsTop) { Width = 9 }],
        },
        Parts =
        [
            new VehiclePart("test_truck_body.mesh"), new VehiclePart("test_truck_deck.mesh") { Level = 0 },
            new VehiclePart("test_truck_hold.mesh") { Level = Hold },
        ],
    };

    /// <summary>
    /// The airship with the hold truck's deck: its platform as tall as the truck's body (24), the deck on its top, the hold and stairs under it,
    /// the ramp at its back.
    /// </summary>
    public static VehicleDefinition HoldAirshipDefinition { get; } = AirshipDefinition with
    {
        Id = HoldAirship,
        Name = "Hold airship",
        Size = new Vector3(40, 24, 100),
        Wheels = [.. AirshipDefinition.Wheels.Select(w => w with { Mount = w.Mount with { Y = -UpperDeck } })],
        Deck = HoldTruckDefinition.Deck,
        Ramp = HoldTruckDefinition.Ramp! with { Seconds = 1 },
        Seats = [new SeatDefinition(new Vector3(0, UpperDeck, 18)) { Name = "Pilot", Driver = true }],
        Parts = HoldTruckDefinition.Parts,
    };

    public static IReadOnlyDictionary<string, VehicleDefinition> All { get; } = new Dictionary<string, VehicleDefinition>
    {
        [Car] = CarDefinition,
        [Cart] = CartDefinition,
        [Crawler] = CrawlerDefinition,
        [Bike] = BikeDefinition,
        [Heli] = HeliDefinition,
        [WeakHeli] = WeakHeliDefinition,
        [Boat] = BoatDefinition,
        [Airship] = AirshipDefinition,
        [HeavyAirship] = HeavyAirshipDefinition,
        [DeckTruck] = DeckTruckDefinition,
        [HoldTruck] = HoldTruckDefinition,
        [HoldAirship] = HoldAirshipDefinition,
    };

    /// <summary>
    /// <see cref="All"/> without <paramref name="id"/> (a mod that is no longer there).
    /// </summary>
    public static IReadOnlyDictionary<string, VehicleDefinition> Without(string id) => All.Where(p => p.Key != id).ToDictionary();
}
