using Meitou.Simulation.Bodies;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Questions about one station, asked by the step, the orders, the saves and the display alike, and answered from what is kept of it, so they
/// hold before a loaded vehicle's first tick too: who works it, whom it is ordered onto, what it draws, whether it has ammunition and what
/// keeps a weapon from firing.
/// </summary>
internal sealed partial class VehicleWeapons
{
    /// <summary>
    /// The seat whose rider works station <paramref name="index"/> of <paramref name="v"/> now (-1: nobody): its seat's rider, or
    /// whoever drives, acting there (not <see cref="Vehicle.Passive"/>).
    /// </summary>
    public static int Seat(Vehicle v, int index)
    {
        int seat = v.Definition.Stations[index].Seat;
        if (seat >= 0) return seat < v.Riders.Length && !v.Riders[seat].IsNone && !v.Passive[seat] ? seat : -1;

        for (int s = 0; s < v.Riders.Length; s++)
            if (v.Steers(s)) return s;

        return -1;
    }

    /// <summary>
    /// Whether the rider of <paramref name="seat"/> is station <paramref name="index"/>'s operator: its seat's, or the driver's while it drives.
    /// </summary>
    static bool Operates(Vehicle v, int index, int seat)
    {
        int own = v.Definition.Stations[index].Seat;
        return own >= 0 ? own == seat && seat < v.Riders.Length && !v.Riders[seat].IsNone && !v.Passive[seat] : v.Steers(seat);
    }

    /// <summary>
    /// Whether the rider of <paramref name="seat"/> is the operator of a station with an armed weapon.
    /// </summary>
    static bool Gunner(Vehicle v, int seat)
    {
        for (int i = 0; i < v.Stations.Length; i++)
            if (v.Stations[i].Armed && Operates(v, i, seat)) return true;

        return false;
    }

    /// <summary>
    /// Who has station <paramref name="index"/>'s place, acting there or not: its seat's rider, or whoever drives, else one in a seat that
    /// drives who can't. Known before a loaded vehicle's riders are seated too (<see cref="Vehicle.Waiting"/>).
    /// </summary>
    public static StationSitter Sitter(World? world, Vehicle v, int index)
    {
        int seat = v.Definition.Stations[index].Seat;
        if (seat >= 0) return SitterOf(world, v, seat);

        var found = StationSitter.Nobody;
        for (int s = 0; s < v.Riders.Length; s++)
        {
            if (!v.Definition.Drives(s) || SitterOf(world, v, s) is not { Id.IsNone: false } sitter) continue;
            if (sitter.Acts) return sitter;
            if (found.Id.IsNone) found = sitter;
        }

        return found;
    }

    static StationSitter SitterOf(World? world, Vehicle v, int seat)
    {
        var loaded = v.Waiting;
        if (seat >= (loaded?.Length ?? v.Riders.Length)) return StationSitter.Nobody;

        var id = loaded is null ? v.Riders[seat] : world?.LastingIds.Find(loaded[seat]) ?? CharacterId.None;
        if (id.IsNone) return StationSitter.Nobody;

        var cold = world is not null && world.Characters.TryResolveNext(id, out int slot) ? world.Characters.Cold(slot) : null;
        bool acts = loaded is null ? !v.Passive[seat] : cold is not null && VehicleRiders.Acts(cold);
        return new StationSitter(id, cold, acts, v.Definition.Seats[seat].LoadsWeapons);
    }

    /// <summary>
    /// The player's attack order to the rider of <paramref name="seat"/>: every station it works with a weapon on it is ordered onto
    /// <paramref name="target"/> (none: the order is taken back). Whether it has an armed weapon to follow it with (serial phases).
    /// </summary>
    public static bool Order(World world, Vehicle v, int seat, CharacterId target)
    {
        bool gunner = Gunner(v, seat);
        for (int i = 0; i < v.Stations.Length; i++)
            if (v.Stations[i].Weapons.Length > 0 && Operates(v, i, seat)) v.Stations[i].Ordered = gunner ? target : CharacterId.None;

        if (gunner) Lasting(world, target);
        return gunner;
    }

    /// <summary>
    /// The player's attack order to whoever drives <paramref name="v"/>: every one of its operators, and of those on what it tows, is ordered onto
    /// <paramref name="target"/> (none: their orders are taken back). Whether any of them has an armed weapon to follow it with (serial phases).
    /// </summary>
    public static bool Order(World world, Vehicle v, CharacterId target)
    {
        bool any = false;
        for (var m = v; m is not null; m = m.Towing)
            for (int seat = 0; seat < m.Riders.Length; seat++) any |= Order(world, m, seat, target);

        return any;
    }

    /// <summary>
    /// Sets a player's switch of a weapon (<see cref="SetWeaponSwitch"/>); false when there is no such weapon.
    /// </summary>
    public static bool Set(Vehicle v, SetWeaponSwitch order)
    {
        if (Array.Find(v.Stations, s => s.Id == order.Station) is not { } state || (uint)order.Weapon >= (uint)state.Weapons.Length) return false;

        var weapon = state.Weapons[order.Weapon];
        if (order.Switch == WeaponSwitch.Armed) weapon.Armed = order.On;
        else weapon.AtWill = order.On;
        return true;
    }

