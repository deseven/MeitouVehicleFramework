using System.Collections.Concurrent;
using Meitou.Content;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The terrain at full resolution for the vehicles' searches (README.md "Planning"), safe on any thread: blocks of the game's heightmap read as
/// they are needed, under a lock, and kept. The walkability's terrain is a coarse grid away from the area loaded at the start and lost the
/// gullies a car wedged in; the environment's full heightmap (the vehicles' physics ground) may only be read on the simulation thread. Where the
/// heightmap cannot be opened or a block holds no sample, the walkability's terrain stands in.
/// </summary>
internal sealed class FullTerrain : IDisposable
{
    /// <summary>
    /// Heightmap samples along a block, and the blocks kept before all are dropped (65 × 65 samples each, about 8 KB).
    /// </summary>
    const int BlockSamples = 64, MaxBlocks = 1024;

    /// <summary>
    /// The heightmap (null: it could not be opened), the lock its reads take, the blocks read, and the stand-in.
    /// </summary>
    readonly TerrainHeightmap? _map;
    readonly object _read = new();
    readonly ConcurrentDictionary<(int X, int Z), HeightWindow> _blocks = new();
    readonly IWalkability _walk;

    /// <summary>
    /// Opens the heightmap of the game install (<see cref="GameInstall.Locate"/>); a failure is logged and the walkability's terrain used.
    /// </summary>
    public FullTerrain(IWalkability walk)
    {
        _walk = walk;
        try
        {
            if (GameInstall.Locate() is { } install) _map = TerrainHeightmap.Open(install);
            else Console.Error.WriteLine("vehicles  no game install found: the searches use the coarse terrain");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"vehicles  the heightmap could not be opened, the searches use the coarse terrain: {e.Message}");
        }
    }

    /// <summary>
    /// The terrain's height at a point.
    /// </summary>
    public float HeightAt(float x, float z)
    {
        if (_map is null) return _walk.TerrainHeight(x, z);

        var (column, row) = WorldLayout.ToSample(x, z);
        var key = ((int)Math.Floor(column / BlockSamples), (int)Math.Floor(row / BlockSamples));
        if (!_blocks.TryGetValue(key, out var block)) block = Read(key);

        return block.TryHeightAt(x, z, out float height) ? height : _walk.TerrainHeight(x, z);
    }

    /// <summary>
    /// Reads a block of the heightmap (one read at a time: the file's reader is not shared across threads).
    /// </summary>
    HeightWindow Read((int X, int Z) key)
    {
        lock (_read)
        {
            if (_blocks.TryGetValue(key, out var known)) return known;
            if (_blocks.Count >= MaxBlocks) _blocks.Clear();

            var block = _map!.ReadWindow(key.X * BlockSamples, key.Z * BlockSamples, BlockSamples + 1, BlockSamples + 1);
            _blocks[key] = block;
            return block;
        }
    }

    /// <summary>
    /// Closes the heightmap.
    /// </summary>
    public void Dispose()
    {
        lock (_read) _map?.Dispose();
    }
}
