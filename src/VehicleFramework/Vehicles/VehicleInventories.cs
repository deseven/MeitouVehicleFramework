using System.Numerics;
using Meitou.Simulation.Items;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's own item storage: a grid its definition gives (<see cref="InventoryDefinition"/>; without stacking
/// every item a cell of its own), opened as a container by its key (<see cref="Key"/>, resolved by <see cref="GroundBags.Find"/> as a ground bag's
/// is: a fixture made for each ask, never registered, its contents the vehicle's own inventory), and made again when a component changes it,
/// what no longer fits dropped beside the vehicle.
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
    /// The container key of vehicle <paramref name="id"/>'s inventory.
    /// </summary>
    public static string Key(VehicleId id) => Prefix + id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// An empty inventory of <paramref name="definition"/> (null: none).
    /// </summary>
    internal static Inventory? Make(InventoryDefinition? definition) =>
        definition is null ? null : new Inventory(definition.Width, definition.Height) { Limited = !definition.Stacks };

    /// <summary>
    /// The container <paramref name="site"/> names when it is a vehicle inventory's key and the vehicle has one: owned by the player's faction (it
    /// is no theft), standing on the ground beside the vehicle's left side (where its opener walks to; the body is solid); null otherwise.
    /// </summary>
    internal static Locks.Fixture? Find(World world, string site)
    {
        if (!site.StartsWith(Prefix, StringComparison.Ordinal) || !int.TryParse(site.AsSpan(Prefix.Length), out int id)) return null;
        if (world.SystemOf<VehicleSystem>()?.Find(new VehicleId(id)) is not { Inventory: { } inventory } v) return null;

        return new Locks.Fixture
        {
            Id = site,
            Building = site,
            Kind = Locks.FixtureKind.Container,
            RecordId = "",
            Owner = world.Player.Faction,
            Position = Beside(world, v),
            Contents = inventory,
        };
    }

    /// <summary>
    /// Whether the character in <paramref name="slot"/> sits in the vehicle whose inventory <paramref name="site"/> names (it opens it from its seat,
    /// in reach wherever the seat is).
    /// </summary>
    internal static bool Inside(World world, int slot, string? site) =>
        site is not null && world.Characters.Cold(slot)?.Riding is { } seat && site == Key(seat.Vehicle);

    /// <summary>
    /// <paramref name="v"/>'s inventory made again for its definition now (another component): every item it held put in again in order, what
    /// does not fit (or every item, with no inventory now) dropped on the ground beside the vehicle.
    /// </summary>
    internal static void Refit(World world, Vehicle v)
    {
        var old = v.Inventory;
        v.Inventory = Make(v.Definition.Inventory);
        if (old is null) return;

        var beside = Beside(world, v);
        foreach (var item in old.Items.ToArray())
        {
            if (v.Inventory?.Add(item) == true) continue;

            world.GroundItems.Drop(item, beside, 0);
        }
    }

    /// <summary>
    /// A spot on the ground beside the vehicle's left side, by its middle.
    /// </summary>
    internal static Vector3 Beside(World world, Vehicle v)
    {
        var at = v.Position + Vector3.Transform(new Vector3(-(v.Definition.Size.X / 2 + BesideGap), 0, 0), v.Rotation);
        return at with { Y = world.Walkability.GroundHeight(at.X, at.Z, at.Y) };
    }
}
