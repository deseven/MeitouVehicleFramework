using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Vehicles whose stores of fuel, water and carbon workers fill and draw from (<see cref="VehicleRefuels"/>), and the workers.
/// </summary>
static class Carrying
{
    /// <summary>
    /// A steam car with a storage (<see cref="Hauler"/>); with stores shared by workers; with a fuel tanker's body; with a second store of each kind that
    /// only gives; and a car without steam that carries both for others. On fuel: a car whose rack carries it as cargo, a tanker whose shared cargo is
    /// taken from and filled up with what is spare, and one that is only taken from.
    /// </summary>
    public const string Hauler = "test-steam-hauler", Common = "test-steam-common", SteamTanker = "test-steam-tanker", Twin = "test-steam-twin", Tender = "test-tender",
        Lorry = "test-cargo-lorry", Tanker = "test-tanker", Bowser = "test-bowser";
    public const float Cargo = 800, Given = 100;

    /// <summary>
    /// Fuel items of a mod's: twenty litres in one, and a small part of a litre, many to a cell.
    /// </summary>
    public const string Drum = "test-drum", Drop = "test-drop";
    public const float DrumLitres = 20, DropLitres = 0.02f;
    static readonly Dictionary<string, float> s_fuels = new()
    {
        [VehicleFrameworkMod.GameFuel] = VehicleFrameworkMod.GameFuelLitres, [Drum] = DrumLitres, [Drop] = DropLitres,
    };

    static readonly ComponentDefinition CargoRack = TestVehicles.Rack with { Id = "test-cargo-rack", FuelCargo = Cargo };
    public static readonly ComponentDefinition GivingTank = WaterTank with { Id = "test-giving-tank", Water = Given, FuelGives = true, FuelTakes = false },
        GivingBunker = Bunker with { Id = "test-giving-bunker", Carbon = Given, FuelGives = true, FuelTakes = false };

    public static SlotDefinition Holding(string id, ComponentDefinition stock) => new(id) { Name = id, Kind = stock.Kind, Width = 2, Height = 2, Stock = stock };

    static VehicleDefinition Stocked(VehicleDefinition of, string id, Func<SlotDefinition, ComponentDefinition?> stock) =>
        of with { Id = id, Name = id, Slots = [.. of.Slots.Select(s => s with { Stock = stock(s) ?? s.Stock })] };

    static VehicleDefinition Racked(string id, ComponentDefinition rack) => Stocked(FuelTests.FuelCarDefinition, id, s => s.Id == TestVehicles.RackSlot ? rack : null);

    static readonly VehicleDefinition HaulerDefinition = SteamCar with { Id = Hauler, Name = Hauler, Inventory = new InventoryDefinition(30, 30) };

    static readonly VehicleDefinition[] s_definitions =
    [
        HaulerDefinition,
        Stocked(HaulerDefinition, Common, s => s.Id switch
        {
            WaterSlot => WaterTank with { Id = "test-shared-tank", FuelShared = true },
            CarbonSlot => Bunker with { Id = "test-shared-bunker", FuelShared = true },
            _ => null,
        }),
        Stocked(HaulerDefinition, SteamTanker, s => s.Id == TestVehicles.RackSlot ? CargoRack with { Id = "test-steam-fuel-rack", FuelCargo = 50 } : null),
        HaulerDefinition with { Id = Twin, Name = Twin, Slots = [.. HaulerDefinition.Slots, Holding("water-2", GivingTank), Holding("carbon-2", GivingBunker)] },
        TestVehicles.CarDefinition with
        {
            Id = Tender, Name = Tender, Slots = [.. TestVehicles.CarDefinition.Slots, Holding(WaterSlot, GivingTank), Holding(CarbonSlot, GivingBunker)],
        },
        Racked(Lorry, CargoRack),
        Racked(Tanker, CargoRack with { Id = "test-tanker-rack", FuelGives = true, FuelShared = true }),
        Racked(Bowser, CargoRack with { Id = "test-bowser-rack", FuelGives = true, FuelTakes = false }),
    ];

    public static SimWorld Depot(float tick = 1f / 30, byte[]? save = null, params VehicleDefinition[] more) =>
        new(definitions: TestVehicles.All.Values.Concat([FuelTests.FuelCarDefinition, .. s_definitions, .. more]).ToDictionary(d => d.Id), fuels: s_fuels, tick: tick, save: save);

    static Supply SupplyOf(FuelPool pool) => pool switch { FuelPool.Water => Supply.Water, FuelPool.Carbon => Supply.Carbon, _ => Supply.Fuel };

    /// <summary>
    /// What one of the game's items for <paramref name="pool"/> holds, and the seconds it takes at a store that isn't shared.
    /// </summary>
    public static (float Unit, float Seconds) Of(FuelPool pool) => pool switch { FuelPool.Water => (10, 3), FuelPool.Carbon => (2, 1), _ => (1, 1) };

    public static VehicleRefuels Works(SimWorld sim, FuelPool pool) => pool is FuelPool.Water or FuelPool.Carbon ? sim.Vehicles.Refills : sim.Vehicles.Refuels;

