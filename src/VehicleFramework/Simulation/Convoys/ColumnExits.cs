using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A parked vehicle's way out of a cluster of others (engine choice): backing straight first or not, then ahead a straight stretch, an arc
/// toward the way out and a straight stretch on until it is past the cluster's front, whose whole swept body comes no nearer any body round
/// it than <see cref="Margin"/> (nor nearer than it stood, for one closer already) and stays on open ground. The bodies are rows of discs
/// that cover their boxes. Pure geometry, the same answer for the same bodies.
/// </summary>
internal static class ColumnExits
{
    /// <summary>
    /// The room kept between the swept body and every other body (units), and the step its poses are checked at (units).
    /// </summary>
    const float Margin = 8, Step = 5;
    /// <summary>
    /// How much nearer than it stood a body may come to one it stands close to already (units: the poses' rounding).
    /// </summary>
    const float Slack = 1;
    /// <summary>
    /// The arc's radius over the vehicle's tightest turning circle (its driver's pursuit does not hold full lock), and the least a
    /// skid-steered one's arc is checked at (radians of its turn on the spot a step).
    /// </summary>
    const float TurnShare = 1.4f, SpotStep = 0.15f;
    /// <summary>
    /// The straight stretches tried before the arc (body lengths), and how far off the way out its heading may stay without an arc (radians).
    /// </summary>
    static readonly float[] Leads = [0, 0.5f, 1, 1.5f, 2, 3];
    const float Facing = 0.2f;
    /// <summary>
    /// The straight stretches tried backing first (body lengths), and how much a unit backed counts against a unit ahead.
    /// </summary>
    static readonly float[] Backs = [0, 0.5f, 1, 1.5f];
    const float BackCost = 1.5f;
    /// <summary>
    /// The least straight stretch after the arc (body lengths), and the room past the cluster's front it ends at (units).
    /// </summary>
    const float LeastTail = 1, Beyond = 30;
    /// <summary>
    /// The spacing of the points the driver is given (units).
    /// </summary>
    const float PointGap = 10;

    /// <summary>
    /// A body on the ground: its middle, its heading (unit), its length and its width (units).
    /// </summary>
    public readonly record struct Body(Vector2 At, Vector2 Forward, float Length, float Width)
    {
        public static Body Of(Vehicle v)
        {
            var forward = new Vector2(v.Forward.X, v.Forward.Z);
            forward = forward.LengthSquared() > 1e-6f ? Vector2.Normalize(forward) : Vector2.UnitY;
            return new Body(new Vector2(v.Position.X, v.Position.Z), forward, v.Definition.Size.Z, 2 * v.Definition.HalfWidth);
        }
    }

    public readonly record struct Disc(Vector2 At, float Radius);

    /// <summary>
    /// A way out: how far it backs straight first (units, 0: not), the points it then drives ahead (from where the backing ends) and its
    /// length (units, backing weighed by <see cref="BackCost"/>).
    /// </summary>
    public sealed record Way(float Back, IReadOnlyList<Vector2> Points, float Length);

    /// <summary>
    /// Adds the discs covering <paramref name="body"/> (a row along its length, each covering its piece of the box) to <paramref name="into"/>.
    /// </summary>
    public static void Discs(Body body, List<Disc> into)
    {
        int count = Math.Max(1, (int)MathF.Ceiling(body.Length / MathF.Max(body.Width, 1)));
        float piece = body.Length / count;
        float radius = MathF.Sqrt(body.Width * body.Width + piece * piece) / 2;
        for (int k = 0; k < count; k++)
            into.Add(new Disc(body.At + body.Forward * ((k + 0.5f) * piece - body.Length / 2), radius));
    }

    /// <summary>
    /// The same for every body of <paramref name="train"/>.
    /// </summary>
    public static void Discs(Train train, List<Disc> into)
    {
        foreach (var v in train) Discs(Body.Of(v), into);
    }

    /// <summary>
    /// How far <paramref name="body"/>'s nearest disc is from the nearest of <paramref name="blocks"/>, past both radii (units; negative: they
    /// overlap; <see cref="float.MaxValue"/> with none).
    /// </summary>
    public static float Gap(Body body, IReadOnlyList<Disc> blocks)
    {
        var own = new List<Disc>();
        Discs(body, own);
        float gap = float.MaxValue;
        foreach (var a in own)
            foreach (var b in blocks)
                gap = MathF.Min(gap, Vector2.Distance(a.At, b.At) - a.Radius - b.Radius);

        return gap;
    }

