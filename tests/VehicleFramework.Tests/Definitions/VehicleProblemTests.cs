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
        { "balance that falls before its largest lean", d => d with { Balance = new BalanceDefinition { MaxLean = 1, FallTilt = 0.8f } } },
        { "balance steered by its sides", d => d with { Balance = new BalanceDefinition(), Skid = new SkidSteering() } },
        { "attachment that leaves two wheels", d => d with
            {
                Attachments = [new AttachmentDefinition("short") { Apply = made => made with { Wheels = [.. made.Wheels.Take(2)] } }],
            } },
        { "attachment that takes a seat away", d => d with
            {
                Attachments = [new AttachmentDefinition("bare") { Apply = made => made with { Seats = [.. made.Seats.Take(1)] } }],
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
        { "two slots of one id", d => d with
            {
                Options = [TestVehicles.Slot("tyres", TestVehicles.Option("a")), TestVehicles.Slot("tyres", TestVehicles.Option("b"))],
            } },
        { "slot without a choice", d => d with { Options = [TestVehicles.Slot("tyres")] } },
        { "two choices of one id", d => d with { Options = [TestVehicles.Slot("tyres", TestVehicles.Option("a"), TestVehicles.Option("a"))] } },
        { "too many slots", d => d with
            {
                Options = [.. Enumerable.Range(0, VehicleDefinition.MaxOptionSlots + 1).Select(i => TestVehicles.Slot($"s{i}", TestVehicles.Option("a")))],
            } },
        { "attachments and points together", d => d with
            {
                Attachments = [TestVehicles.Attachment("a", 0)],
                Points = [new AttachmentPoint("p") { Attachments = [TestVehicles.Attachment("b", 0)] }],
            } },
        { "point without an attachment", d => d with { Points = [new AttachmentPoint("p")] } },
        { "attachment without an id", d => d with { Attachments = [TestVehicles.Attachment("", 0)] } },
        { "attachment with a driver", d => d with { Attachments = [TestVehicles.Attachment("a", 0, TestVehicles.Driver())] } },
        { "attachment with negative mass", d => d with { Attachments = [TestVehicles.Attachment("a", -5)] } },
        { "engine sound with idle over top", d => d with { EngineSound = new EngineSoundDefinition(5000, 1000) } },
        { "turret seat without a building", d => d with
            {
                Seats = [.. d.Seats, new SeatDefinition(Vector3.Zero) { Turret = new TurretSeat("", Vector3.Zero, 0) }],
            } },
        { "no crash tolerance", d => d with { Crashes = new CrashDefinition { MinG = 0 } } },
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

    [Fact]
    public void ADeckWithAPocketOnItsSideAndAMountOnThePocketIsValid()
    {
        var deck = new DeckDefinition(new Vector2(-5, -5), new Vector2(5, 5), 0)
            { Pockets = [new DeckArea(new Vector2(-9, -2), new Vector2(-5, 2))] };
        var car = TestVehicles.Car() with { Deck = deck, Mounts = [new VehicleMount(new Vector3(-7, 0, 0), 0)] };

        Assert.Null(car.Problem());
    }

    [Fact]
    public void ABalancedVehicleNeedsOnlyTwoWheelsAndAnAttachmentMayGiveItAThird()
    {
        var bike = TestVehicles.Car() with { Balance = new BalanceDefinition(), Wheels = [.. TestVehicles.Car().Wheels.Skip(1).Take(2)] };
        var third = TestVehicles.Car().Wheels[0];
        var rig = bike with
        {
            Attachments = [new AttachmentDefinition("third") { Apply = made => made with { Balance = null, Wheels = [.. made.Wheels, third] } }],
        };

        Assert.Null(bike.Problem());
        Assert.Null(rig.Problem());
        Assert.Null(rig.With(rig.Attachments[0]).Balance);
        Assert.Equal(3, rig.With(rig.Attachments[0]).Wheels.Count);
    }
}
