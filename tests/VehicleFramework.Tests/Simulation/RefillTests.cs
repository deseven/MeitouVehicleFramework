using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Water and carbon carried to a vehicle's stores (<see cref="Refill.Boilers"/>) by what moves fuel (<see cref="VehicleRefuels"/>, its rules in
/// <see cref="RefuelTests"/> and <see cref="TransportTankTests"/>). Here is what is their own: each by its own items in their time, from every
/// source, none made or lost; what lacks the larger share first; a worker a store, more at a shared one; the switches; fuel's workers never at
/// water or carbon and these never at fuel, a pair of hands doing one thing; a job beside fuel's; what the player is told.
/// </summary>
public class RefillTests
{
    /// <summary>
    /// The steam car with a storage; with stores shared by workers; with a fuel tanker's body; and with a second store of each kind that only gives.
    /// And a car without steam that carries both for others.
    /// </summary>
    const string Hauler = "test-steam-hauler", Common = "test-steam-common", Tanker = "test-steam-tanker", Twin = "test-steam-twin", Tender = "test-tender";
    const float FuelCargo = 50, Given = 100;

    static readonly ComponentDefinition GivingTank = WaterTank with { Id = "test-giving-tank", Water = Given, FuelGives = true, FuelTakes = false };
    static readonly ComponentDefinition GivingBunker = Bunker with { Id = "test-giving-bunker", Carbon = Given, FuelGives = true, FuelTakes = false };
    static readonly ComponentDefinition FuelRack = TestVehicles.Rack with { Id = "test-steam-fuel-rack", FuelCargo = FuelCargo, FuelGives = true };

    static readonly VehicleDefinition HaulerDefinition = SteamCar with { Id = Hauler, Name = Hauler, Inventory = new InventoryDefinition(30, 30) };

    static SlotDefinition Holding(string id, ComponentDefinition stock) => new(id) { Name = id, Kind = stock.Kind, Width = 2, Height = 2, Stock = stock };

    static VehicleDefinition Stocked(string id, Func<SlotDefinition, ComponentDefinition?> stock) =>
        HaulerDefinition with { Id = id, Name = id, Slots = [.. HaulerDefinition.Slots.Select(s => s with { Stock = stock(s) ?? s.Stock })] };

    static readonly VehicleDefinition[] Definitions =
    [
        HaulerDefinition,
        Stocked(Common, s => s.Id switch
        {
            WaterSlot => WaterTank with { Id = "test-shared-tank", FuelShared = true },
            CarbonSlot => Bunker with { Id = "test-shared-bunker", FuelShared = true },
            _ => null,
        }),
        Stocked(Tanker, s => s.Id == TestVehicles.RackSlot ? FuelRack : null),
        HaulerDefinition with { Id = Twin, Name = Twin, Slots = [.. HaulerDefinition.Slots, Holding("water-2", GivingTank), Holding("carbon-2", GivingBunker)] },
        TestVehicles.CarDefinition with
        {
            Id = Tender, Name = Tender, Slots = [.. TestVehicles.CarDefinition.Slots, Holding(WaterSlot, GivingTank), Holding(CarbonSlot, GivingBunker)],
        },
    ];

    static SimWorld World() => TestDrives.World(more: Definitions);

    /// <summary>
    /// What an item of <paramref name="pool"/>'s holds and the seconds it takes.
    /// </summary>
    static (float Unit, float Seconds) Of(FuelPool pool) => pool == FuelPool.Water ? (10, 3) : (2, 1);

    static FuelPool Other(FuelPool pool) => pool == FuelPool.Water ? FuelPool.Carbon : FuelPool.Water;

    static string SlotOf(FuelPool pool) => pool == FuelPool.Water ? WaterSlot : CarbonSlot;

    static Supply SupplyOf(FuelPool pool) => pool switch { FuelPool.Water => Supply.Water, FuelPool.Carbon => Supply.Carbon, _ => Supply.Fuel };

