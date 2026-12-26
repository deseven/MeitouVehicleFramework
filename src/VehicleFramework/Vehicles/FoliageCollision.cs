using System.Collections.Concurrent;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Ogre;
using Meitou.Data.Physics;
using Meitou.Data.World;
using Meitou.Modding;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What stops a vehicle of the foliage and the map's features without a collision file (PATCHES.md "Foliage collision"): the engine stands a thin
/// post in a mod's bodies' scene for a foliage object with a navmesh cutter, whatever it looks like, and nothing for the rest. A postfix on the
/// gathering of those posts puts each object's own shape there instead: a plant's trunk or a column round a stone (<see cref="TrunkShape"/>), a
/// rough copy of anything else (<see cref="RoughMesh"/>), and nothing for what vehicles drive through (<see cref="DriveThrough"/>). The scene, the
/// planners and the pilots all read what is gathered there, and nothing else does. A shape is worked out from the drawn mesh the first time its
/// record is met and kept for the session: too quick to be worth a file. With any fault the engine's posts stay.
/// </summary>
static class FoliageCollision
{
    /// <summary>
    /// The engine's gatherer and its foliage, internal there, and the members used of them.
    /// </summary>
    const string GathererType = "Meitou.Simulation.Navigation.ZoneGeometryGatherer", PostsMethod = "CutterPosts", RingMethod = "FoliageRing", FeaturesMethod = "Features";
    const string FoliageField = "_foliage", InstallField = "_install", DatabaseField = "_db", TerrainField = "_gatherTerrain", ZonesMethod = "Of", PlaceMethod = "PlaceFoliageZone";

    /// <summary>
    /// The foliage that is neither a plant nor a single stone, and the most triangles each has: there are few of them.
    /// </summary>
    static readonly HashSet<string> Things = [.. """
        18946-Newwworld.mod Ghost-Town House05
        1476-vurt.mod Fallen Tree
        2257-D-vurt.mod Skeleton
        5732-Newwworld.mod FOLIAGE_Boulder-OutcropStar
        4387-Newwworld.mod FOLIAGE_Boulder-Star01
        14559-Newwworld.mod Building_Ruins_Newer01
        3389-Newwworld.mod FOLIAGE_AshlandWreckWall01
        3235-Newwworld.mod FOLIAGE_Bones
        3237-Newwworld.mod FOLIAGE_Bones-Skull
        3238-Newwworld.mod FOLIAGE_Bones-Ribs
        56898-Newwworld.mod Land Tripod
        56896-Newwworld.mod Land Pinion
        56899-Newwworld.mod Land Mast
        4471-Newwworld.mod Rock01 Foliage-Rockstack01
        4473-Newwworld.mod Rock01 Foliage-Rockstack02
        4474-Newwworld.mod Rock01 Foliage-Rockstack03
        4475-Newwworld.mod Rock01 Foliage-Rockstack04
        5771-Newwworld.mod Rock01 Foliage-Rockstack01 Terrain
        5772-Newwworld.mod Rock01 Foliage-Rockstack02  Terrain
        5773-Newwworld.mod Rock01 Foliage-Rockstack03  Terrain
        5774-Newwworld.mod Rock01 Foliage-Rockstack04 Terrain
        5776-Newwworld.mod Rock01 Foliage-Rockstack05 Terrain
        3428-Newwworld.mod Rock_Horizontal_Outcrop
        5628-Newwworld.mod CliffRoots01
        2253-vurt.mod Tusks
        """.Split('\n').Select(line => line[..line.IndexOf(' ')])];
    const int ThingTriangles = 300;

    /// <summary>
    /// A stone lower than this (units) is a plain box: thousands of them lie about.
    /// </summary>
    const float LowStone = 10;

    /// <summary>
    /// A map feature's mesh is taken as it is up to so many triangles; one of more is gathered in cells this wide (units), or in this share of its
    /// size where that is less.
    /// </summary>
    const int PlainFeature = 500;
    const float FeatureCell = 15, FeatureShare = 1 / 8f;

    /// <summary>
    /// A shape in its mesh's space, three points a triangle, and how far it reaches from the origin.
    /// </summary>
    internal sealed record Shape(Vector3[] Points, float Reach);

    /// <summary>
    /// A foliage object without a collision file, and whether the engine stands a post for it.
    /// </summary>
    readonly record struct Placed(FoliageMesh Mesh, Vector3 Position, Matrix4x4 Transform, bool Post);

