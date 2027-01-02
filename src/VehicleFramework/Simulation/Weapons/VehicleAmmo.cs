using Meitou.Simulation.Items;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's ammo store (<see cref="Vehicle.AmmoStore"/>, its size <see cref="VehicleDefinition.AmmoGrid"/>): one grid its weapons take their
/// ammunition from, after what an operator who loads by hand carries (<see cref="Use"/>). It holds ammunition only (<see cref="Kinds"/>): what
/// else gets in is put out beside the vehicle (<see cref="VehicleFitting.Sync"/>), as a storage's <see cref="InventoryDefinition.Only"/> is
/// kept. Opened as a container by its key (<see cref="Key"/>), as the storage's grids are; made again when the components change it, what no
/// longer fits dropped beside the vehicle.
/// </summary>
public static class VehicleAmmo
{
    /// <summary>
    /// The prefix of an ammo store's container key; no fixture id has it.
    /// </summary>
    const string Prefix = "vehicle-ammo:";
    /// <summary>
    /// The side of the grid a saved store is read into before its items are put back: room for any store a save holds.
    /// </summary>
    const int ReadSide = 64;
    /// <summary>
    /// The engine's name of an inventory's main grid.
    /// </summary>
    const string Main = "main";

    /// <summary>
    /// The container key of vehicle <paramref name="id"/>'s ammo store.
    /// </summary>
    public static string Key(VehicleId id) => Prefix + id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The vehicle whose ammo store <paramref name="site"/> names (none: no ammo store's key).
    /// </summary>
    internal static VehicleId Owner(string? site) =>
        site is not null && site.StartsWith(Prefix, StringComparison.Ordinal)
        && int.TryParse(site.AsSpan(Prefix.Length), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int number)
            ? new VehicleId(number)
            : VehicleId.None;

    /// <summary>
    /// The container <paramref name="site"/> names when it is an ammo store's key and the vehicle has one: the player's, standing beside the
    /// vehicle as its storage does; null otherwise.
    /// </summary>
    internal static Locks.Fixture? Find(World world, string site)
    {
        var id = Owner(site);
        if (id.IsNone || world.SystemOf<VehicleSystem>()?.Find(id) is not { AmmoStore: { } store } v) return null;

        return new Locks.Fixture
        {
            Id = site,
            Building = site,
            Kind = Locks.FixtureKind.Container,
            RecordId = "",
            Owner = world.Player.Faction,
            Position = VehicleInventories.Beside(world, v),
            Contents = store,
        };
    }

    /// <summary>
    /// An empty store of <paramref name="grid"/> (null: none).
    /// </summary>
    internal static Inventory? Make(AmmoStoreDefinition? grid) => grid is null ? null : new Inventory(grid.Width, grid.Height);

    /// <summary>
    /// The items that are ammunition: every item a registered weapon names (<see cref="WeaponDefinition.Ammo"/>: the components' weapons and
    /// those built into the vehicles' and the components' stations) and every item one of the game's crossbows loads (<paramref name="crossbows"/>).
    /// </summary>
    internal static HashSet<string> Kinds(IEnumerable<VehicleDefinition> definitions, IEnumerable<ComponentDefinition> components,
        IEnumerable<Meitou.Data.Gameplay.Combat.CrossbowData> crossbows)
    {
        var kinds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var weapon in WeaponDefinition.Registered(definitions, components)) kinds.UnionWith(weapon.Ammo);
        foreach (var crossbow in crossbows)
            for (int k = 0; k < crossbow.AmmoCount; k++) kinds.Add(crossbow.AmmoAt(k));

        return kinds;
    }

    /// <summary>
    /// The shots <paramref name="item"/> holds, as the game counts a crossbow's bolts: its charges, and a full unit's for each further unit of a stack.
    /// </summary>
    internal static float Shots(ItemInstance item) => item.Charges + (item.Quantity - 1) * MathF.Max(item.MaxCharges, 1);

