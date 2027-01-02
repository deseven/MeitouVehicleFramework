using System.Numerics;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Gameplay.Combat;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The vehicles' weapons, once a tick after the bodies have moved: each station (<see cref="WeaponStation"/>) finds who works it, takes a
/// target (<see cref="IWeaponTargeting"/>), turns its carriage toward it and lets its weapons work (<see cref="IVehicleWeapon"/>). The
/// engine's own turret step has no part in it: a station's operator is a gunner to the game through <c>CharacterCold.ModGun</c>, and its
/// shots are the engine's bolts in the operator's name (<see cref="WeaponTick.Shoot"/>).
/// </summary>
internal sealed partial class VehicleWeapons(RngPurpose rolls, VehicleShells shells)
{
    /// <summary>
    /// The prefix of the gunner key a station's operator carries; no turret of the game has it.
    /// </summary>
    const string GunKey = "vehicle-weapon:";
    /// <summary>
    /// How fast a carriage with no target goes back to its rest, of its turn rate.
    /// </summary>
    const float RestRate = 0.5f;

    /// <summary>
    /// What <see cref="Step"/> keeps of each station while it steps a vehicle: its tick and its target (<see cref="Unworked"/>,
    /// <see cref="Pending"/>, else a slot or -1); and the stations sharing a choice.
    /// </summary>
    const int Unworked = -3, Pending = -2;

    readonly List<StationTick> _ticks = [];
    int[] _picked = [];
    readonly List<StationTick> _mates = [];
    readonly WeaponTick _weapon = new();
    /// <summary>
    /// The shells in flight, which a weapon's <see cref="WeaponTick.Launch"/> adds to.
    /// </summary>
    internal VehicleShells Shells => shells;
    /// <summary>
    /// The station whose operator's game choice takes only targets one of its mates can bear on, while that choice runs (null: none).
    /// </summary>
    internal StationTick? Bearing;
    /// <summary>
    /// The operators paid their aiming XP this tick: one who works several stations earns it once.
    /// </summary>
    readonly List<int> _paid = [];
    long _paidTick = -1;

    /// <summary>
    /// One tick of <paramref name="v"/>'s stations: each finds who works it and what its weapons say of themselves, then each takes its
    /// target (<see cref="Pick"/>), and then each aims and its weapons work.
    /// </summary>
    public void Step(World world, Vehicle v)
    {
        Clear(world, v);
        var combat = world.SystemOf<Combat.CombatSystem>();
        ReleaseDropped(world, combat, v);
        Sized(v.Stations.Length);
        for (int i = 0; i < v.Stations.Length; i++)
        {
            DropOrder(world, v, i);
            int seat = combat is null || !Works(v, i) ? -1 : Seat(v, i);
            if (seat < 0 || !world.Characters.TryResolveNext(v.Riders[seat], out int slot) || world.Characters.Cold(slot) is not { } cold)
            {
                _picked[i] = Unworked;
                Idle(world, combat, v, i);
                continue;
            }

            _picked[i] = Pending;
            Ready(world, combat!, v, i, seat, slot, cold);
        }

        for (int i = 0; i < v.Stations.Length; i++)
            if (_picked[i] == Pending) Pick(v, i);

        for (int i = 0; i < v.Stations.Length; i++)
            if (_picked[i] != Unworked) Fire(v, i);
    }

    /// <summary>
    /// Gives the step's lists room for <paramref name="count"/> stations.
    /// </summary>
    void Sized(int count)
    {
        while (_ticks.Count < count) _ticks.Add(new StationTick());
        if (_picked.Length < count) _picked = new int[count];
    }

    /// <summary>
    /// The shooters of stations that went with a refit (<see cref="Vehicle.Unalerted"/>) leave their targets' engaged lists.
    /// </summary>
    static void ReleaseDropped(World world, Combat.CombatSystem? combat, Vehicle v)
    {
        if (v.Unalerted.Count == 0) return;

        foreach (var (target, by) in v.Unalerted)
            if (combat is not null && world.Characters.TryResolveNext(by, out int shooter)) combat.ModShotOver(world, shooter, target);

        v.Unalerted.Clear();
    }

