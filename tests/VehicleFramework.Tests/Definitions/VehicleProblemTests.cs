using System.Numerics;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestDrives;
using Cars = VehicleFramework.Tests.Simulation.TestVehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// What <see cref="VehicleDefinition.Problem"/> has to find before a vehicle gets into the game: what would break a vehicle later and far from its
/// cause (ids that saves go by, references that lead nowhere, a component that makes an impossible vehicle), in every part a definition is made of.
/// Each case names the word its message is about, so that it isn't refused for something else. Plain ranges are not gone through one by one.
/// </summary>
public class VehicleProblemTests
{
    static readonly SlotDefinition GunSlot = new("gun") { Kind = "gun" };

    /// <summary>
    /// A mount for the weapon in slot <paramref name="slot"/>, worked by seat <paramref name="seat"/> (-1: the driver).
    /// </summary>
    static WeaponStationDefinition Mount(string slot, int seat = -1) =>
        WeaponStationDefinition.Mount("mount", slot, Vector3.Zero, 0, seat < 0 ? WeaponOperator.Driver : WeaponOperator.Seat(seat));

    static VehicleDefinition Car => TestVehicles.Car();
    static VehicleDefinition Armed => Car with { Slots = [GunSlot], Weapons = [Mount("gun")] };
    static VehicleDefinition Boat => TestVehicles.Boat();
    static VehicleDefinition Wagon => Simulation.TestTrailers.WagonDefinition;
    static VehicleDefinition Platform => Simulation.DeckLevelTests.PlatformDefinition;

    /// <summary>
    /// The car with one slot, whose stock component makes of it what <paramref name="apply"/> says.
    /// </summary>
    static VehicleDefinition Changed(Func<VehicleDefinition, VehicleDefinition> apply) =>
        Car with { Slots = [TestVehicles.Slot("gear", "gear", TestVehicles.Component("part", "gear", apply: apply))] };

    static VehicleDefinition Stocked(ComponentDefinition part) => Car with { Slots = [TestVehicles.Slot("gear", "gear", part)] };

    static VehicleDefinition Ramped(Func<RampDefinition, RampDefinition> port) => Platform with { Ramps = [port(Platform.Ramps[0]), Platform.Ramps[1]] };

    static VehicleDefinition Legs(Func<LegDefinition, LegDefinition> change) =>
        Cars.WalkerDefinition with { Walker = Cars.WalkerDefinition.Walker! with { Legs = [.. Cars.WalkerDefinition.Walker!.Legs.Select(change)] } };

    static VehicleDefinition Hulled(HullForm form) => Boat with { Hull = new WaterHull { Form = form } };