    /// <summary>
    /// The same for the nearest body of <paramref name="train"/>.
    /// </summary>
    public static float Gap(Train train, IReadOnlyList<Disc> blocks)
    {
        float gap = float.MaxValue;
        foreach (var v in train) gap = MathF.Min(gap, Gap(Body.Of(v), blocks));

        return gap;
    }

    /// <summary>
    /// The shortest way out for <paramref name="body"/> (turning on <paramref name="turning"/>, its tightest turning circle; 0: on the spot)
    /// toward <paramref name="way"/> (unit) until its middle is <paramref name="front"/> along it (plus <see cref="Beyond"/>): each straight
    /// backing of <see cref="Backs"/>, each lead of <see cref="Leads"/>, each side, its swept body clear of <paramref name="blocks"/> and on
    /// ground <paramref name="open"/> lets it (null: any); null when none is.
    /// </summary>
    public static Way? Find(Body body, float turning, Vector2 way, float front, IReadOnlyList<Disc> blocks, Func<Vector2, bool>? open) =>
        Find(body, turning, way, front, blocks, open, out _, out _);

    /// <summary>
    /// As <see cref="Find(Body, float, Vector2, float, IReadOnlyList{Disc}, Func{Vector2, bool}?)"/>, with how many of the ways tried met a
    /// body and how many bad ground (for the trace). One that can't back (<paramref name="backs"/>) tries only the ways straight ahead.
    /// </summary>
    public static Way? Find(Body body, float turning, Vector2 way, float front, IReadOnlyList<Disc> blocks, Func<Vector2, bool>? open,
        out int bodies, out int ground, bool backs = true)
    {
        (bodies, ground) = (0, 0);
        var room = Room(body, blocks);
        Way? best = null;
        foreach (float back in Backs)
        {
            if (back > 0 && !backs) break;

            var backing = new List<(Vector2, Vector2)>();
            for (float d = 0; d <= back * body.Length; d += Step) backing.Add((body.At - body.Forward * d, body.Forward));
            var from = body with { At = body.At - body.Forward * (back * body.Length) };
            backing.Add((from.At, from.Forward));
            if (Free(body, backing, blocks, room, open) is { } stop)
            {
                if (stop) bodies++;
                else ground++;
                continue;
            }

            foreach (float lead in Leads)
            {
                foreach (float side in (ReadOnlySpan<float>)[1, -1])
                {
                    var poses = Poses(from, turning * TurnShare, side, lead * body.Length, way, front + Beyond, out float length);
                    length += back * body.Length * BackCost;
                    if (best is not null && length >= best.Length) continue;
                    if (Free(body, poses, blocks, room, open) is { } met)
                    {
                        if (met) bodies++;
                        else ground++;
                        continue;
                    }

                    best = new Way(back * body.Length, Points(poses), length);
                }
            }
        }

        return best;
    }

    /// <summary>
    /// The room the body must keep from each block: <see cref="Margin"/>, or less where it stands nearer already (its discs overlap the
    /// block's where the boxes are close: it may slide along, not come nearer). Nearer is measured from the line of its discs' middles (on past
    /// its ends for a block beside it), not from the discs where they stand: sliding along a neighbour parked beside it a little ahead or
    /// behind, its discs came abreast of the neighbour's and nearer than they had stood, and a vehicle between two others had no way out ahead.
    /// </summary>
    static float[] Room(Body body, IReadOnlyList<Disc> blocks)
    {
        var own = new List<Disc>();
        Discs(body, own);
        Vector2 first = own[0].At, last = own[^1].At, line = last - first;
        float length = line.LengthSquared();
        var room = new float[blocks.Count];
        for (int i = 0; i < blocks.Count; i++)
        {
            var at = blocks[i].At;
            float t = length > 0 ? Vector2.Dot(at - first, line) / length : 0;
            // Beside the body the line runs on (it slides past), ahead of or behind it the line ends at its discs.
            if (MathF.Abs(Vector2.Dot(at - first, Right(body.Forward))) < body.Width / 2) t = Math.Clamp(t, 0, 1);
            float gap = Vector2.Distance(at, first + line * t) - own[0].Radius - blocks[i].Radius;
            room[i] = MathF.Min(Margin, gap - Slack);
        }

        return room;
    }