    /// <summary>
    /// <paramref name="v"/> leaves the world (removed): its stations' shooters leave their targets' engaged lists.
    /// </summary>
    public static void Forget(World world, Vehicle v)
    {
        var combat = world.SystemOf<Combat.CombatSystem>();
        ReleaseDropped(world, combat, v);
        foreach (var state in v.Stations) Release(world, combat, state);
    }

    /// <summary>
    /// A station nobody works: no target, its shooter off its last target's engaged list, its carriage eased back to its rest.
    /// </summary>
    static void Idle(World world, Combat.CombatSystem? combat, Vehicle v, int index)
    {
        var state = v.Stations[index];
        Release(world, combat, state);
        (state.Worked, state.Operator, state.Target, state.Aim, state.Bears) = (false, CharacterId.None, CharacterId.None, null, false);
        foreach (var weapon in state.Weapons) (weapon.Bears, weapon.Unready) = (false, false);
        var station = v.Definition.Stations[index];
        for (int k = 0; k < station.Weapons.Count && k < state.Weapons.Length; k++)
            station.Weapons[k].Weapon.Behaviour.Unworked(state.Weapons[k].Memory, world.TickSeconds);
        if (station.Carriage is { } carriage && Sized(state, 2))
            WeaponAiming.Rest(carriage, ref state.Angles[0], ref state.Angles[1], carriage.TurnRate * RestRate * world.TickSeconds);
    }

    static void Release(World world, Combat.CombatSystem? combat, StationState state)
    {
        if (!state.Alerted.IsNone && combat is not null && world.Characters.TryResolveNext(state.AlertedBy, out int shooter))
            combat.ModShotOver(world, shooter, state.Alerted);

        (state.Alerted, state.AlertedBy) = (CharacterId.None, CharacterId.None);
    }

    /// <summary>
    /// A worked station before it takes its target: its operator a gunner, its tick (<see cref="StationTick"/>) set and what its weapons say
    /// of themselves.
    /// </summary>
    void Ready(World world, Combat.CombatSystem combat, Vehicle v, int index, int seat, int slot, CharacterCold cold)
    {
        var station = v.Definition.Stations[index];
        var state = v.Stations[index];
        (state.Worked, state.Operator) = (true, world.Characters.IdOf(slot));
        cold.ModGun = GunKey + v.Id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        cold.UseSkill(StatsEnumerated.Turrets, world.Tick);

        var gun = station.Building is { } building ? combat.TurretGuns?.Get(building) : null;
        Sized(state, gun?.Parts.Count ?? (station.Carriage is null ? 0 : 2));
        var tick = _ticks[index].Set(this, world, combat, v, index, seat, slot, cold, gun);
        tick.Rolls = rolls;
        Facts(tick, station, state);
    }

    /// <summary>
    /// Station <paramref name="index"/>'s target this tick, with every station that shares it: one with a targeting of its own chooses alone,
    /// and the stations of one operator on the game's choice (<see cref="WeaponTargeting.Game"/>) share one target, chosen for them all
    /// (<see cref="StationTick.Mates"/>): an operator aims at one thing at a time. A station with no weapon that fires at will takes no target
    /// but the one it is ordered onto.
    /// </summary>
    void Pick(Vehicle v, int index)
    {
        var tick = _ticks[index];
        var station = v.Definition.Stations[index];
        if (!OnGameChoice(station.Definition))
        {
            _picked[index] = tick.AtWill ? station.Definition.Targeting!.Choose(tick) : tick.Ordered;
            return;
        }

        _mates.Clear();
        for (int j = index; j < v.Stations.Length; j++)
            if (_picked[j] == Pending && _ticks[j].Slot == tick.Slot && OnGameChoice(v.Definition.Stations[j].Definition)) _mates.Add(_ticks[j]);

        tick.Mates = _mates;
        int target = WeaponTargeting.Game.Choose(tick);
        tick.Mates = null;
        for (int j = index; j < v.Stations.Length; j++)
            if (_mates.Contains(_ticks[j])) _picked[j] = _ticks[j].AtWill || target == _ticks[j].Ordered ? target : -1;
    }

