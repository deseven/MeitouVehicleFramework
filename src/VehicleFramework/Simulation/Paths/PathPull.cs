using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A plan's way, found on a grid and stitched from many short searches, made one a driver follows at speed: its small kinks dropped
/// (<see cref="Straighten"/>), then pulled straight where the ground allows (<see cref="Pull"/>). A line that replaces a stretch of the way
/// is ground no search looked at: every rule the searches obey (<see cref="GroundPaths.Ask"/>, and what <see cref="GroundPaths"/> keeps by
/// itself) is asked again here (<see cref="Clear"/>), and a new one has to be added to both, or the shortcut breaks it. Not the preference
/// for roads: that is a cost of <see cref="RoadCells"/>, which the map's cells asked here don't hold.
/// </summary>
internal static class PathPull
{
    /// <summary>
    /// How far a point may lie off the line between the points kept either side of it and be dropped (units: well within the room the
    /// searches keep round the body), and how many points one line may replace.
    /// </summary>
    const float StraightWithin = 5;
    const int StraightMost = 40;

    /// <summary>
    /// Drops the points that lie within <see cref="StraightWithin"/> of the line between their neighbours kept: the way is stitched
    /// from many short searches, and where two meet it kinks a little; the driver brakes for each kink as for a bend, the harder the
    /// shorter the legs (a car crawled through flat swamp at 10 km/h). A point kept takes the worst ground cost of those dropped
    /// before it.
    /// </summary>
    internal static void Straighten(List<Vector3> points, List<float> costs)
    {
        var kept = new List<Vector3> { points[0] };
        var keptCosts = new List<float> { costs[0] };
        int from = 0;
        while (from < points.Count - 1)
        {
            int to = from + 1;
            for (int far = from + 2; far < points.Count && far <= from + StraightMost; far++)
            {
                if (!Straight(points, from, far)) break;

                to = far;
            }

            float worst = 1;
            for (int k = from + 1; k <= to; k++) worst = MathF.Max(worst, costs[k]);

            kept.Add(points[to]);
            keptCosts.Add(worst);
            from = to;
        }

        points.Clear();
        points.AddRange(kept);
        costs.Clear();
        costs.AddRange(keptCosts);
    }

    /// <summary>
    /// Whether every point between two lies within <see cref="StraightWithin"/> of the line between them.
    /// </summary>
    static bool Straight(List<Vector3> points, int from, int to)
    {
        Vector2 a = Flat(points[from]), b = Flat(points[to]);
        float length = Vector2.DistanceSquared(a, b);
        for (int k = from + 1; k < to; k++)
        {
            var p = Flat(points[k]);
            float t = length > 0 ? Math.Clamp(Vector2.Dot(p - a, b - a) / length, 0, 1) : 0;
            if (Vector2.Distance(p, Vector2.Lerp(a, b, t)) > StraightWithin) return false;
        }

        return true;
    }

    /// <summary>
    /// How long a straight line may replace a stretch of the way (units), how many points it may skip, how far apart it is looked at
    /// (units: a cell), and over how many samples a climb is measured (three cells, as the near search's).
    /// </summary>
    const float PullMost = 2000, PullStep = GroundMap.Cell;
    /// <summary>
    /// How much dearer than the stretch it replaces a cell of a straight line may be (a share).
    /// </summary>
    const float CostSlack = 1.05f;
    const int PullPoints = 60, PullBase = 3;

