using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

public class VehicleProblemTests
{
    [Fact]
    public void AValidCarBoatAndHelicopterHaveNoProblem()
    {
        Assert.Null(TestVehicles.Car().Problem());
        Assert.Null(TestVehicles.Boat().Problem());
        Assert.Null(TestVehicles.Helicopter().Problem());
        Assert.Null((TestVehicles.Car() with { Inventory = new InventoryDefinition(32, 32) { Count = 2 } }).Problem());
    }

    public static TheoryData<string, Func<VehicleDefinition, VehicleDefinition>> BrokenCars => new()
    {
        { "no driver", d => d with { Seats = [TestVehicles.Passenger()] } },
        { "two drivers", d => d with { Seats = [TestVehicles.Driver(), TestVehicles.Driver()] } },
        { "no id", d => d with { Id = " " } },
        { "zero mass", d => d with { Mass = 0 } },
        { "NaN mass", d => d with { Mass = float.NaN } },
        { "flat body", d => d with { Size = new Vector3(18, 0, 36) } },
        { "mass spread over a flat box", d => d with { MassSize = new Vector3(18, 0, 36) } },
        { "no engine power", d => d with { Power = VehiclePower.Engine(0) } },
        { "no health", d => d with { Health = 0 } },
        { "two wheels", d => d with { Wheels = [.. d.Wheels.Take(2)] } },
        { "no driven wheel", d => d with { Wheels = [.. d.Wheels.Select(w => w with { Driven = false })] } },
        { "wheel without travel", d => d with { Wheels = [.. d.Wheels.Select(w => w with { Travel = 0 })] } },
        { "wheel without a share of the weight", d => d with { Wheels = [.. d.Wheels.Select(w => w with { Share = 0 })] } },
        { "wheel mesh without a size", d => d with { Wheels = [.. d.Wheels.Select(w => w with { MeshSize = new Vector2(0, 3) })] } },
        { "wheel mesh of an endless width", d => d with { Wheels = [.. d.Wheels.Select(w => w with { MeshSize = new Vector2(5, float.PositiveInfinity) })] } },
        { "balance that falls before its largest lean", d => d with { Balance = new BalanceDefinition { MaxLean = 1, FallTilt = 0.8f } } },
        { "balance steered by its sides", d => d with { Balance = new BalanceDefinition(), Skid = new SkidSteering() } },
        { "stock component that leaves two wheels", d => d with
            {
                Slots = [TestVehicles.Slot("gear", "gear", TestVehicles.Component("short", "gear", apply: made => made with { Wheels = [.. made.Wheels.Take(2)] }))],
            } },
        { "stock component that takes a seat away", d => d with
            {
                Slots = [TestVehicles.Slot("gear", "gear", TestVehicles.Component("bare", "gear", apply: made => made with { Seats = [.. made.Seats.Take(1)] }))],
            } },
        { "stock component that changes the medium", d => d with
            {
                Slots = [TestVehicles.Slot("gear", "gear", TestVehicles.Component("wet", "gear", apply: made => made with { Medium = VehicleMedium.Water }))],
            } },
        { "empty slot that takes the driver's seat away", d => d with
            {
                Slots = [TestVehicles.Slot("gear", "gear", TestVehicles.Component("a", "gear")) with { Empty = made => made with { Seats = [] } }],
            } },
        { "empty optional slot that leaves two wheels", d => d with
            {
                Slots = [TestVehicles.Slot("gear", "gear") with { Empty = made => made with { Wheels = [.. made.Wheels.Take(2)] } }],
            } },
        { "negative design load", d => d with { DesignLoad = -1 } },
        { "box without size", d => d with { Boxes = [new BodyBox(Vector3.Zero, new Vector3(1, 0, 1))] } },
        { "ramp without time", d => d with { Ramp = new RampDefinition(Vector3.Zero, 10, 20) { Seconds = 0 } } },
        { "ramp with a gate without height", d => d with { Ramp = new RampDefinition(Vector3.Zero, 10, 20) { Gate = new RampGate(0) { Sink = 1 } } } },
        { "sliding ramp without an angle", d => d with { Ramp = new RampDefinition(Vector3.Zero, 10, 20) { Slides = true, Lowered = 0 } } },
        { "mount without a deck", d => d with { Mounts = [new VehicleMount(Vector3.Zero, 0)] } },
        { "mount off the deck", d => d with
            {
                Deck = new DeckDefinition(new Vector2(-5, -5), new Vector2(5, 5), 0),
                Mounts = [new VehicleMount(new Vector3(50, 0, 0), 0)],
            } },
        { "deck pocket away from the sides", d => d with
            {
                Deck = new DeckDefinition(new Vector2(-5, -5), new Vector2(5, 5), 0)
                    { Pockets = [new DeckArea(new Vector2(-2, 6), new Vector2(2, 9))] },
            } },
        { "two slots of one id", d => d with { Slots = [TestVehicles.Slot("tyres", "tyres"), TestVehicles.Slot("tyres", "gear")] } },
        { "slot without a kind", d => d with { Slots = [TestVehicles.Slot("tyres", " ")] } },
        { "slot wider than any item", d => d with { Slots = [TestVehicles.Slot("tyres", "tyres") with { Width = ComponentDefinition.MaxWidth + 1 }] } },
        { "slot higher than any item", d => d with { Slots = [TestVehicles.Slot("tyres", "tyres") with { Height = ComponentDefinition.MaxHeight + 1 }] } },
        { "stock component of another kind", d => d with { Slots = [TestVehicles.Slot("tyres", "tyres", TestVehicles.Component("a", "engine"))] } },
        { "stock component of another size", d => d with { Slots = [TestVehicles.Slot("tyres", "tyres", TestVehicles.Component("a", "tyres") with { Width = 3 })] } },
        { "stock component its slot's own rule refuses", d => d with
            {
                Slots = [TestVehicles.Slot("tyres", "tyres", TestVehicles.Component("a", "tyres")) with { Refuses = _ => "Not this one." }],
            } },
        { "stock component without an id", d => d with { Slots = [TestVehicles.Slot("tyres", "tyres", TestVehicles.Component("", "tyres"))] } },
        { "stock component with a driver's seat", d => d with
            {
                Slots = [TestVehicles.Slot("tyres", "tyres", TestVehicles.Component("a", "tyres") with { Seats = [TestVehicles.Driver()] })],
            } },
        { "stock component with negative weight", d => d with { Slots = [TestVehicles.Slot("tyres", "tyres", TestVehicles.Component("a", "tyres", -5))] } },
        { "negative resistance", d => d with { Resistance = -1 } },
        { "engine sound with idle over top", d => d with { EngineSound = new EngineSoundDefinition(5000, 1000) } },
        { "turret seat without a building", d => d with
            {
                Seats = [.. d.Seats, new SeatDefinition(Vector3.Zero) { Turret = new TurretSeat("", Vector3.Zero, 0) }],
            } },
        { "no crash tolerance", d => d with { Crashes = new CrashDefinition { MinG = 0 } } },
        { "inventory without a width", d => d with { Inventory = new InventoryDefinition(0, 4) } },
        { "inventory of no grids", d => d with { Inventory = new InventoryDefinition(4, 4) { Count = 0 } } },
        { "inventory of too many grids", d => d with { Inventory = new InventoryDefinition(4, 4) { Count = InventoryDefinition.MostGrids + 1 } } },
        { "stock component with an inventory of no grids", d => d with
            {
                Slots = [TestVehicles.Slot("tyres", "tyres", TestVehicles.Component("a", "tyres") with { Inventory = new InventoryDefinition(4, 4) { Count = 0 } })],
            } },
    };

