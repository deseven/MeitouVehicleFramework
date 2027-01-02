using System.Numerics;
using Meitou.Data.Gameplay.Combat;
using Meitou.Simulation.Items;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A worked station in one tick, as its targeting and its weapons see it: the world, who works it and where it stands. Reused: keep
/// nothing of it past the call.
/// </summary>
public class StationTick
{
    internal Vehicle Vehicle = null!;
    internal Combat.CombatSystem CombatSystem = null!;
    internal StationState State = null!;
    internal TurretGun? Gun;
    internal float ShotSpeed;
    internal float? TurnRate;
    /// <summary>
    /// The elevation the station's furthest-reaching weapon holds (<see cref="WeaponFacts.Elevation"/>; null: it aims along the line).
    /// </summary>
    internal float? Elevation;
    /// <summary>
    /// How far its weapons that fire at will reach (the furthest of them; 0: none does): the range its operator looks for targets in.
    /// </summary>
    internal float RangeAtWill;
    internal RngPurpose Rolls;
    VehicleWeapons? _owner;
    /// <summary>
    /// The weapon tick <see cref="CanBear"/> asks a weapon's <see cref="IVehicleWeapon.Takes"/> through: never the one a weapon works with.
    /// </summary>
    readonly WeaponTick _ask = new();

    /// <summary>
    /// The weapons' step this tick belongs to (its shells).
    /// </summary>
    internal VehicleWeapons? Owner => _owner;
    /// <summary>
    /// The stations of the same operator that share this one's target while it is chosen (<see cref="WeaponTargeting.Game"/>), this one
    /// first; null: this one alone.
    /// </summary>
    internal IReadOnlyList<StationTick>? Mates;

    public World World { get; private set; } = null!;
    /// <summary>
    /// The vehicle (<see cref="VehicleSystem.View"/> gives its state) and the station on it.
    /// </summary>
    public VehicleId VehicleId => Vehicle.Id;
    public WeaponStation Station { get; private set; } = null!;
    internal int Index { get; private set; }
    /// <summary>
    /// The operator: its slot in the character table and its id.
    /// </summary>
    public int Slot { get; private set; }
    public CharacterId Operator => State.Operator;
    internal CharacterCold Cold { get; private set; } = null!;
    /// <summary>
    /// The inventory of an operator whose seat has it load by hand (<see cref="SeatDefinition.LoadsWeapons"/>); null: nothing is taken from it.
    /// </summary>
    internal Inventory? Loader { get; private set; }
    /// <summary>
    /// Where the station stands in the world and the way it faces at rest (radians).
    /// </summary>
    public Vector3 Position { get; private set; }
    public float Yaw { get; private set; }
    /// <summary>
    /// The station's frame in the world, tilted as the vehicle is.
    /// </summary>
    public Matrix4x4 Frame { get; private set; }
    /// <summary>
    /// How far its armed weapons reach (the furthest of them).
    /// </summary>
    public float Range { get; internal set; }
    /// <summary>
    /// Whether a weapon of it fires at will (<see cref="WeaponSwitch.AtWill"/>; its operator takes targets of its own only then), and the target
    /// the player ordered it onto (-1: none).
    /// </summary>
    public bool AtWill => State.AtWill;
    public int Ordered => World.Characters.TryResolveNext(State.Ordered, out int slot) && World.Characters.Previous[slot].Alive ? slot : -1;
    /// <summary>
    /// The target it had last tick (none: none).
    /// </summary>
    public CharacterId Current => State.Target;

    internal StationTick Set(VehicleWeapons owner, World world, Combat.CombatSystem combat, Vehicle v, int index, int seat, int slot, CharacterCold cold, TurretGun? gun)
    {
        (_owner, World, CombatSystem, Vehicle, Index, Station, State, Slot, Cold, Gun) = (owner, world, combat, v, index, v.Definition.Stations[index], v.Stations[index], slot, cold, gun);
        Mates = null;
        Loader = v.Definition.Seats[seat].LoadsWeapons ? cold.Inventory : null;
        var body = Matrix4x4.CreateFromQuaternion(v.Rotation) * Matrix4x4.CreateTranslation(v.Position);
        Frame = WeaponAiming.Station(Station.Definition) * body;
        Position = Frame.Translation;
        Yaw = v.Yaw + Station.Definition.Yaw;
        return this;
    }

