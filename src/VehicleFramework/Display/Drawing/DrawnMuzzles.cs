using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicles' weapons' muzzles as last drawn (<see cref="WeaponDrawing"/>: between the snapshots, recoil and the drawn aim included), for
/// the flashes shown at them. Display only, host thread.
/// </summary>
sealed class DrawnMuzzles
{
    readonly Dictionary<(VehicleId, int, int), Vector3> _muzzles = [];

    /// <summary>
    /// Forgets the last frame's muzzles: the weapons are drawn again.
    /// </summary>
    internal void NewFrame() => _muzzles.Clear();

    internal void Set(VehicleId id, int station, int weapon, Vector3 at) => _muzzles[(id, station, weapon)] = at;

    /// <summary>
    /// Where weapon <paramref name="weapon"/> of station <paramref name="station"/> had its muzzle as drawn this frame; null for one not drawn.
    /// </summary>
    internal Vector3? Of(VehicleId id, int station, int weapon) => _muzzles.TryGetValue((id, station, weapon), out var at) ? at : null;
}
