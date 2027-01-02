using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The tests' stand-in for a mod's launcher of shells, written only with what the framework gives such a weapon: <see cref="Tubes"/> loaded
/// from the ammo store, one every <see cref="ReloadSeconds"/>; once full (or with what it has once the store is empty) a salvo at a crowd,
/// rippled one shell every <see cref="Interval"/> from the tubes' <see cref="Mouths"/>, each off its aim by rolls of its own. A crowd is at
/// least <see cref="MinTargets"/> hostiles and none of the operator's side within the burst's reach and the salvo's spread at that range
/// (<see cref="StationTick.Crowd(Vector3, Vector3, float, float, int)"/>, the shelter seen from <see cref="StationTick.Landing"/>), between
/// <see cref="MinRange"/> and <see cref="Range"/>; only such a target is claimed (<see cref="Takes"/>).
/// </summary>
sealed record TestSalvo(ShellDefinition Shell) : IVehicleWeapon
{
    /// <summary>
    /// Its numbers: the tubes loaded, the seconds the next tube has been loading, whether a salvo is under way and the seconds to its next launch.
    /// </summary>
    public const int Loaded = 0;
    const int Loading = 1, Salvo = 2, Wait = 3, Numbers = 4;

    /// <summary>
    /// Its shell's speed taken for the station's lead when it turns: the bearing barely moves with it.
    /// </summary>
    const float BearingSpeed = 1e5f;

    public int Tubes { get; init; } = 3;
    public float Interval { get; init; } = 0.5f;
    public float ReloadSeconds { get; init; } = 0.5f;
    public float Range { get; init; } = 1500;
    public float MinRange { get; init; } = 300;
    public int MinTargets { get; init; } = 3;
    /// <summary>
    /// How far from the aim its shells land at most, as a share of the range.
    /// </summary>
    public float Spread { get; init; } = 0.07f;
    public IReadOnlyList<string> Ammo { get; init; } = [];
    public IReadOnlyList<Vector3> Mouths { get; init; } = [];

    public WeaponDefinition Weapon() => new(this) { Memory = Numbers, Ammo = Ammo, Shells = [Shell] };

    public WeaponFacts Facts(WeaponTick tick) => new(Range, BearingSpeed)
    {
        Ready = Fed(tick),
        Tolerance = 5,
        Elevation = Shell.Elevation,
        MinRange = MinRange,
    };

    public void Work(WeaponTick tick)
    {
        var m = tick.Memory;
        Reload(tick, m);
        bool full = m[Loaded] >= Tubes || m[Loaded] > 0 && tick.Ammo() == 0;
        if (m[Salvo] == 0 && full && tick.Bears && Clear(tick, tick.Target, MinTargets)) (m[Salvo], m[Wait]) = (1, 0);
        if (m[Salvo] != 0) Ripple(tick, m);
    }

    public bool Takes(WeaponTick tick, int target) => Fed(tick) && Clear(tick, target, MinTargets);

    public WeaponLook Look(ReadOnlySpan<float> memory) =>
        memory.Length < Numbers ? default : new WeaponLook(0, 0) { Loads = (int)memory[Loaded], Loading = memory[Salvo] == 0 && memory[Loaded] < Tubes };

    bool Fed(WeaponTick tick) => tick.Memory[Loaded] > 0 || tick.Ammo() > 0;

    void Reload(WeaponTick tick, Span<float> m)
    {
        if (m[Salvo] != 0 || m[Loaded] >= Tubes) return;

        m[Loading] += tick.Seconds;
        if (m[Loading] < ReloadSeconds) return;

        m[Loading] = 0;
        if (tick.TakeAmmo()) m[Loaded]++;
    }

    void Ripple(WeaponTick tick, Span<float> m)
    {
        m[Wait] -= tick.Seconds;
        while (m[Wait] <= 0 && m[Loaded] > 0)
        {
            if (!tick.Bears || !Clear(tick, tick.Target, 0) || !Launch(tick, m)) break;

            m[Loaded]--;
            m[Wait] += Interval;
        }

        m[Wait] = MathF.Max(0, m[Wait]);
        if (m[Loaded] <= 0) (m[Salvo], m[Loading]) = (0, 0);
    }

    bool Launch(WeaponTick tick, Span<float> m)
    {
        // A speed's share moves the landing along by about twice that share of the range, a bearing's angle across by the range times it.
        var error = new LaunchError(Spread / 4 * (2 * tick.Roll(0) - 1), Spread / 2 * (2 * tick.Roll(1) - 1), 0);
        int tube = Math.Max(0, Tubes - (int)m[Loaded]);
        Vector3? from = Mouths.Count > 0 ? tick.ToWorld(Mouths[tube % Mouths.Count]) : null;
        return tick.Launch(Shell, Aim(tick, tick.Target), from, error);
    }

    /// <summary>
    /// Where the character in <paramref name="target"/> stands, on the ground.
    /// </summary>
    static Vector3 Aim(WeaponTick tick, int target)
    {
        var point = tick.World.Characters.Previous[target].Position;
        return point with { Y = tick.World.Walkability.GroundHeight(point.X, point.Z) };
    }

    /// <summary>
    /// Whether a shell may go at <paramref name="target"/>: within its ranges, no friend within what the salvo covers there and at least
    /// <paramref name="hostiles"/> hostiles that no building shelters from where it would burst.
    /// </summary>
    bool Clear(WeaponTick tick, int target, int hostiles)
    {
        if (target < 0) return false;

        var point = Aim(tick, target);
        float range = new Vector2(point.X - tick.Muzzle.X, point.Z - tick.Muzzle.Z).Length();
        if (range < MinRange || range > Range) return false;

        float covered = Shell.Blast.Reach + Spread * range;
        var crowd = tick.Station.Crowd(point, tick.Station.Landing(Shell, tick.Muzzle, point), covered, covered, hostiles);
        return crowd.Friends == 0 && crowd.Hostiles >= hostiles;
    }
}
