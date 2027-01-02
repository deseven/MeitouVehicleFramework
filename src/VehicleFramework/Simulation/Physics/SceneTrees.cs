using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuUtilities.Memory;
using Meitou.Simulation.Physics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The trees of the vehicles' scene, and the boulders and ruins the game gives no collision, as statics of their own, one a tile, for the vehicles that go
/// through them (<see cref="VehicleDefinition.TreeCollisions"/>). In one mesh with the rest of their tile they couldn't be told from it: Bepu leaves single
/// triangles of a mesh out of contacts, but not out of rays and sweeps.
/// </summary>
internal sealed class SceneTrees(Simulation simulation, BufferPool pool)
{
    /// <summary>
    /// The tiles whose trees are known: the collision's generation they were read at, and their mesh (null: none stand there).
    /// </summary>
    readonly Dictionary<(int X, int Z), (int Generation, (StaticHandle Static, TypedIndex Shape)? Mesh)> _tiles = [];
    readonly HashSet<int> _statics = [];

    public bool Has(StaticHandle handle) => _statics.Contains(handle.Value);

    /// <summary>
    /// Whether the trees of <paramref name="tile"/> stand as the collision has them at <paramref name="generation"/>.
    /// </summary>
    public bool Stand((int X, int Z) tile, int generation) => _tiles.TryGetValue(tile, out var known) && known.Generation == generation;

    /// <summary>
    /// Puts <paramref name="triangles"/> up as the trees of <paramref name="tile"/>, in place of those it had.
    /// </summary>
    public void Plant((int X, int Z) tile, int generation, List<Vector3> triangles)
    {
        Fell(tile);
        _tiles[tile] = (generation, triangles.Count > 0 ? Build(new Vector3(tile.X, 0, tile.Z) * StaticTiles.TileSize, triangles) : null);
    }

    /// <summary>
    /// Fells the trees of the tiles that are gone, those of which <paramref name="stands"/> is not true any more.
    /// </summary>
    public void Keep(Func<(int X, int Z), bool> stands)
    {
        foreach (var tile in _tiles.Keys.Where(t => !stands(t)).Order().ToList()) Fell(tile);
    }

    void Fell((int X, int Z) tile)
    {
        if (!_tiles.Remove(tile, out var known) || known.Mesh is not { } mesh) return;

        _statics.Remove(mesh.Static.Value);
        simulation.Statics.Remove(mesh.Static);
        simulation.Shapes.RemoveAndDispose(mesh.Shape, pool);
    }

    /// <summary>
    /// A static at <paramref name="origin"/> of the triangles, solid from both sides as the tiles' other meshes are.
    /// </summary>
    (StaticHandle, TypedIndex) Build(Vector3 origin, List<Vector3> triangles)
    {
        int count = triangles.Count / 3;
        pool.Take<Triangle>(2 * count, out var faces);
        for (int i = 0; i < count; i++)
        {
            Vector3 a = triangles[3 * i] - origin, b = triangles[3 * i + 1] - origin, c = triangles[3 * i + 2] - origin;
            (faces[2 * i], faces[2 * i + 1]) = (new Triangle(a, b, c), new Triangle(a, c, b));
        }

        var shape = simulation.Shapes.Add(new Mesh(faces, Vector3.One, pool));
        var handle = simulation.Statics.Add(new StaticDescription(origin, Quaternion.Identity, shape));
        _statics.Add(handle.Value);
        return (handle, shape);
    }
}