    /// <summary>
    /// The shots of <paramref name="kinds"/> in <paramref name="store"/> (0: no store).
    /// </summary>
    internal static int Count(Inventory? store, IReadOnlyList<string> kinds)
    {
        if (store is null || kinds.Count == 0) return 0;

        float n = 0;
        foreach (var item in store.Items)
            if (Contains(kinds, item.Record)) n += Shots(item);

        return (int)n;
    }

    /// <summary>
    /// Every shot in <paramref name="store"/>, whatever it is for (0: no store).
    /// </summary>
    internal static int Rounds(Inventory? store) => store is null ? 0 : (int)store.Items.Sum(Shots);

    /// <summary>
    /// How full <paramref name="v"/>'s store is (0 to 1; null: no weapon fitted on it uses ammunition): the cells its items take, each by the
    /// share of its charges left, over the store's cells. None at all is empty.
    /// </summary>
    internal static float? Fill(Vehicle v)
    {
        if (!v.Definition.Stations.Any(s => s.Weapons.Any(w => w.Weapon.Ammo.Count > 0))) return null;
        if (v.AmmoStore is not { } store || store.Width * store.Height is not (> 0 and var cells)) return 0;

        return Math.Clamp(store.Items.Sum(i => i.Width * i.Height * Left(i)) / cells, 0, 1);
    }

    /// <summary>
    /// The share of <paramref name="item"/>'s shots left in it (<see cref="Shots"/>): a stack's of as many full units.
    /// </summary>
    static float Left(ItemInstance item) => Shots(item) / MathF.Max(item.Quantity * MathF.Max(item.MaxCharges, 1), 1);

    /// <summary>
    /// The item of <paramref name="kinds"/> the next shot is taken from: a started one first (part of its charges used: a can that is open is
    /// emptied before another is opened), the earliest kind in the list and the one with the fewest charges left among them; else the first item
    /// of the earliest kind the store holds. Null: none.
    /// </summary>
    public static ItemInstance? Next(Inventory store, IReadOnlyList<string> kinds)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(kinds);
        ItemInstance? started = null, fresh = null;
        int startedRank = int.MaxValue, freshRank = int.MaxValue;
        foreach (var item in store.Items)
        {
            int rank = IndexOf(kinds, item.Record);
            if (rank < 0) continue;

            if (item.MaxCharges > 1 && item.Charges < item.MaxCharges)
            {
                if (rank < startedRank || rank == startedRank && item.Charges < started!.Charges) (started, startedRank) = (item, rank);
            }
            else if (rank < freshRank) (fresh, freshRank) = (item, rank);
        }

