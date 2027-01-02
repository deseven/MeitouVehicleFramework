using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A projectile of the framework's own that flies an arc and bursts (<see cref="VehicleShells"/>): a weapon launches it at a point
/// (<see cref="WeaponTick.Launch(ShellDefinition, Vector3, Vector3?)"/>), it leaves at <see cref="Elevation"/> at the speed that brings it there
/// (off by its <see cref="LaunchError"/>), falls by <see cref="Gravity"/> and bursts where its path meets a building or the ground, or when its <see cref="Lifetime"/> is over, as a small blast (<see cref="Blast"/>). A weapon names
/// the shells it may launch (<see cref="WeaponDefinition.Shells"/>), which is how a save knows them by <see cref="Id"/>.
/// </summary>
/// <param name="Id">Its id, which a save names it by: prefixed by its mod, as content ids are.</param>
public sealed record ShellDefinition(string Id)
{
    /// <summary>
    /// The burst's default: a rocket's warhead, felt to 3 m. Within its first metre (a third of its reach) it is whole: each body part takes 120 cut
    /// and 200 blunt (times 0.85 to 1.15) through its armour and toughness, past twice a human part's 100 health even at toughness 50 (times 1),
    /// so whoever stands there dies unless good heavy armour covers the part (high-grade heavy plate lets through 15% of the cut and 40% of the
    /// blunt: at most 113 a part, which downs but does not kill). It falls to a third at 2 m (heavy wounds) and a tenth at 3 m (light ones).
    /// Everybody it reaches is knocked off its feet for a moment and thrown away from it and up, by its share: about 6 m/s in the core (a
    /// flight of a few metres), 2 m/s at 2 m, and at the edge only enough to fall over. Between a real burst, which fells people where
    /// they stand, and a film's: decided by the owner.
    /// </summary>
    public static readonly BlastDefinition Warhead = new()
    {
        Reach = 30, Blunt = 200, Cut = 120, Engulfs = true, Variation = 0.15f, Core = 1f / 3, Edge = 0.1f, KnockOutShare = 0, Fling = 60,
        Damage = 60, Impulse = 1500, MaxSpeed = 2, VolumeDb = 0, HeardTo = 5000,
    };

    /// <summary>
    /// The angle it leaves at (radians up from level, 0 to half pi exclusive): its speed is what brings it to its point at that angle.
    /// </summary>
    public float Elevation { get; init; } = 0.8f;
    /// <summary>
    /// What pulls it down (units a second squared). The framework's figure, 15 m/s², makes a short artillery arc: at the default elevation
    /// a shot to 30 m lands in about 2 s, one to 150 m in about 4.5 s, topping out at about a quarter of its range.
    /// </summary>
    public float Gravity { get; init; } = 150;
    /// <summary>
    /// The seconds it flies at most: it bursts where it is then.
    /// </summary>
    public float Lifetime { get; init; } = 15;
    /// <summary>
    /// Its burst: a blast at a point (<see cref="BlastDefinition"/>: its reach, its damage at the point by kind falling off to its reach, the
    /// parts it is shared over, the fling, the damage to vehicles and their push, its sound's level, reach and voice).
    /// </summary>
    public BlastDefinition Blast { get; init; } = Warhead;
    /// <summary>
    /// The size of its burst as seen (the fireball's, 1: the smallest vehicle's) and as heard (the explosion's, 1: a car's).
    /// </summary>
    public float FireSize { get; init; } = 0.5f;
    public float SoundSize { get; init; } = 0.6f;
    /// <summary>
    /// What is drawn of it in flight: its origin its place, +z along its flight.
    /// </summary>
    public IReadOnlyList<VehiclePart> Parts { get; init; } = [];
    /// <summary>
    /// The particle effect it trails in flight (a <c>.pu</c> system's name, kept emitting on it while it flies, its particles living out as
    /// their system says; null: none).
    /// </summary>
    public string? Trail { get; init; }
    /// <summary>
    /// Where the trail leaves it, in its own space (+z along its flight; its tail is behind its origin).
    /// </summary>
    public Vector3 TrailFrom { get; init; }

    internal string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Id)) return "A shell needs an id.";
        if (!(Elevation > 0 && Elevation < MathF.PI / 2)) return "A shell leaves at an elevation between 0 and half pi.";
        if (!(Gravity > 0) || !float.IsFinite(Gravity) || !(Lifetime > 0) || !float.IsFinite(Lifetime)) return "A shell needs a gravity and a lifetime.";
        if (Blast is null) return "A shell needs its burst.";
        if (Blast.Problem() is { } problem) return problem;

        return float.IsFinite(FireSize + SoundSize) && FireSize >= 0 && SoundSize > 0 ? null : "A shell's sizes need finite figures.";
    }

    /// <summary>
    /// The velocity that takes it from <paramref name="from"/> to <paramref name="to"/> at its elevation, null when none does (the point is
    /// right above it, or higher than that elevation ever climbs to on its bearing).
    /// </summary>
    public Vector3? Velocity(Vector3 from, Vector3 to)
    {
        var flat = new Vector2(to.X - from.X, to.Z - from.Z);
        float d = flat.Length(), h = to.Y - from.Y, cos = MathF.Cos(Elevation);
        float under = 2 * cos * cos * (d * MathF.Tan(Elevation) - h);
        if (d < 1e-3f || !(under > 0)) return null;

        float speed = MathF.Sqrt(Gravity * d * d / under);
        var way = flat / d;
        return new Vector3(way.X * cos, MathF.Sin(Elevation), way.Y * cos) * speed;
    }

    /// <summary>
    /// <see cref="Velocity(Vector3, Vector3)"/> launched off by <paramref name="error"/>: its speed by its share, its bearing turned and its
    /// elevation raised by its angles.
    /// </summary>
    public Vector3? Velocity(Vector3 from, Vector3 to, LaunchError error)
    {
        if (Velocity(from, to) is not { } solved) return null;

        float speed = solved.Length() * (1 + error.Speed), up = Elevation + error.Elevation;
        float bearing = MathF.Atan2(solved.X, solved.Z) + error.Bearing;
        return new Vector3(MathF.Sin(bearing) * MathF.Cos(up), MathF.Sin(up), MathF.Cos(bearing) * MathF.Cos(up)) * speed;
    }

    /// <summary>
    /// The seconds it flies from <paramref name="from"/> to <paramref name="to"/>, as <see cref="Velocity(Vector3, Vector3)"/> sends it (null: it does not get there).
    /// </summary>
    public float? FlightSeconds(Vector3 from, Vector3 to) =>
        Velocity(from, to) is { } v && new Vector2(v.X, v.Z).Length() is > 0 and var level ? new Vector2(to.X - from.X, to.Z - from.Z).Length() / level : null;
}

/// <summary>
/// How far a shell leaves off the launch that lands it on its point (<see cref="ShellDefinition.Velocity(Vector3, Vector3, LaunchError)"/>): its
/// speed off by <see cref="Speed"/> (a share), its bearing turned by <see cref="Bearing"/> and its elevation raised by <see cref="Elevation"/>
/// (radians). None: exactly on.
/// </summary>
public readonly record struct LaunchError(float Speed, float Bearing, float Elevation);
