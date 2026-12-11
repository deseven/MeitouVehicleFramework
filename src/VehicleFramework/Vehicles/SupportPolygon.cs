using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What a walker stands on, seen from above: the convex hull of the points of its soles that rest on the ground (a point or a line
/// when that is all there is), and the nearest point of it to any other.
/// </summary>
internal sealed class SupportPolygon
{
    readonly List<Vector2> _points = [];
    readonly List<Vector2> _hull = [];

    public int Count => _hull.Count;

    public void Clear() => _points.Clear();

    public void Add(Vector2 point) => _points.Add(point);

    /// <summary>
    /// Makes the hull of the points added (Andrew's monotone chain, counter-clockwise; collinear points dropped).
    /// </summary>
    public void Build()
    {
        _hull.Clear();
        _points.Sort(static (a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        if (_points.Count < 3)
        {
            _hull.AddRange(_points);
            return;
        }

        foreach (var p in _points) Push(p, 2);
        int lower = _hull.Count + 1;
        for (int i = _points.Count - 2; i >= 0; i--) Push(_points[i], lower);
        _hull.RemoveAt(_hull.Count - 1);
    }

    void Push(Vector2 p, int least)
    {
        while (_hull.Count >= least && Cross(_hull[^2], _hull[^1], p) <= 0) _hull.RemoveAt(_hull.Count - 1);
        _hull.Add(p);
    }

    static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);

    /// <summary>
    /// The point of the hull nearest to <paramref name="p"/>: itself when it lies inside.
    /// </summary>
    public Vector2 Nearest(Vector2 p)
    {
        if (_hull.Count == 0) return p;
        if (_hull.Count == 1) return _hull[0];

        bool inside = _hull.Count >= 3;
        var best = _hull[0];
        float bestSquared = float.MaxValue;
        for (int i = 0; i < _hull.Count; i++)
        {
            var a = _hull[i];
            var b = _hull[(i + 1) % _hull.Count];
            if (_hull.Count >= 3 && Cross(a, b, p) < 0) inside = false;
            var on = OnSegment(a, b, p);
            float squared = Vector2.DistanceSquared(on, p);
            if (squared < bestSquared) (best, bestSquared) = (on, squared);
        }

        return inside ? p : best;
    }

    /// <summary>
    /// How far <paramref name="p"/> lies outside the hull (0 inside).
    /// </summary>
    public float Outside(Vector2 p) => Vector2.Distance(Nearest(p), p);

    static Vector2 OnSegment(Vector2 a, Vector2 b, Vector2 p)
    {
        var ab = b - a;
        float length = ab.LengthSquared();
        if (!(length > 0)) return a;

        return a + ab * Math.Clamp(Vector2.Dot(p - a, ab) / length, 0, 1);
    }
}