        return started ?? fresh;
    }

    /// <summary>
    /// Takes one shot of <paramref name="kinds"/> from <paramref name="store"/> (<see cref="Next"/>) as the game takes a bolt
    /// (<c>Ammunition.UseOne</c>): a charge, a stack's unit gone with its last charge and the next unit full, a single item gone with its last.
    /// False when it holds none.
    /// </summary>
    internal static bool Take(Inventory? store, IReadOnlyList<string> kinds)
    {
        if (store is null || kinds.Count == 0 || Next(store, kinds) is not { } item) return false;

        item.Charges -= 1;
        if (item.Charges > 0) return true;

        if (item.Quantity > 1)
        {
            item.Quantity--;
            item.Charges = item.MaxCharges > 0 ? item.MaxCharges : 1;
        }
        else store.RemoveOne(item);

        return true;
    }

    /// <summary>
    /// The shots of <paramref name="kinds"/> a character has for a weapon it loads by hand, in the places the game's crossbow takes its bolts from
    /// (<c>Ammunition.Find</c>): its own <paramref name="inventory"/> and the backpack it wears (0: no inventory).
    /// </summary>
    internal static int Carried(Inventory? inventory, IReadOnlyList<string> kinds) => Count(inventory, kinds) + Count(inventory?.Backpack?.Contents, kinds);

    /// <summary>
    /// Takes one shot of <paramref name="kinds"/> from a character's <paramref name="inventory"/> as its crossbow would, the first kind in the
    /// list it has. False when it has none.
    /// </summary>
    internal static bool Use(Inventory? inventory, IReadOnlyList<string> kinds)
    {
        for (int k = 0; k < kinds.Count; k++)
            if (Combat.Ammunition.UseOne(inventory, kinds[k])) return true;

        return false;
    }

    static int IndexOf(IReadOnlyList<string> kinds, string record)
    {
        for (int k = 0; k < kinds.Count; k++)
            if (string.Equals(kinds[k], record, StringComparison.Ordinal)) return k;

        return -1;
    }

    static bool Contains(IReadOnlyList<string> kinds, string record) => IndexOf(kinds, record) >= 0;

    /// <summary>
    /// <paramref name="v"/>'s store made again for its definition now (another component), when its size changed: every item it held put back at
    /// its own cell where that is inside and free, the rest wherever there is room; what fits nowhere (every item, with no store now) dropped on
    /// the ground beside the vehicle.
    /// </summary>
    internal static void Refit(World world, Vehicle v)
    {
        var old = v.AmmoStore;
        var grid = v.Definition.AmmoGrid;
        if (old is not null && grid is not null && old.Width == grid.Width && old.Height == grid.Height) return;

        v.AmmoStore = Make(grid);
        if (old is null) return;

        var beside = VehicleInventories.Beside(world, v);
        foreach (var item in Settle(old.Items.ToArray(), v.AmmoStore, _ => true)) world.GroundItems.Drop(item, beside, 0);
    }

    /// <summary>
    /// <paramref name="items"/> put into <paramref name="store"/>: first each that <paramref name="takes"/> at its own cell where that is inside
    /// and free, then the rest wherever there is room. Returns what is left: what found no room or is not taken (all of it with no store).
    /// </summary>
    internal static List<ItemInstance> Settle(IReadOnlyList<ItemInstance> items, Inventory? store, Func<string, bool> takes)
    {
        var rest = new List<ItemInstance>();
        foreach (var item in items)
        {
            if (store is not null && takes(item.Record) && item.Section == Main && item.X >= 0 && item.Y >= 0 && item.X + item.Width <= store.Width
                && item.Y + item.Height <= store.Height && store.IsFree(Main, item.X, item.Y, item.Width, item.Height))
                store.Items.Add(item);
            else rest.Add(item);
        }

        var left = new List<ItemInstance>();
        foreach (var item in rest)
        {
            item.Section = Main;
            if (store is null || !takes(item.Record) || !store.Add(item)) left.Add(item);
        }

        return left;
    }

    /// <summary>
    /// A loaded vehicle's store filled from its save (<paramref name="text"/>, the engine's container save; null: empty) as <see cref="Settle"/> puts
    /// items. Returns what found no room or is no ammunition, for the ground beside the vehicle (all of it when the vehicle has no store now).
    /// </summary>
    internal static List<ItemInstance> Load(string? text, Inventory? store, ItemFactory factory, Func<string, bool> takes)
    {
        if (text is null) return [];

        var saved = new Inventory(ReadSide, ReadSide);
        Locks.ContainerSave.Read(text, saved, factory);
        var left = Settle(saved.Items.ToArray(), store, takes);
        if (left.Count > 0) Console.Error.WriteLine($"vehicles  {left.Count} saved ammo store items found no room or are no ammunition: put on the ground beside the vehicle");
        return left;
    }

    /// <summary>
    /// Adds <paramref name="store"/> to the state hash: nothing for a vehicle without one.
    /// </summary>
    internal static void Hash(ref StateHasher hasher, Inventory? store)
    {
        if (store is null) return;

        hasher.Add(store.Width);
        hasher.Add(store.Height);
        hasher.Add(store.Items.Count);
        foreach (var item in store.Items)
        {
            hasher.Add(Rng.StableHash(item.Record));
            hasher.Add(item.Quantity);
            hasher.Add(item.Charges);
        }
    }
}
