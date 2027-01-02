using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Drives a far way ahead of the vehicle as its driver will: the near search itself (<see cref="GroundPaths"/>, the
/// body's width, the buildings and the foliage) toward the point <see cref="Ahead"/> units on along the way, <see cref="Advance"/> units of
/// what it finds taken, and again from there. What it gets through is the way the near searches will find; where it makes no headway, the
/// far search goes round (<see cref="Result.Barrier"/>). The far search's own check counts a cell's closed share and took a row of rocks
/// across it, or a gap narrower than the body, for open ground. Safe on any thread.
/// </summary>
internal static class FarCheck
{
    /// <summary>
    /// How far along the way each search heads (units; a near search's window holds it with room to spare), how much of its answer is taken
    /// before the next, and the searches made at most.
    /// </summary>
    const float Ahead = 600, Advance = 250;
    const int MaxSteps = 400;
    /// <summary>
    /// How much nearer along the way a search must bring it to count as headway (units), how many in a row without stop it, and how near
    /// the way's end is there.
    /// </summary>
    const float Headway = 30, There = 150;
    const int MaxStalls = 4;
    /// <summary>
    /// The least and the most radius of the ground closed where it made no headway (units).
    /// </summary>
    const float LeastBarrier = 150, MostBarrier = 400;
    /// <summary>
    /// The least squared distance (units squared) between two points of the driven way for the heading to be taken from them, how often
    /// (in searches) the map is told the points, and how far the target creeps on when the vehicle has got near it (units).
    /// </summary>
    const float MinHeadingSquared = 100, CarrotStep = Advance / 5;
    const int ReportEvery = 3;

    /// <summary>
    /// What a check asks with: the body's half width, the spots closed for its near searches (where it got stuck) and the steepest ground
    /// it drives up by ground type (<see cref="ClimbLimits"/>).
    /// </summary>
    public readonly record struct Ask(float HalfWidth, IReadOnlyList<GroundPaths.Block> Blocks, float[] Climb)
    {
        /// <summary>
        /// The level's roads (<see cref="RoadCells"/>; null: none).
        /// </summary>
        public Meitou.Simulation.Towns.RoadNetwork? Roads { get; init; }
        /// <summary>
        /// The steepest the ground may lean across the way (<see cref="GroundPaths.Ask.Tilt"/>).
        /// </summary>
        public float? Tilt { get; init; }
        /// <summary>
        /// Told the points driven so far every few searches (the map; null: nobody).
        /// </summary>
        public Action<List<Vector3>>? Driven { get; init; }
        /// <summary>
        /// Whether the plan is given up (asked every search; null: never).
        /// </summary>
        public Func<bool>? Cancelled { get; init; }
        /// <summary>
        /// The radius of the vehicle's tightest turn (units; 0: it turns on the spot) and where it heads at the way's start. Each
        /// search starts with a turn it can make from where the last one left it heading: without, a way doubled back on itself in
        /// hairpins up a slope, and the car had to turn round on the spot at each, where it stuck.
        /// </summary>
        public float Turn { get; init; }
        public Vector2 Forward { get; init; } = Vector2.UnitY;
        /// <summary>
        /// Whether every bend is no tighter than that (<see cref="GroundPaths.Ask.InOneGo"/>, <see cref="GroundPaths.Ask.OrAny"/>).
        /// </summary>
        public bool InOneGo { get; init; }
        public bool OrAny { get; init; }

        /// <summary>
        /// A near search of the check, from <paramref name="from"/> heading <paramref name="forward"/> to <paramref name="target"/> on the way.
        /// </summary>
        public GroundPaths.Ask Near(Vector3 from, Vector2 forward, Vector3 target) =>
            new(from, forward, target, false, null, HalfWidth, Turn, Blocks) { Climb = Climb, Roads = Roads, Tilt = Tilt, InOneGo = InOneGo, OrAny = OrAny };
    }

    /// <summary>
    /// A check's answer: the points driven from the way's start on, how far along the way they reach (units), the ground to close where it
    /// made no headway (null: none), whether it stopped at ground whose collision is not read yet, and the searches made.
    /// </summary>
    public readonly record struct Result(List<Vector3> Points, float Length, (Vector2 At, float Radius)? Barrier, bool Unread, int Legs)
    {
        /// <summary>
        /// Each point's ground cost (<see cref="GroundPaths.Found.Costs"/>: what the driver slows for).
        /// </summary>
        public List<float> Costs { get; init; } = [];
    }

    /// <summary>
    /// Drives <paramref name="way"/> from its first point on, until its end, a stretch it makes no headway on, or ground not read yet.
    /// </summary>
    public static Result Check(GroundMap map, IReadOnlyList<Vector3> way, Ask ask)
    {
        var points = new List<Vector3> { way[0] };
        var costs = new List<float> { 1 };
        float total = Length(way), carrot = MathF.Min(total, Ahead), best = 0;
        int stalls = 0, steps = 0;
        for (; steps < MaxSteps; steps++)
        {
            if (ask.Cancelled?.Invoke() == true) return new Result(points, best, null, true, steps) { Costs = costs };

            var (at, target) = (points[^1], PointAt(way, carrot));
            var heading = ask.Forward;
            for (int k = points.Count - 1; k > 0; k--)
            {
                var last = Flat(points[^1]) - Flat(points[k - 1]);
                if (last.LengthSquared() < MinHeadingSquared) continue;

                heading = Vector2.Normalize(last);
                break;
            }

            var found = GroundPaths.Find(map, ask.Near(at, heading, target));
            if (!found.Whole) return new Result(points, best, null, true, steps) { Costs = costs };

            if (found.Points.Count > 1) Take(points, costs, found, ask.InOneGo);
            else if (!found.Reached) break;

            if (ask.Driven is not null && steps % ReportEvery == ReportEvery - 1) ask.Driven(points);

            at = points[^1];
            float left = Vector2.Distance(Flat(at), Flat(target));
            if (carrot >= total && (left <= There || found.Reached && found.Points.Count < 2)) return new Result(points, total, null, false, steps + 1) { Costs = costs };

            float along = carrot - left;
            (best, stalls) = along > best + Headway ? (along, 0) : (best, stalls + 1);
            if (stalls >= MaxStalls) break;

            while (carrot < total && Vector2.Distance(Flat(at), Flat(PointAt(way, carrot))) < Ahead) carrot = MathF.Min(total, carrot + CarrotStep);
        }

        // What stopped it lies between where it got to and where it headed.
        var (end, aim) = (Flat(points[^1]), Flat(PointAt(way, carrot)));
        float radius = Math.Clamp(Vector2.Distance(end, aim) / 2, LeastBarrier, MostBarrier);
        return new Result(points, best, ((end + aim) / 2, radius), false, steps) { Costs = costs };
    }

    /// <summary>
    /// Adds the first <see cref="Advance"/> units of <paramref name="found"/>'s way (from its second point on) to <paramref name="points"/>,
    /// with their ground costs; with <paramref name="round"/> no less than half of a leg, which the bend before it needs to be driven in one go.
    /// </summary>
    static void Take(List<Vector3> points, List<float> costs, GroundPaths.Found found, bool round)
    {
        var path = found.Points;
        float left = Advance;
        for (int k = 1; k < path.Count && left > 0; k++)
        {
            float length = Vector2.Distance(Flat(path[k - 1]), Flat(path[k]));
            points.Add(length <= left || length <= 0 ? path[k] : Vector3.Lerp(path[k - 1], path[k], round ? MathF.Max(0.5f, left / length) : left / length));
            costs.Add(found.Costs[k]);
            left -= length;
        }
    }

    /// <summary>
    /// The way's length (units, flat).
    /// </summary>
    public static float Length(IReadOnlyList<Vector3> way)
    {
        float length = 0;
        for (int k = 0; k + 1 < way.Count; k++) length += Vector2.Distance(Flat(way[k]), Flat(way[k + 1]));

        return length;
    }

    /// <summary>
    /// The way from <paramref name="along"/> units along it on: the point there, then its points after it.
    /// </summary>
    public static IEnumerable<Vector3> Tail(IReadOnlyList<Vector3> way, float along)
    {
        yield return PointAt(way, along);

        for (int k = 0; k + 1 < way.Count; k++)
        {
            along -= Vector2.Distance(Flat(way[k]), Flat(way[k + 1]));
            if (along < 0) yield return way[k + 1];
        }
    }

    /// <summary>
    /// The point <paramref name="along"/> units along the way (its end past its length).
    /// </summary>
    static Vector3 PointAt(IReadOnlyList<Vector3> way, float along)
    {
        for (int k = 0; k + 1 < way.Count; k++)
        {
            float length = Vector2.Distance(Flat(way[k]), Flat(way[k + 1]));
            if (along <= length && length > 0) return Vector3.Lerp(way[k], way[k + 1], along / length);

            along -= length;
        }

        return way[^1];
    }
}
