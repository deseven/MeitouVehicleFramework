using System.Collections.Concurrent;
using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The buildings' and the foliage's collision for a plan's workers, a patch of <see cref="Side"/> fine map blocks
/// at a time: asked of the host once, by a few workers at a time, sorted by block and kept while plans are in the works. The host keeps
/// 32 gathers besides the loaded zones' (a gather is one zone's collision of one kind) and drops the least recently asked for: once the
/// askers want more than that together, it reads the same zones over and over, one at a time, and hardly any patch gets whole (a plan of
/// 10 s took minutes). A patch reaches into four zones at most, so its buildings are read first and kept, then its foliage (two kinds of
/// the host's): 8 gathers at a time, 24 for all askers. A block has the collision <paramref name="round"/> it too (units; a walker's feet reach
/// past its cells), and the foliage's with its <paramref name="trees"/> or without (<see cref="FoliageFaces"/>). Safe on any thread.
/// </summary>
internal sealed class CollisionPatches(Ragdolls.IRagdollEnvironment statics, float round = 0, bool trees = true)
{
    /// <summary>
    /// Blocks along a patch's side (a power of two: <see cref="Shift"/>), a block's edge (units), the patches kept at most (the least
    /// recently used goes; about 130 KB each), and how many milliseconds a patch is waited for.
    /// </summary>
    const int Side = 8, Shift = 3, Kept = 768, WaitTries = 600;
    const float Edge = 16 * GroundMap.Cell;
    /// <summary>
    /// How many patches are read at a time.
    /// </summary>
    internal const int Askers = 3;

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
    /// Reads a patch from the host, <see cref="Askers"/> threads at a time, waiting for its zones; null when they did not come in time.
    /// </summary>
    Patch? Fetch((int X, int Z) key)
    {
        _fetch.Wait();
        try
        {
            int generation = statics.Generation;
            if (_patches.TryGetValue(key, out var known) && known.Generation == generation) return known;

            var min = new Vector3((key.X << Shift) * Edge - round, 0, (key.Z << Shift) * Edge - round);
            var max = min + new Vector3(Side * Edge + 2 * round, 0, Side * Edge + 2 * round);
            var buildings = new List<Vector3>();
            var foliage = new List<Vector3>();
            int tries = 0;
            if (!Whole(statics.Buildings, min, max, buildings, ref tries)) return null;
            if (!Whole((low, high, into) => statics.Foliage(low, high, into, trees), min, max, foliage, ref tries)) return null;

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
    /// Asks for one kind of collision between the corners until all its zones are read; false once <see cref="WaitTries"/> are used up.
    /// </summary>
    static bool Whole(Func<Vector3, Vector3, List<Vector3>, bool> read, Vector3 min, Vector3 max, List<Vector3> into, ref int tries)
    {
        for (; tries < WaitTries; tries++)
        {
            into.Clear();
            if (read(min, max, into)) return true;

            Thread.Sleep(1);
        }

        return false;
    }

    /// <summary>
    /// Files each triangle under every block of the patch its bounds touch or come within the round of.
    /// </summary>
    void Sort(List<Vector3> triangles, Dictionary<(int X, int Z), List<Vector3>> into, (int X, int Z) key)
    {
        int x0 = key.X << Shift, z0 = key.Z << Shift;
        for (int t = 0; t + 2 < triangles.Count; t += 3)
        {
            var (a, b, c) = (triangles[t], triangles[t + 1], triangles[t + 2]);
            var low = Vector3.Min(a, Vector3.Min(b, c)) - new Vector3(round);
            var high = Vector3.Max(a, Vector3.Max(b, c)) + new Vector3(round);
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
