using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Meitou.Data.World;
using Meitou.Simulation.Navigation;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// An open deck in the engine's own navmesh: the shape's boxes and a patch of ground round it through the engine's gatherer, zone builder and path
/// search, as a zone is built in the game. The builder is internal to the engine, so it is called by reflection.
/// </summary>
sealed class DeckNavmesh
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    /// <summary>
    /// The ground patch round the shape: how far it reaches each way and its squares' size (units).
    /// </summary>
    const float Reach = 250, Square = 5;
    /// <summary>
    /// How near its goal a path must end (units).
    /// </summary>
    const float Near = 6;

    static readonly Assembly Engine = typeof(NavRuntimeShape).Assembly;
    static readonly ZoneCoordinate Zone = new(32, 32);

    readonly NavWorld _world;
    readonly Vector3 _shift;

    /// <summary>
    /// Builds the navmesh of <paramref name="shape"/> on the ground <paramref name="ground"/> (the height at x, z in the shape's world). What
    /// none of <paramref name="seeds"/> (places on the ground, or on a wall with a way up of its own) can be reached from is left out, as the game
    /// leaves out what no exit of the zone leads to.
    /// </summary>
    public DeckNavmesh(NavRuntimeShape shape, Func<float, float, float> ground, params Vector3[] seeds)
    {
        var (ox, oz) = WorldLayout.ZoneOrigin(Zone);
        var middle = new Vector3((float)ox + WorldLayout.ZoneSize / 2, 0, (float)oz + WorldLayout.ZoneSize / 2);
        // The shape stands in the middle of the zone: a zone's edge would cut it.
        _shift = middle - shape.Position with { Y = 0 };

        var geometry = Type("ZoneGeometry");
        var g = Activator.CreateInstance(geometry)!;
        geometry.GetProperty("Zone", Any)!.SetValue(g, Zone);
        geometry.GetProperty("ZoneMin", Any)!.SetValue(g, new Vector2((float)ox, (float)oz));
        geometry.GetProperty("ZoneMax", Any)!.SetValue(g, new Vector2((float)ox + WorldLayout.ZoneSize, (float)oz + WorldLayout.ZoneSize));
        geometry.GetProperty("Margin", Any)!.SetValue(g, 72f);
        Ground(g, geometry, shape.Position, ground);
        ((List<Vector3>)geometry.GetProperty("Seeds", Any)!.GetValue(g)!).AddRange(seeds.Select(s => s + _shift));

        var gatherer = Type("ZoneGeometryGatherer");
        var moved = shape with { Position = shape.Position + _shift, Boxes = [.. shape.Boxes.Select(b => b with { Centre = b.Centre + _shift })] };
        gatherer.GetMethod("AddRuntimeShape", Any)!.Invoke(RuntimeHelpers.GetUninitializedObject(gatherer), [g, moved]);

        var build = Type("ZoneNavMeshBuilder").GetMethods(Any).Single(m => m.Name == "Build" && m.GetParameters().Length == 3);
        var mesh = (ZoneNavMesh)build.Invoke(null, [g, new NavBuildSettings { Threads = 2 }, null])!;
        _world = NavWorld.Empty.With(mesh.WithoutPruned());
    }

    /// <summary>
    /// The path from <paramref name="from"/> to <paramref name="to"/> (the shape's world), empty when the engine finds none that gets there.
    /// </summary>
    public IReadOnlyList<Vector3> Path(Vector3 from, Vector3 to)
    {
        var path = new NavQuery(_world).FindPath(from + _shift, to + _shift, NavAgent.Human);
        if (!path.Found || path.Points.Count == 0 || Vector3.Distance(path.Points[^1], to + _shift) > Near) return [];

        return [.. path.Points.Select(p => p - _shift)];
    }

    /// <summary>
    /// The heights of the floors at <paramref name="at"/> (the shape's world).
    /// </summary>
    public List<float> Heights(Vector3 at)
    {
        var heights = new List<float>();
        _world.HeightsAt(at.X + _shift.X, at.Z + _shift.Z, heights);
        return heights;
    }

    static Type Type(string name) => Engine.GetType("Meitou.Simulation.Navigation." + name, throwOnError: true)!;

    void Ground(object g, Type geometry, Vector3 at, Func<float, float, float> ground)
    {
        var vertex = geometry.GetMethod("AddVertex", Any)!;
        var triangle = geometry.GetMethod("AddTriangle", Any)!;
        int side = (int)(2 * Reach / Square) + 1;
        var ids = new int[side, side];
        for (int i = 0; i < side; i++)
        {
            for (int k = 0; k < side; k++)
            {
                float x = at.X - Reach + i * Square, z = at.Z - Reach + k * Square;
                ids[i, k] = (int)vertex.Invoke(g, [new Vector3(x, ground(x, z), z) + _shift])!;
            }
        }

        for (int i = 0; i + 1 < side; i++)
        {
            for (int k = 0; k + 1 < side; k++)
            {
                triangle.Invoke(g, [ids[i, k], ids[i, k + 1], ids[i + 1, k + 1], NavArea.Ground]);
                triangle.Invoke(g, [ids[i, k], ids[i + 1, k + 1], ids[i + 1, k], NavArea.Ground]);
            }
        }
    }
}