    [Theory]
    [MemberData(nameof(BrokenCars))]
    public void AWronglyMadeCarIsRefusedWithAMessage(string wrong, Func<VehicleDefinition, VehicleDefinition> spoil)
    {
        string? problem = spoil(TestVehicles.Car()).Problem();

        Assert.False(string.IsNullOrWhiteSpace(problem), wrong);
    }

    public static TheoryData<string, Func<VehicleDefinition, VehicleDefinition>> BrokenHelicopters => new()
    {
        { "no flight definition", d => d with { Flight = null } },
        { "two wheels", d => d with { Wheels = [.. d.Wheels.Take(2)] } },
        { "a drivetrain", d => d with { Drivetrain = new DrivetrainDefinition("rod.mesh") } },
        { "gas that lifts nothing", d => d with { Flight = new FlightDefinition { Gas = new GasLift(0) } } },
        { "gas with no spare lift to climb by", d => d with { Flight = new FlightDefinition { Gas = new GasLift(3000) { Spare = 0 } } } },
        { "a pedalled drive", d => d with { Power = VehiclePower.Manual() } },
        { "no rotor radius", d => d with { Flight = new FlightDefinition { RotorRadius = 0 } } },
        { "efficiency over one", d => d with { Flight = new FlightDefinition { Efficiency = 1.1f } } },
        { "a lean past a quarter turn", d => d with { Flight = new FlightDefinition { MaxTilt = 1.5f } } },
        { "a drawn rotor without a mesh", d => d with { Flight = new FlightDefinition { Rotors = [new RotorDefinition("", Vector3.Zero, Vector3.UnitY)] } } },
    };

