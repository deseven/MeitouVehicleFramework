using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The cutaway of a vehicle's deck levels, as the game's buildings hide their upper floors: while the character the player looks at (the
/// inspected one, else the first selected: <see cref="Meitou.Modding.ModFrame.Shown"/>) stands aboard a vehicle, the vehicle's parts of the
/// levels above its level are not drawn (<see cref="VehiclePart.Level"/>), nor its stowed cargo (on the main deck) while it is below the main
/// deck. Display only.
/// </summary>
static class DeckCutaway
{
    /// <summary>
    /// The level of <paramref name="v"/> the player looks at: that of <paramref name="shown"/> when it stands aboard, else null (all drawn).
    /// </summary>
    internal static int? Viewed(VehicleSnapshot v, CharacterId? shown) => shown is { } id ? v.LevelOf(id) : null;

    /// <summary>
    /// Whether <paramref name="part"/> is drawn while the player looks at level <paramref name="viewed"/>: an untagged part always, a tagged one
    /// unless its level is above the viewed one.
    /// </summary>
    internal static bool Shows(VehiclePart part, int? viewed) => part.Level is not { } level || viewed is not { } at || level <= at;

    /// <summary>
    /// Whether the stowed cargo (it stands on the main deck) is drawn while the player looks at level <paramref name="viewed"/>.
    /// </summary>
    internal static bool ShowsCargo(int? viewed) => viewed is not < 0;
}
