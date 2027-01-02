namespace VehicleFramework.Vehicles;

/// <summary>
/// A weapon station as the display gets it (<see cref="VehicleSnapshot.Stations"/>): where its carriage stands (its turn and tilt, or the
/// turn of each part of one of the game's turrets; radians), whether somebody works it, whether it asks for electricity and gets none, whether
/// it has a target and bears on it, and the tick of each weapon's last shot (-1: none yet).
/// </summary>
public sealed record StationView(float[] Angles, bool Worked, bool Unpowered, bool Aiming, bool Bears, long[] Fired)
{
    /// <summary>
    /// Who works it, what it aims at and what the player ordered it onto (none: nobody, nothing).
    /// </summary>
    public CharacterId Operator { get; init; } = CharacterId.None;
    public CharacterId Target { get; init; } = CharacterId.None;
    public CharacterId Ordered { get; init; } = CharacterId.None;
    /// <summary>
    /// The shots each weapon has fired, in its weapons' order.
    /// </summary>
    public int[] Shots { get; init; } = [];
    /// <summary>
    /// How each weapon looks now, in its weapons' order (<see cref="IVehicleWeapon.Look"/>): its spin and whether it fires.
    /// </summary>
    public WeaponLook[] Looks { get; init; } = [];

    /// <summary>
    /// Its weapons now, in their order.
    /// </summary>
    public WeaponView[] Weapons { get; init; } = [];

    /// <summary>
    /// <paramref name="v"/>'s stations now. Who works one, its power and what its switches allow are found from the state, not the last tick's,
    /// so the paused game shows a switch or a load at once.
    /// </summary>
    internal static StationView[] Of(World? world, Vehicle v, bool night)
    {
        if (v.Stations.Length == 0) return [];

        bool[] without = world is null ? [.. v.Stations.Select(s => s.Unpowered)] : VehicleElectrics.Unpowered(world, v, night);
        return [.. v.Stations.Select((_, i) => Of(world, v, i, without[i]))];
    }

    static StationView Of(World? world, Vehicle v, int index, bool unpowered)
    {
        var state = v.Stations[index];
        var station = v.Definition.Stations[index];
        var sitter = VehicleWeapons.Sitter(world, v, index);
        bool worked = !v.Destroyed && state.Armed && !unpowered && sitter.Acts;
        var target = worked && (state.AtWill || state.Target == state.Ordered) ? state.Target : CharacterId.None;
        bool bears = !target.IsNone && state.Weapons.Any(w => w.Armed && w.Bears);
        return new([.. state.Angles], worked, unpowered, !target.IsNone, bears, [.. state.Weapons.Select(w => w.FiredTick)])
        {
            Operator = worked ? sitter.Id : CharacterId.None,
            Target = target,
            Ordered = state.Ordered,
            Shots = [.. state.Weapons.Select(w => w.Shots)],
            Looks = [.. state.Weapons.Select((w, k) => station.Weapons[k].Weapon.Behaviour.Look(w.Memory))],
            Weapons = [.. state.Weapons.Select((_, k) => WeaponView.Of(world, v, index, k, unpowered))],
        };
    }
}

/// <summary>
/// A weapon of a station as the display gets it: the player's switches, whether it could fire now or what keeps it from it, and its ammunition
/// in shots, all kinds it takes together: in the vehicle's ammo store (shared by every weapon that takes them) and, where its operator's
/// seat has it load by hand (<see cref="SeatDefinition.LoadsWeapons"/>), what its operator carries (-1: it needs none, or its operator loads nothing).
/// </summary>
public readonly record struct WeaponView(bool Armed, bool AtWill, WeaponStatus Status, int Stored, int Carried)
{
    /// <summary>
    /// Weapon <paramref name="index"/> of <paramref name="v"/>'s station <paramref name="station"/> now (<paramref name="unpowered"/>: the
    /// station asks for electricity and gets none).
    /// </summary>
    internal static WeaponView Of(World? world, Vehicle v, int station, int index, bool unpowered)
    {
        var state = v.Stations[station].Weapons[index];
        var kinds = v.Definition.Stations[station].Weapons[index].Weapon.Ammo;
        return new(state.Armed, state.AtWill, VehicleWeapons.Status(world, v, station, index, unpowered),
            kinds.Count == 0 ? -1 : VehicleAmmo.Count(v.AmmoStore, kinds), VehicleWeapons.Carried(world, v, station, index));
    }
}
