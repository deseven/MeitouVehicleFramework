using Meitou.Data.Gameplay.Bodies;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The framework's gun (<see cref="GunDefinition"/>): a weapon a mod makes of numbers. Its ammunition is its weapon's
/// (<see cref="WeaponDefinition.Ammo"/>, the gun's own unless a mod sets it with <c>with</c>). For one that does more (a burst, a charge, a
/// projectile of its own) a mod writes its own <see cref="IVehicleWeapon"/>.
/// </summary>
public sealed class GunWeapon(GunDefinition gun) : IVehicleWeapon
{
    /// <summary>
    /// Its numbers: the seconds to its next shot (below 0 while it fires faster than ticks: owed shots), whether its station's guns have
    /// fallen in step, its spin (0 to 1), and the seconds since it last counted as firing (below 0 while it does, so one just installed, all 0,
    /// does not).
    /// </summary>
    const int Wait = 0, InStep = 1, Spin = 2, Quiet = 3, Numbers = 4;

    /// <summary>
    /// How long past its interval a gun still counts as firing for the display (seconds): a tick's worth of slack.
    /// </summary>
    const float FiringSlack = 0.05f;

    /// <summary>
    /// The weapon of <paramref name="gun"/>: give it its look, its carriage and its sound with <c>with</c>.
    /// </summary>
    public static WeaponDefinition Of(GunDefinition gun)
    {
        if (gun.Problem() is { } problem) throw new ArgumentException(problem, nameof(gun));

        return new WeaponDefinition(new GunWeapon(gun)) { Memory = Numbers, Ammo = gun.Ammo };
    }

    public GunDefinition Gun { get; } = gun;

    public WeaponFacts Facts(WeaponTick tick) => new(Gun.Range, Gun.ShotSpeed)
    {
        Ready = Fed(tick),
        TurnRate = Gun.TurnRate,
        Tolerance = Gun.Tolerance,
    };

    public void Work(WeaponTick tick)
    {
        var m = tick.Memory;
        m[Wait] -= tick.Seconds;
        m[Quiet] += tick.Seconds;
        // The guns of one station open fire one after another, spread over the interval, and keep that step while they bear.
        if (!tick.Bears) m[InStep] = 0;
        else if (m[InStep] == 0) (m[InStep], m[Wait]) = (1, MathF.Max(m[Wait], Gun.Interval * tick.Index / tick.Count));

        SpinFor(tick, m);
        int fired = Volley(tick, m);
        if (fired == 0) m[Wait] = MathF.Max(0, m[Wait]);
    }

    public void Unworked(Span<float> memory, float seconds)
    {
        if (memory.Length < Numbers) return;

        memory[Spin] = Down(memory[Spin], seconds);
        memory[Quiet] += seconds;
        memory[Wait] = MathF.Max(0, memory[Wait] - seconds);
        memory[InStep] = 0;
    }

    public WeaponLook Look(ReadOnlySpan<float> memory) =>
        memory.Length < Numbers ? default : new WeaponLook(Gun.Spins ? memory[Spin] : 0, memory[Quiet] < 0 ? 1 / Gun.Interval : 0);

    /// <summary>
    /// Whether it has ammunition, or needs none.
    /// </summary>
    static bool Fed(WeaponTick tick) => tick.Weapon.Weapon.Ammo.Count == 0 || tick.Ammo() > 0;

    /// <summary>
    /// Spins it up toward full while it has a target it can bear on and ammunition, down otherwise.
    /// </summary>
    void SpinFor(WeaponTick tick, Span<float> m)
    {
        if (!Gun.Spins) return;

        bool wanted = tick.Target >= 0 && Fed(tick) && tick.CanBear;
        m[Spin] = wanted ? (Gun.SpinUp > 0 ? MathF.Min(1, m[Spin] + tick.Seconds / Gun.SpinUp) : 1) : Down(m[Spin], tick.Seconds);
    }

    float Down(float spin, float seconds) => Gun.SpinDown > 0 ? MathF.Max(0, spin - seconds / Gun.SpinDown) : 0;

    /// <summary>
    /// The shots this tick owes, each a bolt, a roll and a round of its own, while it bears, is spun up, the line is clear and it has rounds.
    /// How many it fired.
    /// </summary>
    int Volley(WeaponTick tick, Span<float> m)
    {
        if (m[Wait] > 0 || !tick.Bears || Gun.Spins && m[Spin] < 1 || !tick.LineClear()) return 0;

        int fired = 0;
        while (m[Wait] <= 0 && fired < GunDefinition.MostShotsATick && Shot(tick))
        {
            m[Wait] += Gun.Interval;
            fired++;
        }

        if (fired > 0) m[Quiet] = -(Gun.Interval + FiringSlack);
        return fired;
    }

    /// <summary>
    /// One shot, off the barrel by the gun's cone for the operator's Turrets level (<see cref="GunDefinition.Off"/>), its ammunition taken
    /// once the game took it. False when none went (no rounds, or the game refused it).
    /// </summary>
    bool Shot(WeaponTick tick)
    {
        bool fed = tick.Weapon.Weapon.Ammo.Count > 0;
        if (fed && tick.Ammo() <= 0) return false;

        float damage = float.Lerp(Gun.DamageMin, Gun.DamageMax, tick.Roll(2));
        float off = Gun.Off(tick.Skill(StatsEnumerated.Turrets), tick.Roll(0));
        if (!tick.Shoot(Gun.ShotSpeed, Gun.Range, damage, Gun.Mesh, off, null, Gun.TracerLength)) return false;

        // Taken once the shot is fired: one the game refuses costs nothing.
        if (fed) tick.TakeAmmo();
        return true;
    }
}
