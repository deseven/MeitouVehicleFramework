using VehicleFramework.Vehicles;
using Meitou.Modding;

namespace VehicleFramework.Display;

/// <summary>
/// The open decks in the navmesh: a vehicle whose deck is open (<see cref="VehicleDeckNav.Open"/>) has its deck's shape
/// in the navmesh (<see cref="ModContext.Navigation"/>) while it stays so, set again as a ramp of it opens or closes; its shape goes once the deck
/// closes or the vehicle is gone, and every shape is added again after the navmesh's reset.
/// </summary>
sealed class VehicleNav(ModContext mod)
{
    /// <summary>
    /// The decks in the navmesh, each with the ramps its shape was made with (<see cref="VehicleDeckNav.OpenRamps"/>).
    /// </summary>
    readonly Dictionary<VehicleId, long> _open = [];
    /// <summary>
    /// The navmesh's generation the shapes were added in.
    /// </summary>
    int _generation = -1;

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
            long ramps = VehicleDeckNav.OpenRamps(v);
            if ((!_open.TryGetValue(v.Id, out long had) || had != ramps) && VehicleDeckNav.Shape(v) is { } shape && mod.Navigation.Set(shape))
                _open[v.Id] = ramps;
        }

        foreach (var id in _open.Keys.Where(id => !seen.Contains(id)).ToList())
        {
            _open.Remove(id);
            mod.Navigation.Remove(VehicleDeckNav.Key(id));
        }
    }
}
