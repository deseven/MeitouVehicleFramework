using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The cutaway of a vehicle's deck levels, as the game's buildings hide their upper floors: while the character the player looks at (the
/// inspected one, else the first selected: <see cref="Meitou.Modding.ModFrame.Shown"/>) stands on a vehicle's deck (<see cref="LevelOf"/>), the
/// vehicle's parts of the levels above its level are not drawn (<see cref="VehiclePart.Level"/>), nor its stowed cargo (on the main deck) while it
/// is below the main deck, and what stands on those levels is cut away by the engine (<see cref="Meitou.Modding.ModFrame.HiddenCarriers"/>).
/// Display only.
/// </summary>
static class DeckCutaway
{
    /// <summary>
    /// How near a level's height (or the slope of stairs) a character on an open deck stands on it (units, as boarding finds it).
    /// </summary>
    const float Reach = 6;

    /// <summary>
    /// The level of <paramref name="v"/> the player looks at: that of <paramref name="shown"/> (at <paramref name="at"/>) when it stands on the deck
    /// (<see cref="LevelOf"/>), else null (all drawn).
    /// </summary>
    internal static int? Viewed(VehicleSnapshot v, CharacterId? shown, Vector3? at) => shown is { } id ? LevelOf(v, id, at) : null;

    /// <summary>
    /// The level of <paramref name="v"/>'s deck <paramref name="character"/> stands on: its level aboard (a closed deck's), or on an open deck of
    /// several levels the level where it stands at <paramref name="at"/> (on stairs, that of the end it is nearer); null when it is not on the deck.
    /// </summary>
    internal static int? LevelOf(VehicleSnapshot v, CharacterId character, Vector3? at)
    {
        if (v.LevelOf(character) is { } aboard) return aboard;
        if (at is not { } world || v.Definition.Deck is not { Levels.Count: > 0 } deck || !VehicleDeckNav.Open(v)) return null;

        var local = Vector3.Transform(world - v.Position, Quaternion.Conjugate(v.Rotation));
        if (deck.StairsAt(local, Reach) is { } on) return on.Along >= 0.5f ? deck.Stairs[on.Stairs].Upper : deck.Stairs[on.Stairs].Lower;

        return deck.LevelAt(local, Reach);
    }

    /// <summary>
    /// Where <paramref name="character"/> stands in <paramref name="snapshot"/>, or null when it is not there.
    /// </summary>
    internal static Vector3? PositionOf(WorldSnapshot snapshot, CharacterId character)
    {
        foreach (var c in snapshot.Characters)
            if (c.Id == character) return c.Position;

        return null;
    }

    /// <summary>
    /// Whether <paramref name="part"/> is drawn while the player looks at level <paramref name="viewed"/>: an untagged part always, a tagged one
    /// unless its level is above the viewed one.
    /// </summary>
    internal static bool Shows(VehiclePart part, int? viewed) => part.Level is not { } level || viewed is not { } at || level <= at;

    /// <summary>
    /// Whether what stands at <paramref name="seat"/> (its turret) is drawn while the player looks at level <paramref name="viewed"/>: a seat off
    /// every level of the deck (a cab's, one outside the deck) always, one on a level unless that level is above the viewed one.
    /// </summary>
    internal static bool Shows(VehicleDefinition definition, SeatDefinition seat, int? viewed) =>
        viewed is not { } at || definition.Deck is not { Levels.Count: > 0 } deck || deck.NearestLevel(seat.Position, Reach) is not { } level
        || level <= at;

    /// <summary>
    /// Adds to <paramref name="hidden"/> the carriers of <paramref name="v"/>'s levels above <paramref name="viewed"/> (none while it is null), so
    /// the engine cuts away what stands on them as on a building's upper floors: characters, ground items, carried buildings, and the clicks and
    /// build ghosts that would land there.
    /// </summary>
    internal static void HiddenLevels(VehicleSnapshot v, int? viewed, List<CarrierId> hidden)
    {
        if (viewed is not { } at || v.Definition.Deck is not { Levels.Count: > 0 } deck) return;

        if (at < 0) hidden.Add(v.Id.LevelCarrier(0));
        foreach (var level in deck.Levels)
            if (level.Number > at) hidden.Add(v.Id.LevelCarrier(level.Number));
    }

    /// <summary>
    /// Whether the stowed cargo (it stands on the main deck) is drawn while the player looks at level <paramref name="viewed"/>.
    /// </summary>
    internal static bool ShowsCargo(int? viewed) => viewed is not < 0;
}