    /// <summary>
    /// The poses along one way out, a <see cref="Step"/> apart: <paramref name="lead"/> straight ahead, an arc of <paramref name="radius"/> to
    /// <paramref name="side"/> (1: right) until it heads along <paramref name="way"/> (none when it does within <see cref="Facing"/>), then
    /// straight on until its middle is <paramref name="front"/> along the way, at least <see cref="LeastTail"/> body lengths.
    /// </summary>
    static List<(Vector2 At, Vector2 Forward)> Poses(Body body, float radius, float side, float lead, Vector2 way, float front, out float length)
    {
        var poses = new List<(Vector2, Vector2)>();
        var (at, forward) = (body.At, body.Forward);
        for (float d = 0; d < lead; d += Step) poses.Add((at + forward * d, forward));
        at += forward * lead;
        length = lead;

        float off = MathF.Atan2(Vector2.Dot(way, Right(forward)), Vector2.Dot(way, forward));
        float sweep = side > 0 ? off : -off;
        if (sweep < 0) sweep += MathF.Tau;
        if (sweep < Facing || sweep > MathF.Tau - Facing) sweep = 0;

        if (sweep > 0)
        {
            var centre = at + Right(forward) * (side * radius);
            float step = radius > Step ? Step / radius : SpotStep;
            for (float a = 0; a < sweep; a += step)
            {
                var heading = Turn(forward, side * a);
                poses.Add((centre - Right(heading) * (side * radius), heading));
            }

            forward = Turn(forward, side * sweep);
            at = centre - Right(forward) * (side * radius);
            length += MathF.Max(radius, body.Width / 2) * sweep;
        }

        float tail = MathF.Max(LeastTail * body.Length, front - Vector2.Dot(at, way));
        for (float d = 0; d < tail; d += Step) poses.Add((at + forward * d, forward));
        poses.Add((at + forward * tail, forward));
        length += tail;
        return poses;
    }

    /// <summary>
    /// What stops <paramref name="body"/> along <paramref name="poses"/>: null nothing, true a body, false the ground.
    /// </summary>
    static bool? Free(Body body, List<(Vector2 At, Vector2 Forward)> poses, IReadOnlyList<Disc> blocks, float[] room, Func<Vector2, bool>? open)
    {
        int count = Math.Max(1, (int)MathF.Ceiling(body.Length / MathF.Max(body.Width, 1)));
        float piece = body.Length / count;
        float radius = MathF.Sqrt(body.Width * body.Width + piece * piece) / 2;
        foreach (var (at, forward) in poses)
        {
            for (int k = 0; k < count; k++)
            {
                var disc = at + forward * ((k + 0.5f) * piece - body.Length / 2);
                for (int i = 0; i < blocks.Count; i++)
                {
                    float least = radius + blocks[i].Radius + room[i];
                    if (Vector2.DistanceSquared(disc, blocks[i].At) < least * least) return true;
                }
            }

            if (open is not null && (!open(at) || !open(at + forward * (body.Length / 2)) || !open(at - forward * (body.Length / 2)))) return false;
        }

        return null;
    }

    /// <summary>
    /// The points the driver follows: the poses' places about <see cref="PointGap"/> apart, the last one always.
    /// </summary>
    static List<Vector2> Points(List<(Vector2 At, Vector2 Forward)> poses)
    {
        var points = new List<Vector2> { poses[0].At };
        for (int k = 1; k < poses.Count; k++)
            if (Vector2.Distance(points[^1], poses[k].At) >= PointGap || k == poses.Count - 1) points.Add(poses[k].At);

        return points;
    }

    /// <summary>
    /// The bodies of a way out's points from <paramref name="from"/> on (the heading along the way between them), every other one: what a
    /// vehicle still on it will sweep.
    /// </summary>
    public static void Sweep(IReadOnlyList<Vector2> points, int from, float length, float width, List<Disc> into)
    {
        for (int k = Math.Max(1, from); k < points.Count; k += 2)
        {
            var along = points[k] - points[k - 1];
            if (along.LengthSquared() < 1e-6f) continue;

            Discs(new Body(points[k], Vector2.Normalize(along), length, width), into);
        }
    }

    /// <summary>
    /// The right of a heading (the convention of the trail's sides: x right of +z).
    /// </summary>
    public static Vector2 Right(Vector2 forward) => new(forward.Y, -forward.X);

    static Vector2 Turn(Vector2 forward, float angle) => forward * MathF.Cos(angle) + Right(forward) * MathF.Sin(angle);
}
