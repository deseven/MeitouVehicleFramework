using VehicleFramework.Vehicles;
using Meitou.Modding;

namespace VehicleFramework.Display;

/// <summary>
/// The open decks in the navmesh (README.md "Parked deck"): a vehicle whose deck is open (<see cref="VehicleDeckNav.Open"/>) has its deck's shape
/// in the navmesh (<see cref="ModContext.Navigation"/>) while it stays so; its shape goes once it closes or the vehicle is gone, and every shape is
/// added again after the navmesh's reset.
/// </summary>
sealed class VehicleNav(ModContext mod)
{
    /// <summary>
    /// The vehicles whose deck is in the navmesh.
    /// </summary>
    readonly HashSet<VehicleId> _open = [];
    /// <summary>
    /// The navmesh's generation the shapes were added in.
    /// </summary>
    int _generation = -1;

    /// <summary>
    /// Once a frame: the decks opened since added, those closed or gone removed.
    /// </summary>
    internal void Update(WorldSnapshot snapshot)
    {
        if (mod.Navigation.Generation != _generation)
        {
            _open.Clear();
            _generation = mod.Navigation.Generation;
        }

        var seen = new HashSet<VehicleId>();
        foreach (var v in snapshot.Vehicles)
        {
            if (!VehicleDeckNav.Open(v)) continue;

            seen.Add(v.Id);
            if (!_open.Contains(v.Id) && VehicleDeckNav.Shape(v) is { } shape && mod.Navigation.Set(shape)) _open.Add(v.Id);
        }

        foreach (var id in _open.Where(id => !seen.Contains(id)).ToList())
        {
            _open.Remove(id);
            mod.Navigation.Remove(VehicleDeckNav.Key(id));
        }
    }
}
