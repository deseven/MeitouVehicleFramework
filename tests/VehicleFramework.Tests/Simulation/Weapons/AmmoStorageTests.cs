using System.Numerics;
using System.Text.Json.Nodes;
using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle's ammo store in the world (<see cref="VehicleAmmo"/>): there while a weapon attachment is fitted, one grid that grows and shrinks
/// with them, spilling what no longer fits; ammunition only; weighed, hashed and saved; filled by a template's cargo and the stow tool; gone with a
/// wreck.
/// </summary>
public class AmmoStorageTests
{
    const string Armed = "test-ammo-car", SlotA = "mount-a", SlotB = "mount-b";

    /// <summary>
    /// A mount of its own with a gun built in that shoots the test rounds, worked by its one seat, and the room it brings.
    /// </summary>
    static ComponentDefinition Mount(string id, AmmoStoreDefinition store) => new(id)
    {
        Name = id, Kind = "mount", Width = 2, Height = 2, Weight = 10, AmmoStore = store,
        Seats = [new SeatDefinition(new Vector3(0, -2, -9)) { Secured = false }],
        Weapons =
        [
            new WeaponStationDefinition("gun", new Vector3(0, 2, -11), 0)
            {
                Operator = WeaponOperator.Seat(0),
                Places = [new WeaponPlace(Vector3.Zero) { Weapon = GunWeapon.Of(new GunDefinition { Ammo = [TestVehicles.Ammo.Id] }) }],
            },
        ],
    };

    static readonly ComponentDefinition Pedestal = Mount("test-pedestal", new AmmoStoreDefinition(4, 4));
    static readonly ComponentDefinition Arm = Mount("test-arm", new AmmoStoreDefinition(8, 8));

    /// <summary>
    /// The test car with a storage and two mount slots; its template (which registers the mounts) fits both.
    /// </summary>
    static readonly Dictionary<string, VehicleDefinition> Definitions = new(TestVehicles.All)
    {
        [Armed] = TestVehicles.CarDefinition with
        {
            Id = Armed, Inventory = new InventoryDefinition(6, 6),
            Slots =
            [
                .. TestVehicles.CarDefinition.Slots,
                new SlotDefinition(SlotA) { Kind = "mount", Width = 2, Height = 2 },
                new SlotDefinition(SlotB) { Kind = "mount", Width = 2, Height = 2 },
            ],
            Templates = [new VehicleTemplate("armed") { Components = new Dictionary<string, ComponentDefinition> { [SlotA] = Pedestal, [SlotB] = Arm } }],
        },
    };

    static ItemInstance Rounds(int charges = 100, float weight = 0, int stack = 1) => new()
    {
        Record = TestVehicles.Ammo.Id, Name = "Ammo", Type = FcsRecordType.Item, Width = 1, Height = 1, UnitWeight = weight, Charges = charges, MaxCharges = 100,
        StackLimit = stack, Quantity = stack,
    };

    static VehicleId Spawned(SimWorld sim, params ComponentDefinition[] mounts)
    {
        var id = sim.Spawn(Armed);
        if (mounts.Length > 0) sim.Fit(id, SlotA, mounts[0]);
        if (mounts.Length > 1) sim.Fit(id, SlotB, mounts[1]);
        return id;
    }

    static void Put(SimWorld sim, VehicleId id, params ItemInstance[] items) =>
        sim.InTick(_ => Assert.All(items, item => Assert.True(sim.Get(id).AmmoStore!.Add(item))));

    static int Lying(SimWorld sim, string record) => sim.World.GroundItems.All.Where(i => i.Item.Record == record).Sum(i => i.Item.Quantity);

    [Fact]
    public void AVehicleHasAStoreExactlyWhileAWeaponAttachmentIsFittedAndItIsOneGrid()
    {
        using var sim = new SimWorld(definitions: Definitions);
        var id = Spawned(sim);
        Assert.Null(sim.Get(id).AmmoStore);

        sim.Fit(id, SlotA, Pedestal);
        Assert.Equal((4, 4), (sim.Get(id).AmmoStore!.Width, sim.Get(id).AmmoStore!.Height));

        sim.Fit(id, SlotB, Arm);
        Assert.Equal((8, 12), (sim.Get(id).AmmoStore!.Width, sim.Get(id).AmmoStore!.Height));

        sim.Fit(id, SlotA, null);
        sim.Fit(id, SlotB, null);
        Assert.Null(sim.Get(id).AmmoStore);
    }