    /// <summary>
    /// Whether the character in slot <paramref name="target"/> is within <paramref name="range"/> of the operator by the game's range rule
    /// (its height over the target counted); within the station's range when none is given.
    /// </summary>
    public bool Reaches(int target, float? range = null)
    {
        var table = World.Characters;
        if ((uint)target >= (uint)table.HighWater) return false;

        var prev = table.Previous;
        float height = Combat.RangedFormulas.HeightFactor(prev[Slot].Position.Y, prev[target].Position.Y);
        return Combat.RangedFormulas.InRange(Vector3.DistanceSquared(prev[Slot].Position, prev[target].Position), range ?? Range, height);
    }

    /// <summary>
    /// Whether the player's switches let weapon <paramref name="index"/> shoot at the character in slot <paramref name="target"/>: armed, and
    /// firing at will or ordered onto that one.
    /// </summary>
    internal bool Allowed(int index, int target) => State.Weapons[index] is { Armed: true } weapon && (weapon.AtWill || target >= 0 && target == Ordered);

    /// <summary>
    /// Whether the station could bear on the character in slot <paramref name="target"/> now: one of its weapons may shoot at it by the
    /// player's switches (<see cref="WeaponSwitch"/>) and reaches it (<see cref="Reaches"/>, that weapon's range) and its carriage, settled on
    /// where that weapon would aim, points within that weapon's tolerance of it inside its limits (one of the game's turrets turns all round; a
    /// weapon that does not turn must already point at it). The question a target choice asks of a candidate; it does not turn the station.
    /// </summary>
    public bool CanBear(int target)
    {
        for (int k = 0; k < State.Weapons.Length; k++)
            if (CanBear(target, k)) return true;

        return false;
    }

    /// <summary>
    /// Whether weapon <paramref name="index"/> of the station could bear on the character in slot <paramref name="target"/> now (as
    /// <see cref="CanBear(int)"/> for one weapon): its switches allow it, it reaches it and not too near, its carriage settled on its aim points
    /// within its tolerance, and the weapon would take it (<see cref="IVehicleWeapon.Takes"/>).
    /// </summary>
    public bool CanBear(int target, int index)
    {
        var table = World.Characters;
        if ((uint)target >= (uint)table.HighWater || target == Slot || !table.Previous[target].Alive || (uint)index >= (uint)State.Weapons.Length || !Allowed(index, target))
            return false;

        var weapon = State.Weapons[index];
        if (!(weapon.Range > 0) || !Reaches(target, weapon.Range) || !Beyond(target, weapon.MinRange)) return false;

        var (muzzle, _) = Barrel(0);
        if (Combat.CombatSystem.GunAim(World, target, muzzle, ShotSpeed) is not { } aim || !Points(Pointed(aim, weapon.Elevation), weapon.Tolerance)) return false;

        return Station.Weapons[index].Weapon.Behaviour.Takes(_ask.Set(this, index, target), target);
    }

    /// <summary>
    /// Whether the character in slot <paramref name="target"/> stands at least <paramref name="least"/> units from the station, measured level.
    /// </summary>
    public bool Beyond(int target, float least)
    {
        if (!(least > 0)) return true;

        var at = World.Characters.Previous[target].Position;
        return new Vector2(at.X - Position.X, at.Z - Position.Z).LengthSquared() >= least * least;
    }

    /// <summary>
    /// The world point the station points at to aim at <paramref name="aim"/> (a world point): the point itself, or lofted at
    /// <paramref name="elevation"/> on its bearing (<see cref="WeaponAiming.Lofted"/>).
    /// </summary>
    internal Vector3 Pointed(Vector3 aim, float? elevation)
    {
        if (elevation is not { } up) return aim;

        Matrix4x4.Invert(Frame, out var back);
        return Vector3.Transform(WeaponAiming.Lofted(Station.Carriage, Vector3.Transform(aim, back), up), Frame);
    }

