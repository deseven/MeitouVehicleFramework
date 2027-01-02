using Meitou.Simulation;
using Meitou.Simulation.Items;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.Carrying;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What each store of a vehicle holds (<see cref="FuelTanks"/>), fuel, cargo, water, carbon and charge alike: kept in its item, so it goes with a tank
/// taken out and into another vehicle, and through a save; its weight; and its switches (<see cref="Vehicle.Taps"/>), which say what is poured into it,
/// drawn from it and burnt.
/// </summary>
public class TankTests
{
    const string Store = "test-store-car";
    const float HalfChassis = FuelTests.ChassisTank / 2;

    /// <summary>
    /// The burning car with a tank on its rack that its engine does not use, and with its chassis' own fuel in two built-in tanks.
    /// </summary>
    static readonly ComponentDefinition StoreTank = FuelTests.Tank with { Id = "test-store-tank", FuelUsed = false, FuelGives = true, FuelTakes = false };
    static readonly VehicleDefinition StoreCar = FuelTests.FuelCarDefinition with
    {
        Id = Store, Slots = [.. FuelTests.FuelCarDefinition.Slots.Select(s => s.Id == TestVehicles.RackSlot ? s with { Stock = StoreTank } : s)],
    };
    static readonly VehicleDefinition TwinCar = FuelTests.FuelCarDefinition with
    {
        Id = "test-twin-car", BuiltInTanks = [new BuiltInTank("Port tank", HalfChassis, default), new BuiltInTank("Starboard tank", HalfChassis, default)],
    };

    static SimWorld Park(byte[]? save = null) => Depot(save: save, more: [StoreCar, TwinCar, ElectricCar]);

    static void Set(SimWorld sim, Vehicle v, string? slot, FuelPool pool, float amount)
    {
        sim.Send(tick => new SetVehicleFuel(v.Id, amount) { Slot = slot, Pool = pool, Tick = tick });
        sim.Run(1);
    }

    static float[] Litres(Vehicle v) => [.. FuelTanks.Of(v).Select(t => FuelTanks.Litres(v, t))];

    [Theory]
    [InlineData(FuelTests.FuelCar, TestVehicles.RackSlot, FuelPool.Tanks)]
    [InlineData(Lorry, TestVehicles.RackSlot, FuelPool.Cargo)]
    [InlineData(Hauler, WaterSlot, FuelPool.Water)]
    [InlineData(Hauler, CarbonSlot, FuelPool.Carbon)]
    [InlineData(Electric, BatterySlot, FuelPool.Battery)]
    public void AStoreKeepsWhatItHoldsOutOfTheVehicleAndInAnotherOne(string definition, string slot, FuelPool pool)
    {
        using var sim = Park();
        var (v, other) = (sim.Get(sim.Spawn(definition)), sim.Get(sim.Spawn(definition, 600)));
        float own = FuelTanks.Capacity(v.Definition, pool);
        Set(sim, v, slot, pool, 3);
        Set(sim, other, slot, pool, 5);

        var store = sim.Swap(v.Id, slot, null)!;
        float holds = own - FuelTanks.Capacity(v.Definition, pool);
        Assert.Equal(3, FuelTanks.Litres(store, holds), 0.01f);
        var was = sim.Swap(other.Id, slot, store)!;
        Assert.Equal(3, FuelTanks.Litres(VehicleComponents.In(other.Components, slot)!, holds), 0.01f);
        Assert.Equal(5, FuelTanks.Litres(was, holds), 0.01f);
    }

    [Theory]
    [InlineData(FuelTests.FuelCar, null, FuelPool.Tanks)]
    [InlineData("test-twin-car", "built-in-1", FuelPool.Tanks)]
    [InlineData(FuelTests.FuelCar, TestVehicles.RackSlot, FuelPool.Tanks)]
    [InlineData(Lorry, TestVehicles.RackSlot, FuelPool.Cargo)]
    [InlineData(Hauler, WaterSlot, FuelPool.Water)]
    [InlineData(Hauler, CarbonSlot, FuelPool.Carbon)]
    [InlineData(Electric, BatterySlot, FuelPool.Battery)]
    public void WhatAStoreHoldsGoesThroughASaveAndIntoTheHash(string definition, string? slot, FuelPool pool)
    {
        using SimWorld sim = Park(), same = Park();
        var v = sim.Get(sim.Spawn(definition));
        same.Spawn(definition);
        sim.RunSeconds(4);
        same.RunSeconds(4);
        Assert.Equal(same.Hash(), sim.Hash());
        Set(sim, v, slot, pool, 7.5f);
        same.Run(1);
        Assert.NotEqual(same.Hash(), sim.Hash());
        // Settled on its springs under the other weight: the load is counted again in the first step after a load.
        sim.RunSeconds(4);

        using var loaded = Park(sim.Save());
        Assert.Contains(7.5f, Litres(loaded.Get(v.Id)));
        Assert.Equal(Litres(v), Litres(loaded.Get(v.Id)));
        for (int tick = 0; tick < 60; tick++)
        {
            sim.Run(1);
            loaded.Run(1);
            Assert.True(sim.Hash() == loaded.Hash(), $"the loaded world parted at tick {tick}");
        }
    }

