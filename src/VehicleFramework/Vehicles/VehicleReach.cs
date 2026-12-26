using System.Numerics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Items;
using Meitou.Simulation.Player;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How far a vehicle's inventories (its storage's grids, its ammo store, its components) are used from. A store is opened from anywhere
/// (<see cref="Open"/>; decided by the user); an item passes between a character and the vehicle only within <see cref="Items"/> of its body or from
/// its own seats (<see cref="Reaches(World, VehicleSystem, int, string)"/>, which the engine asks; what it lets through past that,
/// <see cref="TooFar"/> refuses).
/// </summary>
static class VehicleReach
{
    /// <summary>
    /// How far from a vehicle's body (units, to the nearest point of its box) a character still puts items in and takes them out.
    /// </summary>
    internal const float Items = 100;

    /// <summary>
    /// The vehicle whose storage or ammo store <paramref name="site"/> names; null for any other key.
    /// </summary>
    internal static Vehicle? StoreOf(VehicleSystem vehicles, string? site) =>
        vehicles.Find(VehicleInventories.Owner(site)) ?? vehicles.Find(VehicleAmmo.Owner(site));

    /// <summary>
    /// Whether the character in <paramref name="slot"/> moves items in and out of the vehicle's inventory <paramref name="site"/> names from
    /// where it is.
    /// </summary>
    internal static bool Reaches(World world, VehicleSystem vehicles, int slot, string site) => Of(vehicles, site) is { } v && Reaches(world, v, slot);

    /// <summary>
    /// The vehicle any of whose inventories <paramref name="site"/> names; null for any other key.
    /// </summary>
    static Vehicle? Of(VehicleSystem vehicles, string site) => StoreOf(vehicles, site) ?? VehicleComponents.Of(vehicles, site);

    /// <summary>
    /// What the engine says when a character is too far from a container.
    /// </summary>
    internal const string OutOfReach = "Out of trading range.";

    /// <summary>
    /// Why the distance forbids a move by hand the engine asks about (null: it doesn't, or the container is no vehicle's). The engine also takes
    /// whoever stands near the spot beside the vehicle for in reach, however high above it the vehicle flies.
    /// </summary>
    internal static string? TooFar(World world, VehicleSystem vehicles, in ContainerSectionAsk ask) =>
        Of(vehicles, ask.Site) is { } v && world.Characters.TryResolveNext(ask.Actor, out int slot) && !Reaches(world, v, slot) ? OutOfReach : null;

    /// <summary>
    /// Whether the character in <paramref name="slot"/> sits in <paramref name="v"/> or is within <see cref="Items"/> of its body.
    /// </summary>
    internal static bool Reaches(World world, Vehicle v, int slot) =>
        world.Characters.Cold(slot)?.Riding is { } seat && seat.Vehicle == v.Id || Gap(v, world.Characters.Next[slot].Position) <= Items;

    /// <summary>
    /// How far <paramref name="at"/> is from <paramref name="v"/>'s body box (0: in it).
    /// </summary>
    static float Gap(Vehicle v, Vector3 at)
    {
        var local = Vector3.Transform(at - v.Position, Quaternion.Conjugate(v.Rotation));
        return Vector3.Max(Vector3.Abs(local) - v.Definition.Size / 2, Vector3.Zero).Length();
    }

    /// <summary>
    /// The one of <paramref name="who"/> a store of <paramref name="v"/> opens for: the nearest to it that is awake, free and has an inventory
    /// of its own to move items with; <see cref="CharacterId.None"/> for nobody.
    /// </summary>
    internal static CharacterId Opener(World world, Vehicle v, IReadOnlyList<CharacterId> who)
    {
        var table = world.Characters;
        var (best, nearest) = (CharacterId.None, float.MaxValue);
        foreach (var id in who)
        {
            if (!table.TryResolveNext(id, out int slot)) continue;
            if (table.Cold(slot) is not { Medical: not { Incapacitated: true }, Inventory: not null, IsImprisoned: false } cold || !cold.CarriedBy.IsNone) continue;

            float gap = cold.Riding is { } seat && seat.Vehicle == v.Id ? 0 : Gap(v, table.Next[slot].Position);
            if (gap < nearest) (best, nearest) = (id, gap);
        }

        return best;
    }

    /// <summary>
    /// Whether <paramref name="opener"/> opens a store of <paramref name="v"/> by the game's own order, which has it stand at the store until the
    /// window closes: one on its feet in reach, or in the vehicle's own seat. Anyone else keeps what it is doing, and its seat elsewhere.
    /// </summary>
    internal static bool ByOrder(World world, Vehicle v, CharacterId opener)
    {
        if (!world.Characters.TryResolveNext(opener, out int slot) || world.Characters.Cold(slot) is not { } cold) return false;
        if (cold.Riding is { } seat) return seat.Vehicle == v.Id;

        return cold.Deck is null && Reaches(world, v, slot) && TaskStart.Eligible(world, cold, TaskType.LootTarget);
    }

    /// <summary>
    /// Opens the store <paramref name="site"/> for <paramref name="opener"/> from where it is, with no order to it: the window shows beside its
    /// inventory, as the engine opens one its walker reached.
    /// </summary>
    internal static void Open(PlayerSeat seat, CharacterId opener, string site)
    {
        (seat.OpenContainer, seat.ContainerOpener, seat.OpeningContainer) = (site, opener, null);
        seat.ContainerOpenings++;
    }
}