    static bool OnGameChoice(WeaponStationDefinition station) => station.Targeting is null || ReferenceEquals(station.Targeting, WeaponTargeting.Game);

    /// <summary>
    /// A worked station takes its picked target, turns toward it and lets its armed weapons work, each with the target only if it may shoot at
    /// it (<see cref="StationTick.Allowed"/>); a disarmed one rests.
    /// </summary>
    void Fire(Vehicle v, int index)
    {
        var tick = _ticks[index];
        var station = v.Definition.Stations[index];
        var state = v.Stations[index];
        int target = Take(tick, state, _picked[index]);
        if (Aim(tick, station, state, target)) Pay(tick.World, tick.CombatSystem, tick.Slot);
        for (int k = 0; k < station.Weapons.Count; k++)
        {
            var behaviour = station.Weapons[k].Weapon.Behaviour;
            if (state.Weapons[k].Armed) behaviour.Work(_weapon.Set(tick, k, tick.Allowed(k, target) ? target : -1));
            else behaviour.Unworked(state.Weapons[k].Memory, tick.World.TickSeconds);
        }
    }

    /// <summary>
    /// The station's target this tick (-1: none): <paramref name="target"/>, if it is a live character other than the operator. A new target
    /// is given its lasting id, and the shooter leaves the engaged list of the one it aimed at before.
    /// </summary>
    static int Take(StationTick tick, StationState state, int target)
    {
        var world = tick.World;
        var table = world.Characters;
        if (target >= 0 && ((uint)target >= (uint)table.HighWater || !table.Previous[target].Alive || target == tick.Slot)) target = -1;

        var targetId = target >= 0 ? table.IdOf(target) : CharacterId.None;
        if (state.Alerted != targetId || state.AlertedBy != state.Operator) Release(world, tick.CombatSystem, state);
        if (targetId != state.Target) Lasting(world, targetId);
        state.Target = targetId;
        return target;
    }

    /// <summary>
    /// The engine's ask of a target choice under way for a station's operator (<see cref="StationTick.GameChoice"/>, serial): whether one of
    /// its mates can bear on the candidate (<see cref="StationTick.CanBear"/>); null for any other ask.
    /// </summary>
    internal bool? Bearable(World world, in Combat.EngageAsk ask)
    {
        if (Bearing is not { } tick || ask.Kind != Combat.EngageKind.Choice || ask.Attacker != tick.Operator) return null;

        return world.Characters.TryResolveNext(ask.Target, out int slot) && tick.MatesBear(slot);
    }

    /// <summary>
    /// Gives <paramref name="state"/> its <paramref name="count"/> angles, at rest, when it has another number. True.
    /// </summary>
    static bool Sized(StationState state, int count)
    {
        if (state.Angles.Length != count) state.Angles = new float[count];
        return true;
    }

    /// <summary>
    /// What the station's armed weapons say of themselves: each its reach, tolerance, elevation and least range, the station's range the
    /// furthest (its shot speed and elevation that weapon's), ready when one is.
    /// </summary>
    void Facts(StationTick tick, WeaponStation station, StationState state)
    {
        (state.Range, state.Ready) = (0, false);
        (tick.ShotSpeed, tick.TurnRate, tick.Elevation, tick.RangeAtWill) = (0, null, null, 0);
        for (int k = 0; k < station.Weapons.Count; k++)
        {
            var weapon = state.Weapons[k];
            weapon.Unready = false;
            if (!weapon.Armed) continue;

            var facts = station.Weapons[k].Weapon.Behaviour.Facts(_weapon.Set(tick, k, -1));
            (weapon.Range, weapon.Tolerance, weapon.Elevation, weapon.MinRange) = (facts.Range, facts.Tolerance, facts.Elevation, facts.MinRange);
            weapon.Unready = !facts.Ready && Fed(tick.World, tick.Vehicle, tick.Index, k);
            state.Ready |= facts.Ready;
            if (weapon.AtWill) tick.RangeAtWill = MathF.Max(tick.RangeAtWill, facts.Range);
            if (facts.Range <= state.Range) continue;

            (state.Range, tick.ShotSpeed, tick.TurnRate, tick.Elevation) = (facts.Range, facts.ShotSpeed, facts.TurnRate, facts.Elevation);
        }

        tick.Range = state.Range;
    }

