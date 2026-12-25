using System.Numerics;
using System.Text.Json.Nodes;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle's fuel: burnt while its engine runs (a share at idle, the rest by the power it uses) and told by its window, its weight in the
/// load, a vehicle out of it that neither starts nor moves (a helicopter comes down), its tanks through a refit and a save.
/// </summary>
public class FuelTests
{
    public const string FuelCar = "test-fuel-car", FuelHeli = "test-fuel-heli";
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

    static readonly VehicleDefinition FuelHeliDefinition = TestVehicles.HeliDefinition with { Id = FuelHeli, Burn = 40, FuelCapacity = 100 };

    internal static SimWorld World(byte[]? save = null) =>
        new(definitions: TestVehicles.All.Values.Concat([FuelCarDefinition, FuelHeliDefinition]).ToDictionary(d => d.Id), save: save);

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

    static (SimWorld Sim, Vehicle Car, CharacterId Driver) Driven(float fuel = Full)
    {
        var sim = World();
        var car = sim.Get(sim.Spawn(FuelCar));
        if (fuel < Full) SetFuel(sim, car.Id, fuel);
        var driver = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(car.Id, driver));
        sim.RunSeconds(2);
        return (sim, car, driver);
    }

    [Fact]
    public void AVehicleComesWithFullTanks()
    {
        using var sim = World();
        var car = sim.Get(sim.Spawn(FuelCar));
        Assert.True(car.Definition.Fuelled);
        Assert.Equal(Full, car.Definition.FuelCapacity);
        Assert.Equal(Full, car.Fuel);
    }

    [Fact]
    public void IdlingItBurnsAShareOfItsFullBurn()
    {
        var (sim, car, _) = Driven();
        using var _ = sim;
        Assert.True(car.EngineOn);
        double before = Left(car);

        sim.RunSeconds(5);

        Assert.Equal(Burn * VehicleFuel.IdleShare, car.FuelBurn, 0.01f);
        Assert.Equal(Burn * VehicleFuel.IdleShare * 5 / SecondsPerHour, before - Left(car), 2e-5);
    }

    [Fact]
    public void StandingTheBurnShownIsAveragedOverWindowsAndSettlesOnASteadyBurn()
    {
        var v = new Vehicle(new VehicleId(1), FuelCarDefinition, default);

        // A burn that jumps every tick shows as its mean, and nothing before a window is full.
        for (int i = 0; i < 10; i++)
        {
            v.FuelBurn = i % 2 == 0 ? 5 : 15;
            VehicleFuel.Tell(v, VehicleFuel.RateWindow / 10);
            if (i < 9) Assert.Equal(-1, v.FuelRate);
        }
        Assert.Equal(10, v.FuelRate, 0.01f);

        // A step in the burn is followed over seconds, not at once.
        v.FuelBurn = 20;
        VehicleFuel.Tell(v, VehicleFuel.RateWindow);
        Assert.InRange(v.FuelRate, 10.5f, 19);
        for (int i = 0; i < 40; i++) VehicleFuel.Tell(v, VehicleFuel.RateWindow);
        Assert.Equal(20, v.FuelRate, 0.05f);
        Assert.Equal(-1, v.FuelPer100Km);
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

    [Fact]
    public void DrivingOffItBurnsMoreThanIdling()
    {
        var (sim, car, driver) = Driven();
        using var _ = sim;

        sim.Send(tick => new MoveOrder([driver], car.Position + car.Forward * 800) { Tick = tick });
        sim.RunSeconds(2);

        Assert.True(car.FuelBurn > 3 * Burn * VehicleFuel.IdleShare, $"burns {car.FuelBurn} l/h");
        Assert.True(car.FuelBurn <= Burn);
    }

    const string Runner = "test-fuel-runner", Geared = "test-fuel-geared", Strider = "test-fuel-strider";

    /// <summary>
    /// The burning car with a resistance, so that its power alone sets its speed; geared, it is held to <paramref name="held"/> units a second.
    /// </summary>
    static VehicleDefinition Resisted(string id, float? held = null) => FuelCarDefinition with
    {
        Id = id, Resistance = 0.18f, Gearing = held is { } top ? new Gearing { TopSpeed = top } : null,
    };

    static (SimWorld Sim, Vehicle Car) Ridden(VehicleDefinition d, Func<float, float, float>? shape = null)
    {
        var sim = new SimWorld(definitions: TestVehicles.All.Values.Append(d).ToDictionary(v => v.Id), shape: shape);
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
        const float seconds = 60;
        var (sim, v) = Ridden(d);
        using var _ = sim;
        sim.Vehicles.DriveTo(v.Id, v.Position + v.Forward * 200000);
        sim.RunSeconds(120);
        double before = Left(v);
        var from = v.Position;
        sim.RunSeconds(seconds);
        float kmh = Vector3.Distance(from, v.Position) / seconds * KmhPerUnit;
        return (kmh, (float)((before - Left(v)) / seconds * SecondsPerHour), v.FuelPer100Km * kmh / 100);
    }

    [Fact]
    public void AtFullLoadItBurnsItsLitresAnHourByTheHourItsSpeedGoesBy()
    {
        var (kmh, burnt, told) = Settled(Resisted(Runner));

        Assert.True(kmh > 50, $"goes {kmh} km/h");
        Assert.Equal(Burn, burnt, 0.02f * Burn);
        Assert.Equal(Burn, told, 0.02f * Burn);
    }

    [Fact]
    public void HeldAtItsGearingsLimitItBurnsByThePowerThatTakesThoughTheThrottleIsFull()
    {
        var free = Settled(Resisted(Runner));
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
    /// The burning helicopter with a resistance of its own, leaning <paramref name="tilt"/> radians at most, in the air over its start.
    /// </summary>
    static (SimWorld Sim, Vehicle Heli) Hovering(float tilt)
    {
        var d = FuelHeliDefinition with { Id = Runner, Resistance = 0.2f, Flight = new FlightDefinition { MaxTilt = tilt } };
        var (sim, heli) = Ridden(d);
        heli.Flight!.Mode = FlightMode.Hover;
        sim.Vehicles.DriveTo(heli.Id, heli.Position + heli.Forward * 500);
        sim.RunSeconds(60);
        Assert.Equal(FlightPhase.Hover, heli.Flight.Phase);
        return (sim, heli);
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

    [Theory]
    [InlineData(0.35f, true)]
    [InlineData(0.1f, false)]
    public void AHelicopterBurnsForItsWayOnTopOfItsHover(float tilt, bool byPower)
    {
        var (sim, heli) = Hovering(tilt);
        using var _ = sim;
        // Hovering, it burns by what holds it up alone.
        float holds = heli.Definition.Flight!.HoverPower(heli.Mass) / heli.Definition.Power.Watts;
        float hover = Load(sim, heli, 30);
        Assert.Equal(VehicleFuel.IdleShare + (1 - VehicleFuel.IdleShare) * holds, hover, 0.02f);

        sim.Vehicles.DriveTo(heli.Id, heli.Position + heli.Forward * 400000);
        sim.RunSeconds(60);
        Assert.True(heli.GroundSpeed > 0.95f * heli.Attainable, $"flies at {heli.GroundSpeed}, makes {heli.Attainable}");
        float way = Load(sim, heli, 30);
        // At the speed its power gives it takes all of it; one its lean holds to less has some to spare.
        if (byPower) Assert.InRange(way, 0.97f, 1.001f);
        else Assert.InRange(way, 1.1f * hover, 0.9f);
    }

    [Fact]
    public void SlowingAndComingDownAHelicopterBurnsNothingForItsWay()
    {
        var (sim, heli) = Hovering(0.35f);
        using var _ = sim;
        float hover = Load(sim, heli, 30);
        sim.Vehicles.DriveTo(heli.Id, heli.Position + heli.Forward * 400000);
        sim.RunSeconds(60);

        float fast = heli.GroundSpeed;
        sim.Vehicles.DriveTo(heli.Id, heli.Position + heli.Forward * 300);
        int slowed = 0;
        for (int tick = 0; tick < 600 && heli.GroundSpeed > 0.3f * fast; tick++, sim.Run(1))
        {
            if (heli.GroundSpeed > 0.9f * fast) continue;

            // Leaning back it only lifts a little more.
            Assert.InRange(heli.FuelBurn / heli.Definition.Burn, 0, 1.2f * hover);
            slowed++;
        }
        Assert.True(slowed > 10, "it did not slow");

        sim.RunSeconds(20);
        sim.Send(tick => new FlightModeOrder(heli.Id, FlightMode.Land) { Tick = tick });
        for (int tick = 0; tick < 3000 && heli.Flight!.Phase != FlightPhase.Descend; tick++) sim.Run(1);
        Assert.Equal(FlightPhase.Descend, heli.Flight!.Phase);
        Assert.InRange(Load(sim, heli, 2), 0, 1.02f * hover);
        Assert.True(heli.Velocity.Y < -10, $"sinks at {heli.Velocity.Y}");
    }

    /// <summary>
    /// The ground falls 12 degrees along +z.
    /// </summary>
    static float Slope(float x, float z) => -MathF.Tan(12 * MathF.PI / 180) * z;

    [Theory]
    [InlineData(0f, null)]
    [InlineData(1f, 60f)]
    public void DownhillWithoutThrottleOrPastItsGearingItIdles(float throttle, float? held)
    {
        var (sim, car) = Ridden(Resisted(Geared, held), Slope);
        using var _ = sim;
        // Set off with some throttle: standing, it is parked.
        car.Manual = new DriveInput(1, 0, 0);
        sim.RunSeconds(6);
        car.Manual = new DriveInput(throttle, 0, 0);
        sim.RunSeconds(2);
        for (int tick = 0; tick < 90; tick++)
        {
            sim.Run(1);
            Assert.True(car.Speed > (held ?? 30), $"rolls at {car.Speed}");
            Assert.Equal(Burn * VehicleFuel.IdleShare, car.FuelBurn, 0.001f);
        }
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

    [Fact]
    public void WithItsEngineOffOrWithoutBurnNothingIsBurnt()
    {
        using var sim = World();
        var parked = sim.Get(sim.Spawn(FuelCar));
        var plain = sim.Get(sim.Spawn(TestVehicles.Car, 100));
        Assert.True(sim.Seat(plain.Id, sim.AddCharacter(80, 0)));

        sim.RunSeconds(4);

        Assert.False(parked.EngineOn);
        Assert.Equal((Full, 0f), (parked.Fuel, parked.FuelBurn));
        Assert.True(plain.EngineOn);
        Assert.False(plain.Definition.Fuelled);
        Assert.Equal(0, plain.FuelBurn);
        Assert.False(plain.Dry);
    }

    [Fact]
    public void OutOfFuelItsEngineDoesNotStartAndAMoveOrderIsRefused()
    {
        var (sim, car, driver) = Driven(fuel: 0);
        using var _ = sim;
        Assert.True(car.Dry);
        Assert.False(car.EngineOn);

        var start = car.Position;
        sim.Send(tick => new MoveOrder([driver], car.Position + car.Forward * 500) { Tick = tick });
        sim.RunClick();
        Assert.Null(car.Route.Goal);
        sim.RunSeconds(4);
        Assert.True(Vector3.Distance(start, car.Position) < 1);
    }

    [Fact]
    public void WithFreeFuelItDrivesOnEmptyTanksAndBurnsNothingUntilThatIsSwitchedOff()
    {
        var (sim, car, driver) = Driven(fuel: 0);
        using var _ = sim;
        sim.Cheat(VehicleCheat.FreeFuel, true);
        Assert.False(car.Dry);

        var start = car.Position;
        sim.Send(tick => new MoveOrder([driver], car.Position + car.Forward * 800) { Tick = tick });
        sim.RunSeconds(4);
        Assert.True(car.EngineOn);
        Assert.True(Vector3.Distance(start, car.Position) > 10);

        SetFuel(sim, car.Id, Full);
        sim.RunSeconds(2);
        Assert.NotNull(car.Route.Goal);
        Assert.Equal((Full, 0f), (car.Fuel, car.FuelBurn));

        SetFuel(sim, car.Id, 0);
        sim.Cheat(VehicleCheat.FreeFuel, false);
        sim.Run(2);
        Assert.True(car.Dry);
        Assert.False(car.EngineOn);
    }

    [Fact]
    public void RunningDryUnderWayItsEngineStopsAndItsGoalIsDropped()
    {
        var (sim, car, driver) = Driven();
        using var _ = sim;
        sim.Send(tick => new MoveOrder([driver], car.Position + car.Forward * 800) { Tick = tick });
        sim.RunSeconds(2);
        Assert.NotNull(car.Route.Goal);

        SetFuel(sim, car.Id, 0);
        sim.Run(2);

        Assert.Null(car.Route.Goal);
        Assert.False(car.EngineOn);
    }

    [Fact]
    public void AHelicopterOutOfFuelInTheAirComesDown()
    {
        using var sim = World();
        var heli = sim.Get(sim.Spawn(FuelHeli));
        Assert.True(sim.Seat(heli.Id, sim.AddCharacter(-20, 0)));
        sim.RunSeconds(1);
        float ground = heli.Position.Y;
        sim.Vehicles.DriveTo(heli.Id, new Vector3(0, SimWorld.Ground, 3000));
        sim.RunSeconds(7);
        Assert.True(heli.Airborne && heli.Position.Y > ground + 30, $"at {heli.Position.Y}");

        SetFuel(sim, heli.Id, 0);
        sim.RunSeconds(40);

        Assert.False(heli.Airborne);
        Assert.True(heli.Position.Y < ground + 10, $"at {heli.Position.Y}");
        Assert.False(heli.EngineOn);
    }

    [Fact]
    public void ItsFuelWeighsInItsLoad()
    {
        using var sim = World();
        var car = sim.Get(sim.Spawn(FuelCar));
        sim.RunSeconds(2);
        Assert.Equal(Full * VehicleDefinition.FuelDensity, car.Load, 0.6f);

        SetFuel(sim, car.Id, 10);
        sim.RunSeconds(2);
        Assert.Equal(10 * VehicleDefinition.FuelDensity, car.Load, 0.6f);
    }

    [Fact]
    public void ATankTakenOutTakesItsFuelAlongAndTheChassisKeepsItsOwn()
    {
        using var sim = World();
        var car = sim.Get(sim.Spawn(FuelCar));
        SetFuel(sim, car.Id, ChassisTank + 15);
        var tank = sim.Swap(car.Id, TestVehicles.RackSlot, null)!;

        Assert.Equal(ChassisTank, car.Definition.FuelCapacity);
        Assert.Equal(ChassisTank, car.Fuel);
        Assert.Equal(15, FuelTanks.Litres(tank, RackTank), 0.01f);
    }

    [Fact]
    public void ItsFuelGoesThroughASaveAndTheLoadedWorldStaysInStep()
    {
        using var sim = World();
        var id = sim.Spawn(FuelCar);
        SetFuel(sim, id, 13);
        SetFuel(sim, id, 21, TestVehicles.RackSlot);
        sim.RunSeconds(2);
        ulong paid = sim.Hash();
        sim.Get(id).FuelOwed = 0.004f;
        Assert.NotEqual(paid, sim.Hash());

        // The chassis' own tank by the framework's save, the rack's in its item's charges by the engine's container save.
        using var loaded = World(sim.Save());
        Assert.Equal((13f, 21f, 0.004f), (loaded.Get(id).OwnFuel, Rack(loaded.Get(id)), loaded.Get(id).FuelOwed));
        // The load is counted again in the first step after a load, as the riders' is.
        sim.Run(1);
        loaded.Run(1);
        Assert.Equal(sim.Hash(), loaded.Hash());

        SetFuel(loaded, id, 20);
        sim.Run(1);
        Assert.NotEqual(sim.Hash(), loaded.Hash());
    }

    [Fact]
    public void ASaveOfPooledFuelPutsItsLitresIntoTheTanksInTheirOrder()
    {
        using var sim = World();
        var id = sim.Spawn(FuelCar);
        var tanker = sim.Spawn(TestVehicles.Car, 600, 0);
        sim.RunSeconds(1);
        var save = JsonNode.Parse(sim.Save())!;
        // As the pooled save wrote it: a level per kind, no litres of the chassis' own.
        var entry = save["Vehicles"]!.AsArray().First(v => v!["Definition"]!.GetValue<string>() == FuelCar)!.AsObject();
        entry.Remove("OwnFuel");
        entry["Fuel"] = ChassisTank + 5;

        using var loaded = World(System.Text.Encoding.UTF8.GetBytes(save.ToJsonString()));
        Assert.Equal((ChassisTank, 5f), (loaded.Get(id).OwnFuel, Rack(loaded.Get(id))));
        Assert.Equal(ChassisTank + 5, loaded.Get(id).Fuel, 0.01f);
        Assert.False(loaded.Get(tanker).Definition.Fuelled);

        // Saved again, it is a save of tanks of their own.
        Assert.DoesNotContain($"\"Fuel\":{ChassisTank + 5}", System.Text.Encoding.UTF8.GetString(loaded.Save()));
    }

    [Fact]
    public void EveryTanksLitresArePartOfTheHash()
    {
        using var sim = World();
        using var twin = World();
        var id = sim.Spawn(FuelCar);
        twin.Spawn(FuelCar);
        sim.Run(1);
        twin.Run(1);
        Assert.Equal(sim.Hash(), twin.Hash());

        SetFuel(sim, id, RackTank - 1, TestVehicles.RackSlot);
        twin.Run(1);
        Assert.NotEqual(sim.Hash(), twin.Hash());
    }
}
