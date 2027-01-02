namespace VehicleFramework.Vehicles;

/// <summary>
/// The player's switches of a weapon (<see cref="SetWeaponSwitch"/>), both on by default.
/// </summary>
public enum WeaponSwitch : byte
{
    /// <summary>
    /// Off, the weapon is out of use: it neither aims nor fires and draws no electricity, and a seat with no other weapon to work is an
    /// ordinary seat.
    /// </summary>
    Armed,
    /// <summary>
    /// Its operator takes targets of its own; off, only the one it is ordered to.
    /// </summary>
    AtWill,
}

/// <summary>
/// Whether a weapon could fire now, else the first thing that keeps it from it (<see cref="WeaponView.Status"/>).
/// </summary>
public enum WeaponStatus : byte
{
    Ready,
    /// <summary>
    /// It has ammunition and is being loaded, or is not ready for another reason of its own.
    /// </summary>
    Reloading,
    Disarmed,
    NoOperator,
    /// <summary>
    /// Somebody sits at its place who can't act (down, or an animal).
    /// </summary>
    OperatorDown,
    NoPower,
    NoAmmo,
}