    /// <summary>
    /// Each record's shape; empty when its mesh could not be read, and the engine's post stands there, if it has one.
    /// </summary>
    static readonly ConcurrentDictionary<string, Shape> Shapes = new(StringComparer.Ordinal);

    /// <summary>
    /// What each of the engine's lists of a zone's obstacles was made from, noted as it was made: the lists leave out what has neither a collision
    /// nor a cutter. They are the engine's to keep and drop, so this always is what stands in the zone.
    /// </summary>
    static readonly ConditionalWeakTable<object, Placed[]> Zones = [];

    /// <summary>
    /// What the zone being placed on this thread holds, from its placement to the end of the list's making; null outside of it.
    /// </summary>
    [ThreadStatic] static Placed[]? _placed;
    [ThreadStatic] static bool _placing;

    /// <summary>
    /// What the patches reach in the engine.
    /// </summary>
    internal sealed record Reached(MethodInfo Posts, MethodInfo Ring, MethodInfo Zones, MethodInfo Place, MethodInfo Meshes, MethodInfo Features, FieldInfo Foliage,
        FieldInfo Install, FieldInfo Database, FieldInfo Terrain);

    static ModContext? _mod;
    static Reached? _engine;
    static volatile bool _on;
    static int _odd, _ran;

    /// <summary>
    /// Whether the player wants these collisions (<see cref="Display.PlayerSettings.TreeCollisions"/>, as the game started). If not, nothing
    /// stands for what has no collision file, the engine's posts included.
    /// </summary>
    static bool _wanted = true;

    /// <summary>
    /// Whether vehicles are stopped by the foliage object <paramref name="record"/>, one without a collision file.
    /// </summary>
    internal static bool Stops(GameRecord record) => _on ? _wanted && !DriveThrough.Has(record.StringId) : record.GetFloat("navmesh cutter") > 0;

    /// <summary>
    /// Patches the gathering of the posts and the placing of what they stand for (from the framework's <see cref="IMod.Initialize"/>). False, with
    /// the reason logged, when the engine no longer has what the patches need or Harmony refuses them. <paramref name="wanted"/>: whether the
    /// player wants the collisions; it holds until the next start, since the engine keeps what it has gathered.
    /// </summary>
    internal static bool Install(ModContext mod, bool wanted)
    {
        (_mod, _wanted) = (mod, wanted);
        try
        {
            Patch(_engine = Reach(), mod.Harmony);
            if (new[] { _engine.Posts, _engine.Place, _engine.Meshes }.Any(m => Harmony.GetPatchInfo(m)?.Postfixes.Any(p => p.owner == mod.Id) != true))
                throw new MissingMethodException("a patch was not applied");

            _on = true;
            return true;
        }
        catch (Exception e)
        {
            _mod.LogError($"trees and stones stop vehicles with the engine's thin posts: {e.GetType().Name}: {e.Message}.");
            return false;
        }
    }

    static void Patch(Reached engine, Harmony harmony)
    {
        static HarmonyMethod Own(string name) => new(typeof(FoliageCollision), name);
        harmony.Patch(engine.Posts, Own(nameof(BeforePosts)), Own(nameof(AfterPosts)));
        harmony.Patch(engine.Place, Own(nameof(BeforePlace)), Own(nameof(AfterPlace)));
        harmony.Patch(engine.Meshes, postfix: Own(nameof(AfterMeshes)));
    }

    /// <summary>
    /// Finds what the patches need of the engine; throws naming what is not there or not as expected.
    /// </summary>
    internal static Reached Reach()
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        MethodInfo Method(Type type, string name, Type returns, params Type[] takes) =>
            type.GetMethod(name, Any, takes) is { } m && returns.IsAssignableFrom(m.ReturnType) ? m : throw new MissingMethodException(type.Name, name);

        var gatherer = typeof(World).Assembly.GetType(GathererType) ?? throw new TypeLoadException(GathererType);
        FieldInfo Field(string name, Type? type = null) => gatherer.GetField(name, Any) is { } f && (type is null || f.FieldType == type) ? f : throw new MissingFieldException(gatherer.Name, name);

