using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation.Combat;

namespace VehicleFramework.Vehicles;

/// <summary>
/// One of the game's turrets as a vehicle's weapon (<see cref="Of"/>): the game's own turret rules worked by the framework's station.
/// Its gun's data is the BUILDING's (range, aim speed, reload, shots, deviation, the harpoon's mesh and the shot's sound); it reloads by
/// its operator's Turrets and dexterity, holds its aim steady before a shot and fires the game's harpoon. It stands on a vehicle, not on a
/// wall: no mount bonus, and its electricity is the vehicle's. It needs no ammunition unless a mod gives it some with <c>with</c>
/// (<see cref="WeaponDefinition.Ammo"/>; the game's bolts: <see cref="RegularBolts"/>, <see cref="HeavyBolts"/>): then each harpoon it fires
/// uses one of them (<see cref="WeaponTick.TakeAmmo()"/>), and without them it does not fire.
/// </summary>
public sealed class TurretWeapon : IVehicleWeapon
{
    const int Loaded = 0, ReloadLeft = 1, Reloading = 2, Steady = 3, Made = 4, Numbers = 5;

    /// <summary>
    /// The game's own bolts, by ITEM record id: Bolts [Regulars] and Bolts [Heavies].
    /// </summary>
    public const string RegularBolts = "95781-rebirth.mod", HeavyBolts = "95872-Newwworld.mod";

    static readonly TurretWeapon s_shared = new();

    /// <summary>
    /// The weapon that is the game's turret <paramref name="building"/> (a BUILDING record's id), drawing <paramref name="draw"/> units of
    /// electricity while it is worked.
    /// </summary>
    public static WeaponDefinition Of(string building, float draw = 0) => new(s_shared) { Building = building, Draw = draw, Memory = Numbers };

    public WeaponFacts Facts(WeaponTick tick)
    {
        if (tick.Turret is not { } gun) return new WeaponFacts(0, 1) { Ready = false };

        return new WeaponFacts(gun.Gun.Range, gun.Gun.ShotSpeed)
        {
            Ready = Fed(tick),
            TurnRate = TurretFormulas.TurnRate(1, gun.Gun.AimSpeed, gun.Damage),
            Tolerance = TurretFormulas.AimedDegrees,
        };
    }

    /// <summary>
    /// Whether it has ammunition, or needs none.
    /// </summary>
    static bool Fed(WeaponTick tick) => tick.Weapon.Weapon.Ammo.Count == 0 || tick.Ammo() > 0;

    public void Work(WeaponTick tick)
    {
        if (tick.Turret is not { } gun) return;

        var m = tick.Memory;
        if (m[Made] == 0) (m[Loaded], m[Steady], m[Made]) = (Math.Max(gun.Gun.NumShots, 1), RangedFormulas.SteadyAim, 1);
        if (!Reload(tick, gun, m) || !tick.Bears) return;

        m[Steady] -= tick.Seconds;
        if (m[Steady] > 0 || !Fed(tick) || !tick.LineClear()) return;

        // Taken once the shot is fired: one the game refuses costs nothing.
        if (Fire(tick, gun) && tick.Weapon.Weapon.Ammo.Count > 0) tick.TakeAmmo();
        m[Loaded]--;
        m[Steady] = RangedFormulas.SteadyAim;
    }

    public WeaponLook Look(ReadOnlySpan<float> memory) =>
        memory.Length < Numbers || memory[Made] == 0 ? default : new WeaponLook(0, 0) { Loading = memory[Reloading] != 0 || memory[Loaded] <= 0 };

    /// <summary>
    /// The game's reload: an empty gun takes a time between its two reload times by the operator's Turrets and dexterity, which earn XP
    /// meanwhile. True when it is loaded.
    /// </summary>
    static bool Reload(WeaponTick tick, Meitou.Data.Gameplay.Combat.TurretGun gun, Span<float> m)
    {
        if (m[Reloading] == 0)
        {
            if (m[Loaded] > 0) return true;

            float s = RangedFormulas.SkillBlend(tick.Skill(StatsEnumerated.Turrets), tick.Skill(StatsEnumerated.Dexterity));
            (m[ReloadLeft], m[Reloading]) = (RangedFormulas.ReloadTime(s, gun.Gun.ReloadTimeMin, gun.Gun.ReloadTimeMax), 1);
            return false;
        }

        m[ReloadLeft] -= tick.Seconds;
        if (m[ReloadLeft] <= 0) (m[ReloadLeft], m[Reloading], m[Loaded], m[Steady]) = (0, 0, Math.Max(gun.Gun.NumShots, 1), RangedFormulas.SteadyAim);
        tick.ReloadXp();
        return false;
    }

    /// <summary>
    /// The game's harpoon: off the barrel by the gun's deviation for the operator's Turrets and perception, its damage, range and speed
    /// by the gun's and the height it is shot from. False when the game refused it.
    /// </summary>
    static bool Fire(WeaponTick tick, Meitou.Data.Gameplay.Combat.TurretGun gun)
    {
        var muzzle = tick.Muzzle;
        float deviation = RangedFormulas.Deviation(gun.Gun.AccuracyDeviationAtZeroSkill, tick.Skill(StatsEnumerated.Turrets), tick.Skill(StatsEnumerated.Perception));
        float height = RangedFormulas.HeightFactor(muzzle.Y, tick.World.Characters.Previous[tick.Target].Position.Y);
        var (lo, hi) = TurretFormulas.PierceEnds(gun.Damage);
        var (damage, range, speed) = TurretFormulas.Harpoon(lo, hi, gun.Gun.Range, gun.Gun.ShotSpeed, TurretFormulas.PowerFactor(1), height, tick.Roll(2));
        return tick.Shoot(speed, range, damage, gun.Gun.LiveAmmoMesh, tick.Roll(0) * deviation, gun.Gun.ShootSound);
    }
}
