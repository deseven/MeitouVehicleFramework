using System.Numerics;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Gameplay.Combat;

namespace VehicleFramework.Vehicles;

/// <summary>
/// One weapon of a worked station in one tick (<see cref="IVehicleWeapon"/>): where it points, what its station aims at, its own numbers
/// and what it may do. Reused: keep nothing of it past the call.
/// </summary>
public sealed class WeaponTick
{
    /// <summary>
    /// The salt of a weapon's rolls among the operator's.
    /// </summary>
    const ulong Salt = 0x5745_4150_4F4EUL;

    StationTick _station = null!;
    int _index;

    public StationTick Station => _station;
    public World World => _station.World;
    /// <summary>
    /// What it is, and its place on the station.
    /// </summary>
    public MountedWeapon Weapon => _station.Station.Weapons[_index];
    /// <summary>
    /// Its number among its station's weapons (from 0), and how many those are.
    /// </summary>
    public int Index => _index;
    public int Count => _station.Station.Weapons.Count;
    /// <summary>
    /// The game's turret it is (<see cref="WeaponDefinition.Building"/>), as the game's data has it; null for any other weapon.
    /// </summary>
    public TurretGun? Turret => _station.Gun;
    /// <summary>
    /// The seconds this tick lasts.
    /// </summary>
    public float Seconds => World.TickSeconds;
    /// <summary>
    /// The operator's slot in the character table.
    /// </summary>
    public int Operator => _station.Slot;
    /// <summary>
    /// The slot of the character its station aims at (-1: none, or one this weapon may not shoot at: it does not fire at will and is not ordered
    /// onto it), the point it aims for, and whether this weapon bears on it: its station within the weapon's tolerance of the aim and the target
    /// within the weapon's own range (<see cref="WeaponFacts"/>). Not yet known in <see cref="IVehicleWeapon.Facts"/>.
    /// </summary>
    public int Target { get; private set; }
    public Vector3? Aim => Target >= 0 ? _station.State.Aim : null;
    public bool Bears => Target >= 0 && _station.State.Weapons[_index].Bears;
    /// <summary>
    /// Whether it could bear on its station's target once its carriage is round (<see cref="StationTick.CanBear(int, int)"/>): in its arc and
    /// reach, whatever the carriage points at now. A gun that spins up gets ready on it while the carriage turns.
    /// </summary>
    public bool CanBear => Target >= 0 && _station.CanBear(Target, _index);
    /// <summary>
    /// Where its shots leave and the way they go (unit length), in the world.
    /// </summary>
    public Vector3 Muzzle => _station.Barrel(_index).Muzzle;
    /// <summary>
    /// A point of the weapon's own space (its origin its place, +z along the barrel) in the world, as it stands now.
    /// </summary>
    public Vector3 ToWorld(Vector3 local) => Vector3.Transform(local, _station.WeaponFrame(_index));
    public Vector3 Forward => _station.Barrel(_index).Forward;
    /// <summary>
    /// Its own numbers (<see cref="WeaponDefinition.Memory"/> of them, all 0 when it is installed): saved and hashed.
    /// </summary>
    public Span<float> Memory => _station.State.Weapons[_index].Memory;
    /// <summary>
    /// The shots it has fired (<see cref="Fired"/>).
    /// </summary>
    public int Shots => _station.State.Weapons[_index].Shots;

    internal WeaponTick Set(StationTick station, int index, int target)
    {
        (_station, _index, Target) = (station, index, target);
        return this;
    }

    /// <summary>
    /// The operator's level in <paramref name="stat"/> as it is now (its injuries and gear counted).
    /// </summary>
    public float Skill(StatsEnumerated stat) => Bodies.StatGetter.Get(_station.Cold, stat, unmodified: false);

    /// <summary>
    /// A number from 0 to 1 of this weapon's own, the same for the same shot count and <paramref name="which"/> in every run.
    /// </summary>
    public float Roll(int which) =>
        Rng.Float(Rng.Hash(World.Seed, Rng.Key(_station.Operator) ^ Salt ^ ((ulong)(uint)_index << 48), _station.Rolls,
            ((ulong)(uint)Shots << 3) + (ulong)(uint)which));

    /// <summary>
    /// Whether a shot from the muzzle at the station's aim may go, by the game's fire decision (no friend first on the line, no building
    /// before the target).
    /// </summary>
    public bool LineClear()
    {
        if (Target < 0 || Aim is not { } aim) return false;

        return _station.CombatSystem.GunLineClear(World, Operator, Target, Muzzle, aim, _station.Range);
    }

    /// <summary>
    /// Fires a bolt of the game's from the muzzle the way the weapon points, turned off it by <paramref name="degrees"/> in a direction of
    /// its own roll: the operator's shot, as a turret's harpoon is (its Turrets level, its crimes, the target's alert), flown and landed by
    /// the game. <paramref name="mesh"/> is shown in flight (empty: nothing); <paramref name="gameSound"/> is one of the game's turret
    /// shot sounds to play (null: the weapon's own, <see cref="WeaponDefinition.Sound"/>). Counts as a shot (<see cref="Fired"/>). False
    /// when nothing was fired (no target).
    /// </summary>
    public bool Shoot(float speed, float range, float damage, string mesh, float degrees, int? gameSound = null) =>
        Shoot(speed, range, damage, mesh, degrees, gameSound, null);