    /// <summary>
    /// Pulls the way straight where the ground allows: each point is joined to the farthest later one a straight line reaches with the
    /// body's width and its room clear of closed ground, over ground costing no more than the stretch it replaces, none of it steeper
    /// than the vehicle drives up, no climb along it past its limit, none leaning across it more than the searches allow
    /// (<see cref="RoutePlanner.Ask.Tilt"/>), no patch closed for the plan in its way (a parked vehicle) and no bend at its ends that the vehicle
    /// has to get round in one go and can't (<see cref="GroundPaths.Ask.InOneGo"/>). A way found on a grid weaves
    /// in steps of 45 degrees over open ground, and the driver brakes for each step (bends held a car to a third of its speed across a flat
    /// swamp).
    /// </summary>
    internal static void Pull(GroundMap fine, RoutePlanner.Ask ask, List<Vector3> points, List<float> costs)
    {
        var kept = new List<Vector3> { points[0] };
        var keptCosts = new List<float> { costs[0] };
        int from = 0;
        while (from < points.Count - 1)
        {
            int to = from + 1;
            float worst = MathF.Max(1, costs[to]), cost = worst;
            for (int far = from + 2; far < points.Count && far <= from + PullPoints; far++)
            {
                worst = MathF.Max(worst, costs[far]);
                if (Vector2.Distance(Flat(points[from]), Flat(points[far])) > PullMost) break;
                if (ask.InOneGo && !GroundPaths.Rounds(kept, ask.Forward, Flat(points[far]), far + 1 < points.Count ? Flat(points[far + 1]) : null, ask.Circle)) continue;
                if (Clear(fine, ask, points[from], points[far], worst)) (to, cost) = (far, worst);
            }

            if (to == from + 1) cost = costs[to];

            kept.Add(points[to]);
            keptCosts.Add(cost);
            from = to;
        }

        points.Clear();
        points.AddRange(kept);
        costs.Clear();
        costs.AddRange(keptCosts);
    }

    /// <summary>
    /// Whether the body drives the straight line from <paramref name="a"/> to <paramref name="b"/> (<see cref="Pull"/>'s rules), over
    /// ground costing no more than <paramref name="worst"/>. A walker's map holds its rule for slopes in its closed cells, and those closed for its
    /// feet alone (<see cref="GroundMap.CellAt"/>) may lie beside the line.
    /// </summary>
    static bool Clear(GroundMap fine, RoutePlanner.Ask ask, Vector3 a, Vector3 b, float worst)
    {
        Vector2 start = Flat(a), way = Flat(b) - start;
        float length = way.Length();
        if (length < PullStep) return true;

        var along = way / length;
        foreach (var block in ask.Blocks)
        {
            // The room the searches keep from a closed patch; one only dearer (a way another is about to drive) is kept off by its own radius.
            float keep = block.Cost > 1 ? block.Radius : block.Radius + ask.HalfWidth + GroundPaths.Margin;
            var nearest = start + along * Math.Clamp(Vector2.Dot(block.At - start, along), 0, length);
            if (Vector2.DistanceSquared(nearest, block.At) < keep * keep) return false;
        }

        var across = new Vector2(-along.Y, along.X);
        int steps = (int)MathF.Ceiling(length / PullStep), room = (int)MathF.Ceiling((ask.HalfWidth + GroundPaths.Margin) / GroundMap.Cell);
        Span<float> heights = stackalloc float[PullBase + 1];
        for (int i = 0; i <= steps; i++)
        {
            var p = start + along * MathF.Min(length, i * PullStep);

            // The body's width and its room: every cell across the line here is open.
            for (int k = -room; k <= room; k++)
            {
                var side = p + across * (k * GroundMap.Cell);
                var beside = fine.CellAt(GroundMap.CellOf(side.X), GroundMap.CellOf(side.Y));
                if (beside.Cost == GroundMap.Closed && (k == 0 || !beside.Sheer)) return false;
            }

            int x = GroundMap.CellOf(p.X), z = GroundMap.CellOf(p.Y);
            var cell = fine.CellAt(x, z);
            if (cell.Cost / GroundMap.Unit > worst * CostSlack) return false;
            if (fine.Feet is not null) continue;

            // Ground steeper than it drives up, whichever way it falls; and the climb along the line over the last cells.
            float limit = ask.Climb[cell.Type];
            float fallX = (fine.CellAt(x + 1, z).Height - fine.CellAt(x - 1, z).Height) / (2 * GroundMap.Cell);
            float fallZ = (fine.CellAt(x, z + 1).Height - fine.CellAt(x, z - 1).Height) / (2 * GroundMap.Cell);
            if (fallX * fallX + fallZ * fallZ > limit * limit) return false;
            if (ask.Tilt is { } tilt && MathF.Abs(fallX * along.Y - fallZ * along.X) > tilt) return false;

            int back = Math.Min(i, PullBase);
            if (back > 0 && (cell.Height - heights[(i - back) % (PullBase + 1)]) / (back * PullStep) > limit) return false;

            heights[i % (PullBase + 1)] = cell.Height;
        }

        return true;
    }
}
