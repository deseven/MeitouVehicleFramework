using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A drawn mesh with fewer triangles, for what is neither a plant nor a single stone (<see cref="TrunkShape"/>) but a ruin, a skeleton, a heap of
/// rocks or a big piece of the map: its corners are gathered in the cells of a grid, each cell's become one in their middle, and the triangles left
/// without an area or twice go. Plain arithmetic on the mesh alone, in its own order: the same shape on every machine.
/// </summary>
static class RoughMesh
{
    /// <summary>
    /// The cells a mesh is gathered in at first by <see cref="Within"/>, along its longest side, and how much bigger they get from one try to the next.
    /// </summary>
    const float Finest = 32, Grow = 1.15f;

    /// <summary>
    /// The longest side of the box round <paramref name="corners"/>.
    /// </summary>
    public static float Extent(Vector3[] corners)
    {
        var size = corners.Aggregate(Vector3.Max) - corners.Aggregate(Vector3.Min);
        return MathF.Max(size.X, MathF.Max(size.Y, size.Z));
    }

    /// <summary>
    /// The mesh of <paramref name="corners"/> (three points a triangle) in <paramref name="most"/> triangles or fewer; as it is where it has no more,
    /// none for one that isn't finite.
    /// </summary>
    public static Vector3[] Within(Vector3[] corners, int most)
    {
        if (corners.Length <= 3 * most) return corners;

        var rough = corners;
        for (float extent = Extent(corners), cell = extent / Finest; rough.Length > 3 * most; cell *= Grow)
        {
            if (!(cell > 0 && float.IsFinite(cell))) return [];

            rough = Gathered(corners, cell);
        }

        return rough;
    }

    /// <summary>
    /// The mesh of <paramref name="corners"/> gathered in cells <paramref name="cell"/> wide.
    /// </summary>
    public static Vector3[] Gathered(Vector3[] corners, float cell)
    {
        var cells = new Dictionary<(int, int, int), int>();
        var known = new HashSet<Vector3>();
        var points = new List<(Vector3 Sum, int Count)>();
        var at = new int[corners.Length];
        for (int i = 0; i < corners.Length; i++)
        {
            var c = corners[i];
            var key = ((int)MathF.Floor(c.X / cell), (int)MathF.Floor(c.Y / cell), (int)MathF.Floor(c.Z / cell));
            if (!cells.TryGetValue(key, out at[i]))
            {
                cells[key] = at[i] = points.Count;
                points.Add(default);
            }

            if (known.Add(c)) points[at[i]] = (points[at[i]].Sum + c, points[at[i]].Count + 1);
        }

        var kept = new HashSet<(int, int, int)>();
        var rough = new List<Vector3>();
        for (int t = 0; t + 2 < at.Length; t += 3)
        {
            int a = at[t], b = at[t + 1], c = at[t + 2];
            if (a == b || b == c || c == a) continue;

            int low = Math.Min(a, Math.Min(b, c)), high = Math.Max(a, Math.Max(b, c));
            if (!kept.Add((low, a + b + c - low - high, high))) continue;

            rough.AddRange([points[a].Sum / points[a].Count, points[b].Sum / points[b].Count, points[c].Sum / points[c].Count]);
        }

        return [.. rough];
    }
}
