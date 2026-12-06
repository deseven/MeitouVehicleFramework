using System.Numerics;
using System.Runtime.CompilerServices;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The line a track's belt runs along in its unit's side view (X forward, Y up from the hub): straight from wheel to wheel on their outer
/// tangents and round each wheel between them, counter-clockwise, <see cref="TrackDefinition.Lift"/> outside the rims. Display only.
/// </summary>
sealed class TrackBelt
{
    /// <summary>
    /// A stretch of the line from <see cref="Start"/> along it: straight from <see cref="From"/> along <see cref="Along"/> with the outside
    /// toward <see cref="Out"/>, or (<see cref="Radius"/> over 0) round <see cref="From"/> from the angle of <see cref="Out"/> on.
    /// </summary>
    readonly record struct Stretch(float Start, float Length, Vector2 From, Vector2 Along, Vector2 Out, float Radius);

    static readonly ConditionalWeakTable<TrackDefinition, TrackBelt> Made = [];

    readonly List<Stretch> _stretches = [];

    /// <summary>
    /// The whole loop's length (units).
    /// </summary>
    public float Length { get; }

    public static TrackBelt Of(TrackDefinition track) => Made.GetValue(track, static t => new TrackBelt(t));

    /// <summary>
    /// The widest turn the belt makes round one wheel (radians): a wider one is a wheel pressed into the loop from outside (a long
    /// belt's wheel risen over a bump), where the line only bends.
    /// </summary>
    const float WidestTurn = 1.5f * MathF.PI;

    internal TrackBelt(TrackDefinition track) : this(track, null)
    {
    }

    /// <summary>
    /// The belt with its wheels at <paramref name="centres"/> (in the track's wheels' order; null: their own).
    /// </summary>
    internal TrackBelt(TrackDefinition track, IReadOnlyList<Vector2>? centres)
    {
        var wheels = centres is null ? track.Wheels.ToList() : [.. track.Wheels.Select((w, i) => w with { Centre = centres[i] })];
        if (Area(wheels) < 0) wheels.Reverse();

        int count = wheels.Count;
        var outs = new Vector2[count];
        for (int i = 0; i < count; i++) outs[i] = Outside(wheels[i], wheels[(i + 1) % count]);

        float length = 0;
        for (int i = 0; i < count && count > 1; i++)
        {
            var (a, b) = (wheels[i], wheels[(i + 1) % count]);
            Vector2 from = a.Centre + outs[i] * (a.Radius + track.Lift), to = b.Centre + outs[i] * (b.Radius + track.Lift);
            float run = Vector2.Distance(from, to);
            if (run > 0) _stretches.Add(new Stretch(length, run, from, (to - from) / run, outs[i], 0));
            length += run;

            var next = outs[(i + 1) % count];
            float radius = b.Radius + track.Lift;
            float sweep = MathF.Atan2(next.Y, next.X) - MathF.Atan2(outs[i].Y, outs[i].X);
            if (sweep < 0) sweep += MathF.Tau;
            if (sweep > WidestTurn) sweep = 0;
            float round = sweep * radius;
            if (round > 0) _stretches.Add(new Stretch(length, round, b.Centre, default, outs[i], radius));
            length += round;
        }

        Length = length;
    }

    /// <summary>
    /// Twice the area the wheels' centres go round, positive counter-clockwise.
    /// </summary>
    static float Area(List<TrackWheel> wheels)
    {
        float area = 0;
        for (int i = 0; i < wheels.Count; i++)
        {
            var (a, b) = (wheels[i].Centre, wheels[(i + 1) % wheels.Count].Centre);
            area += a.X * b.Y - b.X * a.Y;
        }

        return area;
    }

    /// <summary>
    /// The direction from both wheels' centres to their common outer tangent on the right of the way from <paramref name="a"/> to
    /// <paramref name="b"/> (the loop's outside, going counter-clockwise).
    /// </summary>
    static Vector2 Outside(TrackWheel a, TrackWheel b)
    {
        var way = b.Centre - a.Centre;
        float apart = way.Length();
        if (apart <= 0) return -Vector2.UnitY;

        way /= apart;
        float lean = Math.Clamp((a.Radius - b.Radius) / apart, -1, 1);
        return way * lean + new Vector2(way.Y, -way.X) * MathF.Sqrt(1 - lean * lean);
    }

    /// <summary>
    /// The point <paramref name="along"/> the line (units, any number: the loop goes round) and the outside's direction there.
    /// </summary>
    public (Vector2 At, Vector2 Out) Point(double along)
    {
        if (!(Length > 0)) return (default, Vector2.UnitY);

        float s = (float)(along % Length);
        if (s < 0) s += Length;
        var stretch = _stretches[^1];
        foreach (var candidate in _stretches)
        {
            if (s >= candidate.Start + candidate.Length) continue;

            stretch = candidate;
            break;
        }

        float into = Math.Clamp(s - stretch.Start, 0, stretch.Length);
        if (stretch.Radius <= 0) return (stretch.From + stretch.Along * into, stretch.Out);

        float angle = MathF.Atan2(stretch.Out.Y, stretch.Out.X) + into / stretch.Radius;
        var radial = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        return (stretch.From + radial * stretch.Radius, radial);
    }

    /// <summary>
    /// The unit's pieces in the wheel's own space (x its axle, the hub its origin) with the belt run on by <paramref name="travel"/> (units,
    /// the way the wheel rolled, forward positive): each drawn wheel turned by it, each link at its place on the line facing out. A mirrored
    /// unit is turned half round by its wheel's pose, so its belt runs the other way in its own space. <paramref name="centres"/> are the
    /// wheels' places this frame for a long belt (null: the track's own).
    /// </summary>
    public static void Pieces(TrackDefinition track, double travel, bool mirrored, List<(string Mesh, Quaternion Turn, Vector3 At)> into,
        IReadOnlyList<Vector2>? centres = null)
    {
        var belt = centres is null ? Of(track) : new TrackBelt(track, centres);
        double run = mirrored ? -travel : travel;
        for (int i = 0; i < track.Wheels.Count; i++)
        {
            var wheel = track.Wheels[i];
            if (wheel.Mesh is null) continue;

            var centre = centres?[i] ?? wheel.Centre;
            var roll = Quaternion.CreateFromAxisAngle(Vector3.UnitX, (float)(run / wheel.Radius % Math.Tau));
            into.Add((wheel.Mesh, roll, new Vector3(0, centre.Y, centre.X)));
        }

        if (!(belt.Length > 0)) return;

        double pitch = belt.Length / track.Links;
        // The line goes counter-clockwise seen from the unit's right, a belt rolling forward clockwise.
        double first = -(run % pitch);
        for (int i = 0; i < track.Links; i++)
        {
            var (at, outside) = belt.Point(first + i * pitch);
            var facing = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.Atan2(outside.X, outside.Y));
            into.Add((track.Link, facing, new Vector3(0, at.Y, at.X)));
        }
    }
}
