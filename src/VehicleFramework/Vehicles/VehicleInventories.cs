using System.Numerics;
using Meitou.Simulation.Items;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's own item storage: the grids its definition gives (<see cref="InventoryDefinition"/>, one or <see cref="InventoryDefinition.Count"/>;
/// without stacking every item a cell of its own), each opened as a container by its key (<see cref="Key(VehicleId, int)"/>, resolved by
/// <see cref="GroundBags.Find"/> as a ground bag's is: a fixture made for each ask, never registered, its contents one of the vehicle's own
/// inventories), and made again when a component changes them, what no longer fits dropped beside the vehicle.
/// </summary>
public static class VehicleInventories
{
    /// <summary>
    /// The prefix of a vehicle inventory's container key; no fixture id has it.
    /// </summary>
    const string Prefix = "vehicle-inventory:";
    /// <summary>
    /// How far (units) past half the vehicle's width the spot beside it lies.
    /// </summary>
    const float BesideGap = 6;

    /// <summary>
    /// The separator of a further grid's number in its key.
    /// </summary>
    const char GridMark = ':';

    /// <summary>
    /// The container key of vehicle <paramref name="id"/>'s inventory (its first grid).
    /// </summary>
    public static string Key(VehicleId id) => Prefix + id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The container key of grid <paramref name="grid"/> (from 0) of vehicle <paramref name="id"/>'s inventory: the first's is <see cref="Key(VehicleId)"/>.
    /// </summary>
    public static string Key(VehicleId id, int grid) =>
        grid == 0 ? Key(id) : Key(id) + GridMark + grid.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The vehicle and grid <paramref name="site"/> names when it is a vehicle inventory's key; false otherwise.
    /// </summary>
    internal static bool Parse(string? site, out VehicleId id, out int grid)
    {
        (id, grid) = (VehicleId.None, 0);
        if (site is null || !site.StartsWith(Prefix, StringComparison.Ordinal)) return false;

        var rest = site.AsSpan(Prefix.Length);
        int mark = rest.IndexOf(GridMark);
        if (mark >= 0 && (!int.TryParse(rest[(mark + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out grid) || grid < 1))
            return false;
        if (!int.TryParse(mark >= 0 ? rest[..mark] : rest, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int number)) return false;

        id = new VehicleId(number);
        return true;
    }

    /// <summary>
    /// The vehicle whose inventory <paramref name="site"/> names (none: no vehicle inventory's key).
    /// </summary>
    internal static VehicleId Owner(string? site) => Parse(site, out var id, out _) ? id : VehicleId.None;

    /// <summary>
    /// Empty inventories of <paramref name="definition"/>, one a grid (null: none).
    /// </summary>
    internal static Inventory[] Make(InventoryDefinition? definition) => definition is null ? []
        : [.. Enumerable.Range(0, definition.Count).Select(_ => new Inventory(definition.Width, definition.Height) { Limited = !definition.Stacks })];

    /// <summary>
    /// The container <paramref name="site"/> names when it is a vehicle inventory's key and the vehicle has one: owned by the player's faction (it
    /// is no theft), standing on the ground beside the vehicle's left side (where its opener walks to; the body is solid); null otherwise.
    /// </summary>
    internal static Locks.Fixture? Find(World world, string site)
    {
        if (!Parse(site, out var id, out int grid) || world.SystemOf<VehicleSystem>()?.Find(id) is not { } v || grid >= v.Inventories.Length) return null;

        return new Locks.Fixture
        {
            Id = site,
            Building = site,
            Kind = Locks.FixtureKind.Container,
            RecordId = "",
            Owner = world.Player.Faction,
            Position = Beside(world, v),
            Contents = v.Inventories[grid],
        };
    }

    /// <summary>
    /// Whether the character in <paramref name="slot"/> sits in the vehicle whose inventory <paramref name="site"/> names, any of its grids (it
    /// opens them from its seat, in reach wherever the seat is).
    /// </summary>
    internal static bool Inside(World world, int slot, string? site) =>
        world.Characters.Cold(slot)?.Riding is { } seat && Parse(site, out var id, out _) && id == seat.Vehicle;

    /// <summary>
    /// <paramref name="v"/>'s inventories made again for its definition now (another component): every item they held put in again in order,
    /// into its own grid where that is still there and has room, else the first other grid with room; what fits in none (or every item, with
    /// no inventory now) dropped on the ground beside the vehicle.
    /// </summary>
    internal static void Refit(World world, Vehicle v)
    {
        var old = v.Inventories;
        var made = Make(v.Definition.Inventory);
        v.Inventories = made;
        if (old.Length == 0) return;

        var beside = Beside(world, v);
        for (int grid = 0; grid < old.Length; grid++)
            foreach (var item in old[grid].Items.ToArray())
                if (!Put(made, grid, item)) world.GroundItems.Drop(item, beside, 0);
    }

    /// <summary>
    /// <paramref name="item"/> added to grid <paramref name="grid"/> of <paramref name="grids"/> where it is there and has room, else to the
    /// first other with room; false when some of it fits in none (what is left of it stays in <paramref name="item"/>).
    /// </summary>
    static bool Put(Inventory[] grids, int grid, ItemInstance item)
    {
        if (grid < grids.Length && grids[grid].Add(item)) return true;

        for (int other = 0; other < grids.Length; other++)
            if (other != grid && grids[other].Add(item)) return true;

        return false;
    }

    /// <summary>
    /// A loaded vehicle's inventories filled from its save, each grid's items as the engine's container save wrote them (<paramref name="texts"/>,
    /// null: none): see <see cref="Settle"/>. Returns what found no room (a storage smaller now), for the ground beside the vehicle.
    /// </summary>
    internal static List<ItemInstance> Load(IReadOnlyList<string?> texts, Inventory[] grids, ItemFactory factory)
    {
        if (grids.Length == 0) return [];

        var saved = new List<IReadOnlyList<ItemInstance>>();
        foreach (var text in texts)
        {
            var read = new Inventory(grids[0].Width, grids[0].Height) { Limited = grids[0].Limited };
            if (text is not null) Locks.ContainerSave.Read(text, read, factory);
            saved.Add(read.Items);
        }

        var rest = Settle(saved, grids);
        if (rest.Count > 0) Console.Error.WriteLine($"vehicles  {rest.Count} saved storage items found no room in the vehicle: put on the ground beside it");
        return rest;
    }

    /// <summary>
    /// Saved items put back, <paramref name="saved"/> by the grid they were in: first each at its own cell of its own grid where that is inside
    /// it and free (as it was saved), then the rest as <see cref="Refit"/> puts items (a storage changed since: grids smaller or fewer). Returns
    /// the items that found no room at all.
    /// </summary>
    internal static List<ItemInstance> Settle(IReadOnlyList<IReadOnlyList<ItemInstance>> saved, Inventory[] grids)
    {
        var rest = new List<(int Grid, ItemInstance Item)>();
        for (int grid = 0; grid < saved.Count; grid++)
            foreach (var item in saved[grid])
            {
                if (grid < grids.Length && grids[grid] is var into && item.Section == Main && item.X >= 0 && item.Y >= 0
                    && item.X + item.Width <= into.Width && item.Y + item.Height <= into.Height && into.IsFree(Main, item.X, item.Y, item.Width, item.Height))
                    into.Items.Add(item);
                else rest.Add((grid, item));
            }

        var left = new List<ItemInstance>();
        foreach (var (grid, item) in rest)
        {
            item.Section = Main;
            if (!Put(grids, grid, item)) left.Add(item);
        }

        return left;
    }

    /// <summary>
    /// The engine's name of an inventory's main grid.
    /// </summary>
    const string Main = "main";

    /// <summary>
    /// A spot on the ground beside the vehicle's left side, by its middle.
    /// </summary>
    internal static Vector3 Beside(World world, Vehicle v)
    {
        var at = v.Position + Vector3.Transform(new Vector3(-(v.Definition.Size.X / 2 + BesideGap), 0, 0), v.Rotation);
        return at with { Y = world.Walkability.GroundHeight(at.X, at.Z, at.Y) };
    }
}