    [Fact]
    public void TakingAnAttachmentOffSpillsWhatNoLongerFitsAndNothingElse()
    {
        using var sim = new SimWorld(definitions: Definitions);
        var id = Spawned(sim, Pedestal, Arm);
        var items = Enumerable.Range(0, 20).Select(_ => Rounds()).ToArray();
        Put(sim, id, items);
        var inside = items.Where(i => i.X < 4 && i.Y < 4).Select(i => (i, i.X, i.Y)).ToList();

        sim.Fit(id, SlotB, null);

        var store = sim.Get(id).AmmoStore!;
        Assert.Equal(16, store.Items.Count);
        Assert.Equal(4, Lying(sim, TestVehicles.Ammo.Id));
        // What lay inside the smaller grid lies where it lay.
        Assert.All(inside, x => Assert.True(store.Items.Contains(x.i) && x.i.X == x.X && x.i.Y == x.Y));

        sim.Fit(id, SlotA, null);

        Assert.Null(sim.Get(id).AmmoStore);
        Assert.Equal(20, Lying(sim, TestVehicles.Ammo.Id));
    }

    /// <summary>
    /// The fill for a bar: the share of the store's cells taken, each item by what is left in it; none where no weapon fitted needs any.
    /// </summary>
    [Fact]
    public void TheFillIsTheShareOfTheStoresCellsTakenAStartedItemCountingByWhatIsLeftInIt()
    {
        using var sim = new SimWorld(definitions: Definitions);
        var id = Spawned(sim);
        float? Fill() => sim.Vehicles.View(sim.World, id)!.AmmoFill;
        Assert.Null(Fill());

        sim.Fit(id, SlotA, Pedestal);
        Assert.Equal(0f, Fill());

        void Filled(float cells, params ItemInstance[] items)
        {
            sim.InTick(_ => sim.Get(id).AmmoStore!.Items.Clear());
            Put(sim, id, items);
            Assert.Equal(cells / 16, Fill()!.Value, 4);
        }

        Filled(1.5f, Rounds(), Rounds(50));
        // A stack counts by its units, the one in use by what is left in it.
        Filled(3.5f / 4, Rounds(50, stack: 4));
        Filled(16, [.. Enumerable.Range(0, 16).Select(_ => Rounds())]);
    }

    [Fact]
    public void AWreckHasNoStoreAndOfWhatItHeldOnlySomeLightUnitsSurvive()
    {
        using var sim = new SimWorld(definitions: Definitions);
        var id = Spawned(sim, Pedestal);
        Put(sim, id, Rounds(), Rounds(weight: 200));

        sim.Hit(id, 1e6f);

        Assert.True(sim.Get(id).Destroyed);
        Assert.Null(sim.Get(id).AmmoStore);
        Assert.Equal(0f, sim.Vehicles.View(sim.World, id)!.AmmoFill);
        Assert.InRange(Lying(sim, TestVehicles.Ammo.Id), 0, 1);
        Assert.DoesNotContain(sim.World.GroundItems.All, i => i.Item.UnitWeight >= 200);
    }

    [Fact]
    public void WhatIsNoAmmunitionIsPutOutBesideTheVehicle()
    {
        using var sim = new SimWorld(definitions: Definitions);
        var id = Spawned(sim, Pedestal);
        var iron = new ItemInstance { Record = "test-iron", Name = "Iron", Type = FcsRecordType.Item, Width = 1, Height = 1 };
        Put(sim, id, Rounds(), iron);
        sim.Run(1);

        Assert.Equal([TestVehicles.Ammo.Id], sim.Get(id).AmmoStore!.Items.Select(i => i.Record));
        Assert.Equal(1, Lying(sim, "test-iron"));
        Assert.True(sim.Vehicles.IsAmmo(TestVehicles.Ammo.Id));
        Assert.False(sim.Vehicles.IsAmmo("test-iron"));
    }

