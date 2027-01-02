using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The route a column of hulls sails (<see cref="VehicleColumn.Trail"/>) as a line to keep places by: how far along it and how far off it
/// somebody is, and how much water there is beside it.
/// </summary>
internal static class HullRoute
{
    /// <summary>
    /// The spacing (units) at which the route is sampled: of a hull's path along it, and of the water looked at beside it.
    /// </summary>
    internal const float Step = 40;

    /// <summary>
    /// The stretches ahead (<see cref="Along"/>) looked at for the nearest.
    /// </summary>
    const int AlongReach = 3;

    /// <summary>
    /// Lays the column's route anew: <paramref name="points"/>, none of them on the one before it, and two at least.
    /// </summary>
    internal static void Lay(VehicleColumn column, List<Vector2> points)
    {
        column.Trail.Clear();
        column.Arc.Clear();
        column.Rooms.Clear();
        foreach (var p in points)
        {
            if (column.Trail.Count > 0 && Vector2.Distance(p, column.Trail[^1]) < 1) continue;

            column.Arc.Add(column.Trail.Count == 0 ? 0 : column.Arc[^1] + Vector2.Distance(p, column.Trail[^1]));
            column.Trail.Add(p);
        }

        if (column.Trail.Count == 1)
        {
            column.Trail.Add(column.Trail[0] + Vector2.UnitY);
            column.Arc.Add(1);
        }
    }

    /// <summary>
    /// The point <paramref name="arc"/> along the column's route and the way the route goes there; past either end, on along its first
    /// or last stretch.
    /// </summary>
    internal static (Vector2 At, Vector2 Along) On(VehicleColumn column, float arc)
    {
        var (route, arcs) = (column.Trail, column.Arc);
        int k = arcs.BinarySearch(arc);
        k = Math.Clamp(k >= 0 ? k : ~k - 1, 0, route.Count - 2);
        var along = route[k + 1] - route[k];
        along = along.LengthSquared() > NoDirection ? Vector2.Normalize(along) : Vector2.UnitY;
        return (route[k] + along * (arc - arcs[k]), along);
    }

    /// <summary>
    /// How far along the route <paramref name="at"/> is and how far to its right, by the nearest of the stretches from
    /// <paramref name="from"/> on (a few ahead: a hull does not jump to a later part of a route that comes back past it); the stretch
    /// taken is kept in <paramref name="from"/>.
    /// </summary>
    internal static (float Arc, float Across) Along(VehicleColumn column, Vector2 at, ref int from)
    {
        var (route, arcs) = (column.Trail, column.Arc);
        float best = float.MaxValue, arc = 0, across = 0;
        int taken = from;
        for (int k = Math.Clamp(from, 0, route.Count - 2); k <= Math.Min(from + AlongReach, route.Count - 2); k++)
        {
            var leg = route[k + 1] - route[k];
            float length = MathF.Max(leg.Length(), 1e-3f);
            var along = leg / length;
            float t = Vector2.Dot(at - route[k], along);

            // The ends go on as lines; between, a stretch is its own length.
            float held = Math.Clamp(t, k == 0 ? float.MinValue : 0, k == route.Count - 2 ? float.MaxValue : length);
            float distance = Vector2.Distance(at, route[k] + along * held);
            if (distance >= best) continue;

            (best, taken, arc, across) = (distance, k, arcs[k] + held, Vector2.Dot(at - route[k], new Vector2(along.Y, -along.X)));
        }

        from = taken;
        return (arc, across);
    }

    /// <summary>
    /// How far the water is deep enough for every member to the route's left and right at <paramref name="arc"/> (the terrain at every
    /// heightmap sample out to <paramref name="most"/>; kept per <see cref="Step"/>).
    /// </summary>
    internal static (float Left, float Right) Room(VehicleColumn column, Func<float, float, float> terrain, float arc, float depth, float most)
    {
        int key = (int)MathF.Floor(arc / Step);
        if (column.Rooms.TryGetValue(key, out var known)) return known;

        var (at, along) = On(column, key * Step);
        var right = new Vector2(along.Y, -along.X);
        float Reach(Vector2 side)
        {
            const float step = Meitou.Data.World.WorldLayout.SampleSpacing;
            for (float d = 0; d <= most; d += step)
            {
                var p = at + side * d;
                if (terrain(p.X, p.Y) > Meitou.Data.World.WorldWater.Height - depth) return MathF.Max(0, d - step);
            }

            return most;
        }

        return column.Rooms[key] = (Reach(-right), Reach(right));
    }
}
