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
/// The foliage's trunks for what flies (PATCHES.md "Foliage posts"): most trees stand in the vehicles' scene as their trunk alone
/// (<see cref="FoliageCollision"/>), too thin for a pilot's look down to find. A postfix on the foliage placement notes the place and top of each
/// object without a collision file that stops vehicles (its mesh's bounds, turned and scaled as placed).
/// Everything it needs is looked up by name and checked; with any fault nothing more is noted and the pilots fly by the scene alone.
/// </summary>
static class FoliagePosts
{
    /// <summary>
    /// The foliage's field with the game's install (private there): where a mesh's file is found.
    /// </summary>
    const string InstallField = "_install";

    /// <summary>
    /// The least height of a post over its object's position (units), as the engine's own posts have it.
    /// </summary>
    const float MinTop = 1;

    /// <summary>
    /// Each mesh's top over its origin for an orientation and scale, by mesh path (null: its bounds could not be read).
    /// </summary>
    static readonly ConcurrentDictionary<string, OgreBounds?> Bounds = new();
    /// <summary>
    /// The zones already noted (the renderer asks for zones again).
    /// </summary>
    static readonly ConditionalWeakTable<FoliageZone, object> Noted = [];

    /// <summary>
    /// The posts by the cell of the ground they stand in (<see cref="CellSize"/> units square): each one's position and, in W, its
    /// top's height. For what flies: a post is too thin for a look down to find.
    /// </summary>
    static readonly ConcurrentDictionary<(int, int), ConcurrentBag<Vector4>> Cells = new();
    const float CellSize = 256;

    static (int, int) Cell(float x, float z) => ((int)MathF.Floor(x / CellSize), (int)MathF.Floor(z / CellSize));

    /// <summary>
    /// The posts noted within <paramref name="reach"/> of (<paramref name="x"/>, <paramref name="z"/>): each one's position and,
    /// in W, its top's height. As the others here for the pilot of <paramref name="d"/>: none when it goes through trees
    /// (<see cref="VehicleDefinition.TreeCollisions"/>).
    /// </summary>
    internal static IEnumerable<Vector4> Near(VehicleDefinition d, float x, float z, float reach)
    {
        if (!d.TreeCollisions) yield break;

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
    /// The zones noted, true once all their posts are in <see cref="Cells"/> (whichever thread places a zone notes it), and the foliage they
    /// come from (once the engine has placed a zone).
    /// </summary>
    static readonly ConcurrentDictionary<ZoneCoordinate, bool> Zones = new();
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
    /// How many zones placed for the pilots are timed in the log.
    /// </summary>
    const int TimedLogs = 5;

    /// <summary>
    /// The least a post stands over its foot to count as a tree for what flies (units), and the ticks between two zones placed for it.
    /// </summary>
    const float TreeHeight = 150;
    const int ScoutEvery = 15;

    /// <summary>
    /// A new world (a load, a new game) starts knowing nothing: what the pilots of another one asked about is not this one's, and its ticks
    /// start over. Simulation thread.
    /// </summary>
    internal static void Forget()
    {
        Scouted.Clear();
        Trees.Clear();
        _scoutedAt = long.MinValue;
    }

    /// <summary>
    /// Asks about the zone of (<paramref name="x"/>, <paramref name="z"/>) for what flies: placed now when nobody placed it yet
    /// (one zone every <see cref="ScoutEvery"/> ticks; the first ones timed in the log). False while it is not known.
    /// </summary>
    internal static bool Scout(VehicleDefinition d, float x, float z, long tick)
    {
        var zone = WorldLayout.ZoneOf(x, z);
        if (!d.TreeCollisions || Scouted.Contains(zone)) return true;
        if (!_on || _foliage is not { } foliage) return false;

        if (!Zones.TryGetValue(zone, out bool whole))
        {
            if (tick - _scoutedAt is >= 0 and < ScoutEvery) return false;

            _scoutedAt = tick;
            try
            {
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                foliage.Zone(zone);
                if (_timed++ < TimedLogs)
                    _mod?.Log($"foliage zone {zone.X},{zone.Y} placed for the pilots in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms.");
            }
            catch (Exception e)
            {
                Off(e);
                return false;
            }

            Zones.TryGetValue(zone, out whole);
        }

        // Another thread is still noting it: what the pilot took of it now it would keep.
        if (!whole) return false;

        Scouted.Add(zone);
        return true;
    }

    /// <summary>
    /// The trees round (<paramref name="x"/>, <paramref name="z"/>), its cell and the eight round it: their tops' mean height and
    /// the tallest's; null where there are none or its zone was not asked about (<see cref="Scout"/>).
    /// </summary>
    internal static (float Mean, float Tallest)? Over(VehicleDefinition d, float x, float z)
    {
        if (!d.TreeCollisions || !Scouted.Contains(WorldLayout.ZoneOf(x, z))) return null;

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
    static volatile bool _on;
    static int _ran;

    /// <summary>
    /// Patches the foliage placement (from the framework's <see cref="IMod.Initialize"/>). False, with the reason logged, when the engine no
    /// longer has what the patch needs or Harmony refuses it: no posts are noted.
    /// </summary>
    internal static bool Install(ModContext mod)
    {
        _mod = mod;
        try
        {
            var zone = AccessTools.Method(typeof(FoliageWorld), nameof(FoliageWorld.Zone), [typeof(ZoneCoordinate)]);
            if (zone is null || zone.ReturnType != typeof(FoliageZone)) return Refuse("FoliageWorld.Zone is not as expected");
            if (AccessTools.Field(typeof(FoliageWorld), InstallField) is not { } install || install.FieldType != typeof(GameInstall))
                return Refuse($"FoliageWorld.{InstallField} is not the game install");

            _install = install;
            mod.Harmony.Patch(zone, postfix: new HarmonyMethod(typeof(FoliagePosts), nameof(AfterZone)));
            if (Harmony.GetPatchInfo(zone)?.Postfixes.Any(p => p.owner == mod.Id) != true) return Refuse("the patch was not applied");

            _on = true;
            return true;
        }
        catch (Exception e)
        {
            return Refuse(e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>
    /// The postfix: the place and top of each object without a collision file that stops vehicles noted, once per zone.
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
            if (!Zones.TryAdd(__result.Zone, false)) return;

            if (Interlocked.Exchange(ref _ran, 1) == 0) _mod?.Log("the foliage posts patch runs.");
            var install = (GameInstall)_install!.GetValue(__instance)!;
            foreach (var inst in __result.Instances)
            {
                var record = inst.Mesh.Record;
                if (record.GetPath("collision").Length != 0 || !FoliageCollision.Stops(record) || Top(install, inst) is not { } top) continue;

                Cells.GetOrAdd(Cell(inst.Position.X, inst.Position.Z), _ => []).Add(new Vector4(inst.Position, inst.Position.Y + MathF.Max(top, MinTop)));
            }

            Zones[__result.Zone] = true;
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
    /// game's rocks) the whole file read, its stored box or the box round its triangles; null when neither reads (that
    /// object is not noted).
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
    /// A fault: the patch is off for the session (nothing more is noted or scouted).
    /// </summary>
    static void Off(Exception e)
    {
        _on = false;
        _mod?.LogError("the foliage posts patch failed and is off: " + e.GetType().Name + ": " + e.Message);
    }

    static bool Refuse(string reason)
    {
        _mod?.LogError("the pilots do not know the foliage's posts: " + reason + ".");
        return false;
    }
}
