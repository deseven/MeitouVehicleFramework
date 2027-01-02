using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle's storage (<see cref="VehicleInventories"/>) of several grids: each its own container, all weighed, saved and hashed; what of it
/// survives the vehicle's destruction (<see cref="VehicleSalvage"/>); and a vehicle despawned with everything it holds.
/// </summary>
public class StorageTests
{
    const int Side = 10, Grids = 2;

    /// <summary>
    /// The test vehicles with the car given a storage of <see cref="Grids"/> grids.
    /// </summary>
    static readonly Dictionary<string, VehicleDefinition> Stored = new(TestVehicles.All)
    {
        [TestVehicles.Car] = TestVehicles.CarDefinition with { Inventory = new InventoryDefinition(Side, Side) { Count = Grids } },
    };

    static ItemInstance Goods(string record, float unitWeight, int quantity) => new()
    {
        Record = record, Name = record, Type = FcsRecordType.Item, Width = 1, Height = 1, UnitWeight = unitWeight, StackLimit = 1000, Quantity = quantity,
    };

    static void Put(SimWorld sim, VehicleId id, int grid, ItemInstance item) => sim.InTick(_ => Assert.True(sim.Get(id).Inventories[grid].Add(item)));

    [Fact]
    public void EachGridIsAContainerOfItsOwnAndARiderReachesThemAll()
    {
        using var sim = new SimWorld(definitions: Stored);
        var id = sim.Spawn(TestVehicles.Car);
        var v = sim.Get(id);
        var rider = sim.AddCharacter(30, 0, player: true);
        Assert.True(sim.Seat(id, rider));
        Assert.True(sim.World.Characters.TryResolveNext(rider, out int slot));

        Assert.Equal(Grids, v.Inventories.Length);
        Assert.Equal(VehicleInventories.Key(id), VehicleInventories.Key(id, 0));
        for (int grid = 0; grid < Grids; grid++)
        {
            string key = VehicleInventories.Key(id, grid);
            Assert.Same(v.Inventories[grid], VehicleInventories.Find(sim.World, key)?.Contents);
            Assert.True(sim.Vehicles.Reaches(sim.World, slot, key));
            Assert.Equal(id, VehicleInventories.Owner(key));
        }

        Assert.Null(VehicleInventories.Find(sim.World, VehicleInventories.Key(id, Grids)));
        Assert.Null(VehicleInventories.Find(sim.World, VehicleInventories.Key(id) + ":x"));
    }

    [Fact]
    public void TheLoadAndTheHashCountEveryGrid()
    {
        using var sim = new SimWorld(definitions: Stored);
        using var twin = new SimWorld(definitions: Stored);
        var id = sim.Spawn(TestVehicles.Car);
        twin.Spawn(TestVehicles.Car);
        Put(sim, id, 1, Goods("test-iron", 5, 20));
        twin.Run(1);
        sim.RunSeconds(2);
        twin.RunSeconds(2);

        Assert.Equal(100, sim.Get(id).Load, 0.5f);
        Assert.NotEqual(sim.Hash(), twin.Hash());
    }

    [Fact]
    public void SavedItemsGoBackToTheirGridAndOnesOfABiggerOldGridFindRoomInTheOthers()
    {
        var grids = VehicleInventories.Make(new InventoryDefinition(4, 4) { Count = 2 });
        // A save of one 6 by 6 grid, full: 36 items, some lying outside the 4 by 4 grids.
        var old = new List<ItemInstance>();
        for (int y = 0; y < 6; y++)
            for (int x = 0; x < 6; x++) old.Add(new ItemInstance { Record = "test-box", Width = 1, Height = 1, X = x, Y = y });
        var kept = old[7];

        int lost = VehicleInventories.Settle([old], grids).Count;

        Assert.Equal(36 - 32, lost);
        Assert.Equal(16, grids[0].Items.Count);
        Assert.Equal(16, grids[1].Items.Count);
        Assert.Contains(kept, grids[0].Items);
        Assert.Equal((1, 1), (kept.X, kept.Y));
    }

