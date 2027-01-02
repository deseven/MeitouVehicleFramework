namespace VehicleFramework.Vehicles;

/// <summary>
/// What goes into a vehicle's storage, ammo store and slots, as the engine's item containers (<see cref="Items.IContainerSource"/>).
/// </summary>
public sealed partial class VehicleSystem
{
    /// <summary>
    /// The items that are fuel, litres by item record (<see cref="FuelItems"/>).
    /// </summary>
    internal IReadOnlyDictionary<string, float> Fuels { get; }
    readonly IReadOnlyDictionary<string, float> _waters, _carbons;

    /// <summary>
    /// The items a store of <paramref name="supply"/> is filled from: what one holds (litres of fuel or water, kilograms of carbon) by item record.
    /// </summary>
    internal IReadOnlyDictionary<string, float> Supplies(Supply supply) =>
        supply switch { Supply.Water => _waters, Supply.Carbon => _carbons, _ => Fuels };
    /// <summary>
    /// The items that are ammunition (<see cref="VehicleAmmo.Kinds"/>), found once they are first asked for.
    /// </summary>
    HashSet<string>? _ammo;

    /// <summary>
    /// Whether <paramref name="record"/>'s items are ammunition: what a registered weapon uses, or what one of the game's crossbows loads. Only
    /// they go into an ammo store.
    /// </summary>
    public bool IsAmmo(string record) =>
        (_ammo ??= VehicleAmmo.Kinds(_definitions.Values, _components.Values, _data?.Combat.Crossbows ?? [])).Contains(record);

    /// <summary>
    /// A test tool's <paramref name="count"/> items of <paramref name="record"/> put into <paramref name="v"/> one by one: ammunition into its ammo store
    /// where it has one, anything else into the first grid of its storage with room; what finds none is not made.
    /// </summary>
    void Stow(Vehicle v, string record, int count)
    {
        var into = IsAmmo(record) && v.AmmoStore is { } store ? [store] : v.Inventories;
        for (int n = 0; n < count; n++)
            if (Factory?.Create(record) is not { } item || !into.Any(grid => grid.Add(item))) return;
    }

    public Locks.Fixture? Container(World world, string site) =>
        VehicleInventories.Find(world, site) ?? VehicleAmmo.Find(world, site) ?? VehicleComponents.Find(world, site);

    /// <summary>
    /// Why <paramref name="item"/> may not be installed into <paramref name="slot"/> of vehicle <paramref name="vehicle"/> now, in
    /// the player's language, or null when it may: the vehicle there and neither a wreck nor under way, the slot its own, the
    /// item a component of the slot's kind and size that the slot's own rule lets in. A taken slot is no reason: what is in
    /// it comes out for the new one. Every way a component is installed asks this (<see cref="InstallComponent"/>; a drop on
    /// the vehicle window's slot, <see cref="Refuses"/>). Only reads.
    /// </summary>
    public string? Refusal(VehicleId vehicle, string slot, Items.ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(item);
        return Find(vehicle) is { } v ? VehicleFitting.Refusal(this, v, slot, item) : Texts.Tr("The vehicle is gone.");
    }

    public bool Reaches(World world, int slot, string site) => VehicleReach.Reaches(world, this, slot, site);

    public IReadOnlyList<Items.ContainerSection> Sections(World world, string site) =>
        VehicleComponents.Of(this, site) is { } v ? VehicleComponents.Sections(v.Definition) : [];

    /// <summary>
    /// The engine's name of a container's main grid in an ask.
    /// </summary>
    const string MainGrid = "main";

    /// <summary>
    /// The rule of a vehicle's containers for a move by hand, by one who reaches them (<see cref="VehicleReach"/>). A components inventory's
    /// slots: what goes in is what <see cref="Refusal"/> lets in, and nothing comes out of a vehicle under way. A main grid: the ammo store
    /// takes only ammunition, a storage only what it is for (<see cref="InventoryDefinition.Only"/>). Another mod's container, and a move
    /// already refused, are left as they are.
    /// </summary>
    public string? Refuses(World world, in Items.ContainerSectionAsk ask)
    {
        if (ask.Refusal is not null) return ask.Refusal;
        if (VehicleReach.TooFar(world, this, ask) is { } far) return far;
        if (ask.Section.Name == MainGrid) return ask.Use == Items.StorageUse.Put ? Unsuited(ask.Site, ask.Item.Record) : null;
        if (VehicleComponents.Of(this, ask.Site) is not { } v) return null;

        return ask.Use == Items.StorageUse.Take ? VehicleFitting.Locked(v) : VehicleFitting.Refusal(this, v, ask.Section.Name, ask.Item);
    }

    /// <summary>
    /// Why <paramref name="record"/>'s items don't go into the main grid of the container <paramref name="site"/> names (null: they
    /// do, or it is no ammo store and no storage of a vehicle's).
    /// </summary>
    string? Unsuited(string site, string record)
    {
        if (Find(VehicleAmmo.Owner(site)) is { AmmoStore: not null })
            return IsAmmo(record) ? null : Texts.Tr("The ammo store takes only ammunition.");

        return Find(VehicleInventories.Owner(site)) is { Definition.Inventory: { } storage } && !storage.Takes(record)
            ? Texts.Tr("This storage doesn't take that.")
            : null;
    }
}
