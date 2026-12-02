using System.Numerics;
using Meitou.Simulation.Towns;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The level's roads for the ground vehicles' searches (README.md "Planning"): ground off them costs <see cref="OffRoad"/> times more where
/// a search's window holds any, so a way keeps to a road that leads its way and leaves it where the road is too steep for the vehicle or
/// leads elsewhere. The roads are the walkers' (<see cref="RoadNetwork"/>): mostly level, clear ground. Safe on any thread.
/// </summary>
internal static class RoadCells
{
    /// <summary>
    /// What ground off the roads costs more, and how far from a road's line its ground reaches (units; the level's roads are 76.5 wide).
    /// </summary>
    public const float OffRoad = 1.6f, HalfWidth = 40;

    [ThreadStatic] static List<int>? s_roads;

    /// <summary>
    /// Calls <paramref name="mark"/> with points every <paramref name="step"/> units along the roads within <paramref name="radius"/> of
    /// <paramref name="centre"/>; whether there was any.
    /// </summary>
    public static bool Visit(RoadNetwork roads, Vector2 centre, float radius, float step, Action<Vector2> mark)
    {
        var near = s_roads ??= [];
        roads.RoadsNear(centre, radius, near);
        foreach (int road in near)
        {
            var points = roads.PointsOf(road);
            for (int k = 0; k + 1 < points.Length; k++)
            {
                int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(points[k], points[k + 1]) / step));
                for (int i = 0; i <= steps; i++)
                {
                    var p = Vector2.Lerp(points[k], points[k + 1], i / (float)steps);
                    if (Vector2.DistanceSquared(p, centre) <= radius * radius) mark(p);
                }
            }
        }

        return near.Count > 0;
    }
}