    /// <summary>
    /// How far weapon <paramref name="index"/> points off <paramref name="point"/> now (degrees), from its muzzle.
    /// </summary>
    internal float Off(int index, Vector3 point)
    {
        var (from, forward) = Barrel(index);
        return MathF.Acos(Math.Clamp(Vector3.Dot(forward, Vector3.Normalize(point - from)), -1, 1)) * (180 / MathF.PI);
    }

    /// <summary>
    /// Where <paramref name="shell"/> launched from <paramref name="from"/> at <paramref name="point"/> bursts: the point, or the first
    /// building in its way (a roof over it), as the shells themselves have it.
    /// </summary>
    public Vector3 Landing(ShellDefinition shell, Vector3 from, Vector3 point) =>
        World.SystemOf<VehicleSystem>()?.ShellCover?.Landing(World, shell, from, point) ?? point;

    /// <summary>
    /// Who stands round <paramref name="point"/>: the live hostiles not down within <paramref name="reach"/> (whom the operator takes for
    /// enemies, as the game's turret choice does: <c>CharacterFacts.RegardsEnemy</c>) that no building shelters from a burst there (as a shell's
    /// burst has it: <see cref="VehicleBlasts.Burst"/>), and the operator's own side within <paramref name="friendReach"/>, sheltered or not: its
    /// faction and the factions allied to it, whoever rides or stands on this vehicle, and the vehicle itself (its footprint). The question a
    /// weapon that hurts all round a point asks before it shoots there.
    /// </summary>
    public (int Hostiles, int Friends) Crowd(Vector3 point, float reach, float friendReach) => Crowd(point, point, reach, friendReach, int.MaxValue);

    /// <summary>
    /// <see cref="Crowd(Vector3, float, float)"/> with the shelter looked at from <paramref name="burst"/> (where a burst aimed at the point goes
    /// off: on a roof over it), the hostiles counted up to <paramref name="enough"/> and the look over at the first friend when that is given:
    /// what a yes-or-no question needs, with no more shelter tests than that.
    /// </summary>
    public (int Hostiles, int Friends) Crowd(Vector3 point, Vector3 burst, float reach, float friendReach, int enough)
    {
        var table = World.Characters;
        var cover = World.SystemOf<VehicleSystem>()?.ShellCover;
        bool quick = enough < int.MaxValue;
        int hostiles = 0, friends = CombatPicture.Gap(Vehicle, point) <= friendReach ? 1 : 0;
        float most = MathF.Max(reach, friendReach);
        for (int s = 0; s < table.HighWater && !(quick && friends > 0); s++)
        {
            var prev = table.Previous;
            if (!prev[s].Alive || s == Slot || table.Cold(s) is not { } cold) continue;

            float d2 = Vector3.DistanceSquared(prev[s].Position, point);
            if (d2 > most * most) continue;

            if (d2 <= friendReach * friendReach && OwnSide(cold, Relations)) friends++;
            else if (hostiles < enough && d2 <= reach * reach && Hostile(s, cold) && !Sheltered(cover, burst, prev[s].Position)) hostiles++;
        }

        return (hostiles, friends);
    }

    /// <summary>
    /// The game's relations between factions (none without its data).
    /// </summary>
    Meitou.Data.Gameplay.FactionRelations? Relations => World.SystemOf<VehicleSystem>()?.Data?.Relations;

    /// <summary>
    /// Whether the operator takes the live character in slot <paramref name="s"/>, not down, for an enemy (<see cref="Crowd(Vector3, float, float)"/>).
    /// </summary>
    bool Hostile(int s, CharacterCold cold) =>
        !Meitou.Simulation.Bodies.CharacterFacts.TargetDown(cold)
        && Meitou.Simulation.Bodies.CharacterFacts.RegardsEnemy(World, CombatSystem.Memory, Relations, Slot, Cold, s, cold);

    /// <summary>
    /// Whether a building of <paramref name="cover"/> shelters a character standing at <paramref name="feet"/> from a burst at
    /// <paramref name="point"/>.
    /// </summary>
    bool Sheltered(BuildingCover? cover, Vector3 point, Vector3 feet) =>
        cover?.Shelters(World, point, feet + new Vector3(0, BuildingCover.Chest, 0)) == true;

