namespace VehicleFramework.Vehicles;

/// <summary>
/// The fuel items (<see cref="FuelItems.Settle"/>) and tanks (<see cref="FuelTanks.Settle"/>) of a loaded world, and of who comes into it later, put right
/// where a mod reaches them. Not reached: a town's containers, which come with the town (its shops sell full units whatever lies in them), what another
/// mod keeps in containers of its own, and a machine's inputs, which hold a count of units, not items.
/// </summary>
internal sealed class LoadedFuel(VehicleSystem vehicles)
{
    /// <summary>
    /// The tanks <see cref="Settle(World)"/> has looked at, which keeps their marks apart.
    /// </summary>
    int _settled;

    /// <summary>
    /// Who came into the world since the last tick (a squad of the save the game kept stored till now): their items are put right at the next.
    /// </summary>
    readonly List<CharacterId> _came = [];

    internal void Came(CharacterId character) => _came.Add(character);

    internal void Step(World world)
    {
        foreach (var id in _came)
            if (world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot)?.Inventory is { } carried) Settle(world, carried);
        _came.Clear();
    }

    /// <summary>
    /// Everything a mod reaches in a world just loaded: the characters' inventories and bags, the vehicles' storages and components, the machines'
    /// storages and what lies on the ground (a changed item no longer counts as read from its zone's list, so its zone is written again with it).
    /// </summary>
    internal void Settle(World world)
    {
        var table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
            if (table.Cold(slot)?.Inventory is { } carried) Settle(world, carried);
        foreach (var v in vehicles.All)
        {
            foreach (var storage in v.Inventories) Settle(world, storage);
            Settle(world, v.Components);
        }
        foreach (var machine in world.Machines.All)
            if (machine.Storage is { } storage) Settle(world, storage);
        foreach (var lying in world.GroundItems.All)
            if (Settle(world, lying.Item)) lying.Item.Saved = null;
    }

    void Settle(World world, Items.Inventory inventory)
    {
        foreach (var item in inventory.All()) Settle(world, item);
    }

    bool Settle(World world, Items.ItemInstance item) => vehicles.Fuels.ContainsKey(item.Record) ? FuelItems.Settle(item)
        : vehicles.Components.TryGetValue(item.Record, out var c) && c.Holds > 0
            && FuelTanks.Settle(item, FormattableString.Invariant($"tank {world.Tick}.load.{_settled++}"));
}