    public static TheoryData<string, string, VehicleDefinition> Broken => new()
    {
        { "two drivers", "driver", Car with { Seats = [TestVehicles.Driver(), TestVehicles.Driver()] } },
        { "a mass that is no number", "mass", Car with { Mass = float.NaN } },
        { "two wheels", "wheels", Car with { Wheels = [.. Car.Wheels.Take(2)] } },
        { "no driven wheel", "driven", Car with { Wheels = [.. Car.Wheels.Select(w => w with { Driven = false })] } },

        { "two slots of one id", "slot", Car with { Slots = [TestVehicles.Slot("gear", "gear"), TestVehicles.Slot("gear", "tyres")] } },
        { "a stock component of another kind", "stock", Stocked(TestVehicles.Component("part", "engine")) },
        { "a stock component that leaves two wheels", "stock", Changed(made => made with { Wheels = [.. made.Wheels.Take(2)] }) },
        { "a stock component that takes a seat away", "stock", Changed(made => made with { Seats = [.. made.Seats.Take(1)] }) },
        { "a stock component that changes the medium", "medium", Changed(made => made with { Medium = VehicleMedium.Water }) },
        { "a stock component that brings a driver's seat", "driver", Stocked(TestVehicles.Component("part", "gear") with { Seats = [TestVehicles.Driver()] }) },
        { "an empty slot that leaves two wheels", "empty", Car with
            {
                Slots = [TestVehicles.Slot("gear", "gear", TestVehicles.Component("part", "gear")) with { Empty = made => made with { Wheels = [.. made.Wheels.Take(2)] } }],
            } },

        { "a weapon worked from a seat it does not have", "seat", Armed with { Weapons = [Mount("gun", Car.Seats.Count)] } },
        { "a weapon in a slot it does not have", "slot", Armed with { Weapons = [Mount("nowhere")] } },
        { "two weapon stations of one id", "id", Armed with { Weapons = [Mount("gun"), Mount("gun")] } },
        { "a weapon station's id with a slash", "id", Armed with { Weapons = [Mount("gun") with { Id = "a/b" }] } },
        { "a component's weapon worked from a seat it does not have", "seat",
            Stocked(TestVehicles.Component("part", "gear") with { Slots = [GunSlot], Weapons = [Mount("gun", 0)] }) },

        { "two ramps of one id", "ramp", Ramped(r => r with { Id = "starboard" }) },
        { "a side ramp off its edge", "ramp", Ramped(r => r with { Hinge = new Vector3(10, 4.5f, 0) }) },
        { "a side ramp and no deck", "deck", Platform with { Deck = null } },
        { "a deck level outside the body", "level", Platform with { Deck = Platform.Deck! with { Levels = [new(new Vector2(-48, 80), new Vector2(48, 160), 12, 12)] } } },
        { "a mount off the deck", "deck", Platform with { Mounts = [new VehicleMount(new Vector3(90, 0, 0), 0)] } },

        { "an aircraft that says nothing of its flight", "flight", TestVehicles.Helicopter() with { Flight = null } },
        { "a hull deeper than its body", "draft", Boat with { Hull = new WaterHull { Draft = 20 } } },
        { "a hull's mesh that is open", "hull", Hulled(new HullForm { Vertices = [Vector3.Zero, Vector3.UnitX, Vector3.UnitY], Triangles = [0, 1, 2] }) },
        { "a walker with wheels", "wheels", Cars.WalkerDefinition with { Wheels = Car.Wheels } },
        { "a walker whose legs all step at once", "group", Legs(l => l with { Group = 0 }) },

        { "steam and electric", "steam", SteamCar with { Power = SteamCar.Power with { Generates = 0, Electric = new ElectricDrive() } } },
        { "a steam engine that burns fuel", "fuel", SteamCar with { Burn = 5 } },
        { "a chassis' own water", "components", SteamCar with { WaterCapacity = 10 } },
        { "motors of more than the vehicle's power", "power", Car with { Wheels = [.. Car.Wheels.Select(w => w with { Driven = true, Watts = Car.Power.Watts })] } },

        { "a boat with a hitch", "ground", Boat with { Hitch = new HitchDefinition(new Vector3(0, 0, -30)) } },
        { "a hitch ahead of the middle", "hitch", Car with { Hitch = new HitchDefinition(new Vector3(0, -2, 15)) } },
        { "a drawbar whose eye lies behind its pivot", "eye", Wagon with { Drawbar = Wagon.Drawbar! with { Eye = new Vector3(0, -4, 10) } } },
        { "a drawbar at the back", "pivot", Wagon with { Drawbar = Wagon.Drawbar! with { Pivot = new Vector3(0, -4, -16) } } },
        { "a drawbar that steers wheels that don't", "steer", Wagon with { Wheels = [.. Wagon.Wheels.Select(w => w with { Steers = false })] } },
        { "a wheel that folds on a vehicle nothing tows", "fold", Car with { Wheels = [.. Car.Wheels, Car.Wheels[0] with { Mount = new Vector3(0, -3, 11), Steers = false, Folds = 2 }] } },
        { "a trailer with a driver's seat", "driver", Wagon with { Seats = [TestVehicles.Driver()] } },
        { "a trailer that drives a wheel", "drive", Wagon with { Wheels = [.. Wagon.Wheels.Select(w => w with { Driven = !w.Steers })] } },
        { "a boat without a drive", "drive", Boat with { Power = VehiclePower.None, Seats = [] } },
        { "a trailer with a gun for its driver", "driver", Wagon with { Slots = [GunSlot], Weapons = [Mount("gun")] } },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public void AWronglyMadeVehicleIsRefusedForWhatIsWrong(string wrong, string about, VehicleDefinition d)
    {
        string? problem = d.Problem();

        Assert.True(problem?.Contains(about, StringComparison.OrdinalIgnoreCase), $"{wrong}: {problem ?? "no problem"}");
    }

    public static TheoryData<string, VehicleDefinition> Unusual => new()
    {
        { "a deck with a pocket on its side and a mount on the pocket", Car with
            {
                Deck = new DeckDefinition(new Vector2(-5, -5), new Vector2(5, 5), 0) { Pockets = [new DeckArea(new Vector2(-9, -2), new Vector2(-5, 2))] },
                Mounts = [new VehicleMount(new Vector3(-7, 0, 0), 0)],
            } },
        { "a bow ramp and no deck", Boat with { Ramp = new RampDefinition(new Vector3(0, 1, 30), 8, 6) { AtFront = true } } },
        { "a trailer nobody rides on and without a hitch", Wagon with { Seats = [], Hitch = null } },
        { "a car that can be towed", Car with { Drawbar = new DrawbarDefinition(new Vector3(0, -2, 11), new Vector3(0, -2, 20)) } },
        { "an electric one sold without a motor", ElectricCar with { Slots = [.. ElectricCar.Slots.Select(s => s with { Stock = s.Id == RearSlot ? null : s.Stock })] } },
    };

    [Theory]
    [MemberData(nameof(Unusual))]
    public void AnUnusualButSoundOneIsTaken(string what, VehicleDefinition d) => Assert.True(d.Problem() is null, $"{what}: {d.Problem()}");

    /// <summary>
    /// A component's own figures are checked when its mod adds it, whether any vehicle has it or not. An item has one quantity, so it holds one thing.
    /// </summary>
    [Fact]
    public void AComponentHoldsOneThingInASaneAmount()
    {
        Assert.Null(WaterTank.Problem());
        Assert.NotNull((WaterTank with { Carbon = 1 }).Problem());
        Assert.NotNull((Battery with { Fuel = 1 }).Problem());
        Assert.NotNull((WaterTank with { Water = 0, Fuel = 1, FuelCargo = 1 }).Problem());
        Assert.NotNull((WaterTank with { Water = float.NaN }).Problem());
        Assert.NotNull((Motor with { ChargeRate = 10 }).Problem());
    }
}
