using System.Collections.Concurrent;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Content;
using Meitou.Data.Ogre;
using Meitou.Data.Physics;
using Meitou.Data.World;
using Meitou.Modding;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Foliage posts as tall as their object (PATCHES.md "Foliage posts"): the engine stands a foliage object that has a navmesh cutter but no
/// collision in a mod's bodies' scene as an eight-sided post 100 units up and down from it, a tree's trunk; a stone of that kind became an
/// invisible wall a barge could not pass. A postfix on the foliage placement notes each such object's top (its mesh's bounds, turned and scaled
/// as placed) by its position, and a prefix on the post builder ends the post there. Everything it needs is looked up by name and checked; an
/// object whose top is not known, or any fault, keeps the engine's post.
/// </summary>
static class FoliagePosts
{
    /// <summary>
    /// The engine's geometry gatherer (internal there), its post builder, and its cutter's half height.
    /// </summary>
    const string GathererType = "Meitou.Simulation.Navigation.ZoneGeometryGatherer", PostMethod = "AddCutterPost",
        HalfHeightField = "CutterHalfHeight", InstallField = "_install";

    /// <summary>
    /// The post's width as a share of the cutter's and its sides (the engine's own <c>PostShare</c> and <c>PostSides</c>).
    /// </summary>
    const float PostShare = 0.3f;
    const int PostSides = 8;

    /// <summary>
    /// The least height of a post over its object's position (units): a flat object still stops nothing but a wheel's edge.
    /// </summary>
    const float MinTop = 1;

    /// <summary>
    /// The top of each cutter-only object over its position (units), by its position (the post builder's only key).
    /// </summary>
    static readonly ConcurrentDictionary<Vector3, float> Tops = new();
    /// <summary>
    /// Each mesh's top over its origin for an orientation and scale, by mesh path (null: its bounds could not be read).
    /// </summary>
    static readonly ConcurrentDictionary<string, OgreBounds?> Bounds = new();
    /// <summary>
    /// The zones already noted (the renderer asks for zones again).
    /// </summary>
    static readonly ConditionalWeakTable<FoliageZone, object> Noted = new();

    /// <summary>
    /// The posts by the cell of the ground they stand in (<see cref="CellSize"/> units square): each one's position and, in W, its
    /// top's height. For what flies: a post is too thin for a look down to find.
    /// </summary>
    static readonly ConcurrentDictionary<(int, int), ConcurrentBag<Vector4>> Cells = new();
    const float CellSize = 256;

    static (int, int) Cell(float x, float z) => ((int)MathF.Floor(x / CellSize), (int)MathF.Floor(z / CellSize));

    /// <summary>
    /// The posts noted within <paramref name="reach"/> of (<paramref name="x"/>, <paramref name="z"/>): each one's position and,
    /// in W, its top's height.
    /// </summary>
    internal static IEnumerable<Vector4> Near(float x, float z, float reach)
    {
        var (x0, z0) = Cell(x - reach, z - reach);
        var (x1, z1) = Cell(x + reach, z + reach);
        for (int cx = x0; cx <= x1; cx++)
        {
            for (int cz = z0; cz <= z1; cz++)
            {
                if (!Cells.TryGetValue((cx, cz), out var posts)) continue;

                foreach (var post in posts)
                    if ((post.X - x) * (post.X - x) + (post.Z - z) * (post.Z - z) <= reach * reach) yield return post;
            }
        }
    }

    /// <summary>
    /// The height of the tallest post noted within <paramref name="reach"/> of (<paramref name="x"/>, <paramref name="z"/>); null
    /// for none.
    /// </summary>
    internal static float? Tallest(float x, float z, float reach)
    {
        float? top = null;
        foreach (var post in Near(x, z, reach)) top = MathF.Max(top ?? float.MinValue, post.W);

        return top;
    }

    /// <summary>
    /// The zones whose posts are in <see cref="Cells"/>, and the foliage they come from (once the engine has placed a zone).
    /// </summary>
    static readonly ConcurrentDictionary<ZoneCoordinate, byte> Zones = new();
    static volatile FoliageWorld? _foliage;

    /// <summary>
    /// For what flies (the simulation's thread only): the zones it has asked about (what it may read: the same in every run of a
    /// game, whatever the renderer placed meanwhile), each cell's trees (null: none), the tick of the last zone placed for it, and
    /// how many of those were timed in the log.
    /// </summary>
    static readonly HashSet<ZoneCoordinate> Scouted = [];
    static readonly Dictionary<(int, int), (float Mean, float Tallest)?> Trees = [];
    static long _scoutedAt = long.MinValue;
    static int _timed;

    /// <summary>
    /// The least a post stands over its foot to count as a tree for what flies (units), and the ticks between two zones placed for it.
    /// </summary>
    const float TreeHeight = 150;
    const int ScoutEvery = 15;

