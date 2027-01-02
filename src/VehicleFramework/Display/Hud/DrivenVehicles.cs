using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A vehicle a selected character drives, and that character (the first of them, for a team's).
/// </summary>
readonly record struct DrivenVehicle(VehicleSnapshot Vehicle, CharacterSnapshot Pilot);

/// <summary>
/// The vehicles the selected characters drive, what the HUD's docks show and set: in the characters' order, the first one's first, each vehicle
/// once. One who only sits in a vehicle, or does nothing at its controls (<see cref="VehicleSnapshot.Passive"/>), brings none. Host thread.
/// </summary>
sealed class DrivenVehicles
{
    WorldSnapshot? _shown;
    List<DrivenVehicle> _found = [];

    /// <summary>
    /// Those of <paramref name="shown"/>, found once a snapshot: each dock asks several times a frame.
    /// </summary>
    internal IReadOnlyList<DrivenVehicle> Of(WorldSnapshot shown)
    {
        if (!ReferenceEquals(shown, _shown)) (_shown, _found) = (shown, Find(shown));

        return _found;
    }

    static List<DrivenVehicle> Find(WorldSnapshot shown)
    {
        var found = new List<DrivenVehicle>();
        if (shown.Vehicles.Count == 0) return found;

        foreach (var c in shown.Characters)
        {
            if (!c.Selected || shown.Vehicles.FirstOrDefault(v => Drives(v, c.Id)) is not { } vehicle) continue;

            if (!found.Exists(d => d.Vehicle.Id == vehicle.Id)) found.Add(new(vehicle, c));
        }

        return found;
    }

    static bool Drives(VehicleSnapshot v, CharacterId who) =>
        !v.Destroyed && Array.IndexOf(v.Riders, who) is >= 0 and var seat && v.Definition.Drives(seat) && !(seat < v.Passive.Length && v.Passive[seat]);
}