    [Fact]
    public void AnEmptyTankIsStillAnItemAndPartFullTanksNeverStackOrJoin()
    {
        using var sim = Depot();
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
        using var sim = Depot();
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar));
        FuelTests.SetFuel(sim, car.Id, 5, TestVehicles.RackSlot);
        sim.RunSeconds(1);

        // The engine's container save keeps no marks: the load puts one back.
        using var loaded = Depot(save: sim.Save());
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
        SimWorld Of(Func<VehicleDefinition, VehicleDefinition> made, byte[]? save = null) =>
            new(definitions: TestVehicles.All.Values.Concat([made(FuelTests.FuelCarDefinition), made(TwinCar)]).ToDictionary(d => d.Id), save: save);

        using var sim = Of(Bigger);
        var full = sim.Spawn(FuelTests.FuelCar);
        var part = sim.Spawn(FuelTests.FuelCar, 600, 0);
        var paired = sim.Spawn(TwinCar.Id, 0, 600);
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
    }

    [Fact]
    public void FuelIsLoadButNoPartOfTheDesignMassAndWeighsInATankThatLiesInAStorageToo()
    {
        using var sim = Park();
        var lorry = sim.Get(sim.Spawn(Lorry));
        sim.RunSeconds(2);
        float load = lorry.Load, design = lorry.Definition.DesignMass;
        float Counted() => VehicleWeights.Count(sim.World, lorry, sim.Vehicles.All, sim.Vehicles.Fuels, sim.Vehicles.Components);

        Set(sim, lorry, TestVehicles.RackSlot, FuelPool.Cargo, 150);
        sim.RunSeconds(2);
        Assert.Equal(load + 150 * VehicleDefinition.FuelDensity, lorry.Load, 0.6f);
        Assert.Equal(design, lorry.Definition.DesignMass);

        var tank = VehicleComponents.Item(sim.Vehicles.Factory, FuelTests.Tank);
        sim.InTick(_ => Assert.True(lorry.Inventory!.Add(tank)));
        float full = Counted();
        FuelTanks.Put(tank, FuelTests.RackTank, 10, "test");
        Assert.Equal(full - (FuelTests.RackTank - 10) * VehicleDefinition.FuelDensity, Counted(), 0.01f);
    }

    [Fact]
    public void ATankItsEngineDoesNotUseIsNotBurntAndWithFuelOnlyThereItIsDry()
    {
        using var sim = Park();
        var (car, driver) = Manned(sim, Store);
        sim.RunSeconds(2);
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

    /// <summary>
    /// A new tank starts as its component says; the player's setting is kept until another tank is in its slot.
    /// </summary>
    [Fact]
    public void TheSwitchesGoThroughASaveAndAreResetWhenTheirSlotChanges()
    {
        using var sim = Park();
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar));
        var lorry = sim.Get(sim.Spawn(Lorry, 0, 600));
        var usual = new FuelTap(Use: true, Gives: false, Takes: true);
        Assert.Equal([usual], car.Taps);
        foreach (var which in Enum.GetValues<FuelSwitch>()) Tap(sim, car, TestVehicles.RackSlot, which, which == FuelSwitch.Gives);
        Tap(sim, lorry, TestVehicles.RackSlot, FuelSwitch.Use, true);
        var set = new FuelTap(Use: false, Gives: true, Takes: false);
        Assert.Equal([set], car.Taps);
        Assert.False(Assert.Single(lorry.Taps).Use, "an engine burns its cargo");

        sim.RunSeconds(3);
        using var loaded = Park(sim.Save());
        Assert.Equal([set], loaded.Get(car.Id).Taps);
        sim.Run(1);
        loaded.Run(1);
        Assert.Equal(sim.Hash(), loaded.Hash());
        foreach (var which in Enum.GetValues<FuelSwitch>())
        {
            Tap(loaded, loaded.Get(car.Id), TestVehicles.RackSlot, which, which != FuelSwitch.Gives);
            sim.Run(1);
            Assert.NotEqual(sim.Hash(), loaded.Hash());
            Tap(loaded, loaded.Get(car.Id), TestVehicles.RackSlot, which, which == FuelSwitch.Gives);
            sim.Run(1);
            Assert.Equal(sim.Hash(), loaded.Hash());
        }

        sim.Fit(car.Id, TestVehicles.RackSlot, StoreTank);
        Assert.Equal([GivesOnly with { Use = false }], car.Taps);
        sim.Fit(car.Id, TestVehicles.RackSlot, null);
        Assert.Empty(car.Taps);
    }

    static readonly FuelTap TakesOnly = new(true, false, true), Both = new(true, true, true), Neither = new(true, false, false), GivesOnly = new(true, true, false);

    /// <summary>
    /// A vehicle of random tanks: the chassis' own of each kind (maybe none) and up to five slots' (regular or transport) with random switches
    /// and litres, their items in its components inventory.
    /// </summary>
    static Vehicle Random(Random random)
    {
        var slots = new List<FuelSlot>();
        var components = new List<ComponentDefinition>();
        var taps = new[] { TakesOnly, Both, Neither, GivesOnly };
        for (int i = 0; i < random.Next(0, 6); i++)
        {
            bool cargo = random.Next(2) == 0;
            float holds = random.Next(1, cargo ? 300 : 80);
            var tap = taps[random.Next(4)] with { Use = !cargo && random.Next(3) > 0 };
            components.Add(TestVehicles.Rack with { Id = "c" + i, Fuel = cargo ? 0 : holds, FuelCargo = cargo ? holds : 0 });
            slots.Add(new FuelSlot("s" + i, "c" + i, cargo ? 0 : holds, cargo ? holds : 0, tap));
        }

        var d = FuelTests.FuelCarDefinition with
        {
            FuelCapacity = random.Next(3) * random.Next(1, 50) + slots.Sum(s => s.Fuel),
            FuelCargoCapacity = random.Next(3) * random.Next(1, 50) + slots.Sum(s => s.Cargo),
            FuelSlots = slots,
        };
        var v = new Vehicle(new VehicleId(1), d, default);
        for (int i = 0; i < slots.Count; i++) VehicleComponents.Put(v.Components, slots[i].Slot, VehicleComponents.Item(null, components[i]));
        foreach (var t in FuelTanks.Of(v))
            FuelTanks.Set(v, t, random.Next(4) == 0 ? random.Next(2) * t.Capacity : (float)random.NextDouble() * t.Capacity, 0);
        return v;
    }

    [Fact]
    public void FuelIsPouredOnlyIntoTanksThatTakeDrawnOnlyFromTanksThatGiveAndBurntOnlyFromUsedOnes()
    {
        var random = new Random(11);
        for (int n = 0; n < 2000; n++)
        {
            var v = Random(random);
            var tanks = FuelTanks.Of(v);
            foreach (var pool in (FuelPool[])[FuelPool.Tanks, FuelPool.Cargo])
                foreach (bool spare in (bool[])[false, true])
                {
                    // Pouring the room lands only in takes-only tanks, or for spare fuel only in both-on ones, and fills them.
                    var before = Litres(v);
                    float room = FuelTanks.Room(v, pool, spare);
                    Assert.Equal(room, FuelTanks.Pour(v, pool, spare, room + 5, 0), 0.01f);
                    var after = Litres(v);
                    for (int t = 0; t < tanks.Count; t++)
                    {
                        var c = tanks[t].Class;
                        if (after[t] > before[t] + 0.001f) Assert.True(tanks[t].Pool == pool && c == (spare ? FuelClass.Both : FuelClass.TakesOnly), $"poured into a {c} tank");
                        if (tanks[t].Pool == pool && c == (spare ? FuelClass.Both : FuelClass.TakesOnly)) Assert.Equal(tanks[t].Capacity, after[t], 0.01f);
                    }
                    Assert.Equal(0, FuelTanks.Room(v, pool, spare), 0.01f);

                    // Drawing what may be drawn takes only from giving tanks (for spare room only from gives-only ones) and empties them.
                    before = after;
                    float drawable = FuelTanks.Drawable(v, pool, spare);
                    Assert.Equal(drawable, FuelTanks.Draw(v, pool, spare, drawable + 5, 0), 0.01f);
                    after = Litres(v);
                    for (int t = 0; t < tanks.Count; t++)
                        if (after[t] < before[t] - 0.001f)
                            Assert.True(tanks[t].Pool == pool && (tanks[t].Class == FuelClass.GivesOnly || !spare && tanks[t].Class == FuelClass.Both),
                                $"drew from a {tanks[t].Class} tank");
                }

            // The engine burns only used regular tanks, giving ones first and the chassis' own last.
            var full = Litres(v);
            float used = v.Fuel, burn = (float)random.NextDouble() * (used + 10);
            Assert.Equal(MathF.Min(burn, used), FuelTanks.Burn(v, burn, 0), 0.01f);
            var left = Litres(v);
            int Rank(FuelTank t) => t.Own ? 4 : t.Class switch { FuelClass.GivesOnly => 0, FuelClass.Both => 1, FuelClass.Neither => 2, _ => 3 };
            for (int t = 0; t < tanks.Count; t++)
            {
                if (left[t] >= full[t] - 0.001f) continue;
                Assert.True(tanks[t].Pool == FuelPool.Tanks && tanks[t].Tap.Use, "burnt a tank its engine does not use");
                // A tank burnt from means every used tank before it in the order is empty.
                for (int u = 0; u < tanks.Count; u++)
                    if (u != t && tanks[u].Pool == FuelPool.Tanks && tanks[u].Tap.Use && (Rank(tanks[u]) < Rank(tanks[t]) || Rank(tanks[u]) == Rank(tanks[t]) && u < t))
                        Assert.Equal(0, left[u], 0.01f);
            }
        }
    }
}