        var foliage = Field(FoliageField);
        return new Reached(Method(gatherer, PostsMethod, typeof(void), typeof(ZoneCoordinate), typeof(List<Vector3>)),
            Method(gatherer, RingMethod, typeof(IReadOnlyList<ZoneCoordinate>), typeof(ZoneCoordinate)),
            Method(foliage.FieldType, ZonesMethod, typeof(object[][]), typeof(IReadOnlyList<ZoneCoordinate>)),
            Method(foliage.FieldType, PlaceMethod, typeof(object[]), typeof(ZoneCoordinate)), Method(typeof(FoliageWorld), nameof(FoliageWorld.ZoneMeshes), typeof(FoliageZone), typeof(ZoneCoordinate)),
            Method(gatherer, FeaturesMethod, typeof(MapFeatureFile)), foliage, Field(InstallField, typeof(GameInstall)), Field(DatabaseField, typeof(GameDatabase)),
            Field(TerrainField, typeof(TerrainEditLayer)));
    }

    static void BeforePlace() => (_placing, _placed) = (true, null);

    /// <summary>
    /// The placing of a zone inside of the making of its list: what has no collision file, copied, since the engine uses the placement's own list again.
    /// </summary>
    static void AfterMeshes(FoliageZone __result)
    {
        if (!_placing || !_on || !_wanted) return;

        try
        {
            _placed = [.. from o in __result.Instances
                let record = o.Mesh.Record
                where record.GetPath("collision").Length == 0
                let post = record.GetFloat("navmesh cutter") > 0
                where post || Stops(record)
                select new Placed(o.Mesh, o.Position, o.Transform, post)];
        }
        catch (Exception e)
        {
            Off(e);
        }
    }

    static void AfterPlace(object __result)
    {
        if (_placed is { } placed && __result is not null) Zones.AddOrUpdate(__result, placed);
        (_placing, _placed) = (false, null);
    }

    static void BeforePosts(List<Vector3> output, out int __state) => __state = output.Count;

    /// <summary>
    /// The postfix: the posts just added to <paramref name="output"/>, one an object, become the shapes of all that stands in the zone.
    /// </summary>
    static void AfterPosts(object __instance, ZoneCoordinate zone, List<Vector3> output, int __state)
    {
        if (!_on) return;

        if (!_wanted)
        {
            output.RemoveRange(__state, output.Count - __state);
            if (Interlocked.Exchange(ref _ran, 1) == 0) _mod?.Log("the foliage collision patch runs: the player wants no such collisions.");
            return;
        }

        try
        {
            var engine = _engine!;
            var ring = (IReadOnlyList<ZoneCoordinate>)engine.Ring.Invoke(null, [zone])!;
            var placed = new List<Placed>();
            bool noted = true;
            foreach (var list in (object[][])engine.Zones.Invoke(engine.Foliage.GetValue(__instance), [ring])!)
            {
                noted &= Zones.TryGetValue(list, out var those);
                placed.AddRange(those ?? []);
            }

            // The same objects in the same order as the engine just went through. Only a town founded that very moment may have changed them.
            int added = output.Count - __state, posts = placed.Count(o => o.Post && WorldLayout.ZoneOf(o.Position.X, o.Position.Z) == zone);
            if (!noted || (posts == 0 ? added != 0 : added % posts != 0))
            {
                if (Interlocked.Exchange(ref _odd, 1) == 0) _mod?.LogError($"{added} points of posts for {posts} objects in zone {zone.X},{zone.Y}: left as they are.");
                return;
            }

            if (Interlocked.Exchange(ref _ran, 1) == 0) _mod?.Log("the foliage collision patch runs.");
            var install = (GameInstall)engine.Install.GetValue(__instance)!;
            var shapes = new List<Vector3>();
            int each = posts == 0 ? 0 : added / posts, post = __state;
            foreach (var o in placed)
            {
                bool own = o.Post && WorldLayout.ZoneOf(o.Position.X, o.Position.Z) == zone;
                if (Stops(o.Mesh.Record))
                {
                    var shape = Shapes.GetOrAdd(o.Mesh.StringId, _ => Of(install, o.Mesh));
                    if (shape.Points.Length > 0) Add(shape, o.Transform, zone, shapes);
                    else if (own) shapes.AddRange(output.GetRange(post, each));
                }

                if (own) post += each;
            }

            AddFeatures(engine, __instance, install, zone, ring, shapes);
            output.RemoveRange(__state, added);
            output.AddRange(shapes);
        }
        catch (Exception e)
        {
            Off(e);
        }
    }

    /// <summary>
    /// The map's features without a collision file, as the engine goes through those that have one.
    /// </summary>
    static void AddFeatures(Reached engine, object gatherer, GameInstall install, ZoneCoordinate zone, IReadOnlyList<ZoneCoordinate> ring, List<Vector3> shapes)
    {
        var db = (GameDatabase)engine.Database.GetValue(gatherer)!;
        var terrain = (TerrainEditLayer)engine.Terrain.GetValue(gatherer)!;
        var features = ((MapFeatureFile)engine.Features.Invoke(gatherer, null)!).Zones;
        foreach (var near in ring)
        {
            int index = near.Y * WorldLayout.ZoneCount + near.X;
            if (index >= features.Count || terrain.Maps.ClearsFeatures(near)) continue;

            foreach (var f in features[index])
            {
                if (DriveThrough.Has(f.StringId) || db.Find(f.StringId) is not { Type: FcsRecordType.MapFeatures } record || record.GetPath("collision").Length > 0) continue;

                Add(Shapes.GetOrAdd(f.StringId, _ => Of(install, record)), WorldObjectLayout.InstanceTransform(f.Position, f.Rotation, f.Scale), zone, shapes);
            }
        }
    }

    /// <summary>
    /// Adds the triangles of <paramref name="shape"/> placed by <paramref name="transform"/> whose middle is in <paramref name="zone"/>, as the
    /// engine shares out its own: a wide thing reaches into the next zone.
    /// </summary>
    static void Add(Shape shape, Matrix4x4 transform, ZoneCoordinate zone, List<Vector3> shapes)
    {
        float scale = MathF.Sqrt(MathF.Max(new Vector3(transform.M11, transform.M12, transform.M13).LengthSquared(),
            MathF.Max(new Vector3(transform.M21, transform.M22, transform.M23).LengthSquared(), new Vector3(transform.M31, transform.M32, transform.M33).LengthSquared())));
        float reach = shape.Reach * scale, x = transform.M41, z = transform.M43;
        ZoneCoordinate least = WorldLayout.ZoneOf(x - reach, z - reach), most = WorldLayout.ZoneOf(x + reach, z + reach);
        if (zone.X < least.X || zone.X > most.X || zone.Y < least.Y || zone.Y > most.Y) return;

        bool whole = least == most;
        for (int i = 0; i + 2 < shape.Points.Length; i += 3)
        {
            Vector3 a = Vector3.Transform(shape.Points[i], transform), b = Vector3.Transform(shape.Points[i + 1], transform), c = Vector3.Transform(shape.Points[i + 2], transform);
            var middle = (a + b + c) / 3;
            if (!whole && WorldLayout.ZoneOf(middle.X, middle.Z) != zone) continue;

            shapes.Add(a);
            shapes.Add(b);
            shapes.Add(c);
        }
    }

    static Shape Of(GameInstall install, FoliageMesh mesh) => Read(install, mesh.MeshPath,
        corners => Things.Contains(mesh.StringId) ? RoughMesh.Within(corners, ThingTriangles) : TrunkShape.Build(corners, LowStone / mesh.MaxScale));

    static Shape Of(GameInstall install, GameRecord feature) => Read(install, feature.GetPath("mesh") is { Length: > 0 } mesh ? mesh : feature.GetPath("phs or mesh"),
        corners => corners.Length <= 3 * PlainFeature ? corners : RoughMesh.Gathered(corners, MathF.Min(RoughMesh.Extent(corners) * FeatureShare, FeatureCell)));

    /// <summary>
    /// The shape <paramref name="made"/> of the mesh at <paramref name="path"/>; an empty one when it cannot be read.
    /// </summary>
    static Shape Read(GameInstall install, string path, Func<Vector3[], Vector3[]> made)
    {
        try
        {
            if (path.Length > 0 && CollisionPaths.Resolve(install, path) is { } file && made(OgreMeshReader.ReadFile(file).TriangleCorners()) is { Length: > 0 } points
                && points.All(p => float.IsFinite(p.LengthSquared())) && points.Max(p => p.Length()) is var reach)
                return new Shape(points, reach);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OgreFormatException or ArgumentException or IndexOutOfRangeException
            or OverflowException)
        {
        }

        return new Shape([], 0);
    }

    static void Off(Exception e)
    {
        _on = false;
        _mod?.LogError("the foliage collision patch failed and is off: " + e.GetType().Name + ": " + e.Message);
    }
}