    /// <summary>
    /// A vehicle of <paramref name="definition"/> with <paramref name="lacking"/> missing in its full stores of <paramref name="pool"/>.
    /// </summary>
    public static Vehicle Short(SimWorld sim, string definition, FuelPool pool, float lacking, float x = 0, float z = 0)
    {
        var v = sim.Get(sim.Spawn(definition, x, z));
        foreach (var of in (FuelPool[])[FuelPool.Cargo, FuelPool.Water, FuelPool.Carbon]) Fill(sim, v, of, FuelTanks.Capacity(v.Definition, of));
        Fill(sim, v, pool, FuelTanks.Capacity(v.Definition, pool) - lacking);
        return v;
    }

    /// <summary>
    /// A character of the player's beside <paramref name="v"/>, <paramref name="along"/> its side.
    /// </summary>
    public static CharacterId Worker(SimWorld sim, Vehicle v, float along = 0) =>
        sim.AddCharacter(v.Position.X - v.Definition.Size.X, v.Position.Z + along, player: true);

    public static int Slot(SimWorld sim, CharacterId id) => sim.World.Characters.TryResolveNext(id, out int slot) ? slot : throw new InvalidOperationException();

    public static Inventory Own(SimWorld sim, CharacterId id) => sim.World.Characters.Cold(Slot(sim, id))!.Inventory!;

    /// <summary>
    /// Puts <paramref name="items"/> of the game's items for <paramref name="pool"/> (or of <paramref name="record"/>) into <paramref name="into"/>.
    /// </summary>
    public static void Give(SimWorld sim, Inventory into, FuelPool pool, int items, string? record = null) => sim.InTick(_ =>
    {
        for (int i = 0; i < items; i++) Assert.True(into.Add(Item(pool, record)));
    });

    static ItemInstance Item(FuelPool pool, string? record) => record switch
    {
        Drum => new ItemInstance { Record = Drum, Name = "Drum", Type = FcsRecordType.Item, Width = 4, Height = 6, StackLimit = 1, MaxCharges = 1 },
        Drop => new ItemInstance { Record = Drop, Name = "Drop", Type = FcsRecordType.Item, Width = 1, Height = 1, StackLimit = 1000, MaxCharges = 1 },
        _ => FuelItems.Make(null, SupplyOf(pool)),
    };

    /// <summary>
    /// What the items for <paramref name="pool"/> in <paramref name="inventory"/> hold.
    /// </summary>
    public static float Held(Inventory inventory, FuelPool pool)
    {
        if (SupplyOf(pool) == Supply.Fuel) return inventory.Items.Sum(i => i.Quantity * s_fuels.GetValueOrDefault(i.Record));

        string record = FuelItems.Make(null, SupplyOf(pool)).Record;
        return inventory.Items.Where(i => i.Record == record).Sum(i => i.Quantity) * Of(pool).Unit;
    }

    /// <summary>
    /// All there is of what <paramref name="pool"/> holds: in stores, storages and hands.
    /// </summary>
    public static float Everything(SimWorld sim, FuelPool pool, params CharacterId[] workers)
    {
        var pools = FuelTanks.Pools.Where(p => p != FuelPool.Battery && SupplyOf(p) == SupplyOf(pool)).ToList();
        return sim.Vehicles.All.Sum(v => pools.Sum(p => FuelTanks.Total(v, p)) + v.Inventories.Sum(i => Held(i, pool))) + workers.Sum(w => Held(Own(sim, w), pool));
    }

    /// <summary>
    /// The player orders <paramref name="workers"/> to fill <paramref name="v"/>'s stores of <paramref name="pool"/>'s work: what they are told.
    /// </summary>
    public static List<string> Ask(SimWorld sim, Vehicle v, FuelPool pool, params CharacterId[] workers)
    {
        sim.World.TakeMessages();
        sim.Send(tick => pool is FuelPool.Water or FuelPool.Carbon ? new RefillVehicleOrder(workers, v.Id) { Tick = tick } : new RefuelVehicleOrder(workers, v.Id) { Tick = tick });
        sim.Run(1);
        return [.. sim.World.TakeMessages()];
    }

    /// <summary>
    /// Runs until nobody works at that any more, <paramref name="check"/>ing four times a second.
    /// </summary>
    public static void Work(SimWorld sim, FuelPool pool, Action? check = null)
    {
        for (float seconds = 0; seconds < 600 && Works(sim, pool).Count > 0; seconds += 0.25f)
        {
            sim.RunSeconds(0.25f);
            check?.Invoke();
        }

        Assert.Equal(0, Works(sim, pool).Count);
    }

    /// <summary>
    /// What <paramref name="worker"/> would do under the job.
    /// </summary>
    public static VehicleRefuels.Work? Pick(SimWorld sim, CharacterId worker, FuelPool pool)
    {
        int slot = Slot(sim, worker);
        return Works(sim, pool).Pick(sim.World, slot, sim.World.Characters.Cold(slot)!);
    }

    public static void Tap(SimWorld sim, Vehicle v, string slot, FuelSwitch which, bool on)
    {
        sim.Send(tick => new SetFuelTap(v.Id, slot, which, on) { Tick = tick });
        sim.Run(1);
    }

    public static void FillUp(Inventory inventory) =>
        Assert.True(inventory.Add(new ItemInstance { Record = "test-crate", Name = "Crate", Type = FcsRecordType.Item, Width = 8, Height = 8 }));
}
