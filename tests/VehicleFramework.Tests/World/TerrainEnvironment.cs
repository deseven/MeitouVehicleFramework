using System.Numerics;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What the vehicles' physics scene and the shells' buildings are built from over <paramref name="ground"/>: its terrain (the lake's bed under the
/// water, as the game's ragdoll geometry has it), the buildings a test puts up (<see cref="Build"/>: none by default), each a box's faces but
/// its floor, as building collision triangles, and the rocks and trees it has grow (<see cref="Grow"/>).
/// </summary>
sealed class TerrainEnvironment(FlatGround ground) : Meitou.Simulation.Ragdolls.IRagdollEnvironment
{
    readonly List<(Vector3 Min, Vector3 Max)> _boxes = [];
    readonly List<Vector3> _foliage = [];
    int _generation;

    public float GroundHeight(float x, float z, float nearY) => ground.Terrain(x, z);

    public int Generation => _generation;

    /// <summary>
    /// Puts up a building: the walls and the roof of the box from <paramref name="min"/> to <paramref name="max"/>.
    /// </summary>
    public void Build(Vector3 min, Vector3 max)
    {
        _boxes.Add((min, max));
        _generation++;
    }

    /// <summary>
    /// Has foliage collision come up: three points a triangle.
    /// </summary>
    public void Grow(IEnumerable<Vector3> triangles)
    {
        _foliage.AddRange(triangles);
        _generation++;
    }

    public bool Foliage(Vector3 min, Vector3 max, List<Vector3> triangles)
    {
        for (int i = 0; i + 2 < _foliage.Count; i += 3)
        {
            Vector3 a = _foliage[i], b = _foliage[i + 1], c = _foliage[i + 2], lo = Vector3.Min(a, Vector3.Min(b, c)), hi = Vector3.Max(a, Vector3.Max(b, c));
            if (lo.X <= max.X && hi.X >= min.X && lo.Z <= max.Z && hi.Z >= min.Z) triangles.AddRange([a, b, c]);
        }

        return true;
    }

    public bool Buildings(Vector3 min, Vector3 max, List<Vector3> triangles)
    {
        foreach (var (lo, hi) in _boxes)
            if (lo.X <= max.X && hi.X >= min.X && lo.Z <= max.Z && hi.Z >= min.Z) Faces(lo, hi, triangles);

        return true;
    }

    /// <summary>
    /// The box's four walls and its roof, two triangles each.
    /// </summary>
    static void Faces(Vector3 lo, Vector3 hi, List<Vector3> triangles)
    {
        Vector3 C(float x, float y, float z) => new(x, y, z);
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) => triangles.AddRange([a, b, c, a, c, d]);

        Quad(C(lo.X, hi.Y, lo.Z), C(hi.X, hi.Y, lo.Z), C(hi.X, hi.Y, hi.Z), C(lo.X, hi.Y, hi.Z));
        Quad(C(lo.X, lo.Y, lo.Z), C(hi.X, lo.Y, lo.Z), C(hi.X, hi.Y, lo.Z), C(lo.X, hi.Y, lo.Z));
        Quad(C(lo.X, lo.Y, hi.Z), C(hi.X, lo.Y, hi.Z), C(hi.X, hi.Y, hi.Z), C(lo.X, hi.Y, hi.Z));
        Quad(C(lo.X, lo.Y, lo.Z), C(lo.X, lo.Y, hi.Z), C(lo.X, hi.Y, hi.Z), C(lo.X, hi.Y, lo.Z));
        Quad(C(hi.X, lo.Y, lo.Z), C(hi.X, lo.Y, hi.Z), C(hi.X, hi.Y, hi.Z), C(hi.X, hi.Y, lo.Z));
    }
}
