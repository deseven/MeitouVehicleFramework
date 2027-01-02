using System.Numerics;
using BepuPhysics;
using BepuUtilities.Memory;
using Meitou.Simulation.Physics;
using Meitou.Simulation.Ragdolls;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The static tiles of the vehicles' scene (<see cref="StaticTiles"/>), with every wide face in them once. The environment gives a tile each
/// triangle that reaches over it, whole, and a big rock is a hundred or two triangles, some of them 150 m wide: each tile round it held most of the
/// rock, and every look down and every body there met it some hundred times over. Round a small vehicle stand few tiles, but to a walking base of
/// 50 m one rock cost a whole tick. So a face wider than a tile stands in one tile only, its home: the first tile of the block its middle is in,
/// built and kept with every tile it reaches over. Cut up between the tiles instead, a wall had an edge every 3.2 m, and what scraped along it was
/// stopped by them.
/// </summary>
internal sealed class SceneTiles(Simulation simulation, BufferPool pool) : IRagdollEnvironment
{
    const float Tile = StaticTiles.TileSize;
    /// <summary>
    /// The side of a block (tiles): the larger, the fewer homes a rock has, and the longer it takes to go through a block for its wide faces.
    /// </summary>
    const int Block = 8;

    // The foliage's collision too (rocks, trees): characters stand on the rocks the navmesh has, and wheels rolled through them.
    readonly StaticTiles _tiles = new(simulation, pool) { IncludeFoliage = true };
    /// <summary>
    /// The homes of the wide faces over each tile that has any.
    /// </summary>
    readonly Dictionary<(int X, int Z), List<(int X, int Z)>> _homes = [];
    /// <summary>
    /// Scratch lists: the homes a call needs, the faces a tile is told of, its trees', and those a home has taken already.
    /// </summary>
    readonly List<(int X, int Z)> _near = [];
    readonly List<Vector3> _found = [], _trees = [];
    readonly HashSet<(Vector3, Vector3, Vector3)> _taken = [];
    /// <summary>
    /// What the tiles are built from, in between of which this stands.
    /// </summary>
    IRagdollEnvironment _world = null!;
    /// <summary>
    /// What is left of the budget of the call under way.
    /// </summary>
    int _budget;

    /// <summary>
    /// The trees apart from the rest, once a vehicle goes through them (<see cref="Part"/>; null before: they are in the tiles' own meshes).
    /// </summary>
    public SceneTrees? Trees { get; private set; }

    /// <summary>
    /// Has the trees stand apart from now on. Every tile is asked for again, as after a change of the collision.
    /// </summary>
    public SceneTrees Part() => Trees ??= new SceneTrees(simulation, pool);

    /// <inheritdoc cref="StaticTiles.Count"/>
    public int Count => _tiles.Count;

    /// <inheritdoc cref="StaticTiles.IsBuilding"/>
    public bool IsBuilding(StaticHandle handle) => _tiles.IsBuilding(handle) || Trees?.Has(handle) == true;

    /// <summary>
    /// <see cref="StaticTiles.Cover(Vector3, float, IRagdollEnvironment, long, ref int)"/>, with the homes of what reaches over those tiles.
    /// </summary>
    public void Cover(Vector3 centre, float reach, IRagdollEnvironment world, long tick, ref int budget)
    {
        (_world, _budget) = (world, budget);
        _tiles.Cover(centre, reach, this, tick, ref _budget);
        foreach (var home in Homes(centre, reach)) _tiles.Cover(Middle(home, centre.Y), 0, this, tick, ref _budget);
        budget = _budget;
    }

    /// <summary>
    /// <see cref="StaticTiles.Covered"/>, with the homes of what reaches over those tiles.
    /// </summary>
    public bool Covered(Vector3 centre, float reach)
    {
        if (!_tiles.Covered(centre, reach)) return false;

        foreach (var home in Homes(centre, reach))
            if (!_tiles.Covered(Middle(home, 0), 0)) return false;

        return true;
    }

    /// <inheritdoc cref="StaticTiles.Sweep"/>
    public void Sweep(long tick)
    {
        _tiles.Sweep(tick);
        if (tick % StaticTiles.TileLife != 0) return;

        // Together: a tile that kept its trees would not look for their homes again.
        bool Stands((int X, int Z) tile) => _tiles.Covered(Middle(tile, 0), 0);
        foreach (var tile in _homes.Keys.ToList())
            if (!Stands(tile)) _homes.Remove(tile);

        Trees?.Keep(Stands);
    }