    /// <summary>
    /// The player's <paramref name="who"/> with <paramref name="into"/> open, lifts <paramref name="item"/> out of its own inventory and puts it into the main grid:
    /// what the engine said to it.
    /// </summary>
    static IReadOnlyList<string> Dragged(SimWorld sim, CharacterId who, ItemInstance item, string into)
    {
        var own = sim.World.Characters.Cold(sim.World.Characters.TryResolveNext(who, out int slot) ? slot : -1)!.Inventory!;
        sim.InTick(_ => Assert.True(own.Add(item)));
        var token = new InventoryItemToken(own.All().ToList().IndexOf(item), item.Record, item.Section, item.X, item.Y, item.Quantity, item.Quality);
        sim.World.TakeMessages();
        sim.Send(tick => new LiftItem(who, ItemOwner.Of(who), token, 1) { Tick = tick });
        sim.Run(1);

        // The test world's characters keep no window open over a tick: the placement comes in the paused game.
        (sim.World.Player.OpenContainer, sim.World.Player.ContainerOpener) = (into, who);
        sim.World.Commands.Enqueue(new PlaceHeld(ItemOwner.AtSite(into), "main", 0, 0) { Tick = sim.Tick });
        sim.World.ApplyPausedInterfaceCommands();
        return sim.World.TakeMessages();
    }

    [Fact]
    public void WhatIsNoAmmunitionIsRefusedWhenDraggedIntoTheStoreAndAmmunitionGoesIn()
    {
        using var sim = new SimWorld(definitions: Definitions);
        var id = Spawned(sim, Pedestal);
        var who = sim.AddCharacter(-20, 0, player: true);
        sim.Run(1);
        var iron = new ItemInstance { Record = "test-iron", Name = "Iron", Type = FcsRecordType.Item, Width = 1, Height = 1 };

        Assert.NotEmpty(Dragged(sim, who, iron, VehicleAmmo.Key(id)));
        Assert.Empty(sim.Get(id).AmmoStore!.Items);
        Assert.Equal(0, Lying(sim, "test-iron"));

        // A click that moves it there is refused as well (it went back to its owner's inventory).
        var own = sim.World.Characters.Cold(sim.World.Characters.TryResolveNext(who, out int slot) ? slot : -1)!.Inventory!;
        var token = new InventoryItemToken(own.All().ToList().IndexOf(iron), iron.Record, iron.Section, iron.X, iron.Y, iron.Quantity, iron.Quality);
        sim.Send(tick => new Meitou.Simulation.Production.PutInMachine(who, token, VehicleAmmo.Key(id), -1, -1) { Tick = tick });
        sim.Run(1);
        Assert.Empty(sim.Get(id).AmmoStore!.Items);
        Assert.Equal(0, Lying(sim, "test-iron"));
        Assert.True(own.Remove(iron));

        // Iron goes into the plain storage, and rounds into the store.
        Assert.Empty(Dragged(sim, who, iron, VehicleInventories.Key(id)));
        Assert.Equal(["test-iron"], sim.Get(id).Inventories[0].Items.Select(i => i.Record));
        Assert.Empty(Dragged(sim, who, Rounds(), VehicleAmmo.Key(id)));
        Assert.Equal([TestVehicles.Ammo.Id], sim.Get(id).AmmoStore!.Items.Select(i => i.Record));
    }

    [Fact]
    public void ItsItemsWeighInTheLoadAndTheHash()
    {
        using var sim = new SimWorld(definitions: Definitions);
        using var twin = new SimWorld(definitions: Definitions);
        var id = Spawned(sim, Pedestal);
        Spawned(twin, Pedestal);
        Put(sim, id, Rounds(weight: 15), Rounds(weight: 15));
        twin.Run(1);
        sim.RunSeconds(2);
        twin.RunSeconds(2);

        Assert.Equal(30, sim.Get(id).Load, 0.5f);
        Assert.NotEqual(sim.Hash(), twin.Hash());
    }

