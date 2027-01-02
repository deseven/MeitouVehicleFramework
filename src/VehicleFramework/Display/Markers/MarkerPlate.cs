using System.Numerics;

namespace VehicleFramework.Display;

/// <summary>
/// What the marker's own forms (<see cref="CourseArrow"/>, <see cref="StopSign"/>) are made of: a flat plate with sloped edges lying in the plane of
/// x and z, as triangles in the engine's marker layout, six floats a vertex (position, normal), counterclockwise from outside. Its underside is left
/// out: it is only seen from above.
/// </summary>
static class MarkerPlate
{
    /// <summary>
    /// A plate's height and how far its edges slope in, for a form about 1 long.
    /// </summary>
    internal const float Height = 0.04f, Slope = 0.025f;

    /// <summary>
    /// A point of the plate's foot and one of its top.
    /// </summary>
    internal static Vector3 Low(Vector2 p) => new(p.X, 0, p.Y);
    internal static Vector3 High(Vector2 p) => new(p.X, Height, p.Y);

    /// <summary>
    /// A plate with the corners <paramref name="low"/> at its foot, which a circle of radius <paramref name="inside"/> about
    /// <paramref name="middle"/> touches on every side: drawn in toward that, every edge comes in by the same.
    /// </summary>
    internal static void Convex(List<float> data, Vector2[] low, Vector2 middle, float inside)
    {
        var high = low.Select(p => middle + (p - middle) * (1 - Slope / inside)).ToArray();
        for (int i = 0; i < low.Length; i++)
        {
            int j = (i + 1) % low.Length;
            if (i > 0 && j > 0) Triangle(data, High(high[0]), High(high[i]), High(high[j]));
            Flat(data, Low(low[i]), Low(low[j]), High(high[j]), High(high[i]));
        }
    }

    internal static void Flat(List<float> data, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        Triangle(data, a, b, c);
        Triangle(data, a, c, d);
    }

    internal static void Triangle(List<float> data, Vector3 a, Vector3 b, Vector3 c)
    {
        var normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
        foreach (var p in new[] { a, b, c }) data.AddRange([p.X, p.Y, p.Z, normal.X, normal.Y, normal.Z]);
    }
}
