using System.Collections.Concurrent;
using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The buildings' and the foliage's collision for a plan's workers (README.md "Planning"), a patch of <see cref="Side"/> fine map blocks
/// at a time: asked of the host once, by one worker at a time, sorted by block and kept while plans are in the works. The host keeps
/// the collision of 24 zones besides the loaded ones and reads a zone again whenever it is asked for one it dropped: a few workers, each
/// somewhere else, made it read the same zones thousands of times and queued for it for most of their time. One patch asks for 8 at
/// most (two zones each way, buildings and foliage), so three askers at a time stay within what the host keeps. Safe on any thread.
/// </summary>
internal sealed class CollisionPatches(Ragdolls.IRagdollEnvironment statics)
{
    /// <summary>
    /// Blocks along a patch's side (a power of two: <see cref="Shift"/>), a block's edge (units), the patches kept at most (the least
    /// recently used goes; about 130 KB each), and how many milliseconds a patch is waited for.
    /// </summary>
    const int Side = 8, Shift = 3, Kept = 768, WaitTries = 600, Askers = 3;
    const float Edge = 16 * GroundMap.Cell;

    /// <summary>
    /// A patch: each block's building triangles and foliage triangles (three points each), the collision's generation it was read
    /// at, and when it was last used.
    /// </summary>
    sealed class Patch(int generation)
    {
        public readonly Dictionary<(int X, int Z), List<Vector3>> Buildings = [], Foliage = [];
        public readonly int Generation = generation;
        public long Used;
    }

    readonly ConcurrentDictionary<(int X, int Z), Patch> _patches = new();
    readonly SemaphoreSlim _fetch = new(Askers, Askers);
    long _clock;

    /// <summary>
    /// Adds block (<paramref name="bx"/>, <paramref name="bz"/>)'s triangles to <paramref name="into"/>, the buildings' first
    /// (<paramref name="buildings"/>: how many points are theirs). False when its patch could not be read whole in time.
    /// </summary>
    public bool Block(int bx, int bz, List<Vector3> into, out int buildings)
    {
        buildings = 0;
        var key = (bx >> Shift, bz >> Shift);
        if (!_patches.TryGetValue(key, out var patch) || patch.Generation != statics.Generation) patch = Fetch(key);
        if (patch is null) return false;

        patch.Used = Interlocked.Increment(ref _clock);
        if (patch.Buildings.TryGetValue((bx, bz), out var own)) into.AddRange(own);

        buildings = into.Count;
        if (patch.Foliage.TryGetValue((bx, bz), out var foliage)) into.AddRange(foliage);

        return true;
    }

    /// <summary>
    /// Drops every patch (no plan is in the works).
    /// </summary>
    public void Clear() => _patches.Clear();

    /// <summary>
    /// Reads a patch from the host, one thread at a time, waiting for its zones; null when they did not come in time.
    /// </summary>
    Patch? Fetch((int X, int Z) key)
    {
        _fetch.Wait();
        try
        {
            int generation = statics.Generation;
            if (_patches.TryGetValue(key, out var known) && known.Generation == generation) return known;

            var min = new Vector3((key.X << Shift) * Edge, 0, (key.Z << Shift) * Edge);
            var max = min + new Vector3(Side * Edge, 0, Side * Edge);
            var buildings = new List<Vector3>();
            var foliage = new List<Vector3>();
            bool whole = false;
            for (int tries = 0; !whole && tries < WaitTries; tries++)
            {
                buildings.Clear();
                foliage.Clear();
                whole = statics.Buildings(min, max, buildings) & statics.Foliage(min, max, foliage);
                if (!whole) Thread.Sleep(1);
            }

            if (!whole) return null;

            var patch = new Patch(generation) { Used = Interlocked.Increment(ref _clock) };
            Sort(buildings, patch.Buildings, key);
            Sort(foliage, patch.Foliage, key);
            while (_patches.Count >= Kept && _patches.MinBy(p => p.Value.Used) is { Value: not null } oldest) _patches.TryRemove(oldest.Key, out _);

            _patches[key] = patch;
            return patch;
        }
        finally
        {
            _fetch.Release();
        }
    }

    /// <summary>
    /// Files each triangle under every block of the patch its bounds touch.
    /// </summary>
    static void Sort(List<Vector3> triangles, Dictionary<(int X, int Z), List<Vector3>> into, (int X, int Z) key)
    {
        int x0 = key.X << Shift, z0 = key.Z << Shift;
        for (int t = 0; t + 2 < triangles.Count; t += 3)
        {
            var (a, b, c) = (triangles[t], triangles[t + 1], triangles[t + 2]);
            var low = Vector3.Min(a, Vector3.Min(b, c));
            var high = Vector3.Max(a, Vector3.Max(b, c));
            int bx0 = Math.Max(x0, (int)MathF.Floor(low.X / Edge)), bx1 = Math.Min(x0 + Side - 1, (int)MathF.Floor(high.X / Edge));
            int bz0 = Math.Max(z0, (int)MathF.Floor(low.Z / Edge)), bz1 = Math.Min(z0 + Side - 1, (int)MathF.Floor(high.Z / Edge));
            for (int bz = bz0; bz <= bz1; bz++)
            {
                for (int bx = bx0; bx <= bx1; bx++)
                {
                    if (!into.TryGetValue((bx, bz), out var list)) into[(bx, bz)] = list = [];

                    list.Add(a);
                    list.Add(b);
                    list.Add(c);
                }
            }
        }
    }
}
