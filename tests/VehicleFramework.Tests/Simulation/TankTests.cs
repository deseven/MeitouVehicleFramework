using Meitou.Simulation;
using Meitou.Simulation.Items;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Each tank's own fuel, kept in its item (<see cref="FuelTanks"/>): it goes with a tank taken out and into another vehicle, an empty tank is
/// still an item, a part-full one never stacks or joins with another, a tank lying in a vehicle's storage weighs its fuel; the engine burns only
/// the tanks it uses (<see cref="FuelTap.Use"/>), giving ones first and the chassis' own last, and is dry with fuel left only in the others; a
/// store tank (not used, giving) feeds its own vehicle's used tank through a worker; the totals shown count the used tanks.
/// </summary>
public class TankTests
{
    const string Store = "test-store-car", Feeder = "test-feeding-car";

    /// <summary>
    /// A regular tank its engine does not use, which gives and takes no fuel (a store), and one it uses that gives only.
    /// </summary>
    static readonly ComponentDefinition StoreTank = FuelTests.Tank with { Id = "test-store-tank", FuelUsed = false, FuelGives = true, FuelTakes = false };
    static readonly ComponentDefinition FeederTank = FuelTests.Tank with { Id = "test-feeding-tank", FuelGives = true, FuelTakes = false };

    static VehicleDefinition Racked(string id, ComponentDefinition rack) => FuelTests.FuelCarDefinition with
    {
        Id = id, Slots = [.. FuelTests.FuelCarDefinition.Slots.Select(s => s.Id == TestVehicles.RackSlot ? s with { Stock = rack } : s)],
    };

    static SimWorld World(byte[]? save = null) => new(
        definitions: TestVehicles.All.Values.Concat([FuelTests.FuelCarDefinition, Racked(Store, StoreTank), Racked(Feeder, FeederTank)]).ToDictionary(d => d.Id),
        save: save);