    /// <summary>
    /// A vehicle whose stores hold these shares of what they can.
    /// </summary>
    static Vehicle Put(SimWorld sim, string definition, float water, float carbon, float x = 0, float z = 0)
    {
        var v = sim.Get(sim.Spawn(definition, x, z));
        Fill(sim, v, FuelPool.Water, water * v.Definition.WaterCapacity);
        Fill(sim, v, FuelPool.Carbon, carbon * v.Definition.CarbonCapacity);
        return v;
    }

    static void Give(SimWorld sim, Inventory into, FuelPool pool, int items) => sim.InTick(_ =>
    {
        for (int i = 0; i < items; i++) Assert.True(into.Add(FuelItems.Make(null, SupplyOf(pool))));
    });

    static void Tap(SimWorld sim, Vehicle v, FuelPool pool, FuelSwitch which, bool on)
    {
        sim.Send(tick => new SetFuelTap(v.Id, SlotOf(pool), which, on) { Tick = tick });
        sim.Run(1);
    }

    static CharacterId Worker(SimWorld sim, Vehicle v, float along = 0) =>
        sim.AddCharacter(v.Position.X - v.Definition.Size.X, v.Position.Z + along, player: true);

    static Inventory Own(SimWorld sim, CharacterId id) => RefuelTests.Carried(sim, id);

    /// <summary>
    /// What the game's own items for <paramref name="pool"/> in <paramref name="inventory"/> hold.
    /// </summary>
    static float Held(Inventory inventory, FuelPool pool)
    {
        string record = FuelItems.Make(null, SupplyOf(pool)).Record;
        return inventory.Items.Where(i => i.Record == record).Sum(i => i.Quantity) * Of(pool).Unit;
    }

    /// <summary>
    /// All of <paramref name="pool"/>'s there is: in stores, storages and hands.
    /// </summary>
    static float Everything(SimWorld sim, FuelPool pool, params CharacterId[] workers) =>
        sim.Vehicles.All.Sum(v => FuelTanks.Total(v, pool) + v.Inventories.Sum(i => Held(i, pool))) + workers.Sum(w => Held(Own(sim, w), pool));

    static void Ask(SimWorld sim, Vehicle v, params CharacterId[] workers)
    {
        sim.Send(tick => new RefillVehicleOrder(workers, v.Id) { Tick = tick });
        sim.Run(1);
    }

    static List<string> Answer(SimWorld sim, Vehicle v, params CharacterId[] workers)
    {
        sim.World.TakeMessages();
        Ask(sim, v, workers);
        return [.. sim.World.TakeMessages()];
    }

    static void Work(SimWorld sim, Action? check = null)
    {
        for (float seconds = 0; seconds < 600 && sim.Vehicles.Refills.Count > 0; seconds += 0.25f)
        {
            sim.RunSeconds(0.25f);
            check?.Invoke();
        }

        Assert.Equal(0, sim.Vehicles.Refills.Count);
    }

    static int Slot(SimWorld sim, CharacterId id) => sim.World.Characters.TryResolveNext(id, out int slot) ? slot : throw new InvalidOperationException();

    static VehicleRefuels.Work? Pick(SimWorld sim, CharacterId worker, VehicleRefuels? of = null) =>
        (of ?? sim.Vehicles.Refills).Pick(sim.World, Slot(sim, worker), sim.World.Characters.Cold(Slot(sim, worker))!);

    static bool Refillable(SimWorld sim, Vehicle v) => sim.Vehicles.View(sim.World, v.Id)!.Refillable;