    /// <summary>
    /// Turns the station toward <paramref name="target"/> (-1: back to its rest) and finds which weapons bear: the station within a weapon's
    /// tolerance of the led aim point (a lofted weapon's: its elevation on the point's bearing, <see cref="StationTick.Pointed"/>) and the target
    /// within that weapon's reach, by the game's range rule from the operator's place, and beyond its least range; one that may not shoot at it
    /// (<see cref="StationTick.Allowed"/>) does not. Whether the target is within the station's range (the operator's XP, as a turret's gunner
    /// earns it).
    /// </summary>
    static bool Aim(StationTick tick, WeaponStation station, StationState state, int target)
    {
        (state.Aim, state.Bears) = (null, false);
        foreach (var weapon in state.Weapons) weapon.Bears = false;
        var carriage = station.Carriage;
        if (target < 0)
        {
            float rest = (tick.TurnRate ?? carriage?.TurnRate ?? 0) * RestRate * tick.World.TickSeconds;
            if (carriage is not null) WeaponAiming.Rest(carriage, ref state.Angles[0], ref state.Angles[1], rest);
            return false;
        }

        var (muzzle, _) = tick.Barrel(0);
        if (Combat.CombatSystem.GunAim(tick.World, target, muzzle, tick.ShotSpeed) is not { } aim) return false;

        state.Aim = aim;
        float off = Turn(tick, carriage, state, tick.Pointed(aim, tick.Elevation));
        for (int k = 0; k < state.Weapons.Length; k++)
        {
            if (!tick.Allowed(k, target)) continue;

            var weapon = state.Weapons[k];
            float own = weapon.Elevation == tick.Elevation ? off : tick.Off(k, tick.Pointed(aim, weapon.Elevation));
            weapon.Bears = own <= weapon.Tolerance && tick.Reaches(target, weapon.Range) && tick.Beyond(target, weapon.MinRange);
            state.Bears |= weapon.Bears;
        }

        return tick.Reaches(target, state.Range);
    }

    /// <summary>
    /// Turns the station's carriage toward <paramref name="aim"/> by a tick's turn; how far it points off it then (degrees).
    /// </summary>
    static float Turn(StationTick tick, CarriageDefinition? carriage, StationState state, Vector3 aim)
    {
        float dt = tick.World.TickSeconds;
        if (tick.Gun is { } gun)
        {
            float rate = tick.TurnRate ?? 0;
            return rate > 0 && gun.Parts.Count > 0 ? TurretRig.Turn(gun.Parts, state.Angles, tick.Position, tick.Yaw, gun.Scale, aim, rate * dt) : 0;
        }

        if (carriage is not null)
        {
            Matrix4x4.Invert(tick.Frame, out var back);
            return WeaponAiming.Turn(carriage, Vector3.Transform(aim, back), ref state.Angles[0], ref state.Angles[1], (tick.TurnRate ?? carriage.TurnRate) * dt);
        }

        return tick.Off(0, aim);
    }

    void Pay(World world, Combat.CombatSystem combat, int slot)
    {
        if (_paidTick != world.Tick)
        {
            _paid.Clear();
            _paidTick = world.Tick;
        }

        if (_paid.Contains(slot)) return;

        _paid.Add(slot);
        combat.GunXp(world, slot, world.TickSeconds, reloading: false);
    }

    /// <summary>
    /// A rider who left a vehicle works none of its stations any more.
    /// </summary>
    public static void Left(CharacterCold cold)
    {
        if (cold.ModGun is { } key && key.StartsWith(GunKey, StringComparison.Ordinal)) cold.ModGun = null;
    }

    /// <summary>
    /// A tick's start for <paramref name="v"/>: its riders are gunners only while they work a station this tick.
    /// </summary>
    public static void Clear(World world, Vehicle v)
    {
        foreach (var rider in v.Riders)
            if (!rider.IsNone && world.Characters.TryResolveNext(rider, out int slot) && world.Characters.Cold(slot) is { } cold) Left(cold);
    }
}