    /// <summary>
    /// The homes of the wide faces over the tiles round <paramref name="centre"/> within <paramref name="reach"/>, each once.
    /// </summary>
    List<(int X, int Z)> Homes(Vector3 centre, float reach)
    {
        _near.Clear();
        if (_homes.Count == 0) return _near;

        int toX = Cell(centre.X + reach), fromZ = Cell(centre.Z - reach), toZ = Cell(centre.Z + reach);
        for (int x = Cell(centre.X - reach); x <= toX; x++)
        {
            for (int z = fromZ; z <= toZ; z++)
            {
                if (!_homes.TryGetValue((x, z), out var homes)) continue;

                foreach (var home in homes)
                    if (!_near.Contains(home)) _near.Add(home);
            }
        }

        return _near;
    }

    static int Cell(float at) => (int)MathF.Floor(at / Tile);

    static (int X, int Z) Home(Vector3 at) => (Cell(at.X / Block) * Block, Cell(at.Z / Block) * Block);

    static Vector3 Middle((int X, int Z) tile, float y) => new((tile.X + 0.5f) * Tile, y, (tile.Z + 0.5f) * Tile);

    static bool Wide(Vector3 a, Vector3 b, Vector3 c)
    {
        var size = Vector3.Max(a, Vector3.Max(b, c)) - Vector3.Min(a, Vector3.Min(b, c));
        return size.X > Tile || size.Z > Tile;
    }

    /// <summary>
    /// What <paramref name="ask"/> has for the tile from <paramref name="min"/> to <paramref name="max"/>: of the faces over it the narrow ones, and
    /// where it is a home, the wide ones of its block. False while that is not known yet.
    /// </summary>
    bool Gather(Func<Vector3, Vector3, List<Vector3>, bool> ask, Vector3 min, Vector3 max, List<Vector3> triangles)
    {
        _found.Clear();
        if (!ask(min, max, _found)) return false;

        (int X, int Z) tile = (Cell(min.X), Cell(min.Z)), block = Home(min);
        for (int i = 0; i + 2 < _found.Count; i += 3)
        {
            Vector3 a = _found[i], b = _found[i + 1], c = _found[i + 2];
            if (!Wide(a, b, c))
            {
                triangles.AddRange([a, b, c]);
                continue;
            }

            var home = Home((a + b + c) / 3);
            if (!_homes.TryGetValue(tile, out var homes)) _homes[tile] = homes = [];
            if (!homes.Contains(home)) homes.Add(home);
        }

        if (tile != block) return true;

        // Asked for so much ground at once, the environment tells of a face once for each of its own cells the face reaches over.
        _found.Clear();
        _taken.Clear();
        if (!ask(min, min + new Vector3(Block * Tile, 0, Block * Tile), _found)) return false;

        for (int i = 0; i + 2 < _found.Count; i += 3)
        {
            Vector3 a = _found[i], b = _found[i + 1], c = _found[i + 2];
            if (Wide(a, b, c) && Home((a + b + c) / 3) == block && _taken.Add((a, b, c))) triangles.AddRange([a, b, c]);
        }

        return true;
    }

    /// <summary>
    /// The foliage of the tile from <paramref name="min"/> to <paramref name="max"/>. Once the trees stand apart they are put up here as they are found, and
    /// the tile gets the rest. A tile without a mesh of its own is charged for theirs.
    /// </summary>
    bool Foliage(Vector3 min, Vector3 max, List<Vector3> triangles)
    {
        if (Trees is null) return Gather(_world.Foliage, min, max, triangles);
        if (!Gather((a, b, into) => _world.Foliage(a, b, into, trees: false), min, max, triangles)) return false;

        // They stand already where the tile still waits for its buildings.
        var tile = (Cell(min.X), Cell(min.Z));
        int now = _world.Generation;
        if (Trees.Stand(tile, now)) return true;

        _trees.Clear();
        if (!Gather(_world.Trees, min, max, _trees)) return false;

        Trees.Plant(tile, now, _trees);
        if (_trees.Count > 0 && triangles.Count == 0) _budget -= StaticTiles.BuildingUnits;
        return true;
    }

    int IRagdollEnvironment.Generation => _world.Generation + (Trees is null ? 0 : 1);
    int IRagdollEnvironment.GroundGeneration => _world.GroundGeneration;
    float IRagdollEnvironment.GroundHeight(float x, float z, float nearY) => _world.GroundHeight(x, z, nearY);
    bool IRagdollEnvironment.Buildings(Vector3 min, Vector3 max, List<Vector3> triangles) => Gather(_world.Buildings, min, max, triangles);
    bool IRagdollEnvironment.Features(Vector3 min, Vector3 max, List<Vector3> triangles) => Gather(_world.Features, min, max, triangles);
    bool IRagdollEnvironment.Foliage(Vector3 min, Vector3 max, List<Vector3> triangles) => Foliage(min, max, triangles);
}