    [Theory]
    [InlineData(FuelPool.Water, false)]
    [InlineData(FuelPool.Water, true)]
    [InlineData(FuelPool.Carbon, false)]
    [InlineData(FuelPool.Carbon, true)]
    public void AStoreTakesWholeItemsEachInItsTimeAndASharedOneInHalfOfIt(FuelPool pool, bool shared)
    {
        using var sim = World();
        var v = Put(sim, shared ? Common : Hauler, 0, 0);
        var (unit, seconds) = Of(pool);
        int each = (int)MathF.Round(seconds / sim.World.TickSeconds / (shared ? 2 : 1));
        Give(sim, v.Inventory!, pool, 3);
        var worker = Worker(sim, v);
        var cold = sim.World.Characters.Cold(Slot(sim, worker))!;

        Ask(sim, v, worker);
        for (int item = 1; item <= 3; item++)
        {
            sim.Run(each - 3);
            Assert.Equal((item - 1) * unit, FuelTanks.Total(v, pool), 0.01f);
            Assert.NotNull(cold.ModTaskBar);
            sim.Run(3);
            Assert.Equal(item * unit, FuelTanks.Total(v, pool), 0.01f);
        }

        sim.Run(1);
        Assert.Equal(0, sim.Vehicles.Refills.Count);
        Assert.Null(cold.ModTaskBar);
        Assert.Equal(0, FuelTanks.Total(v, Other(pool)));
    }

    public enum From
    {
        Carried, Stored, AnothersStorage, AnothersStore, ItsOwnStore,
    }

    public static TheoryData<FuelPool, From> Sources()
    {
        var data = new TheoryData<FuelPool, From>();
        foreach (var pool in (FuelPool[])[FuelPool.Water, FuelPool.Carbon])
            foreach (var from in Enum.GetValues<From>()) data.Add(pool, from);
        return data;
    }

    /// <summary>
    /// From each source trip after trip until it is full or there is no more, and no more than it lacks.
    /// </summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public void FromEverySourceItIsFilledAndNothingIsMadeOrLost(FuelPool pool, From from)
    {
        using var sim = World();
        var v = Put(sim, from == From.ItsOwnStore ? Twin : Hauler, 0, 0);
        var worker = Worker(sim, v);
        var (unit, _) = Of(pool);
        float room = FuelTanks.Room(v, pool, spare: false), had = room + 1.5f * unit;
        switch (from)
        {
            case From.Carried:
                Give(sim, Own(sim, worker), pool, 2);
                had = 2 * unit;
                break;
            case From.Stored:
                Give(sim, v.Inventory!, pool, (int)(had / unit));
                break;
            case From.AnothersStorage:
                // It lacks none itself.
                Give(sim, Put(sim, Hauler, 1, 1, x: 300).Inventory!, pool, (int)(had / unit));
                break;
            case From.AnothersStore:
                Fill(sim, Put(sim, Tender, 0, 0, x: 300), pool, had);
                break;
            case From.ItsOwnStore:
                sim.Send(tick => new SetVehicleFuel(v.Id, had) { Slot = SlotOf(pool) + "-2", Pool = pool, Tick = tick });
                sim.Run(1);
                break;
        }
        float all = Everything(sim, pool, worker), filled = MathF.Min(room, had);

        Ask(sim, v, worker);
        Work(sim, () => Assert.Equal(all, Everything(sim, pool, worker), 0.01f));

        Assert.Equal(room - filled, FuelTanks.Room(v, pool, spare: false), 0.01f);
        Assert.Equal(0, Held(Own(sim, worker), pool));
        Assert.Equal(0, FuelTanks.Total(v, Other(pool)));
    }

    /// <summary>
    /// It goes by the share, not by litres and kilograms (the first lacks more water than carbon by those).
    /// </summary>
    [Theory]
    [InlineData(0.5f, 0.4f, FuelPool.Carbon)]
    [InlineData(0.2f, 0.5f, FuelPool.Water)]
    [InlineData(0.5f, 0.5f, FuelPool.Water)]
    public void WhatLacksTheLargerShareIsFilledFirstAndThenTheOther(float water, float carbon, FuelPool first)
    {
        using var sim = World();
        var v = Put(sim, Hauler, water, carbon);
        var worker = Worker(sim, v);
        Give(sim, v.Inventory!, FuelPool.Water, 5);
        Give(sim, v.Inventory!, FuelPool.Carbon, 15);
        float second = FuelTanks.Total(v, Other(first));
        Assert.Equal(first, Pick(sim, worker)?.Pool);

        Ask(sim, v, worker);
        while (FuelTanks.Room(v, first, spare: false) >= Of(first).Unit)
        {
            sim.Run(1);
            Assert.Equal(second, FuelTanks.Total(v, Other(first)));
        }
        Work(sim);

        Assert.True(FuelTanks.Room(v, FuelPool.Water, false) < 10 && FuelTanks.Room(v, FuelPool.Carbon, false) < 2);
    }

