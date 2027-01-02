using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// Which tank a <see cref="TankView.Slot"/> means (<see cref="FuelTank.Slot"/>).
/// </summary>
static class TankSlots
{
    /// <summary>
    /// The number of the built-in tank at <paramref name="slot"/> among the definition's (<see cref="VehicleDefinition.BuiltInTanks"/>); null: it is none
    /// of them.
    /// </summary>
    internal static int? BuiltIn(int slot) => slot <= FuelTank.BuiltInSlot(0) ? FuelTank.BuiltInSlot(0) - slot : null;

    /// <summary>
    /// What a command names the tank at <paramref name="slot"/> by (<see cref="SetFuelTap"/>): its slot's id or a built-in tank's key (null: the
    /// chassis' own, which has none).
    /// </summary>
    internal static string? Key(VehicleDefinition d, int slot) =>
        slot >= 0 ? d.FuelSlots[slot].Slot : BuiltIn(slot) is { } tank ? FuelTanks.BuiltInKey(tank) : null;
}
