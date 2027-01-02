using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's footprint swept over the next <see cref="Horizon"/> seconds, seen from above, and where two such meet: the geometry
/// <see cref="GroundAvoidance"/> decides by.
/// </summary>
internal sealed class FootprintSweep
{
    /// <summary>
    /// How far ahead a footprint is swept (s) and how often (s).
    /// </summary>
    public const float Horizon = 4, Step = 0.25f;
    public const int Samples = (int)(Horizon / Step);
    /// <summary>
    /// The gap between two footprints that is a meeting (units), and how much nearer than now they must come for it to count: two side by
    /// side that stay so are no meeting.
    /// </summary>
    public const float Margin = 10;
    const float Closing = 2;
    /// <summary>
    /// The gap between two footprints under which they touch (units).
    /// </summary>
    public const float Touch = 5;
    /// <summary>
    /// The speed under which a vehicle stands (units per second).
    /// </summary>
    public const float Still = 2;
    /// <summary>
    /// The seconds within which two reach a crossing at the same time (the higher id gives way then).
    /// </summary>
    public const float TieSeconds = 0.5f;

    public required Vehicle V;
    /// <summary>
    /// At each sample: the footprint's middle, and its forward.
    /// </summary>
    public readonly Vector2[] At = new Vector2[Samples + 1], Ahead = new Vector2[Samples + 1];
    /// <summary>
    /// The footprint's middle from the vehicle's origin (x right, y forward).
    /// </summary>
    Vector2 Offset;
    /// <summary>
    /// The footprint's half extents, its farthest corner from the origin, and the speed it is swept with (units, units per second).
    /// </summary>
    public float HalfX, HalfZ, Reach, Speed;
    /// <summary>
    /// Whether it stands, and whether the others give way to it.
    /// </summary>
    public bool Stands, Priority;

    public Vector2 Right(int k) => new(Ahead[k].Y, -Ahead[k].X);

    /// <summary>
    /// <paramref name="v"/>'s footprint, its body and its boxes', not carried anywhere yet.
    /// </summary>
    public static FootprintSweep Of(Vehicle v)
    {
        var d = v.Definition;
        float x0 = -d.Size.X / 2, x1 = d.Size.X / 2, z0 = -d.Size.Z / 2, z1 = d.Size.Z / 2;
        foreach (var box in d.Boxes)
            (x0, x1, z0, z1) = (MathF.Min(x0, box.Centre.X - box.Size.X / 2), MathF.Max(x1, box.Centre.X + box.Size.X / 2),
                MathF.Min(z0, box.Centre.Z - box.Size.Z / 2), MathF.Max(z1, box.Centre.Z + box.Size.Z / 2));

        var s = new FootprintSweep { V = v, Offset = new((x0 + x1) / 2, (z0 + z1) / 2), HalfX = (x1 - x0) / 2, HalfZ = (z1 - z0) / 2 };
        s.Reach = new Vector2(MathF.Max(-x0, x1), MathF.Max(-z0, z1)).Length();
        return s;
    }

    /// <summary>
    /// The footprint carried along the path from where the vehicle is (as its driver aims, its aim shifted <paramref name="shift"/> to its
    /// right), <paramref name="speed"/> units a second.
    /// </summary>
    public void Along(float speed, float shift)
    {
        var route = V.Route;
        var at = Flat(V.Position);
        var ahead = Heading(V);
        Speed = speed;
        Stands = speed < Still;
        var from = at;
        // The combat AI's steer goes straight at its point (TacticalDriver.Drive): swept that way at the speed it asks.
        var tactic = route.Tactic is not null && route.Goal is { } point && Vector2.DistanceSquared(Flat(point), at) > 1 ? Vector2.Normalize(Flat(point) - at) : (Vector2?)null;
        if (route.Tactic is { } steer && tactic is not null) Speed = speed = MathF.Max(speed, MathF.Min(steer.Speed, V.SpeedCap));
        for (int k = 0; k <= Samples; k++)
        {
            var p = k == 0 ? at : tactic is { } line ? at + line * MathF.Min(speed * k * Step, Vector2.Distance(Flat(route.Goal!.Value), at))
                : PathPursuit.Aim(route.Path, route.Next, at, speed * k * Step);
            if (Vector2.DistanceSquared(p, from) > 1) ahead = Vector2.Normalize(p - from);
            Place(k, k == 0 ? p : p + new Vector2(ahead.Y, -ahead.X) * shift, ahead);
            from = p;
        }
    }

    /// <summary>
    /// The footprint carried along the vehicle's velocity, its heading kept.
    /// </summary>
    public void Straight()
    {
        var velocity = new Vector2(V.Velocity.X, V.Velocity.Z);
        Speed = velocity.Length();
        Stands = Speed < Still;
        if (Stands) velocity = Vector2.Zero;
        var at = Flat(V.Position);
        var ahead = Heading(V);
        for (int k = 0; k <= Samples; k++) Place(k, at + velocity * (k * Step), ahead);
    }

    public void Place(int k, Vector2 origin, Vector2 ahead)
    {
        var right = new Vector2(ahead.Y, -ahead.X);
        At[k] = origin + right * Offset.X + ahead * Offset.Y;
        Ahead[k] = ahead;
    }