    /// <summary>
    /// With none of what it lacks most about, the other is filled all the same.
    /// </summary>
    [Fact]
    public void WhatThereIsNoneOfDoesntHoldUpTheOther()
    {
        using var sim = World();
        var v = Put(sim, Hauler, 0, 0.5f);
        var worker = Worker(sim, v);
        Give(sim, v.Inventory!, FuelPool.Carbon, 15);

        Assert.Equal(FuelPool.Carbon, Pick(sim, worker)?.Pool);
        Assert.Empty(Answer(sim, v, worker));
        Work(sim);

        Assert.Equal(Carbon - 1, FuelTanks.Total(v, FuelPool.Carbon), 0.01f);
    }

    [Theory]
    [InlineData(FuelPool.Water)]
    [InlineData(FuelPool.Carbon)]
    public void AStoreShortOfLessThanAnItemIsFull(FuelPool pool)
    {
        using var sim = World();
        var v = Put(sim, Hauler, 1, 1);
        float unit = Of(pool).Unit, full = FuelTanks.Total(v, pool);
        var worker = Worker(sim, v);
        Give(sim, Own(sim, worker), pool, 1);

        Fill(sim, v, pool, full - 0.95f * unit);
        Assert.False(Refillable(sim, v));
        Assert.Null(Pick(sim, worker));
        Assert.Empty(Answer(sim, v, worker));
        Assert.Equal(0, sim.Vehicles.Refills.Count);

        Fill(sim, v, pool, full - unit);
        Assert.True(Refillable(sim, v));
        Ask(sim, v, worker);
        Work(sim);
        Assert.Equal(full, FuelTanks.Total(v, pool));
    }

    /// <summary>
    /// A steam vehicle with a fuel tanker's body, everything it lacks lying in its storage: fuel is the one work's, water and carbon the other's.
    /// </summary>
    [Fact]
    public void WhoRefuelsNeverTouchesWaterOrCarbonAndWhoRefillsNeverFuel()
    {
        using var sim = World();
        var v = Put(sim, Tanker, 0, 0);
        Fill(sim, v, FuelPool.Cargo, 0);
        var worker = Worker(sim, v);
        RefuelTests.Give(sim, v.Inventory!, 3);
        Give(sim, v.Inventory!, FuelPool.Water, 1);
        Give(sim, v.Inventory!, FuelPool.Carbon, 2);
        float Stored(FuelPool pool) => FuelTanks.Total(v, pool);
        Assert.True(Refillable(sim, v));
        Assert.True(VehicleRefuels.Refuelable(v));

        sim.Send(tick => new RefuelVehicleOrder([worker], v.Id) { Tick = tick });
        sim.Run(1);
        Assert.Equal((1, 0), (sim.Vehicles.Refuels.Count, sim.Vehicles.Refills.Count));
        RefuelTests.Work(sim);
        Assert.Equal((3f, 0f, 0f), (Stored(FuelPool.Cargo), Stored(FuelPool.Water), Stored(FuelPool.Carbon)));
        Assert.Null(Pick(sim, worker, sim.Vehicles.Refuels));

        RefuelTests.Give(sim, v.Inventory!, 1);
        Ask(sim, v, worker);
        Assert.Equal((0, 1), (sim.Vehicles.Refuels.Count, sim.Vehicles.Refills.Count));
        Work(sim);
        Assert.Equal((3f, 10f, 4f), (Stored(FuelPool.Cargo), Stored(FuelPool.Water), Stored(FuelPool.Carbon)));
        Assert.Null(Pick(sim, worker));
        Assert.Equal(FuelPool.Cargo, Pick(sim, worker, sim.Vehicles.Refuels)?.Pool);
    }