    [Fact]
    public void AnotherComponentLeavesTheStorageAsItLay()
    {
        using var sim = new SimWorld(definitions: Stored);
        var id = sim.Spawn(TestVehicles.Car);
        var (a, b) = (Goods("test-iron", 1, 3), Goods("test-cloth", 1, 2));
        (a.X, a.Y, b.X, b.Y) = (5, 5, 3, 2);
        sim.InTick(_ =>
        {
            sim.Get(id).Inventories[0].Items.Add(a);
            sim.Get(id).Inventories[1].Items.Add(b);
        });
        var before = sim.Get(id).Inventories;

        sim.Fit(id, TestVehicles.EngineSlot, TestVehicles.StrongEngine);
        sim.Run(1);

        var v = sim.Get(id);
        Assert.Same(TestVehicles.StrongEngine, v.Definition.Installed[TestVehicles.EngineSlot]);
        Assert.NotSame(before, v.Inventories);
        Assert.Equal((5, 5), (Assert.Single(v.Inventories[0].Items).X, v.Inventories[0].Items[0].Y));
        Assert.Equal((3, 2), (Assert.Single(v.Inventories[1].Items).X, v.Inventories[1].Items[0].Y));
        Assert.Equal(0, sim.World.GroundItems.Count);
    }

    [Fact]
    public void ADestroyedVehicleThrowsOutSomeOfItsLightGoodsUnitByUnitAndNoneOfItsHeavyOnes()
    {
        using var sim = new SimWorld(definitions: Stored);
        var id = sim.Spawn(TestVehicles.Car);
        Put(sim, id, 0, Goods("test-cloth", 0, 100));
        Put(sim, id, 1, Goods("test-plate", VehicleSalvage.NoneFrom, 30));
        int before = sim.World.GroundItems.Count;

        sim.Hit(id, 10 * sim.Get(id).Definition.Health);

        var v = sim.Get(id);
        Assert.True(v.Destroyed);
        Assert.Empty(v.Inventories);
        var thrown = sim.World.GroundItems.All.Skip(before).Select(g => g.Item).ToList();
        Assert.All(thrown, i => Assert.Equal(1, i.Quantity));
        Assert.All(thrown, i => Assert.Equal("test-cloth", i.Record));
        Assert.InRange(thrown.Count, 30, 90);   // 60 expected of 100
    }

    [Fact]
    public void WhatSurvivesIsTheSameForTheSameSeedEveryUnitIsCountedAndItLiesRoundTheWreck()
    {
        (int Thrown, int Lost, List<(string, System.Numerics.Vector3)> Lying) Run()
        {
            using var sim = new SimWorld(definitions: Stored);
            var id = sim.Spawn(TestVehicles.Car);
            Put(sim, id, 0, Goods("test-cloth", 2, 40));
            Put(sim, id, 0, Goods("test-tools", 8, 1));
            Put(sim, id, 1, Goods("test-rations", 1, 25));
            var salvage = new VehicleSalvage(RngPurpose.Spawn);
            (int, int) counted = default;
            sim.InTick(world => counted = salvage.Scatter(world, sim.Get(id)));
            var v = sim.Get(id);
            Assert.All(v.Inventories, i => Assert.Empty(i.Items));
            float far = MathF.Max(v.Definition.Size.X, v.Definition.Size.Z) / 2 + BlastDefinition.Default.Reach + 10;
            Assert.All(sim.World.GroundItems.All, g => Assert.InRange(System.Numerics.Vector2.Distance(new(g.Position.X, g.Position.Z), new(v.Position.X, v.Position.Z)), 0, far));
            return (counted.Item1, counted.Item2, [.. sim.World.GroundItems.All.Select(g => (g.Item.Record, g.Position))]);
        }

        var first = Run();
        var second = Run();

        Assert.Equal(40 + 1 + 25, first.Thrown + first.Lost);
        Assert.InRange(first.Thrown, 1, 40 + 1 + 25 - 1);
        Assert.Equal(first.Thrown, first.Lying.Count);
        Assert.Equal(first.Lying, second.Lying);
    }