    /// <summary>
    /// The way a sweep goes: from its first sample to its next it moves along, else its heading.
    /// </summary>
    public Vector2 Way()
    {
        for (int k = 1; k <= Samples; k++)
        {
            var d = At[k] - At[0];
            if (d.LengthSquared() > 4) return Vector2.Normalize(d);
        }

        return Ahead[0];
    }

    /// <summary>
    /// The first sample at which it comes within <see cref="Margin"/> of <paramref name="other"/>, nearer than <see cref="Closing"/> past
    /// how near they are now; null: they don't meet (or are too far apart to).
    /// </summary>
    public int? Meets(FootprintSweep other)
    {
        float far = Reach + other.Reach + (Speed + other.Speed) * Horizon + Margin;
        if (Vector2.DistanceSquared(At[0], other.At[0]) > far * far) return null;

        float now = Gap(other);
        for (int k = 1; k <= Samples; k++)
        {
            float gap = Gap(other, k, k);
            if (gap < Margin && gap < now - Closing) return k;
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="other"/> goes by were this one standing where it is. A long one crossing slantwise does while it is never
    /// all ahead of the nose: by that alone the one giving way drove on into its side.
    /// </summary>
    public bool LetsBy(FootprintSweep other)
    {
        float now = Gap(other);
        for (int k = 1; k <= Samples; k++)
        {
            float gap = Gap(other, 0, k);
            if (gap < Margin && gap < now - Closing) return false;
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="other"/> as it will be at sample <paramref name="k"/> lies ahead of this one's nose now (its tail's when it
    /// backs: the combat AI's steer backing out of a crowd).
    /// </summary>
    public bool Faces(FootprintSweep other, int k)
    {
        var front = Vector2.Dot(Way(), Ahead[0]) < 0 ? -Ahead[0] : Ahead[0];
        float nearest = float.MaxValue;
        foreach (var corner in other.Corners(k)) nearest = MathF.Min(nearest, Vector2.Dot(corner - At[0], front));
        return nearest > HalfZ - Touch;
    }

    /// <summary>
    /// Whether <paramref name="other"/> is clear of the strip this one drives along now, to its side.
    /// </summary>
    public bool Beside(FootprintSweep other)
    {
        var right = Way();
        right = new Vector2(right.Y, -right.X);
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (var corner in other.Corners(0))
        {
            float x = Vector2.Dot(corner - At[0], right);
            (lo, hi) = (MathF.Min(lo, x), MathF.Max(hi, x));
        }

        return lo > HalfX || hi < -HalfX;
    }

    /// <summary>
    /// Whether of two crossing this one goes first: the one that reaches where their ways cross sooner (the one already past it first),
    /// within <see cref="TieSeconds"/> the lower id. The same answer for both, from their own sweeps.
    /// </summary>
    public bool CrossesFirst(FootprintSweep other)
    {
        var wa = Way();
        var wb = other.Way();
        float cross = wa.X * wb.Y - wa.Y * wb.X;
        var d = other.At[0] - At[0];
        float mine, theirs;
        if (MathF.Abs(cross) < 1e-3f) (mine, theirs) = (0, 0);
        else
        {
            float u = (d.X * wb.Y - d.Y * wb.X) / cross, w = (d.X * wa.Y - d.Y * wa.X) / cross;
            mine = u < 0 ? -1 : u / MathF.Max(Speed, 1);
            theirs = w < 0 ? -1 : w / MathF.Max(other.Speed, 1);
        }

        if (MathF.Abs(mine - theirs) > TieSeconds) return mine < theirs;

        return V.Id.Value < other.V.Id.Value;
    }

    /// <summary>
    /// How near the two are at their samples <paramref name="k"/> and <paramref name="j"/> (units; negative: how deep they overlap).
    /// </summary>
    public float Gap(FootprintSweep other, int k = 0, int j = 0) =>
        Gap(At[k], Ahead[k], HalfX, HalfZ, other.At[j], other.Ahead[j], other.HalfX, other.HalfZ);

    /// <summary>
    /// The separation of two oriented boxes along the axes of both (units; negative: how deep they overlap).
    /// </summary>
    public static float Gap(Vector2 ca, Vector2 fa, float hxa, float hza, Vector2 cb, Vector2 fb, float hxb, float hzb)
    {
        var ra = new Vector2(fa.Y, -fa.X);
        var rb = new Vector2(fb.Y, -fb.X);
        var d = cb - ca;
        float best = float.MinValue;
        foreach (var n in (ReadOnlySpan<Vector2>)[fa, ra, fb, rb])
        {
            float reachA = hza * MathF.Abs(Vector2.Dot(fa, n)) + hxa * MathF.Abs(Vector2.Dot(ra, n));
            float reachB = hzb * MathF.Abs(Vector2.Dot(fb, n)) + hxb * MathF.Abs(Vector2.Dot(rb, n));
            best = MathF.Max(best, MathF.Abs(Vector2.Dot(d, n)) - reachA - reachB);
        }

        return best;
    }

    public Vector2[] Corners(int k)
    {
        var f = Ahead[k] * HalfZ;
        var r = Right(k) * HalfX;
        return [At[k] + f + r, At[k] + f - r, At[k] - f - r, At[k] - f + r];
    }

    public static Vector2 Heading(Vehicle v)
    {
        var f = Flat(v.Forward);
        return f.LengthSquared() > 1e-6f ? Vector2.Normalize(f) : Vector2.UnitY;
    }
}
