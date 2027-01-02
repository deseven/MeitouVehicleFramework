using Meitou.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.Carrying;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A component whose own slots take a water tank and a bunker: what lies there is a store of the vehicle as one in a slot of its own is.
/// </summary>
public class FittedStoreTests
{
    static readonly string Tank = SlotDefinition.FittedId(TestVehicles.RackSlot, WaterSlot), Bin = SlotDefinition.FittedId(TestVehicles.RackSlot, CarbonSlot);

    /// <summary>
    /// What its bunker holds is for others; its tank is as it comes.
    /// </summary>
    static readonly ComponentDefinition Tray = TestVehicles.Rack with
    {
        Id = "test-tray", Name = "Tray",
        Slots =
        [
            new SlotDefinition(WaterSlot) { Kind = WaterTank.Kind, Width = 2, Height = 2 },
            new SlotDefinition(CarbonSlot) { Kind = Bunker.Kind, Width = 2, Height = 2, Adapt = bin => bin with { FuelGives = true } },
        ],
    };

    static SimWorld Yard(byte[]? save = null) => new(components: [Tray, WaterTank, Bunker], save: save);

    static Vehicle Carrier(SimWorld sim)
    {
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        sim.Fit(car.Id, TestVehicles.RackSlot, Tray);
        sim.Fit(car.Id, Tank, WaterTank);
        sim.Fit(car.Id, Bin, Bunker);
        return car;
    }

    static (float Water, float Carbon) Left(Vehicle v) => (FuelTanks.Total(v, FuelPool.Water), FuelTanks.Total(v, FuelPool.Carbon));

    [Fact]
    public void WhatIsFittedInAComponentIsAStoreOfTheVehicleAndKeepsWhatItHolds()
    {
        using var sim = Yard();
        var car = Carrier(sim);
        Assert.Null(car.Definition.Problem());
        Assert.Equal((Water, Carbon), (car.Definition.WaterCapacity, car.Definition.CarbonCapacity));
        Assert.Equal(TestVehicles.CarMass + Tray.Weight + WaterTank.Weight + Bunker.Weight, car.Definition.Mass, 1);

        Fill(sim, car, FuelPool.Water, 12);
        Fill(sim, car, FuelPool.Carbon, 7);
        Assert.Equal((12, 7), Left(car));

        var tank = sim.Swap(car.Id, Tank, null)!;
        Assert.Equal(12, FuelTanks.Litres(tank, Water), 0.01f);
        Assert.Equal((0, Carbon), (car.Definition.WaterCapacity, car.Definition.CarbonCapacity));

        sim.Fit(car.Id, TestVehicles.RackSlot, null);
        Assert.Empty(car.Definition.FuelSlots);
    }

    [Fact]
    public void WorkersFillAndEmptyItAsAnyOtherAndASaveKeepsIt()
    {
        byte[] save;
        using (var sim = Yard())
        {
            var car = Carrier(sim);
            Assert.Equal([false, true], car.Taps.Select(t => t.Gives));

            Fill(sim, car, FuelPool.Water, Water - 20);
            Fill(sim, car, FuelPool.Carbon, Carbon - 6);
            var worker = Worker(sim, car);
            Give(sim, Own(sim, worker), FuelPool.Water, 2);
            Give(sim, Own(sim, worker), FuelPool.Carbon, 2);
            Ask(sim, car, FuelPool.Water, worker);
            Work(sim, FuelPool.Water);
            Assert.Equal((Water, Carbon - 2), Left(car));

            Tap(sim, car, Tank, FuelSwitch.Gives, true);
            save = sim.Save();
        }

        using var loaded = Yard(save);
        var back = loaded.Vehicles.All.Single();
        Assert.Equal((Water, Carbon - 2), Left(back));
        Assert.Equal([true, true], back.Taps.Select(t => t.Gives));
    }
}
