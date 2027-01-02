using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

/// <summary>
/// Small made-up worlds for the searches: heights from a function, nothing from the game's files.
/// </summary>
static class SyntheticWorld
{
    /// <summary>
    /// Ground well above the water (the water is at <see cref="WorldWater.Height"/>), and a wall's top on it.
    /// </summary>
    public const float Land = 200, WallTop = 700;

    public static readonly float[] AnyClimb = [.. Enumerable.Repeat(1f, (int)Enum.GetValues<GroundType>().Max() + 1)];

    sealed class Walk(Func<float, float, float> height) : IWalkability
    {
        public float GroundHeight(float x, float z) => height(x, z);
        public bool IsWalkable(float x, float z) => true;
        public PathResult FindPath(Vector3 from, Vector3 to) => PathResult.NotFound;
        float IWalkability.TerrainHeight(float x, float z) => height(x, z);
    }

    /// <summary>
    /// A terrain read from a function, with no heightmap looked for.
    /// </summary>
    public static FullTerrain Terrain(Func<float, float, float> height) => new(new Walk(height), false);

    public static bool Inside(float x, float z, float x0, float z0, float x1, float z1) => x >= x0 && x <= x1 && z >= z0 && z <= z1;

    /// <summary>
    /// The points along the segments of a path, every <paramref name="step"/> units.
    /// </summary>
    public static IEnumerable<Vector3> Samples(IReadOnlyList<Vector3> path, float step)
    {
        for (int i = 0; i + 1 < path.Count; i++)
        {
            int n = Math.Max(1, (int)MathF.Ceiling(Vector3.Distance(path[i], path[i + 1]) / step));
            for (int k = 0; k <= n; k++) yield return Vector3.Lerp(path[i], path[i + 1], k / (float)n);
        }
    }

    public static float Length(IReadOnlyList<Vector3> path)
    {
        float sum = 0;
        for (int i = 0; i + 1 < path.Count; i++) sum += Vector3.Distance(path[i], path[i + 1]);

        return sum;
    }

    public static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));

    /// <summary>
    /// The first bend of a path that one turning no tighter than <paramref name="radius"/> doesn't get round in one go, since its arc and that of the bend
    /// before it don't both have room on the stretch between them. Null: there is none. The last stretch isn't asked: the goal may lie in the middle of a bend.
    /// </summary>
    public static Vector3? TooTight(IReadOnlyList<Vector3> path, float radius)
    {
        float before = 0;
        for (int k = 1; k + 1 < path.Count; k++)
        {
            Vector2 to = TopView.Flat(path[k] - path[k - 1]), on = TopView.Flat(path[k + 1] - path[k]);
            float arc = radius * MathF.Tan(SpeedAhead.Bend(to, on) / 2);
            if (before + arc > to.Length()) return path[k];

            before = arc;
        }

        return null;
    }
}

/// <summary>
/// A made-up sea chart over a square of open cells, with the terrain that goes with it: <paramref name="depth"/> gives the water's depth
/// (units) at a cell of the chart's inside, by column and row.
/// </summary>
sealed class SyntheticSea
{
    public const int Inner = 100;

    public SeaChart Chart { get; }
    public Func<float, float, float> Bed { get; }

    readonly Func<int, int, float> _depth;

    public SyntheticSea(Func<int, int, float> depth)
    {
        _depth = depth;
        int size = Inner + 2 * SeaChart.Pad;
        var bytes = new byte[size * size];
        for (int i = 0; i < bytes.Length; i++)
        {
            int x = i % size - SeaChart.Pad, z = i / size - SeaChart.Pad;
            bool world = x >= 0 && z >= 0 && x < Inner && z < Inner;
            bytes[i] = world ? (byte)Math.Clamp(depth(x, z) * 4, 0, 255) : byte.MaxValue;
        }

        Chart = new SeaChart(size, bytes, bytes, SeaChart.Offings(bytes, size));
        Bed = (x, z) =>
        {
            int cell = Chart.CellOf(x, z);
            int cx = cell % size - SeaChart.Pad, cz = cell / size - SeaChart.Pad;
            bool world = cx >= 0 && cz >= 0 && cx < Inner && cz < Inner;
            return WorldWater.Height - (world ? depth(cx, cz) : SeaChart.Deepest);
        };
    }

    /// <summary>
    /// The middle of the cell in column <paramref name="x"/> and row <paramref name="z"/> of the inside, at the water level.
    /// </summary>
    public Vector3 At(int x, int z)
    {
        var m = Chart.Middle((z + SeaChart.Pad) * Chart.Size + x + SeaChart.Pad);
        return new Vector3(m.X, WorldWater.Height, m.Y);
    }

    public int Cell(int x, int z) => (z + SeaChart.Pad) * Chart.Size + x + SeaChart.Pad;

    public float DepthAt(Vector3 p)
    {
        int cell = Chart.CellOf(p.X, p.Z);
        return _depth(cell % Chart.Size - SeaChart.Pad, cell / Chart.Size - SeaChart.Pad);
    }
}