    /// <summary>
    /// Asks about the zone of (<paramref name="x"/>, <paramref name="z"/>) for what flies: placed now when nobody placed it yet
    /// (one zone every <see cref="ScoutEvery"/> ticks; the first ones timed in the log). False while it is not known.
    /// </summary>
    internal static bool Scout(float x, float z, long tick)
    {
        var zone = WorldLayout.ZoneOf(x, z);
        if (Scouted.Contains(zone)) return true;
        if (!_on || _foliage is not { } foliage) return false;

        if (!Zones.ContainsKey(zone))
        {
            if (tick - _scoutedAt < ScoutEvery) return false;

            _scoutedAt = tick;
            try
            {
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                foliage.Zone(zone);
                if (_timed++ < 5)
                    _mod?.Log($"foliage zone {zone.X},{zone.Y} placed for the pilots in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms.");
            }
            catch (Exception e)
            {
                Off(e);
                return false;
            }
        }

        Scouted.Add(zone);
        return true;
    }

    /// <summary>
    /// The trees round (<paramref name="x"/>, <paramref name="z"/>), its cell and the eight round it: their tops' mean height and
    /// the tallest's; null where there are none or its zone was not asked about (<see cref="Scout"/>).
    /// </summary>
    internal static (float Mean, float Tallest)? Over(float x, float z)
    {
        if (!Scouted.Contains(WorldLayout.ZoneOf(x, z))) return null;

        var cell = Cell(x, z);
        if (Trees.TryGetValue(cell, out var known)) return known;

        float sum = 0, tallest = float.MinValue;
        int count = 0;
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dz = -1; dz <= 1; dz++)
            {
                if (!Cells.TryGetValue((cell.Item1 + dx, cell.Item2 + dz), out var posts)) continue;

                foreach (var post in posts)
                {
                    if (post.W - post.Y < TreeHeight) continue;

                    (sum, tallest, count) = (sum + post.W, MathF.Max(tallest, post.W), count + 1);
                }
            }
        }

        // A cell at a zone's edge counts its neighbours only once they are known: not kept until then.
        (float, float)? trees = count > 0 ? (sum / count, tallest) : null;
        bool whole = true;
        for (int dx = -1; dx <= 1 && whole; dx++)
            for (int dz = -1; dz <= 1 && whole; dz++)
                whole = Scouted.Contains(WorldLayout.ZoneOf((cell.Item1 + dx + 0.5f) * CellSize, (cell.Item2 + dz + 0.5f) * CellSize));

        if (whole) Trees[cell] = trees;
        return trees;
    }

    static ModContext? _mod;
    static FieldInfo? _install;
    static float _halfHeight;
    static volatile bool _on;
    static int _ran;

    /// <summary>
    /// Patches the foliage placement and the post builder (from the framework's <see cref="IMod.Initialize"/>). False, with the reason logged,
    /// when the engine no longer has what the patch needs or Harmony refuses it: the posts stay the engine's.
    /// </summary>
    internal static bool Install(ModContext mod)
    {
        _mod = mod;
        try
        {
            if (typeof(Meitou.Simulation.World).Assembly.GetType(GathererType) is not { } gatherer) return Refuse($"the engine has no {GathererType}");

            var post = AccessTools.Method(gatherer, PostMethod, [typeof(Vector3), typeof(float), typeof(List<Vector3>)]);
            if (post is not { IsStatic: true } || post.ReturnType != typeof(void)) return Refuse($"{GathererType}.{PostMethod} is not as expected");
            if (gatherer.GetField(HalfHeightField, BindingFlags.Public | BindingFlags.Static) is not { IsLiteral: true } half
                || half.GetRawConstantValue() is not float halfHeight)
                return Refuse($"{GathererType}.{HalfHeightField} is not a float constant");

            var zone = AccessTools.Method(typeof(FoliageWorld), nameof(FoliageWorld.Zone), [typeof(ZoneCoordinate)]);
            if (zone is null || zone.ReturnType != typeof(FoliageZone)) return Refuse("FoliageWorld.Zone is not as expected");
            if (AccessTools.Field(typeof(FoliageWorld), InstallField) is not { } install || install.FieldType != typeof(GameInstall))
                return Refuse($"FoliageWorld.{InstallField} is not the game install");

            _install = install;
            _halfHeight = halfHeight;
            mod.Harmony.Patch(zone, postfix: new HarmonyMethod(typeof(FoliagePosts), nameof(AfterZone)));
            mod.Harmony.Patch(post, prefix: new HarmonyMethod(typeof(FoliagePosts), nameof(BeforePost)));
            if (Harmony.GetPatchInfo(zone)?.Postfixes.Any(p => p.owner == mod.Id) != true
                || Harmony.GetPatchInfo(post)?.Prefixes.Any(p => p.owner == mod.Id) != true)
                return Refuse("the patch was not applied");

            _on = true;
            return true;
        }
        catch (Exception e)
        {
            return Refuse(e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>
    /// The postfix: each cutter-only object's top noted by its position, once per placed zone.
    /// </summary>
    static void AfterZone(FoliageWorld __instance, FoliageZone __result)
    {
        if (!_on || __result is null) return;

        try
        {
            if (Noted.TryGetValue(__result, out _)) return;

            Noted.AddOrUpdate(__result, Noted);
            _foliage ??= __instance;

            // A zone is placed again and again (the renderer's, the scene's, a scouting): its posts go into the cells once.
            bool first = Zones.TryAdd(__result.Zone, 0);
            var install = (GameInstall)_install!.GetValue(__instance)!;
            foreach (var inst in __result.Instances)
            {
                var record = inst.Mesh.Record;
                if (record.GetPath("collision").Length != 0 || !(record.GetFloat("navmesh cutter") > 0)) continue;
                if (Top(install, inst) is not { } top) continue;

                Tops[inst.Position] = top;
                if (first)
                    Cells.GetOrAdd(Cell(inst.Position.X, inst.Position.Z), _ => []).Add(new Vector4(inst.Position, inst.Position.Y + MathF.Max(top, MinTop)));
            }
        }
        catch (Exception e)
        {
            Off(e);
        }
    }

    /// <summary>
    /// The highest point of <paramref name="inst"/>'s mesh over its position, its bounds' corners turned and scaled as placed; null when the
    /// mesh's bounds cannot be read.
    /// </summary>
    static float? Top(GameInstall install, FoliageInstance inst)
    {
        var bounds = Bounds.GetOrAdd(inst.Mesh.MeshPath, path => CollisionPaths.Resolve(install, path) is { } file ? ReadBounds(file) : null);
        if (bounds is not { } b) return null;

        float top = float.MinValue;
        for (int c = 0; c < 8; c++)
        {
            var corner = new Vector3((c & 1) == 0 ? b.Min.X : b.Max.X, (c & 2) == 0 ? b.Min.Y : b.Max.Y, (c & 4) == 0 ? b.Min.Z : b.Max.Z);
            top = MathF.Max(top, Vector3.Transform(corner * inst.Scale, inst.Orientation).Y);
        }

        return top;
    }

    /// <summary>
    /// A mesh file's bounds: the stored box read without the geometry, else (an old exporter's wrong chunk lengths stop that walk: most of the
    /// game's rocks, **Observed** 2026-12-01) the whole file read, its stored box or the box round its triangles; null when neither reads (that
    /// object keeps the engine's post).
    /// </summary>
    static OgreBounds? ReadBounds(string file)
    {
        if (OgreMeshReader.TryReadBounds(file, out var quick) && quick.Max.Y >= quick.Min.Y) return quick;

        OgreMesh mesh;
        try
        {
            mesh = OgreMeshReader.Read(File.ReadAllBytes(file));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or EndOfStreamException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }

        if (mesh.Bounds is { } stored && stored.Max.Y >= stored.Min.Y) return stored;

        var corners = mesh.TriangleCorners();
        if (corners.Length == 0) return null;

        Vector3 min = corners[0], max = corners[0];
        foreach (var c in corners) (min, max) = (Vector3.Min(min, c), Vector3.Max(max, c));
        return new OgreBounds(min, max, 0);
    }

    /// <summary>
    /// The prefix: the post round an object whose top is known ends there (the engine's otherwise); its bottom, width and sides are the engine's.
    /// </summary>
    static bool BeforePost(Vector3 at, float half, List<Vector3> output)
    {
        if (!_on || !Tops.TryGetValue(at, out float top)) return true;

        try
        {
            if (Interlocked.Exchange(ref _ran, 1) == 0) _mod?.Log("the foliage posts patch runs.");

            float radius = half * PostShare;
            Vector3 down = at - new Vector3(0, _halfHeight, 0), up = at + new Vector3(0, MathF.Max(top, MinTop), 0);
            for (int k = 0; k < PostSides; k++)
            {
                float a0 = MathF.Tau * k / PostSides, a1 = MathF.Tau * (k + 1) / PostSides;
                var r0 = new Vector3(MathF.Cos(a0), 0, MathF.Sin(a0)) * radius;
                var r1 = new Vector3(MathF.Cos(a1), 0, MathF.Sin(a1)) * radius;
                output.AddRange([down + r0, down + r1, up + r1, down + r0, up + r1, up + r0, up, up + r0, up + r1, down, down + r1, down + r0]);
            }

            return false;
        }
        catch (Exception e)
        {
            Off(e);
            return true;
        }
    }

    /// <summary>
    /// A fault: the patch is off for the session (the engine's posts from then on).
    /// </summary>
    static void Off(Exception e)
    {
        _on = false;
        _mod?.LogError("the foliage posts patch failed and is off: " + e.GetType().Name + ": " + e.Message);
    }

    /// <summary>
    /// Logs why the patch is not installed.
    /// </summary>
    static bool Refuse(string reason)
    {
        _mod?.LogError("foliage posts stay the engine's full height: " + reason + ".");
        return false;
    }
}
