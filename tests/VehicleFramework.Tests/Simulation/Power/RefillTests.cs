using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.Carrying;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What is water's and carbon's own in bringing them to a vehicle (<see cref="Refill.Boilers"/>; the rules they share with fuel: <see cref="RefuelTests"/>):
/// what lacks the larger share first; fuel's workers never at water or carbon and these never at fuel, a pair of hands doing one thing; a job beside
/// fuel's; what the player is told.
/// </summary>
public class RefillTests
{
    /// <summary>
    /// A vehicle whose stores hold these shares of what they can.
    /// </summary>
    static Vehicle Put(SimWorld sim, string definition, float water, float carbon)
    {
        var v = sim.Get(sim.Spawn(definition));
        Fill(sim, v, FuelPool.Water, water * v.Definition.WaterCapacity);
        Fill(sim, v, FuelPool.Carbon, carbon * v.Definition.CarbonCapacity);
        return v;
    }

    /// <summary>
    /// It goes by the share, not by litres and kilograms (the first lacks more water than carbon by those).
    /// </summary>
    [Theory]
    [InlineData(0.5f, 0.4f, FuelPool.Carbon)]
    [InlineData(0.2f, 0.5f, FuelPool.Water)]
    public void WhatLacksTheLargerShareIsFilledFirstAndThenTheOther(float water, float carbon, FuelPool first)
    {
        using var sim = Depot();
        var v = Put(sim, Hauler, water, carbon);
        var worker = Worker(sim, v);
        Give(sim, v.Inventory!, FuelPool.Water, 5);
        Give(sim, v.Inventory!, FuelPool.Carbon, 15);
        var other = first == FuelPool.Water ? FuelPool.Carbon : FuelPool.Water;
        float second = FuelTanks.Total(v, other);

        Ask(sim, v, first, worker);
        for (int tick = 0; tick < 3600 && FuelTanks.Room(v, first, spare: false) >= Of(first).Unit; tick++)
        {
            sim.Run(1);
            Assert.Equal(second, FuelTanks.Total(v, other));
        }
        Work(sim, first);

        Assert.True(FuelTanks.Room(v, FuelPool.Water, false) < 10 && FuelTanks.Room(v, FuelPool.Carbon, false) < 2);
    }

    [Fact]
    public void WhatThereIsNoneOfDoesntHoldUpTheOther()
    {
        using var sim = Depot();
        var v = Put(sim, Hauler, 0, 0.5f);
        var worker = Worker(sim, v);
        Give(sim, v.Inventory!, FuelPool.Carbon, 15);

        Assert.Equal(FuelPool.Carbon, Pick(sim, worker, FuelPool.Water)?.Pool);
        Assert.Empty(Ask(sim, v, FuelPool.Water, worker));
        Work(sim, FuelPool.Water);

        Assert.Equal(Carbon - 1, FuelTanks.Total(v, FuelPool.Carbon), 0.01f);
    }

    /// <summary>
    /// A steam vehicle with a fuel tanker's body, everything it lacks lying in its storage: fuel is the one work's, water and carbon the other's.
    /// </summary>
    [Fact]
    public void WhoRefuelsNeverTouchesWaterOrCarbonAndWhoRefillsNeverFuel()
    {
        using var sim = Depot();
        var v = Put(sim, SteamTanker, 0, 0);
        Fill(sim, v, FuelPool.Cargo, 0);
        var worker = Worker(sim, v);
        Give(sim, v.Inventory!, FuelPool.Cargo, 3);
        Give(sim, v.Inventory!, FuelPool.Water, 1);
        Give(sim, v.Inventory!, FuelPool.Carbon, 2);
        (float, float, float) Stored() => (v.FuelCargo, FuelTanks.Total(v, FuelPool.Water), FuelTanks.Total(v, FuelPool.Carbon));

        Ask(sim, v, FuelPool.Cargo, worker);
        Work(sim, FuelPool.Cargo);
        Assert.Equal((3f, 0f, 0f), Stored());
        Assert.Null(Pick(sim, worker, FuelPool.Cargo));

        Give(sim, v.Inventory!, FuelPool.Cargo, 1);
        Ask(sim, v, FuelPool.Water, worker);
        Work(sim, FuelPool.Water);
        Assert.Equal((3f, 10f, 4f), Stored());
        Assert.Null(Pick(sim, worker, FuelPool.Water));
    }

