namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's own item storage: a grid of <paramref name="Width"/> by <paramref name="Height"/> cells, or <see cref="Count"/> such grids,
/// each opened on its own; without <see cref="Stacks"/> every item takes a cell of its own.
/// </summary>
/// <param name="Width">The grid's width (cells).</param>
/// <param name="Height">The grid's height (cells).</param>
public sealed record InventoryDefinition(int Width, int Height)
{
    /// <summary>
    /// The most grids one storage has.
    /// </summary>
    public const int MostGrids = 8;

    /// <summary>
    /// Whether items stack in it as in a storage box (false: one item a cell).
    /// </summary>
    public bool Stacks { get; init; } = true;
    /// <summary>
    /// How many separate grids of <see cref="Width"/> by <see cref="Height"/> it has (1 to <see cref="MostGrids"/>): a big storage split into
    /// grids that each fit on a screen. Each is its own container (<see cref="VehicleInventories.Key(VehicleId, int)"/>).
    /// </summary>
    public int Count { get; init; } = 1;
    /// <summary>
    /// The only items it takes, by record id (null or empty: any item): a tank of fuel cans, a rack for one kind of goods. The framework puts
    /// nothing else into it (a refit, a save loaded), and anything else the player drags in is put out beside the vehicle at once
    /// (<see cref="VehicleFitting.Sync"/>): the engine asks a mod nothing about its container's main grid, so the drop can't be refused.
    /// </summary>
    public IReadOnlyList<string>? Only { get; init; }
    /// <summary>
    /// How much more a cell holds (1 or more): an item's own stack times it where <see cref="Stacks"/>, else exactly this many of any item
    /// (rounded down). The engine's storage bonus (<see cref="Items.Inventory.StackBonusMult"/>).
    /// </summary>
    public float StackMult { get; init; } = 1;

    /// <summary>
    /// Whether it takes <paramref name="record"/>'s items (<see cref="Only"/>).
    /// </summary>
    public bool Takes(string record) => Only is not { Count: > 0 } || Only.Contains(record);

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem() =>
        !(Width > 0 && Height > 0 && Count is >= 1 and <= MostGrids) ? $"An inventory needs a positive width and height and 1 to {MostGrids} grids."
        : !(StackMult >= 1) || !float.IsFinite(StackMult) ? "An inventory's stack multiplier must be 1 or more."
        : Only is not null && Only.Any(string.IsNullOrWhiteSpace) ? "An inventory's accepted items need record ids."
        : null;
}
