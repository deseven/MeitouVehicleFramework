using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The test car driven by steam, its water and its carbon in slots of their own, and by electric motors, one an axle, off its batteries; both with
/// the powered car's lamps and a rack for its turrets.
/// </summary>
static class TestDrives
{
    public const string Steam = "test-steam-car", SlowSteam = "test-slow-steam-car", Electric = "test-electric-car";
    public const string WaterSlot = "water", CarbonSlot = "carbon", RearSlot = "motor-rear", FrontSlot = "motor-front", BatterySlot = "battery", SecondSlot = "battery2";

    /// <summary>
    /// A plant that is hot in seconds and thirsty, so that a few seconds of it show in its stores.
    /// </summary>
    public static readonly SteamPlant Plant = new() { Water = 20, Carbon = 10, WaterIdle = 0.1f, CarbonIdle = 0.2f, HeatSeconds = 10, CoolSeconds = 20 };

    /// <summary>
    /// Longer than any of the clocks that take an order for lost (a stuck driver's, a column's, a blocked ramp's; seconds).
    /// </summary>
    public const float SlowHeat = 150;

    public const float Watts = 20000, Water = 40, Carbon = 30, Charge = 20, SecondCharge = 5, Generates = TestVehicles.Generated;

    public static readonly ComponentDefinition WaterTank = new("test-water-tank") { Name = "Water tank", Kind = "water", Width = 2, Height = 2, Weight = 20, Water = Water };
    public static readonly ComponentDefinition Bunker = new("test-bunker") { Name = "Bunker", Kind = "carbon", Width = 2, Height = 2, Weight = 15, Carbon = Carbon };
    public static readonly ComponentDefinition Battery = new("test-battery")
    {
        Name = "Battery", Kind = "battery", Width = 2, Height = 2, Weight = 75, Battery = Charge, ChargeRate = 60,
    };
    public static readonly ComponentDefinition SmallBattery = Battery with { Id = "test-battery-small", Name = "Small battery", Weight = 20, Battery = SecondCharge, ChargeRate = 15 };
    public static readonly ComponentDefinition Motor = new("test-motor") { Name = "Motor", Kind = "motor", Width = 2, Height = 2, Weight = 40, Watts = Watts };
    public static readonly ComponentDefinition WeakMotor = Motor with { Id = "test-motor-weak", Name = "Weak motor", Watts = Watts / 4 };

    static VehicleDefinition Bare(string id, VehiclePower power, params SlotDefinition[] slots) => TestVehicles.PoweredDefinition with
    {
        Id = id, Name = id, Power = power, Resistance = 0.18f,
        Slots = [.. TestVehicles.PoweredDefinition.Slots.Where(s => s.Id != TestVehicles.EngineSlot), .. slots],
    };

    static SlotDefinition Store(string id, ComponentDefinition? stock, string kind) => new(id) { Name = id, Kind = kind, Width = 2, Height = 2, Stock = stock };

    public static VehicleDefinition SteamCar { get; } = Bare(Steam, VehiclePower.Engine(Watts) with { Steam = Plant, Generates = Generates },
        Store(WaterSlot, WaterTank, "water"), Store(CarbonSlot, Bunker, "carbon"));

    /// <summary>
    /// The same with a boiler that takes <see cref="SlowHeat"/>.
    /// </summary>
    public static VehicleDefinition SlowSteamCar { get; } = SteamCar with
    {
        Id = SlowSteam, Name = SlowSteam, Power = SteamCar.Power with { Steam = Plant with { HeatSeconds = SlowHeat, CarbonIdle = 0.1f, Carbon = 1 } },
    };

    /// <summary>
    /// The slot of the motor of the axle whose wheels are mounted at <paramref name="z"/>: it drives them, each with half its watts.
    /// </summary>
    static SlotDefinition Axle(string id, float z, ComponentDefinition? stock) => Store(id, stock, "motor") with
    {
        OneOf = "motor",
        Fit = (d, motor) => d with { Wheels = [.. d.Wheels.Select(w => w.Mount.Z == z ? w with { Driven = true, Watts = motor.Watts / 2 } : w)] },
    };

    public static VehicleDefinition ElectricCar { get; } = Bare(Electric, VehiclePower.Engine(0) with { Electric = new ElectricDrive { Efficiency = 0.8f } },
        Axle(RearSlot, -TestVehicles.WheelZ, Motor), Axle(FrontSlot, TestVehicles.WheelZ, null), Store(BatterySlot, Battery, "battery"), Store(SecondSlot, null, "battery")) with
    {
        Wheels = [.. TestVehicles.Wheels().Select(w => w with { Driven = false })],
    };

    public static readonly IReadOnlyList<ComponentDefinition> Components = [WaterTank, Bunker, Battery, SmallBattery, Motor, WeakMotor];

    /// <summary>
    /// A world of the test vehicles, the burning car (<see cref="FuelTests.FuelCarDefinition"/>), these and <paramref name="more"/>.
    /// </summary>
    public static SimWorld World(byte[]? save = null, bool combat = false, float? lakeBed = null, Func<float, float, float>? shape = null, params VehicleDefinition[] more) =>
        new(definitions: TestVehicles.All.Values.Concat([TestVehicles.PoweredDefinition, FuelTests.FuelCarDefinition, SteamCar, SlowSteamCar, ElectricCar, .. more]).ToDictionary(d => d.Id),
            components: Components, save: save, combat: combat, lakeBed: lakeBed, shape: shape);

    /// <summary>
    /// A vehicle of <paramref name="definition"/> in <paramref name="sim"/> with the player's driver at its controls.
    /// </summary>
    public static (Vehicle V, CharacterId Driver) Manned(SimWorld sim, string definition, float x = 0, float z = 0)
    {
        var v = sim.Get(sim.Spawn(definition, x, z));
        var driver = sim.AddCharacter(x - 30, z - 30, player: true);
        Assert.True(sim.Seat(v.Id, driver, 0));
        return (v, driver);
    }

    public static void Heat(SimWorld sim, Vehicle v, float temperature = SteamPlant.Working)
    {
        sim.Send(tick => new SetBoiler(v.Id, temperature) { Tick = tick });
        sim.Run(1);
    }

    public static void Fill(SimWorld sim, Vehicle v, FuelPool pool, float amount)
    {
        sim.Send(tick => new SetVehicleFuel(v.Id, amount) { Pool = pool, Tick = tick });
        sim.Run(1);
    }

    public static void Order(SimWorld sim, Vector3 goal, params CharacterId[] drivers) => sim.Send(tick => new MoveOrder(drivers, goal) { Tick = tick });

    public static void Leave(SimWorld sim, CharacterId who) => sim.InTick(world => Assert.True(sim.Vehicles.Unseat(world, who)));

    /// <summary>
    /// What its stores of <paramref name="pool"/> hold less what was used and is not yet taken from them.
    /// </summary>
    public static double Left(Vehicle v, FuelPool pool) => (double)FuelTanks.Total(v, pool) - v.Feeds.Single(f => f.Pool == pool).Owed;

    public static Vector3 Ahead(Vehicle v, float distance) => v.Position + Vector3.Normalize(v.Forward with { Y = 0 }) * distance;

    public static string Text(string text, Vehicle v, params string[] more) => global::VehicleFramework.Texts.Tr(text, [v.Definition.Text(v.Definition.Name), .. more]);
}