    [Fact]
    public void AStoreTakesOneWorkerAndAThirdIsToldSo()
    {
        using var sim = World();
        var v = Put(sim, Hauler, 0, 0);
        Give(sim, v.Inventory!, FuelPool.Water, 4);
        Give(sim, v.Inventory!, FuelPool.Carbon, 15);
        CharacterId[] who = [Worker(sim, v), Worker(sim, v, 20), Worker(sim, v, -20)];

        Ask(sim, v, who);
        Assert.Equal(2, sim.Vehicles.Refills.Count);
        sim.RunSeconds(4);
        Assert.Equal((10f, 8f), (FuelTanks.Total(v, FuelPool.Water), FuelTanks.Total(v, FuelPool.Carbon)));
        Assert.Equal([Text("Somebody is refilling {1} already.", v)], Answer(sim, v, who[2]));

        // One called away, its store is the third's.
        Order(sim, v.Position + new System.Numerics.Vector3(-300, 0, 0), who[0]);
        sim.Run(1);
        Assert.Equal(1, sim.Vehicles.Refills.Count);
        Assert.Empty(Answer(sim, v, who[2]));
        Assert.Equal(2, sim.Vehicles.Refills.Count);
        Work(sim);
        Assert.Equal((Water, Carbon), (FuelTanks.Total(v, FuelPool.Water), FuelTanks.Total(v, FuelPool.Carbon)));
    }

    [Theory]
    [InlineData(FuelPool.Water)]
    [InlineData(FuelPool.Carbon)]
    public void ASharedStoreTakesAllWhoComeAndNeverMoreThanItHolds(FuelPool pool)
    {
        using var sim = World();
        var v = Put(sim, Common, 1, 1);
        var (unit, _) = Of(pool);
        float full = FuelTanks.Total(v, pool);
        Fill(sim, v, pool, full - 3.5f * unit);
        CharacterId[] who = [Worker(sim, v), Worker(sim, v, 20), Worker(sim, v, -20)];
        foreach (var id in who) Give(sim, Own(sim, id), pool, 2);
        float all = Everything(sim, pool, who);

        Ask(sim, v, who);
        Assert.Equal(3, sim.Vehicles.Refills.Count);
        Work(sim, () =>
        {
            Assert.True(FuelTanks.Total(v, pool) <= full);
            Assert.Equal(all, Everything(sim, pool, who), 0.01f);
        });

        Assert.Equal(full - 0.5f * unit, FuelTanks.Total(v, pool), 0.01f);
    }

    /// <summary>
    /// A giving store too has one worker at a time, whichever vehicle they draw for; its water and its carbon are two stores.
    /// </summary>
    [Fact]
    public void AGivingStoreIsDrawnFromByOneAtATime()
    {
        using var sim = World();
        var tender = Put(sim, Tender, 1, 1, x: 300);
        Vehicle[] dry = [Put(sim, Hauler, 0, 0), Put(sim, Hauler, 0, 0, z: 300), Put(sim, Hauler, 0, 0, z: -300)];
        CharacterId[] who = [.. dry.Select(v => Worker(sim, v))];

        for (int i = 0; i < 3; i++) Ask(sim, dry[i], who[i]);

        Assert.Equal(2, sim.Vehicles.Refills.Count);
        sim.RunSeconds(30);
        Assert.True(FuelTanks.Total(tender, FuelPool.Water) < Given && FuelTanks.Total(tender, FuelPool.Carbon) < Given);
        Assert.Equal((0f, 0f), (FuelTanks.Total(dry[2], FuelPool.Water), FuelTanks.Total(dry[2], FuelPool.Carbon)));
    }