    /// <summary>
    /// One pair of hands: an order, a repair, refuelling and refilling each take the place of what the worker did.
    /// </summary>
    [Fact]
    public void AWorkerDoesOneThingAtATime()
    {
        using var sim = Depot();
        var v = Put(sim, SteamTanker, 0, 0);
        Fill(sim, v, FuelPool.Cargo, 0);
        sim.Hit(v.Id, v.Definition.Health / 2);
        var worker = Worker(sim, v);
        Give(sim, v.Inventory!, FuelPool.Cargo, 9);
        Give(sim, v.Inventory!, FuelPool.Water, 4);
        (int Refills, int Refuels, int Repairs) Does(Func<long, SimCommand> order)
        {
            sim.Send(order);
            sim.Run(5);
            return (sim.Vehicles.Refills.Count, sim.Vehicles.Refuels.Count, sim.Vehicles.Repairs.Count);
        }
        SimCommand Refill(long tick) => new RefillVehicleOrder([worker], v.Id) { Tick = tick };
        SimCommand Repair(long tick) => new RepairVehicleOrder([worker], v.Id) { Tick = tick };
        SimCommand Refuel(long tick) => new RefuelVehicleOrder([worker], v.Id) { Tick = tick };

        Assert.Equal((1, 0, 0), Does(Refill));
        Assert.Equal((0, 0, 1), Does(Repair));
        Assert.Equal((1, 0, 0), Does(Refill));
        Assert.Equal((0, 1, 0), Does(Refuel));
        Assert.Equal((0, 0, 1), Does(Repair));
        Assert.Equal((0, 1, 0), Does(Refuel));
        Assert.Equal((1, 0, 0), Does(Refill));
        Assert.Equal((0, 0, 0), Does(tick => new MoveOrder([worker], v.Position + new Vector3(-300, 0, 0)) { Tick = tick }));
    }

    /// <summary>
    /// Its number is saved with a character's jobs. The game's job chooser isn't in these worlds: here it is asked and started as the chooser does, every
    /// tick.
    /// </summary>
    [Fact]
    public void ItsJobIsOneOfItsOwnAndFillsByItselfForAsLongAsSomethingLacks()
    {
        using var sim = Depot();
        var v = Put(sim, SteamTanker, 0.5f, 0.8f);
        Fill(sim, v, FuelPool.Cargo, 0);
        Give(sim, v.Inventory!, FuelPool.Cargo, 3);
        Give(sim, v.Inventory!, FuelPool.Water, 3);
        Give(sim, v.Inventory!, FuelPool.Carbon, 4);
        var worker = sim.AddCharacter(v.Position.X - 200, v.Position.Z, player: true);
        int slot = Slot(sim, worker);
        for (int given = 0; given < 2; given++)
        {
            sim.Send(tick => new RefillJobOrder([worker]) { Tick = tick });
            sim.Run(1);
        }
        Assert.Equal(7304, (int)Assert.Single(sim.World.Characters.Cold(slot)!.Jobs).Type);

        bool can = true, running = false;
        for (int tick = 0; can && tick < 3000; tick++)
            sim.InTick(world =>
            {
                Assert.False(sim.Vehicles.Refuels.CanRun(world, slot, 0).Can);
                (can, running, _) = sim.Vehicles.Refills.CanRun(world, slot, 0);
                if (can && !running) sim.Vehicles.Refills.Start(world, slot, 0);
            });

        Assert.Equal((Water, Carbon, 0f), (FuelTanks.Total(v, FuelPool.Water), FuelTanks.Total(v, FuelPool.Carbon), v.FuelCargo));
        Assert.Equal(0, sim.Vehicles.Refills.Count);
    }

    [Theory]
    [InlineData(0, 1, "No water for {1}: none carried, in its storage or in a vehicle standing near.")]
    [InlineData(1, 0, "No carbon for {1}: none carried, in its storage or in a vehicle standing near.")]
    [InlineData(0, 0, "No water or carbon for {1}: none carried, in its storage or in a vehicle standing near.")]
    public void WithNoneToBeHadThePlayerIsToldOfWhat(float water, float carbon, string told)
    {
        using var sim = Depot();
        var v = Put(sim, Hauler, water, carbon);

        Assert.Equal([Text(told, v)], Ask(sim, v, FuelPool.Water, Worker(sim, v)));
        Assert.Equal(0, sim.Vehicles.Refills.Count);
    }

    /// <summary>
    /// Two worlds in step: the one somebody refills in hashes differently while they do, and as before once they stop with nothing moved.
    /// </summary>
    [Fact]
    public void ItIsInTheStateHashOnlyWhileSomebodyWorks()
    {
        using SimWorld sim = Depot(), same = Depot();
        var (v, other) = (Put(sim, Hauler, 0, 0), Put(same, Hauler, 0, 0));
        Give(sim, v.Inventory!, FuelPool.Water, 1);
        Give(same, other.Inventory!, FuelPool.Water, 1);
        var (worker, idle) = (Worker(sim, v), Worker(same, other));
        Ask(sim, v, FuelPool.Water, worker);
        Ask(same, other, FuelPool.Water);
        Assert.NotEqual(same.Hash(), sim.Hash());

        foreach (var (world, who) in ((SimWorld, CharacterId)[])[(sim, worker), (same, idle)])
        {
            Order(world, v.Position + new Vector3(-300, 0, 0), who);
            world.Run(1);
        }
        Assert.Equal(0, sim.Vehicles.Refills.Count);
        Assert.Equal(same.Hash(), sim.Hash());
    }
}