    [Fact]
    public void ASaveKeepsTheStoreAndItsRoundsAndTheLoadedWorldStaysInStep()
    {
        using var before = new SimWorld(definitions: Definitions);
        var id = Spawned(before, Pedestal, Arm);
        var started = Rounds(charges: 37);
        Put(before, id, Rounds(), started);
        before.RunSeconds(3);

        using var after = new SimWorld(definitions: Definitions, save: before.Save());

        var store = Assert.Single(after.Vehicles.All).AmmoStore!;
        Assert.Equal((8, 12), (store.Width, store.Height));
        Assert.Equal(137, VehicleAmmo.Count(store, [TestVehicles.Ammo.Id]));
        Assert.Contains(store.Items, i => i.Charges == 37 && i.X == started.X && i.Y == started.Y);
        for (int tick = 0; tick < 60; tick++)
        {
            before.Run(1);
            after.Run(1);
            Assert.True(before.Hash() == after.Hash(), $"the loaded world parted at tick {tick}");
        }
    }

    [Fact]
    public void ASaveWithoutAStoreLoadsWithAnEmptyOne()
    {
        using var before = new SimWorld(definitions: Definitions);
        var id = Spawned(before, Pedestal);
        Put(before, id, Rounds());
        before.RunSeconds(1);
        var file = JsonNode.Parse(before.Save())!;
        var entry = file["Vehicles"]![0]!.AsObject();
        Assert.True(entry.Remove("Ammo"));

        using var after = new SimWorld(definitions: Definitions, save: System.Text.Encoding.UTF8.GetBytes(file.ToJsonString()));
        after.RunSeconds(1);

        Assert.Empty(Assert.Single(after.Vehicles.All).AmmoStore!.Items);
    }

    [Fact]
    public void ASavedStoreWhoseAttachmentsAreGoneSpillsBesideTheVehicle()
    {
        using var before = new SimWorld(definitions: Definitions);
        var id = Spawned(before, Pedestal);
        Put(before, id, Rounds(), Rounds());
        before.RunSeconds(1);
        var file = JsonNode.Parse(before.Save())!;
        file["Vehicles"]![0]!["Components"]!.AsObject().Remove(SlotA);

        using var after = new SimWorld(definitions: Definitions, save: System.Text.Encoding.UTF8.GetBytes(file.ToJsonString()));
        after.RunSeconds(1);

        Assert.Null(Assert.Single(after.Vehicles.All).AmmoStore);
        Assert.Equal(2, Lying(after, TestVehicles.Ammo.Id));
    }

    [Fact]
    public void ATemplatesCargoAndTheStowToolPutAmmunitionInTheStoreWhereThereIsOneAndTheRestInTheStorage()
    {
        using var sim = new SimWorld(definitions: Definitions);
        sim.Send(tick => new SpawnVehicle(Armed, new Vector3(0, SimWorld.Ground, 0), 0)
        {
            Tick = tick,
            Components = new Dictionary<string, string> { [SlotA] = Pedestal.Id },
            Cargo = new Dictionary<string, int> { [TestVehicles.Ammo.Id] = 3, [TestVehicles.Rifle.Id] = 1 },
        });
        sim.Run(1);
        var v = Assert.Single(sim.Vehicles.All);

        Assert.Equal(3, v.AmmoStore!.Items.Count(i => i.Record == TestVehicles.Ammo.Id));
        Assert.Equal([TestVehicles.Rifle.Id], v.Inventories[0].Items.Select(i => i.Record));

        sim.Send(tick => new StowVehicleItems(v.Id, TestVehicles.Ammo.Id, 2) { Tick = tick });
        sim.Run(1);

        Assert.Equal(5, v.AmmoStore.Items.Count);
        Assert.Single(v.Inventories[0].Items);

        sim.Fit(v.Id, SlotA, null);
        sim.Send(tick => new StowVehicleItems(v.Id, TestVehicles.Ammo.Id, 2) { Tick = tick });
        sim.Run(1);
        Assert.Equal(3, v.Inventories[0].Items.Count);
    }
}