    [Theory]
    [InlineData(FuelPool.Water)]
    [InlineData(FuelPool.Carbon)]
    public void TheSwitchesHoldAsThoseOfATankDo(FuelPool pool)
    {
        using var sim = World();
        float Share(FuelPool of) => of == pool ? 0 : 1;
        var v = Put(sim, Hauler, Share(FuelPool.Water), Share(FuelPool.Carbon));
        var worker = Worker(sim, v);
        float unit = Of(pool).Unit;
        Give(sim, v.Inventory!, pool, 1);

        // Takes none: nothing is brought.
        Tap(sim, v, pool, FuelSwitch.Takes, false);
        Assert.False(Refillable(sim, v));
        Assert.Equal([Text("{1}'s stores that lack water or carbon do not take any.", v)], Answer(sim, v, worker));
        Assert.Null(Pick(sim, worker));

        // Takes and gives: only what is spare, so not while another lacks it.
        Tap(sim, v, pool, FuelSwitch.Takes, true);
        Tap(sim, v, pool, FuelSwitch.Gives, true);
        var other = Put(sim, Hauler, Share(FuelPool.Water), Share(FuelPool.Carbon), x: 300);
        Assert.Equal([Text("{1}'s stores that lack water or carbon take only what is spare, and other vehicles still need it.", v)], Answer(sim, v, worker));
        Assert.Equal((other, false), (Pick(sim, worker)?.Target, Pick(sim, worker)?.Spare));
        Fill(sim, other, pool, 1000);
        Ask(sim, v, worker);
        Work(sim);
        Assert.Equal(unit, FuelTanks.Total(v, pool), 0.01f);

        // Never out of another that takes as well, and out of one that only gives.
        Tap(sim, other, pool, FuelSwitch.Gives, true);
        Assert.Single(Answer(sim, v, worker));
        Tap(sim, other, pool, FuelSwitch.Takes, false);
        Assert.Empty(Answer(sim, v, worker));
        Work(sim);
        Assert.True(FuelTanks.Room(v, pool, spare: true) < unit);
    }

    [Fact]
    public void AStoreThatOnlyTakesComesBeforeOneThatGivesTooHoweverMuchThatLacks()
    {
        using var sim = World();
        var v = Put(sim, Hauler, 0, 0.9f);
        Tap(sim, v, FuelPool.Water, FuelSwitch.Gives, true);
        var worker = Worker(sim, v);
        Give(sim, v.Inventory!, FuelPool.Water, 4);
        Give(sim, v.Inventory!, FuelPool.Carbon, 1);

        Ask(sim, v, worker);
        sim.RunSeconds(1.5f);
        Assert.Equal((0f, 29f), (FuelTanks.Total(v, FuelPool.Water), FuelTanks.Total(v, FuelPool.Carbon)));
        Work(sim);
        Assert.Equal(Water, FuelTanks.Total(v, FuelPool.Water));
    }

    /// <summary>
    /// One pair of hands: an order, a repair, refuelling and refilling each take the place of what the worker did.
    /// </summary>
    [Fact]
    public void AWorkerDoesOneThingAtATime()
    {
        using var sim = World();
        var v = Put(sim, Tanker, 0, 0);
        Fill(sim, v, FuelPool.Cargo, 0);
        sim.Hit(v.Id, v.Definition.Health / 2);
        var worker = Worker(sim, v);
        RefuelTests.Give(sim, v.Inventory!, 9);
        Give(sim, v.Inventory!, FuelPool.Water, 4);
        (int Refills, int Refuels, int Repairs) Does(Func<long, SimCommand> order)
        {
            sim.Send(order);
            sim.Run(5);
            return (sim.Vehicles.Refills.Count, sim.Vehicles.Refuels.Count, sim.Vehicles.Repairs.Count);
        }
        SimCommand Refill(long tick) => new RefillVehicleOrder([worker], v.Id) { Tick = tick };

        Assert.Equal((1, 0, 0), Does(Refill));
        Assert.Equal((0, 0, 1), Does(tick => new RepairVehicleOrder([worker], v.Id) { Tick = tick }));
        Assert.Equal((1, 0, 0), Does(Refill));
        Assert.Equal((0, 1, 0), Does(tick => new RefuelVehicleOrder([worker], v.Id) { Tick = tick }));
        Assert.Equal((1, 0, 0), Does(Refill));
        Assert.Equal((0, 0, 0), Does(tick => new MoveOrder([worker], v.Position + new System.Numerics.Vector3(-300, 0, 0)) { Tick = tick }));
    }

