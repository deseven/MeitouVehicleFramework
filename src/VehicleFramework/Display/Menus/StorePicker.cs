using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The inventories of <paramref name="vehicle"/> to pick from (<see cref="VehicleSnapshot.Stores"/>): its storage's grids, numbered when there
/// are several, and its ammo store; how full each is and what it weighs in its tooltip. It goes when the vehicle is gone or a wreck.
/// </summary>
sealed class StorePicker(VehicleId vehicle) : IPicker
{
    public PickerContent? Content(PickerView view)
    {
        if (view.Vehicle(vehicle) is not { Destroyed: false, Stores.Length: > 0 } v) return null;

        return new PickerContent(Texts.Tr("Inventory"),
        [
            new PickerGroup("", [.. v.Stores.Zip(InventoryTab.Names(v.Stores), (s, name) => new PickerItem(s.Key, name) { Container = s.Key, Tip = Tip(s) })]),
        ]);
    }

    static string Tip(StoreView store) => Texts.Tr("{1} of {2} cells taken, {3} kg", store.Taken, store.Cells, InventoryTab.Kilograms(store));
}
