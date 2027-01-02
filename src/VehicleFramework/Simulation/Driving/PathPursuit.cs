using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Following a path: the point of it the vehicle heads for, the one it aims at, the turn that takes it there (pure pursuit: the one that
/// would arc it through that point), and how far it has left.
/// </summary>
internal static class PathPursuit
{
    /// <summary>
    /// How many times the aim is brought nearer to clear closed ground, and the share of its distance it keeps each time.
    /// </summary>
    const int ClearTries = 5;
    const float ClearShrink = 0.6f;

    /// <summary>
    /// Passes every path point (but the last) the vehicle is already beyond: past the line across the path's way in at that point (the first point,
    /// the search's start, once the vehicle is within its own radius of it). A point slid past is not driven back to.
    /// </summary>
    internal static void Advance(IReadOnlyList<Vector3> path, ref int next, Vector2 at, float radius)
    {
        while (next < path.Count - 1)
        {
            // The first point (where the vehicle was when the path was asked for) is passed within the radius, or once the vehicle is past it
            // along the first leg: a path that came in while it drove on started behind it, and it turned back for it.
            var point = Flat(path[next]);
            // A later point is passed once the body is over it too: beside a point where the path turns back sharply the vehicle was
            // never past its line, and kept trying to turn onto it on the spot.
            bool passed = next == 0
                ? Vector2.Distance(at, point) < radius || Vector2.Dot(at - point, Flat(path[1]) - point) > 0
                : Vector2.Dot(at - point, point - Flat(path[next - 1])) >= 0 || Vector2.Distance(at, point) < radius;
            if (!passed) break;

            next++;
        }
    }

    /// <summary>
    /// The way <paramref name="v"/> has left to its goal: along its path, or straight there while it has none (0 without a goal).
    /// </summary>
    internal static float Remaining(Vehicle v) => v.Route.Goal is { } goal ? Remaining(v, goal) : 0;

    /// <summary>
    /// The way <paramref name="v"/> has left to <paramref name="goal"/>: along its path, or straight there while it has none.
    /// </summary>
    internal static float Remaining(Vehicle v, Vector3 goal)
    {
        var at = Flat(v.Position);
        return v.Route.Path.Count > 0 && v.Route.Next < v.Route.Path.Count ? Left(v.Route, at) : Vector2.Distance(at, Flat(goal));
    }

    /// <summary>
    /// The distance left along the path: to its next point, then along the rest, then from its end to the goal (<see cref="VehicleRoute.Beyond"/>).
    /// </summary>
    internal static float Left(VehicleRoute route, Vector2 at)
    {
        float left = route.Beyond + Vector2.Distance(at, Flat(route.Path[route.Next]));
        for (int k = route.Next; k < route.Path.Count - 1; k++) left += Vector2.Distance(Flat(route.Path[k]), Flat(route.Path[k + 1]));

        return left;
    }

    /// <summary>
    /// The point <paramref name="reach"/> along the path from the vehicle (through its next point; the last point when the path is shorter).
    /// </summary>
    internal static Vector2 Aim(IReadOnlyList<Vector3> path, int next, Vector2 at, float reach)
    {
        var from = at;
        for (int k = next; k < path.Count; k++)
        {
            var to = Flat(path[k]);
            float length = Vector2.Distance(from, to);
            if (length >= reach) return from + (to - from) * (reach / length);

            reach -= length;
            from = to;
        }

        return from;
    }

    /// <summary>
    /// The aim brought nearer along the path until the vehicle, with what it tows, passes clear of closed ground on the straight line to it (pure
    /// pursuit cuts a path's corners, and the line to a far aim crossed the rock the path went round); no nearer than half the body's length.
    /// </summary>
    internal static Vector2 ClearAim(Vehicle v, VehicleRoute route, GroundMap map, Vector2 at, Vector2 aim)
    {
        float reach = Vector2.Distance(at, aim), least = v.Definition.Size.Z / 2, half = TrainShape.HalfWidth(v);
        for (int k = 0; k < ClearTries && reach > least && !Clear(map, at, aim, half); k++)
        {
            reach = MathF.Max(least, reach * ClearShrink);
            aim = Aim(route.Path, route.Next, at, reach);
        }

        return aim;
    }

    /// <summary>
    /// Whether a band <paramref name="half"/> wide each side of the line from <paramref name="a"/> to <paramref name="b"/> crosses no closed cell
    /// (cells not worked out yet count as open, and sheer ones beside the line, <see cref="GroundMap.CellAt"/>).
    /// </summary>
    internal static bool Clear(GroundMap map, Vector2 a, Vector2 b, float half)
    {
        var along = b - a;
        float length = along.Length();
        if (length < 1) return true;

        // Lanes a cell apart at most: three lines across a wide body let a tree between them through.
        var side = new Vector2(along.Y, -along.X) / length * half;
        int steps = (int)MathF.Ceiling(length / (GroundMap.Cell / 2)), lanes = Math.Max(1, (int)MathF.Ceiling(half / GroundMap.Cell));
        for (int i = 1; i <= steps; i++)
        {
            var p = a + along * (i / (float)steps);
            for (int s = -lanes; s <= lanes; s++)
            {
                var q = p + side * (s / (float)lanes);
                if (map.TryAt(q.X, q.Y, out byte cost) && cost == GroundMap.Closed && (s == 0 || !map.Sheer(q.X, q.Y))) return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The aim's angle off the nose (positive toward the vehicle's +x) and the steering turn that arcs the vehicle through it (pure pursuit:
    /// atan(2 L sin a / d), L the wheelbase, d the distance).
    /// </summary>
    internal static (float Angle, float Turn) Pursuit(Vehicle v, Vector2 at, Vector2 aim)
    {
        var forward = Nose(v);
        var side = new Vector2(forward.Y, -forward.X);
        var to = aim - at;
        float angle = MathF.Atan2(Vector2.Dot(to, side), Vector2.Dot(to, forward));
        float distance = MathF.Max(to.Length(), 1);
        return (angle, MathF.Atan(2 * Cornering.Wheelbase(v.Definition) * MathF.Sin(angle) / distance));
    }
}
