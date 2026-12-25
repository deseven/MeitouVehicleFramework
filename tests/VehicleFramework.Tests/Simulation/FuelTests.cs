using System.Numerics;
using System.Text.Json.Nodes;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle's fuel: burnt while its engine runs (a share at idle, the rest by the power it uses), its weight in the load, a vehicle out of
/// it that neither starts nor moves (a helicopter comes down), its tanks through a refit and a save.
/// </summary>
public class FuelTests
{
    public const string FuelCar = "test-fuel-car", FuelHeli = "test-fuel-heli";
    // The tanks hold two and four of the game's fuel items.
    public const float Burn = 12, ChassisTank = 2 * VehicleFrameworkMod.GameFuelLitres, RackTank = 4 * VehicleFrameworkMod.GameFuelLitres, Full = ChassisTank + RackTank;

    public static readonly ComponentDefinition Thirsty = TestVehicles.WeakEngine with { Id = "test-engine-fuel", Burn = Burn };
    public static readonly ComponentDefinition Tank = TestVehicles.Rack with { Id = "test-tank", Fuel = RackTank };

    /// <summary>
    /// The car burning fuel, a tank of its chassis' own and one in its rack, with storage.
    /// </summary>
    public static readonly VehicleDefinition FuelCarDefinition = TestVehicles.CarDefinition with
    {
        Id = FuelCar, FuelCapacity = ChassisTank, Inventory = new InventoryDefinition(6, 6),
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
    /// Game hours in a second of game time (a game day is 24 hours of 1200/11 s each).
    /// </summary>
    const float HoursPerSecond = 11f / 1200;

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

    /// <summary>
    /// An engine that burns little idles its full tank down too: a tick's burn is far under the litres a tank counts as full within, and a
    /// full tank taken down by so little was put back full.
    /// </summary>
    [Fact]
    public void AFrugalEngineIdlingBurnsItsShareOfAFullTank()
    {
        const float frugal = 2, seconds = 5, near = 0.05f;
        var definition = FuelCarDefinition with
        {
            Id = "test-frugal-car",
            Slots = [.. FuelCarDefinition.Slots.Select(s => s.Id == TestVehicles.EngineSlot ? s with { Stock = Thirsty with { Id = "test-engine-frugal", Burn = frugal } } : s)],
        };
        using var sim = new SimWorld(definitions: TestVehicles.All.Values.Append(definition).ToDictionary(d => d.Id));
        var car = sim.Get(sim.Spawn(definition.Id));
        Assert.True(sim.Seat(car.Id, sim.AddCharacter(-20, 0)));
        sim.RunSeconds(2);
        Assert.True(car.EngineOn);
        float before = car.Fuel;

        sim.RunSeconds(seconds);

        float expected = frugal * VehicleFuel.IdleShare * seconds * HoursPerSecond;
        Assert.True(MathF.Abs(before - car.Fuel - expected) < near * expected, $"burnt {before - car.Fuel} litres, not {expected}");
    }

    [Fact]
    public void IdlingItBurnsAShareOfItsFullBurn()
    {
        var (sim, car, _) = Driven();
        using var _ = sim;
        Assert.True(car.EngineOn);
        float before = car.Fuel;

        sim.RunSeconds(5);

        Assert.Equal(Burn * VehicleFuel.IdleShare, car.FuelBurn, 0.01f);
        Assert.Equal(Burn * VehicleFuel.IdleShare * 5 * HoursPerSecond, before - car.Fuel, 0.002f);
    }

    [Fact]
    public void TheBurnShownIsAveragedOverWindowsAndSettlesOnASteadyBurn()
    {
        var (sim, car, _) = Driven();
        using var _ = sim;
        var v = new Vehicle(new VehicleId(1), FuelCarDefinition, default) { FuelBurn = 10 };

        // A burn that jumps every tick shows as its mean, and nothing before a window is full.
        for (int i = 0; i < 10; i++)
        {
            v.FuelBurn = i % 2 == 0 ? 5 : 15;
            VehicleFuel.Rate(v, VehicleFuel.RateWindow / 10);
            if (i < 9) Assert.Equal(-1, v.FuelRate);
        }
        Assert.Equal(10, v.FuelRate, 0.01f);

        // A step in the burn is followed over seconds, not at once.
        v.FuelBurn = 20;
        VehicleFuel.Rate(v, VehicleFuel.RateWindow);
        Assert.InRange(v.FuelRate, 10.5f, 15);
        for (int i = 0; i < 40; i++) VehicleFuel.Rate(v, VehicleFuel.RateWindow);
        Assert.Equal(20, v.FuelRate, 0.05f);

        sim.RunSeconds(5);
        Assert.Equal(Burn * VehicleFuel.IdleShare, car.FuelRate, 0.01f);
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

        // The chassis' own tank by the framework's save, the rack's in its item's charges by the engine's container save.
        using var loaded = World(sim.Save());
        Assert.Equal((13f, 21f), (loaded.Get(id).OwnFuel, Rack(loaded.Get(id))));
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