    [Fact]
    public void ADespawnedVehicleIsGoneWithItsStorageItsRiderOnItsFeetAndNothingOnTheGround()
    {
        using var sim = new SimWorld(definitions: Stored);
        var id = sim.Spawn(TestVehicles.Car);
        var rider = sim.AddCharacter(30, 0, player: true);
        Assert.True(sim.Seat(id, rider));
        Put(sim, id, 0, Goods("test-cloth", 1, 10));
        Put(sim, id, 1, Goods("test-tools", 3, 1));
        int before = sim.World.GroundItems.Count;

        sim.Send(tick => new RemoveVehicle(id) { Tick = tick });
        sim.RunSeconds(1);

        Assert.Null(sim.Vehicles.Find(id));
        Assert.Equal(0, sim.Vehicles.Count);
        Assert.True(sim.World.Characters.TryResolveNext(rider, out int slot));
        Assert.Null(sim.World.Characters.Cold(slot)!.Riding);
        Assert.Equal(before, sim.World.GroundItems.Count);
        Assert.Null(VehicleInventories.Find(sim.World, VehicleInventories.Key(id, 1)));
    }

    [Fact]
    public void AStorageForSomeItemsOnlyIsGivenNoOthers()
    {
        var only = new InventoryDefinition(4, 4) { Only = ["test-can"] };
        var grids = VehicleInventories.Make(only);
        var can = Goods("test-can", 1, 3);
        var rock = Goods("test-rock", 1, 3);
        can.X = rock.X = -1;

        var left = VehicleInventories.Settle([[can, rock]], grids, only);

        Assert.Equal([rock], left);
        Assert.Equal([can], grids[0].Items);
    }

    [Theory]
    [InlineData(false, 5.5f, 5)]
    [InlineData(true, 2, 20)]
    public void ACellHoldsWhatTheMultiplierGives(bool stacks, float mult, int holds)
    {
        var grid = VehicleInventories.Make(new InventoryDefinition(1, 1) { Stacks = stacks, StackMult = mult })[0];
        var stack = new ItemInstance { Record = "test-can", Name = "test-can", Type = FcsRecordType.Item, Width = 1, Height = 1, StackLimit = 10, Quantity = 100 };

        Assert.Equal(holds, grid.LimitOf(stack));
        grid.Add(stack);
        Assert.Equal(holds, grid.Items.Sum(i => i.Quantity));
    }

    [Fact]
    public void FuelItemsInItsStorageWeighWhatTheirLitresDo()
    {
        using var sim = new SimWorld(definitions: Stored);
        var id = sim.Spawn(TestVehicles.Car);
        Put(sim, id, 0, Goods(VehicleFrameworkMod.GameFuel, 12, 3));
        Put(sim, id, 1, Goods("test-iron", 5, 2));
        sim.RunSeconds(2);

        Assert.Equal(3 * VehicleFrameworkMod.GameFuelLitres * VehicleDefinition.FuelDensity + 2 * 5, sim.Get(id).Load, 0.5f);
    }

    [Fact]
    public void AnItemItsStorageDoesNotTakeIsPutOutBesideTheVehicleAtTheNextStep()
    {
        var defs = new Dictionary<string, VehicleDefinition>(TestVehicles.All)
        {
            [TestVehicles.Car] = TestVehicles.CarDefinition with { Inventory = new InventoryDefinition(4, 4) { Only = ["test-can"] } },
        };
        using var sim = new SimWorld(definitions: defs);
        var id = sim.Spawn(TestVehicles.Car);
        var can = Goods("test-can", 1, 2);
        var rock = Goods("test-rock", 1, 2);
        int before = sim.World.GroundItems.Count;

        // As a player's drag through the engine's container puts them: straight into the grid.
        sim.InTick(_ => Assert.True(sim.Get(id).Inventories[0].Add(can) && sim.Get(id).Inventories[0].Add(rock)));
        sim.Run(1);

        Assert.Equal([can], sim.Get(id).Inventories[0].Items);
        Assert.Equal(before + 1, sim.World.GroundItems.Count);
    }
}