    /// <summary>
    /// Whether <paramref name="cold"/> is of the operator's own side (<see cref="Crowd"/>).
    /// </summary>
    bool OwnSide(CharacterCold cold, Meitou.Data.Gameplay.FactionRelations? relations) =>
        cold.Faction == Cold.Faction || relations?.IsAlly(Cold.Faction, cold.Faction) == true
        || (cold.Riding?.Vehicle ?? cold.Deck?.Vehicle) == Vehicle.Id;

    /// <summary>
    /// Whether the station, settled on <paramref name="aim"/> (a point of the world), points within <paramref name="tolerance"/> degrees of it.
    /// </summary>
    bool Points(Vector3 aim, float tolerance)
    {
        if (Gun is not null) return true;
        if (Station.Carriage is { } carriage)
        {
            Matrix4x4.Invert(Frame, out var back);
            return WeaponAiming.Bears(carriage, Vector3.Transform(aim, back), tolerance);
        }

        return Off(0, aim) <= tolerance;
    }

    /// <summary>
    /// Whether this station or one of its mates (<see cref="Mates"/>) could bear on <paramref name="target"/>.
    /// </summary>
    internal bool MatesBear(int target)
    {
        if (Mates is null) return CanBear(target);

        foreach (var mate in Mates)
            if (mate.CanBear(target)) return true;

        return false;
    }

    /// <summary>
    /// Whether this station or one of its mates fires at will.
    /// </summary>
    internal bool MatesAtWill => Mates is null ? AtWill : Mates.Any(m => m.AtWill);

    /// <summary>
    /// The game's turret's choice in the operator's name (the engine's <c>GunTarget</c>) from the mate that reaches furthest at will: its place,
    /// the way it faces and its range, keeping the current target while the game would. With <paramref name="bearable"/> only a candidate one of
    /// the mates can bear on is taken (the framework's engagement filter refuses the rest, <see cref="VehicleWeapons.Bearable"/>), so an
    /// unreachable target is dropped for one that can be shot. -1: none.
    /// </summary>
    internal int GameChoice(bool bearable)
    {
        var lead = this;
        if (Mates is not null)
            foreach (var mate in Mates)
                if (mate.RangeAtWill > lead.RangeAtWill) lead = mate;
        if (!(lead.RangeAtWill > 0)) return -1;

        if (bearable && _owner is null) return -1;
        if (bearable) _owner!.Bearing = this;
        try
        {
            return CombatSystem.GunTarget(World, Slot, lead.Position, lead.Yaw, lead.RangeAtWill, Current);
        }
        finally
        {
            if (_owner is not null) _owner.Bearing = null;
        }
    }

    /// <summary>
    /// The frame weapon <paramref name="index"/> lies in now, in the world: on the station's carriage, on its own, or fixed.
    /// </summary>
    internal Matrix4x4 WeaponFrame(int index) => WeaponAiming.Weapon(Station, index, State.Angles, Frame);

    /// <summary>
    /// Where weapon <paramref name="index"/>'s shots leave and the way they go (unit length), in the world.
    /// </summary>
    internal (Vector3 Muzzle, Vector3 Forward) Barrel(int index)
    {
        if (Gun is { } gun) return TurretRig.Barrel(gun, State.Angles, Position, Yaw);

        var frame = WeaponFrame(index);
        return (Vector3.Transform(Station.Weapons[index].Weapon.Muzzle, frame), Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, frame)));
    }
}

/// <summary>
/// Who has a station's place (<see cref="VehicleWeapons.Sitter"/>): its id (none: nobody), the character (null outside a world), whether it
/// acts there (<see cref="VehicleRiders.Acts"/>) and whether its seat has it load by hand (<see cref="SeatDefinition.LoadsWeapons"/>).
/// </summary>
internal readonly record struct StationSitter(CharacterId Id, CharacterCold? Cold, bool Acts, bool Loads)
{
    public static readonly StationSitter Nobody = new(CharacterId.None, null, false, false);
}
