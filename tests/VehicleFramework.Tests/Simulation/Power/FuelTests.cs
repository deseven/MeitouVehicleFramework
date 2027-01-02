using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The fuel an engine burns: a share of its full burn at idle, the rest by the power it uses and not by the throttle, in litres by the hour its speed
/// goes by; and what its window tells of that.
/// </summary>
public class FuelTests
{
    public const string FuelCar = "test-fuel-car";
    // A thirsty engine, so that a few seconds of it show in the tanks: 0.1 l a second at full load.
    public const float Burn = 360, ChassisTank = 80, RackTank = 160, Full = ChassisTank + RackTank;

    public static readonly ComponentDefinition Thirsty = TestVehicles.WeakEngine with { Id = "test-engine-fuel", Burn = Burn };
    public static readonly ComponentDefinition Tank = TestVehicles.Rack with { Id = "test-tank", Fuel = RackTank };

    /// <summary>
    /// The car burning fuel, a tank of its chassis' own and one in its rack, with storage for a hundred fuel items.
    /// </summary>
    public static readonly VehicleDefinition FuelCarDefinition = TestVehicles.CarDefinition with
    {
        Id = FuelCar, FuelCapacity = ChassisTank, Inventory = new InventoryDefinition(30, 30),
        Slots = [.. TestVehicles.CarDefinition.Slots.Select(s => s.Id switch
        {
            TestVehicles.EngineSlot => s with { Stock = Thirsty },
            TestVehicles.RackSlot => s with { Stock = Tank },
            _ => s,
        })],
    };

    internal static SimWorld World(byte[]? save = null) =>
        new(definitions: TestVehicles.All.Values.Append(FuelCarDefinition).ToDictionary(d => d.Id), save: save);

    /// <summary>
    /// The seconds of game time in the hour of a burn, the one of a speed in km/h (not the game clock's), and km/h in a unit a second.
    /// </summary>
    const float SecondsPerHour = 3600, KmhPerUnit = 0.36f;

    /// <summary>
    /// The litres in <paramref name="v"/>'s tanks less those burnt and not yet taken from them.
    /// </summary>
    static double Left(Vehicle v) => (double)InTanks(v) - v.FuelOwed;

    internal static void SetFuel(SimWorld sim, VehicleId id, float litres, string? slot = null)
    {
        sim.Send(tick => new SetVehicleFuel(id, litres) { Slot = slot, Tick = tick });
        sim.Run(1);
    }

    /// <summary>
    /// The litres in all of <paramref name="v"/>'s tanks.
    /// </summary>
    internal static float InTanks(Vehicle v) => FuelTanks.Of(v).Sum(t => FuelTanks.Litres(v, t));

    /// <summary>
    /// The litres in the rack's tank of <paramref name="v"/>.
    /// </summary>
    internal static float Rack(Vehicle v) => FuelTanks.Litres(VehicleComponents.In(v.Components, TestVehicles.RackSlot)!, RackTank);

    /// <summary>
    /// Full tanks are what a new vehicle comes with.
    /// </summary>
    [Fact]
    public void ParkedItBurnsNothingIdlingAShareAndDrivingOffMore()
    {
        using var sim = World();
        var car = sim.Get(sim.Spawn(FuelCar));
        sim.RunSeconds(4);
        Assert.Equal((Full, 0f, false), (car.Fuel, car.FuelBurn, car.EngineOn));

        var driver = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(car.Id, driver));
        sim.RunSeconds(2);
        double before = Left(car);
        sim.RunSeconds(5);
        Assert.Equal(Burn * VehicleFuel.IdleShare * 5 / SecondsPerHour, before - Left(car), 2e-5);