    static (SimWorld Sim, Vehicle Car, CharacterId Driver) Driven(string definition)
    {
        var sim = World();
        var car = sim.Get(sim.Spawn(definition));
        var driver = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(car.Id, driver));
        sim.RunSeconds(2);
        return (sim, car, driver);
    }

    [Fact]
    public void ATankKeepsItsFuelOutOfTheVehicleAndInAnotherOne()
    {
        using var sim = World();
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar));
        var other = sim.Get(sim.Spawn(FuelTests.FuelCar, 600, 0));
        FuelTests.SetFuel(sim, car.Id, 12, TestVehicles.RackSlot);
        FuelTests.SetFuel(sim, other.Id, 30, TestVehicles.RackSlot);

        var tank = sim.Swap(car.Id, TestVehicles.RackSlot, null)!;
        Assert.Equal(FuelTests.ChassisTank, car.Fuel);
        Assert.Equal(12, FuelTanks.Litres(tank, FuelTests.RackTank), 0.01f);

        var was = sim.Swap(other.Id, TestVehicles.RackSlot, tank)!;
        Assert.Equal(12, FuelTests.Rack(other), 0.01f);
        Assert.Equal(30, FuelTanks.Litres(was, FuelTests.RackTank), 0.01f);

        sim.Swap(car.Id, TestVehicles.RackSlot, was);
        Assert.Equal(FuelTests.ChassisTank + 30, car.Fuel, 0.01f);
    }

    [Fact]
    public void AnEmptyTankIsStillAnItemAndPartFullTanksNeverStackOrJoin()
    {
        using var sim = World();
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar));
        var other = sim.Get(sim.Spawn(FuelTests.FuelCar, 600, 0));
        FuelTests.SetFuel(sim, car.Id, 0, TestVehicles.RackSlot);
        FuelTests.SetFuel(sim, other.Id, 0, TestVehicles.RackSlot);
        var empty = sim.Swap(car.Id, TestVehicles.RackSlot, null)!;
        var also = sim.Swap(other.Id, TestVehicles.RackSlot, null)!;
        Assert.Equal((1, 0f), (empty.Quantity, empty.Charges));

        // The engine pools two charged items whose charges fit in one unit into one: the marks keep two empty tanks apart, even in a bag
        // that stacks what does not stack elsewhere.
        Assert.NotEqual(empty.Tags, also.Tags);
        Assert.False(InventoryCommands.Stackable(empty, also));
        var bag = new Inventory(8, 8) { StackBonusMult = 5 };
        Assert.True(bag.Add(empty) && bag.Add(also));
        Assert.Equal([1, 1], bag.Items.Select(i => i.Quantity));

        // Full tanks lose the mark and stack as new ones do, each unit full.
        var full = VehicleComponents.Item(sim.Vehicles.Factory, FuelTests.Tank);
        FuelTanks.Put(empty, FuelTests.RackTank, FuelTests.RackTank, "unused");
        Assert.Equal("", empty.TagOf(VehicleFrameworkMod.Id));
        Assert.True(InventoryCommands.Stackable(empty, full));
    }

    [Fact]
    public void ATanksMarkGoesBackOnAfterALoad()
    {
        using var sim = World();
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar));
        FuelTests.SetFuel(sim, car.Id, 5, TestVehicles.RackSlot);
        sim.RunSeconds(1);

        // The engine's container save keeps no marks: the load puts one back.
        using var loaded = World(sim.Save());
        var tank = VehicleComponents.In(loaded.Get(car.Id).Components, TestVehicles.RackSlot)!;
        Assert.Equal(5, FuelTests.Rack(loaded.Get(car.Id)), 0.01f);
        Assert.NotEqual("", tank.TagOf(VehicleFrameworkMod.Id));
    }

    /// <summary>
    /// A tank made smaller since the save was made: it loads full and as a new one (so its price too), never over, wherever it lies; one that
    /// still holds what was in it keeps its litres. The chassis' own and built-in tanks the same.
    /// </summary>
    [Fact]
    public void ATankSavedWithMoreLitresThanItHoldsNowLoadsFull()
    {
        const float times = 5;
        static VehicleDefinition Bigger(VehicleDefinition d) => d with
        {
            FuelCapacity = d.FuelCapacity * times, BuiltInTanks = [.. d.BuiltInTanks.Select(t => t with { Capacity = t.Capacity * times })],
            Slots = [.. d.Slots.Select(s => s.Id == TestVehicles.RackSlot ? s with { Stock = s.Stock! with { Fuel = s.Stock.Fuel * times } } : s)],
        };
        var twin = FuelTests.FuelCarDefinition with
        {
            Id = "test-twin-car", BuiltInTanks = [new BuiltInTank("Port tank", FuelTests.ChassisTank / 2, default), new BuiltInTank("Starboard tank", FuelTests.ChassisTank / 2, default)],
        };
        SimWorld Of(Func<VehicleDefinition, VehicleDefinition> made, byte[]? save = null) =>
            new(definitions: TestVehicles.All.Values.Concat([made(FuelTests.FuelCarDefinition), made(twin)]).ToDictionary(d => d.Id), save: save);

        using var sim = Of(Bigger);
        var full = sim.Spawn(FuelTests.FuelCar);
        var part = sim.Spawn(FuelTests.FuelCar, 600, 0);
        var paired = sim.Spawn(twin.Id, 0, 600);
        FuelTests.SetFuel(sim, part, 30);
        FuelTests.SetFuel(sim, part, FuelTests.RackTank + 1, TestVehicles.RackSlot);
        FuelTests.SetFuel(sim, paired, 10, FuelTanks.BuiltInKey(1));
        FuelTests.SetFuel(sim, paired, 20, TestVehicles.RackSlot);
        sim.RunSeconds(1);

        using var loaded = Of(d => d, sim.Save());
        Assert.Equal((FuelTests.ChassisTank, FuelTests.RackTank), (loaded.Get(full).OwnFuel, FuelTests.Rack(loaded.Get(full))));
        Assert.Equal((30f, FuelTests.RackTank), (loaded.Get(part).OwnFuel, FuelTests.Rack(loaded.Get(part))));
        Assert.Equal([FuelTests.ChassisTank / 2, 10f], loaded.Get(paired).BuiltIn);
        Assert.Equal(20, FuelTests.Rack(loaded.Get(paired)));

        var made = VehicleComponents.Item(loaded.Vehicles.Factory, FuelTests.Tank);
        foreach (var id in (VehicleId[])[full, part])
        {
            var tank = VehicleComponents.In(loaded.Get(id).Components, TestVehicles.RackSlot)!;
            Assert.Equal((made.Charges, made.MaxCharges, ""), (tank.Charges, tank.MaxCharges, tank.Tags));
        }

        // One lying in a storage or carried, marked as part-full by the older version.
        var lying = VehicleComponents.Item(loaded.Vehicles.Factory, FuelTests.Tank);
        lying.Charges = FuelTests.RackTank * times / 2;
        lying.SetTag(VehicleFrameworkMod.Id, "tank 1.2.3");
        loaded.InTick(world =>
        {
            Assert.True(loaded.Get(full).Inventory!.Add(lying));
            loaded.Vehicles.Settle(world);
        });
        Assert.Equal((made.Charges, ""), (lying.Charges, lying.Tags));
    }

    [Fact]
    public void ATankLyingInItsStorageWeighsItsFuel()
    {
        using var sim = World();
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar));
        var tank = VehicleComponents.Item(sim.Vehicles.Factory, FuelTests.Tank);
        sim.InTick(_ => Assert.True(car.Inventory!.Add(tank)));
        float Load() => VehicleWeights.Count(sim.World, car, sim.Vehicles.All, sim.Vehicles.Fuels, sim.Vehicles.Components);
        float full = Load();

        FuelTanks.Put(tank, FuelTests.RackTank, 10, "test");
        Assert.Equal(full - (FuelTests.RackTank - 10) * VehicleDefinition.FuelDensity, Load(), 0.01f);
    }

    [Fact]
    public void ATankItsEngineDoesNotUseIsNotBurntAndWithFuelOnlyThereItIsDry()
    {
        var (sim, car, driver) = Driven(Store);
        using var _ = sim;
        Assert.True(car.EngineOn);
        sim.RunSeconds(5);
        Assert.True(car.OwnFuel < FuelTests.ChassisTank);
        Assert.Equal(FuelTests.RackTank, FuelTests.Rack(car), 0.01f);
        Assert.Equal(car.OwnFuel, car.Fuel);

        FuelTests.SetFuel(sim, car.Id, 0);
        FuelTests.SetFuel(sim, car.Id, FuelTests.RackTank, TestVehicles.RackSlot);
        sim.Run(2);
        Assert.True(car.Dry);
        Assert.False(car.EngineOn);
        sim.World.TakeMessages();
        sim.Send(tick => new MoveOrder([driver], car.Position + car.Forward * 500) { Tick = tick });
        sim.Run(2);
        Assert.Contains(VehicleSystem.DryText(car.Definition, elsewhere: true), sim.World.TakeMessages());
    }

    [Fact]
    public void GivingTanksAreBurntFirstAndTheChassisOwnLast()
    {
        var (sim, car, _) = Driven(Feeder);
        using var _ = sim;
        sim.RunSeconds(5);

        Assert.Equal(FuelTests.ChassisTank, car.OwnFuel);
        Assert.True(FuelTests.Rack(car) < FuelTests.RackTank);
    }

    [Fact]
    public void AStoreTankFeedsItsOwnVehiclesUsedTankThroughAWorker()
    {
        using var sim = World();
        var car = sim.Get(sim.Spawn(Store));
        FuelTests.SetFuel(sim, car.Id, FuelTests.ChassisTank - 9);
        FuelTests.SetFuel(sim, car.Id, FuelTests.RackTank, TestVehicles.RackSlot);
        var worker = sim.AddCharacter(-car.Definition.Size.X, 0, player: true);
        Assert.True(sim.World.Characters.TryResolveNext(worker, out int slot));

        // The job would do it from the vehicle itself.
        var work = sim.Vehicles.Refuels.Pick(sim.World, slot, sim.World.Characters.Cold(slot)!);
        Assert.Equal((car.Id, FuelPool.Tanks, false, car.Id), (work?.Target.Id, work?.Pool, work?.Spare, work?.Source));

        sim.Send(tick => new RefuelVehicleOrder([worker], car.Id) { Tick = tick });
        sim.Run(1);
        RefuelTests.Work(sim);

        Assert.Equal(FuelTests.ChassisTank, car.OwnFuel, 0.01f);
        Assert.Equal(FuelTests.RackTank - 9, FuelTests.Rack(car), 0.01f);
        Assert.Equal(0, RefuelTests.Litres(RefuelTests.Carried(sim, worker)), 0.01f);
    }

    [Fact]
    public void TheTotalsShownCountTheUsedTanksAndEachTankIsShownWithItsLitres()
    {
        using var sim = World();
        var car = sim.Get(sim.Spawn(Store));
        FuelTests.SetFuel(sim, car.Id, 7);
        FuelTests.SetFuel(sim, car.Id, FuelTests.RackTank, TestVehicles.RackSlot);
        var view = sim.Vehicles.View(sim.World, car.Id)!;

        Assert.Equal((7f, FuelTests.RackTank, 0f), (view.Fuel, view.FuelUnused, view.FuelCargo));
        Assert.Equal([(-1, 7f, FuelTests.ChassisTank), (0, FuelTests.RackTank, FuelTests.RackTank)],
            view.Tanks.Select(t => (t.Slot, t.Litres, t.Capacity)));
        Assert.False(view.Tanks[1].Tap.Use);
    }
}