    [Theory]
    [MemberData(nameof(BrokenHelicopters))]
    public void AWronglyMadeHelicopterIsRefusedWithAMessage(string wrong, Func<VehicleDefinition, VehicleDefinition> spoil)
    {
        string? problem = spoil(TestVehicles.Helicopter()).Problem();

        Assert.False(string.IsNullOrWhiteSpace(problem), wrong);
    }

    public static TheoryData<string, Func<VehicleDefinition, VehicleDefinition>> BrokenBoats => new()
    {
        { "wheels", d => d with { Wheels = TestVehicles.Car().Wheels } },
        { "a draft deeper than the body", d => d with { Hull = new WaterHull { Draft = 20 } } },
        { "no drag", d => d with { Hull = new WaterHull { Drag = 0 } } },
        { "no turn rate", d => d with { Hull = new WaterHull { TurnRate = 0 } } },
    };

    [Theory]
    [MemberData(nameof(BrokenBoats))]
    public void AWronglyMadeBoatIsRefusedWithAMessage(string wrong, Func<VehicleDefinition, VehicleDefinition> spoil)
    {
        string? problem = spoil(TestVehicles.Boat()).Problem();

        Assert.False(string.IsNullOrWhiteSpace(problem), wrong);
    }

    static VehicleDefinition Walker => Simulation.TestVehicles.WalkerDefinition;

    static VehicleDefinition WithLegs(VehicleDefinition d, Func<LegDefinition, LegDefinition> change) =>
        d with { Walker = d.Walker! with { Legs = [.. d.Walker.Legs.Select(change)] } };

    [Fact]
    public void AValidWalkerHasNoProblem() => Assert.Null(Walker.Problem());

    public static TheoryData<string, Func<VehicleDefinition, VehicleDefinition>> BrokenWalkers => new()
    {
        { "wheels", d => d with { Wheels = TestVehicles.Car().Wheels } },
        { "skid steering", d => d with { Skid = new SkidSteering() } },
        { "one leg", d => d with { Walker = d.Walker! with { Legs = [d.Walker.Legs[0]] } } },
        { "all legs in one group", d => WithLegs(d, l => l with { Group = 0 }) },
        { "a gap in the groups", d => WithLegs(d, l => l with { Group = l.Group * 2 }) },
        { "a leg without a shin", d => WithLegs(d, l => l with { Shin = 0 }) },
        { "a foot without a sole", d => WithLegs(d, l => l with { Sole = new Vector2(8, 0) }) },
        { "a straight stand", d => d with { Walker = d.Walker! with { Stand = 1 } } },
        { "no step time", d => d with { Walker = d.Walker! with { StepSeconds = 0 } } },
        { "a fall tilt of a quarter turn", d => d with { Walker = d.Walker! with { FallTilt = MathF.PI / 2 } } },
        { "no knock speed", d => d with { Walker = d.Walker! with { KnockSpeed = 0 } } },
        { "no acceleration", d => d with { Walker = d.Walker! with { Acceleration = 0 } } },
    };

    [Theory]
    [MemberData(nameof(BrokenWalkers))]
    public void AWronglyMadeWalkerIsRefusedWithAMessage(string wrong, Func<VehicleDefinition, VehicleDefinition> spoil)
    {
        string? problem = spoil(Walker).Problem();

        Assert.False(string.IsNullOrWhiteSpace(problem), wrong);
    }

    [Fact]
    public void ADeckWithAPocketOnItsSideAndAMountOnThePocketIsValid()
    {
        var deck = new DeckDefinition(new Vector2(-5, -5), new Vector2(5, 5), 0)
            { Pockets = [new DeckArea(new Vector2(-9, -2), new Vector2(-5, 2))] };
        var car = TestVehicles.Car() with { Deck = deck, Mounts = [new VehicleMount(new Vector3(-7, 0, 0), 0)] };

        Assert.Null(car.Problem());
    }

    [Fact]
    public void ABalancedVehicleNeedsOnlyTwoWheelsAndAComponentMayGiveItAThird()
    {
        var bike = TestVehicles.Car() with { Balance = new BalanceDefinition(), Wheels = [.. TestVehicles.Car().Wheels.Skip(1).Take(2)] };
        var third = TestVehicles.Car().Wheels[0];
        var sidecar = TestVehicles.Component("third", "sidecar", apply: made => made with { Balance = null, Wheels = [.. made.Wheels, third] });
        var rig = bike with { Slots = [TestVehicles.Slot("side", "sidecar", sidecar)] };

        Assert.Null(bike.Problem());
        Assert.Null(rig.Problem());
        Assert.Null(rig.Stocked.Balance);
        Assert.Equal(3, rig.Stocked.Wheels.Count);
        Assert.NotNull(rig.With("side", null).Balance);
    }
}
