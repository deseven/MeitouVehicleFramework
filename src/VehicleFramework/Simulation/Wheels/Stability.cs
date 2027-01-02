using System.Numerics;
using System.Runtime.CompilerServices;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How easily a ground vehicle on wheels goes over: its tip (the sideways pull, in g, or the tangent of the ground's tilt, at which its
/// weight stands over the nearest edge of what its wheels stand on): the centre of mass's distance to the nearest side of its wheels' outline
/// over its height above their contact at rest. A narrow, high body has a small one (a sidecar rig's three wheels about 0.6), a car a large
/// one (well over 1). What drives it reads it (<see cref="VehicleDriver"/>: bends and ground tilted across the way); a convoy's least is its
/// members' (<see cref="Vehicle.Tip"/>).
/// </summary>
internal static class Stability
{
    /// <summary>
    /// The tip of anything that does not go over by it (no wheels to stand on, balanced on two in line, a walker, a hull, an aircraft).
    /// </summary>
    public const float None = float.MaxValue;

    /// <summary>
    /// The share of its tip the ground may lean across its way in its plans and near searches (<see cref="Across"/>): where its driver
    /// crawls, so a way planned never asks for that.
    /// </summary>
    public const float CloseShare = 0.6f;

    /// <summary>
    /// The steepest tilt across its way (rise over run) a vehicle of tip <paramref name="tip"/> is planned over: <see cref="CloseShare"/> of
    /// it, straight up and down such ground stays open; null when that is no less than the steepest ground the maps leave open (30
    /// degrees), so a vehicle that does not tip there plans as before. Crossed along its slope at a crawl, a sidecar rig rolled over on a
    /// bank it would have gone straight up, and at three quarters of its tip it still rolled braking down a slope across it.
    /// By which tip a vehicle's ways are chosen: <see cref="Ways"/>.
    /// </summary>
    public static float? Across(float tip) => tip * CloseShare < GroundMap.Steep ? tip * CloseShare : null;

    /// <summary>
    /// One edge of the outline its wheels stand on: its outward normal (x right, y forward) and the pull along that normal (g) at which
    /// the weight stands over it.
    /// </summary>
    public readonly record struct Edge(Vector2 Out, float Tip);

    static readonly ConditionalWeakTable<VehicleDefinition, Edge[]> s_edges = [];

    /// <summary>
    /// The tip of <paramref name="d"/> (<see cref="None"/>: it does not go over by it): its least edge's.
    /// </summary>
    public static float Tip(VehicleDefinition d)
    {
        float tip = None;
        foreach (var e in Edges(d)) tip = MathF.Min(tip, e.Tip);

        return tip;
    }

    /// <summary>
    /// The tip of <paramref name="v"/> with those it tows: the least of its own and of what each of them takes to its side, the way none of them is held
    /// up by its drawbar.
    /// </summary>
    public static float Tip(Vehicle v)
    {
        float tip = Tip(v.Definition);
        for (var towed = v.Towing; towed is not null; towed = towed.Towing)
            foreach (var e in Edges(towed.Definition))
                if (MathF.Abs(e.Out.X) > 1e-3f) tip = MathF.Min(tip, e.Tip / MathF.Abs(e.Out.X));

        return tip;
    }

    /// <summary>
    /// The tip <paramref name="v"/>'s ways are chosen by (<see cref="Across"/>): its column's least (<see cref="Vehicle.Tip"/>) where it leads, since the others
    /// come after it, and its own where it follows: a stable follower boxed in by ground its column's least member would not cross kept nosing into a
    /// parked one.
    /// </summary>
    public static float Ways(Vehicle v)
    {
        float own = Tip(v);
        return v.Route is { Trailing: false, Chase: null } ? MathF.Min(v.Tip, own) : own;
    }

    /// <summary>
    /// The edges <paramref name="d"/> goes over by (none: it does not go over by a pull).
    /// </summary>
    public static Edge[] Edges(VehicleDefinition d) => s_edges.GetValue(d, Work);

    /// <summary>
    /// How much of what <paramref name="d"/> takes a pull uses (1: over an edge): <paramref name="pull"/> is the push on its centre of
    /// mass against its wheels in g (x right, y forward: the ground's lean toward its low side, braking ahead, a bend's toward its
    /// outside), against each edge's tip scaled by <paramref name="scale"/> (a column's least tip over its own). A sidecar rig goes over a
    /// corner: its front corner by braking down a slope, though the slope across its way and the braking alone each leave it standing.
    /// </summary>
    public static float Use(VehicleDefinition d, Vector2 pull, float scale = 1)
    {
        float use = 0;
        foreach (var e in Edges(d)) use = MathF.Max(use, Vector2.Dot(e.Out, pull) / (e.Tip * scale));

        return use;
    }

    /// <summary>
    /// The most push ahead (<paramref name="way"/> 1; backing -1) in g a brake may put on <paramref name="d"/> with <paramref name="side"/>
    /// (g, right) from the ground's lean and its use kept to <paramref name="share"/> (<see cref="Use"/>); <see cref="float.MaxValue"/>:
    /// no edge limits it.
    /// </summary>
    public static float Push(VehicleDefinition d, float side, float way, float share, float scale = 1)
    {
        float most = float.MaxValue;
        foreach (var e in Edges(d))
        {
            float ahead = e.Out.Y * way;
            if (ahead > 1e-3f) most = MathF.Min(most, (share * e.Tip * scale - e.Out.X * side) / ahead);
        }

        return most;
    }

    static Edge[] Work(VehicleDefinition d)
    {
        if (d.Medium != VehicleMedium.Ground || d.Walker is not null || d.Balance is not null || d.Wheels.Count < 3) return [];

        var hull = Outline(d.Wheels.Select(w => new Vector2(w.Mount.X, w.Mount.Z)).ToList());
        if (hull.Count < 3) return [];

        var centre = new Vector2(d.CentreOfMass.X, d.CentreOfMass.Z);
        float arm = VehicleBalance.Arm(d);
        var edges = new List<Edge>();
        for (int i = 0; i < hull.Count; i++)
        {
            var a = hull[i];
            var b = hull[(i + 1) % hull.Count];
            var edge = b - a;
            if (edge.LengthSquared() < 1e-6f) continue;

            // The outline runs anticlockwise: a centre inside lies left of every edge, and the edge's outside to its right.
            float margin = (edge.X * (centre.Y - a.Y) - edge.Y * (centre.X - a.X)) / edge.Length();
            edges.Add(new Edge(Vector2.Normalize(new Vector2(edge.Y, -edge.X)), MathF.Max(0, margin) / arm));
        }

        return [.. edges];
    }

    /// <summary>
    /// The convex outline of <paramref name="points"/>, anticlockwise (x right, y forward).
    /// </summary>
    static List<Vector2> Outline(List<Vector2> points)
    {
        points = [.. points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y)];
        if (points.Count < 3) return points;

        static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var hull = new List<Vector2>();
        foreach (var pass in new[] { points, Enumerable.Reverse(points).ToList() })
        {
            int start = hull.Count;
            foreach (var p in pass)
            {
                while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }

            hull.RemoveAt(hull.Count - 1);
        }

        return hull;
    }
}
