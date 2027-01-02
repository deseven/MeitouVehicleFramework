namespace VehicleFramework.Vehicles;

/// <summary>
/// A station as a vehicle has it (<see cref="VehicleDefinition.Stations"/>): its definition in the vehicle's space, its id among the
/// vehicle's stations, its operator's seat among the vehicle's and the weapons that stand on it now.
/// </summary>
/// <param name="Id">Its id in the vehicle: its definition's, after its component's slot and a '/' for a component's.</param>
/// <param name="Definition">The station, placed in the vehicle's space.</param>
/// <param name="Seat">Its operator's seat among the vehicle's seats; -1: the driver.</param>
/// <param name="Weapons">The weapons on it, in its places' order (an empty place has none).</param>
public sealed record WeaponStation(string Id, WeaponStationDefinition Definition, int Seat, IReadOnlyList<MountedWeapon> Weapons)
{
    /// <summary>
    /// The carriage that aims it: its own, else its one weapon's (null: it does not turn, or it is one of the game's turrets).
    /// </summary>
    public CarriageDefinition? Carriage => Definition.Carriage ?? (Weapons.Count == 1 ? Weapons[0].Weapon.Carriage : null);

    /// <summary>
    /// The game's turret it is (a plain mount with such a weapon), else null.
    /// </summary>
    public string? Building => Definition.Carriage is null && Weapons.Count == 1 ? Weapons[0].Weapon.Building : null;

    /// <summary>
    /// The electricity it asks for while it is worked with every weapon armed.
    /// </summary>
    public float Draw => Weapons.Sum(w => w.Weapon.Draw);
}

/// <summary>
/// A weapon on a station (<see cref="WeaponStation.Weapons"/>): what it is, its place there, and the vehicle's slot it is installed in
/// (empty: built in).
/// </summary>
public sealed record MountedWeapon(WeaponDefinition Weapon, WeaponPlace Place, int Index, string Slot = "");