    /// <summary>
    /// The game's job chooser isn't in these worlds: here it is asked and started as the chooser does, every tick.
    /// </summary>
    [Fact]
    public void ItsJobIsOneOfItsOwnAndFillsByItselfForAsLongAsSomethingLacks()
    {
        using var sim = World();
        var v = Put(sim, Tanker, 0.5f, 0.8f);
        Fill(sim, v, FuelPool.Cargo, 0);
        RefuelTests.Give(sim, v.Inventory!, 3);
        Give(sim, v.Inventory!, FuelPool.Water, 3);
        Give(sim, v.Inventory!, FuelPool.Carbon, 4);
        var worker = sim.AddCharacter(v.Position.X - 200, v.Position.Z, player: true);
        int slot = Slot(sim, worker);
        var cold = sim.World.Characters.Cold(slot)!;
        for (int given = 0; given < 2; given++)
        {
            sim.Send(tick => new RefillJobOrder([worker]) { Tick = tick });
            sim.Run(1);
        }
        Assert.Equal((7304, "Refilling boilers"), ((int)Assert.Single(cold.Jobs).Type, Refill.Boilers.Name));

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
        Assert.Equal((10f, 2f), (Held(v.Inventory!, FuelPool.Water), Held(v.Inventory!, FuelPool.Carbon)));
    }

    [Theory]
    [InlineData(0, 1, "No water for {1}: none carried, in its storage or in a vehicle standing near.")]
    [InlineData(1, 0, "No carbon for {1}: none carried, in its storage or in a vehicle standing near.")]
    [InlineData(0, 0, "No water or carbon for {1}: none carried, in its storage or in a vehicle standing near.")]
    public void WithNoneToBeHadThePlayerIsToldOfWhat(float water, float carbon, string told)
    {
        using var sim = World();
        var v = Put(sim, Hauler, water, carbon);
        var worker = Worker(sim, v);

        Assert.Equal([Text(told, v)], Answer(sim, v, worker));
        Assert.Equal(0, sim.Vehicles.Refills.Count);
    }

    [Fact]
    public void AWorkerWithNoRoomToCarryItIsNotSentForAnyAndThePlayerIsToldOfWhat()
    {
        using var sim = World();
        var v = Put(sim, Hauler, 0, 1);
        Put(sim, Tender, 1, 1, x: 300);
        var worker = Worker(sim, v);
        Assert.NotNull(Pick(sim, worker));
        sim.InTick(_ => Assert.True(Own(sim, worker).Add(new ItemInstance { Record = "test-crate", Name = "Crate", Type = FcsRecordType.Item, Width = 8, Height = 8 })));

        Assert.Null(Pick(sim, worker));
        Assert.StartsWith("No room to carry Water", Assert.Single(Answer(sim, v, worker)));
    }

    /// <summary>
    /// Two worlds in step: the one somebody refills in hashes differently while they do, and as before once they stop with nothing moved.
    /// </summary>
    [Fact]
    public void ItIsInTheStateHashOnlyWhileSomebodyWorks()
    {
        using SimWorld sim = World(), same = World();
        foreach (var world in (SimWorld[])[sim, same]) Give(world, Put(world, Hauler, 0, 0).Inventory!, FuelPool.Water, 1);
        var v = sim.Vehicles.All.Single();
        var (worker, idle) = (Worker(sim, v), Worker(same, same.Vehicles.All.Single()));
        Ask(sim, v, worker);
        Ask(same, v, []);
        Assert.NotEqual(same.Hash(), sim.Hash());

        foreach (var (world, who) in ((SimWorld, CharacterId)[])[(sim, worker), (same, idle)])
        {
            Order(world, v.Position + new System.Numerics.Vector3(-300, 0, 0), who);
            world.Run(1);
        }
        Assert.Equal(0, sim.Vehicles.Refills.Count);
        Assert.Equal(same.Hash(), sim.Hash());
    }
}
