using Meitou.Simulation.Items;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's inventories as the display gets them (<see cref="VehicleSnapshot.Stores"/>).
/// </summary>
static class VehicleStores
{
    internal static StoreView[] Of(Vehicle v, IReadOnlyDictionary<string, float> fuels, IReadOnlyDictionary<string, ComponentDefinition> components)
    {
        if (v.Destroyed) return [];

        return
        [
            .. v.Inventories.Select((grid, i) => View(VehicleInventories.Key(v.Id, i), grid, VehicleWeights.Held(grid, fuels, components), ammo: false)),
            .. v.AmmoStore is { } store ? [View(VehicleAmmo.Key(v.Id), store, store.ContentWeight(), ammo: true)] : Array.Empty<StoreView>(),
        ];
    }

    static StoreView View(string key, Inventory grid, float weight, bool ammo) =>
        new(key, ammo, grid.Width, grid.Height, grid.Items.Sum(i => i.Width * i.Height), weight);
}
