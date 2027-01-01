using Meitou.Data.Fcs;
using Meitou.Simulation.Items;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Fuel items (<see cref="VehicleFrameworkMod.Fuels"/>), and in the same way the water and carbon ones (<see cref="VehicleFrameworkMod.Supplies"/>):
/// each is worth its registered litres, whole. The charges of one that has several say nothing about them.
/// </summary>
internal static class FuelItems
{
    /// <summary>
    /// A new one of the game's own items of <paramref name="supply"/>: made by its item factory, else (no game data) with what its record says.
    /// </summary>
    public static ItemInstance Make(ItemFactory? factory, Supply supply = Supply.Fuel)
    {
        var (record, name, cells, weight) = supply switch
        {
            Supply.Water => (VehicleFrameworkMod.GameWater, "Water", 5, 10f),
            Supply.Carbon => (VehicleFrameworkMod.GameCarbon, "Carbon", 3, 2f),
            _ => (VehicleFrameworkMod.GameFuel, "Fuel", 3, 1f),
        };
        return factory?.Create(record) ?? new ItemInstance
        {
            Record = record, Name = name, Type = FcsRecordType.Item, Width = cells, Height = cells, StackLimit = 1, UnitWeight = weight, MaxCharges = 1,
        };
    }

    /// <summary>
    /// A unit of an older save, which kept its litres left in charges its record does not have now and a part-used one's mark, made an ordinary
    /// one: the engine takes saved charges as they are and prices the item by them. True when it changed.
    /// </summary>
    public static bool Settle(ItemInstance item)
    {
        float full = MathF.Max(item.MaxCharges, 1), charges = full > 1 ? MathF.Min(item.Charges, full) : full;
        if (item.Charges == charges && item.TagOf(VehicleFrameworkMod.Id).Length == 0) return false;

        item.Charges = charges;
        item.SetTag(VehicleFrameworkMod.Id, "");
        return true;
    }
}