        TestDrives.Order(sim, TestDrives.Ahead(car, 800), driver);
        sim.RunSeconds(2);
        Assert.InRange(car.FuelBurn, 3 * Burn * VehicleFuel.IdleShare, Burn);
    }

    [Fact]
    public void TravellingItsConsumptionByTheWayReadsSteadilyAndIsKeptWhileItStands()
    {
        const float kmh = 60, burn = 6, dt = 1f / 30;
        var v = new Vehicle(new VehicleId(1), FuelCarDefinition, default) { GroundSpeed = kmh / KmhPerUnit, FuelBurn = burn };
        v.Route.Set(new Vector3(0, 0, 1e6f));
        void Travel(float seconds)
        {
            for (int i = 0; i < seconds / dt; i++) VehicleFuel.Tell(v, dt);
        }

        Travel(5);
        Assert.Equal(-1, v.FuelPer100Km);
        Travel(60);
        const float expected = 100 * burn / kmh;
        Assert.Equal(expected, v.FuelPer100Km, 0.05f);
        Assert.Equal(-1, v.FuelRate);

        // A short climb at twice the burn barely shows.
        v.FuelBurn = 2 * burn;
        Travel(3);
        Assert.InRange(v.FuelPer100Km, expected, 1.15f * expected);

        // Waiting with its engine on is none of it, nor is what moves it with nowhere to go (a hull bobbing on the waves).
        float before = v.FuelPer100Km;
        v.GroundSpeed = 0;
        Travel(20);
        v.GroundSpeed = kmh / KmhPerUnit;
        v.Route.Set(null);
        Travel(20);
        Assert.Equal(before, v.FuelPer100Km);
        Assert.Equal(2 * burn, v.FuelRate, 0.05f);
    }

    const string Runner = "test-fuel-runner", Geared = "test-fuel-geared", Strider = "test-fuel-strider";

    /// <summary>
    /// The burning car with a resistance, so that its power alone sets its speed; geared, it is held to <paramref name="held"/> units a second.
    /// </summary>
    static VehicleDefinition Resisted(string id, float? held = null) => FuelCarDefinition with
    {
        Id = id, Resistance = 0.18f, Gearing = held is { } top ? new Gearing { TopSpeed = top } : null,
    };

    static (SimWorld Sim, Vehicle Car) Ridden(VehicleDefinition d)
    {
        var sim = new SimWorld(definitions: TestVehicles.All.Values.Append(d).ToDictionary(v => v.Id));
        var v = sim.Get(sim.Spawn(d.Id));
        Assert.True(sim.Seat(v.Id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);
        return (sim, v);
    }

    /// <summary>
    /// Sent a long way ahead on the flat, how fast it goes there once settled (km/h) and what it burns (litres an hour, by what is gone
    /// of its fuel; and by what its window says of 100 km).
    /// </summary>
    static (float Kmh, float Burnt, float Told) Settled(VehicleDefinition d)
    {
        const float seconds = 20;
        var (sim, v) = Ridden(d);
        using var _ = sim;
        sim.Vehicles.DriveTo(v.Id, v.Position + v.Forward * 50000);
        sim.RunSeconds(60);
        double before = Left(v);
        var from = v.Position;
        sim.RunSeconds(seconds);
        float kmh = Vector3.Distance(from, v.Position) / seconds * KmhPerUnit;
        return (kmh, (float)((before - Left(v)) / seconds * SecondsPerHour), v.FuelPer100Km * kmh / 100);
    }

    [Fact]
    public void AtFullLoadItBurnsItsLitresAnHourAndHeldByItsGearingWhatThatPowerTakes()
    {
        var free = Settled(Resisted(Runner));
        Assert.True(free.Kmh > 50, $"goes {free.Kmh} km/h");
        Assert.Equal(Burn, free.Burnt, 0.02f * Burn);
        Assert.Equal(Burn, free.Told, 0.02f * Burn);

        var held = Settled(Resisted(Geared, free.Kmh / KmhPerUnit / 2));

        Assert.InRange(held.Kmh, 0.45f * free.Kmh, 0.52f * free.Kmh);
        // What resists it grows with its speed: at half the speed less than half the power goes into it.
        Assert.InRange(held.Burnt, 1.2f * Burn * VehicleFuel.IdleShare, Burn * (VehicleFuel.IdleShare + (1 - VehicleFuel.IdleShare) / 2));
    }

    [Fact]
    public void AWalkerHeldToItsPaceBurnsLessThanAtFullLoad()
    {
        // The same walker with little and with much more power than its pace takes.
        VehicleDefinition Strides(float watts) => TestVehicles.WalkerDefinition with
        {
            Id = Strider, Resistance = 0, Power = VehiclePower.Engine(watts), Burn = Burn, FuelCapacity = 100,
        };
        var weak = Settled(Strides(100000));
        var strong = Settled(Strides(2000000));

        Assert.True(strong.Kmh > weak.Kmh, $"{strong.Kmh} km/h and {weak.Kmh} km/h");
        Assert.Equal(Burn, weak.Burnt, 0.05f * Burn);
        Assert.InRange(strong.Burnt, 1.2f * Burn * VehicleFuel.IdleShare, 0.7f * Burn);
    }

    /// <summary>
    /// What <paramref name="v"/> burns on average over <paramref name="seconds"/> (a share of its full burn).
    /// </summary>
    static float Load(SimWorld sim, Vehicle v, float seconds)
    {
        double before = Left(v);
        sim.RunSeconds(seconds);
        return (float)((before - Left(v)) / seconds * SecondsPerHour / v.Definition.Burn);
    }

    [Fact]
    public void AHelicopterBurnsToStayUpAndMoreForItsWay()
    {
        var (sim, heli) = Ridden(TestVehicles.HeliDefinition with { Id = Runner, Burn = 40, FuelCapacity = 100, Resistance = 0.2f });
        using var _ = sim;
        heli.Flight!.Mode = FlightMode.Hover;
        sim.Vehicles.DriveTo(heli.Id, heli.Position + heli.Forward * 500);
        sim.RunSeconds(40);
        Assert.Equal(FlightPhase.Hover, heli.Flight.Phase);
        float hover = Load(sim, heli, 10);
        Assert.InRange(hover, 2 * VehicleFuel.IdleShare, 0.9f);

        sim.Vehicles.DriveTo(heli.Id, heli.Position + heli.Forward * 400000);
        sim.RunSeconds(40);
        Assert.InRange(Load(sim, heli, 10), 1.1f * hover, 1.001f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BrakedItIdles(bool skid)
    {
        var (sim, car) = Ridden(skid ? TestVehicles.CrawlerDefinition with { Id = Runner, Burn = Burn, FuelCapacity = 100 } : Resisted(Runner));
        using var _ = sim;
        sim.Vehicles.DriveTo(car.Id, car.Position + car.Forward * 200000);
        sim.RunSeconds(10);
        Assert.True(car.Speed > 60, $"goes {car.Speed}");

        car.Manual = DriveInput.Hold;
        for (int tick = 0; tick < 90; tick++)
        {
            sim.Run(1);
            Assert.Equal(Burn * VehicleFuel.IdleShare, car.FuelBurn, 0.001f);
        }
        Assert.True(car.Speed < 30, $"still goes {car.Speed}");
    }

    /// <summary>
    /// A tick's burn is less than a tank's litres resolve: a full tank whose engine burns little still loses all that was burnt.
    /// </summary>
    [Fact]
    public void AFullTankLosesWhatALittleEngineBurns()
    {
        const float little = 1.5f;
        var (sim, car) = Ridden(FuelCarDefinition with
        {
            Id = Runner, FuelCapacity = 0,
            Slots = [.. FuelCarDefinition.Slots.Select(s => s.Id == TestVehicles.EngineSlot ? s with { Stock = Thirsty with { Burn = little } } : s)],
        });
        using var _ = sim;
        sim.Vehicles.DriveTo(car.Id, car.Position + car.Forward * 200000);
        double before = Left(car), burnt = 0;
        float full = InTanks(car);
        for (int tick = 0; tick < 3000; tick++)
        {
            sim.Run(1);
            burnt += car.FuelBurn * sim.World.TickSeconds / SecondsPerHour;
        }

        Assert.True(burnt > 0.02, $"burnt {burnt} l");
        Assert.True(InTanks(car) < full, "its tank is still full");
        Assert.Equal(burnt, before - Left(car), 0.02 * burnt);
    }
}