    /// <summary>
    /// Drops the order of station <paramref name="index"/> once its target is gone, dead or down, or nobody with an armed weapon sits at its place.
    /// </summary>
    static void DropOrder(World world, Vehicle v, int index)
    {
        var state = v.Stations[index];
        if (state.Ordered.IsNone) return;

        var table = world.Characters;
        bool gone = !table.TryResolveNext(state.Ordered, out int slot) || !table.Previous[slot].Alive
            || CharacterFacts.TargetDown(table.Cold(slot));
        if (gone || !Gunner(v, Seat(v, index))) state.Ordered = CharacterId.None;
    }

    /// <summary>
    /// The electricity station <paramref name="index"/> asks for now (units): its armed weapons' draw while somebody works it.
    /// </summary>
    public static float Asks(Vehicle v, int index) => Seat(v, index) >= 0 ? Draw(v, index) : 0;

    /// <summary>
    /// What station <paramref name="index"/>'s armed weapons draw together, worked or not (units).
    /// </summary>
    public static float Draw(Vehicle v, int index)
    {
        float draw = 0;
        var (weapons, states) = (v.Definition.Stations[index].Weapons, v.Stations[index].Weapons);
        for (int k = 0; k < states.Length; k++)
            if (states[k].Armed) draw += weapons[k].Weapon.Draw;

        return draw;
    }

    /// <summary>
    /// Whether station <paramref name="index"/> is worked now: it has an armed weapon, an operator who acts and the electricity it draws.
    /// </summary>
    public static bool Works(Vehicle v, int index) =>
        !v.Destroyed && v.Stations[index] is { Unpowered: false, Armed: true } && Seat(v, index) >= 0;

    /// <summary>
    /// The least range among <paramref name="v"/>'s worked stations that could shoot (infinite: none): the distance its weapons all reach from.
    /// </summary>
    public static float Reach(Vehicle v)
    {
        float least = float.PositiveInfinity;
        for (int i = 0; i < v.Stations.Length; i++)
            if (Works(v, i) && v.Stations[i] is { Ready: true, Range: > 0 } state) least = MathF.Min(least, state.Range);

        return least;
    }

    /// <summary>
    /// The shots the operator of station <paramref name="index"/> carries for its weapon <paramref name="weapon"/>; -1: the weapon needs none,
    /// its operator's seat loads nothing (<see cref="SeatDefinition.LoadsWeapons"/>) or nobody sits there.
    /// </summary>
    public static int Carried(World? world, Vehicle v, int index, int weapon)
    {
        var station = v.Definition.Stations[index];
        var kinds = station.Weapons[weapon].Weapon.Ammo;
        if (kinds.Count == 0 || Sitter(world, v, index) is not { Loads: true, Cold: { } cold }) return -1;

        return VehicleAmmo.Carried(cold.Inventory, kinds);
    }

    /// <summary>
    /// Whether weapon <paramref name="weapon"/> of station <paramref name="index"/> has ammunition or needs none: loaded
    /// (<see cref="WeaponLook.Loads"/>), in the ammo store or carried by the operator who loads it. Found from what is saved, so it is right
    /// before a loaded vehicle's first tick too.
    /// </summary>
    public static bool Fed(World? world, Vehicle v, int index, int weapon)
    {
        var definition = v.Definition.Stations[index].Weapons[weapon].Weapon;
        return definition.Ammo.Count == 0 || definition.Behaviour.Look(v.Stations[index].Weapons[weapon].Memory).Loads > 0
            || HasMore(world, v, index, weapon);
    }

    /// <summary>
    /// Whether there is ammunition for the weapon to take, beside what it has loaded (<see cref="VehicleCheat.FreeAmmo"/>: always).
    /// </summary>
    static bool HasMore(World? world, Vehicle v, int index, int weapon) =>
        v.Cheats.Contains(VehicleCheat.FreeAmmo) || VehicleAmmo.Count(v.AmmoStore, v.Definition.Stations[index].Weapons[weapon].Weapon.Ammo) > 0
        || Carried(world, v, index, weapon) > 0;

    /// <summary>
    /// Whether weapon <paramref name="weapon"/> of station <paramref name="index"/> could fire, else the first thing that keeps it from it
    /// (<paramref name="unpowered"/>: the station asks for electricity and gets none).
    /// </summary>
    public static WeaponStatus Status(World? world, Vehicle v, int index, int weapon, bool unpowered)
    {
        if (!v.Stations[index].Weapons[weapon].Armed) return WeaponStatus.Disarmed;

        var sitter = Sitter(world, v, index);
        if (sitter.Id.IsNone) return WeaponStatus.NoOperator;
        if (!sitter.Acts) return WeaponStatus.OperatorDown;
        if (unpowered) return WeaponStatus.NoPower;
        if (!Fed(world, v, index, weapon)) return WeaponStatus.NoAmmo;

        return Loading(world, v, index, weapon) ? WeaponStatus.Reloading : WeaponStatus.Ready;
    }

    /// <summary>
    /// Whether a weapon with ammunition is being loaded (<see cref="WeaponLook.Loading"/>, with something left to load), or said at its last
    /// tick that it was not ready.
    /// </summary>
    static bool Loading(World? world, Vehicle v, int index, int weapon)
    {
        var state = v.Stations[index].Weapons[weapon];
        var definition = v.Definition.Stations[index].Weapons[weapon].Weapon;
        return state.Unready || definition.Behaviour.Look(state.Memory).Loading && (definition.Ammo.Count == 0 || HasMore(world, v, index, weapon));
    }
}