    /// <summary>
    /// <see cref="Shoot(float, float, float, string, float, int?)"/> with the length of the shot's tracer in units
    /// (<paramref name="tracerLength"/>, <see cref="GunDefinition.TracerLength"/>; null: the engine's).
    /// </summary>
    public bool Shoot(float speed, float range, float damage, string mesh, float degrees, int? gameSound, float? tracerLength)
    {
        if (Target < 0) return false;

        var direction = Combat.RangedFormulas.Deviate(Forward, degrees, Roll(7));
        var state = _station.State;
        var bolt = new Combat.ModBolt(Operator, Target, Muzzle, direction, speed, range, damage)
        {
            Mesh = mesh,
            Turret = true,
            ShootSound = gameSound,
            TracerLength = tracerLength,
        };
        if (_station.CombatSystem.ModShot(World, bolt) < 0) return false;

        (state.Alerted, state.AlertedBy) = (World.Characters.IdOf(Target), _station.Operator);
        Fired();
        return true;
    }

    /// <summary>
    /// Launches <paramref name="shell"/> (one of its weapon's <see cref="WeaponDefinition.Shells"/>) from <paramref name="from"/> (null: the
    /// muzzle) to land at <paramref name="point"/>, in the operator's name: it leaves at the shell's elevation on the point's bearing at the
    /// speed that brings it there (<see cref="ShellDefinition.Elevation"/>), flies under the shell's gravity and bursts where it meets the
    /// ground (<see cref="VehicleShells"/>). Counts as a shot (<see cref="Fired"/>); takes no ammunition. False when nothing was launched (a
    /// shell its weapon does not name, a point it cannot reach at that elevation).
    /// </summary>
    public bool Launch(ShellDefinition shell, Vector3 point, Vector3? from = null) => Launch(shell, point, from, default);

    /// <summary>
    /// <see cref="Launch(ShellDefinition, Vector3, Vector3?)"/>, the shell leaving off its solution by <paramref name="error"/> (its own
    /// dispersion, <see cref="LaunchError"/>).
    /// </summary>
    public bool Launch(ShellDefinition shell, Vector3 point, Vector3? from, LaunchError error)
    {
        ArgumentNullException.ThrowIfNull(shell);
        if (!Weapon.Weapon.Shells.Contains(shell) || _station.Owner is not { } owner) return false;
        if (!owner.Shells.Launch(World, shell, from ?? Muzzle, point, _station.Operator, error)) return false;

        Fired();
        return true;
    }

    /// <summary>
    /// A shot was fired: its sound and its flash are shown (<see cref="WeaponDefinition.Sound"/>, <see cref="WeaponDefinition.Flash"/>), and
    /// the rolls move on.
    /// </summary>
    public void Fired()
    {
        var state = _station.State.Weapons[_index];
        state.Shots++;
        state.FiredTick = World.Tick;
    }

    /// <summary>
    /// The operator's XP for <see cref="Seconds"/> of reloading, as a turret's gunner earns it.
    /// </summary>
    public void ReloadXp() => _station.CombatSystem.GunXp(World, Operator, Seconds, reloading: true);

    /// <summary>
    /// How many shots of its own ammunition (<see cref="WeaponDefinition.Ammo"/>) there are for it, as the game counts a crossbow's bolts (an
    /// item's charges, a plain item one): in the vehicle's ammo store and, where its operator's seat has it load by hand
    /// (<see cref="SeatDefinition.LoadsWeapons"/>), on its operator. With <see cref="VehicleCheat.FreeAmmo"/> always plenty.
    /// </summary>
    public int Ammo() => Ammo(Weapon.Weapon.Ammo);

    /// <summary>
    /// How many shots of the item <paramref name="item"/> (its record's id) there are for it, as <see cref="Ammo()"/>.
    /// </summary>
    public int Ammo(string item) => Ammo([item]);

    /// <summary>
    /// The shots a weapon is told there are when it needs none: more than any salvo asks for.
    /// </summary>
    const int FreeShots = 10_000;

    bool Free => _station.Vehicle.Cheats.Contains(VehicleCheat.FreeAmmo);

    int Ammo(IReadOnlyList<string> kinds) => Free && kinds.Count > 0
        ? FreeShots
        : VehicleAmmo.Carried(_station.Loader, kinds) + VehicleAmmo.Count(_station.Vehicle.AmmoStore, kinds);

    /// <summary>
    /// Takes one shot of its own ammunition as the game takes a bolt (a charge, the item gone with its last): where its operator loads by hand,
    /// first from what that one carries, the first kind in its list it has; then from the vehicle's ammo store, a started item first, else a
    /// fresh one of the first kind it holds (<see cref="VehicleAmmo.Next"/>). False when there is none.
    /// With <see cref="VehicleCheat.FreeAmmo"/> nothing is taken, and it is true.
    /// </summary>
    public bool TakeAmmo() => TakeAmmo(Weapon.Weapon.Ammo);

    /// <summary>
    /// Takes one shot of <paramref name="item"/>, as <see cref="TakeAmmo()"/>.
    /// </summary>
    public bool TakeAmmo(string item) => TakeAmmo([item]);

    bool TakeAmmo(IReadOnlyList<string> kinds) => Free && kinds.Count > 0
        || VehicleAmmo.Use(_station.Loader, kinds) || VehicleAmmo.Take(_station.Vehicle.AmmoStore, kinds);
}
