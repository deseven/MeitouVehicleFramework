using System.Collections.Concurrent;
using Meitou.Content;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The terrain at full resolution for the vehicles' searches, safe on any thread: blocks of the game's heightmap read as
/// they are needed, under a lock, and kept. The walkability's terrain is a coarse grid away from the area loaded at the start and lost the
/// gullies a car wedged in; the environment's full heightmap (the vehicles' physics ground) may only be read on the simulation thread. Where the
/// heightmap cannot be opened or a block holds no sample, the walkability's terrain stands in.
/// </summary>
internal sealed class FullTerrain : IDisposable
{
    /// <summary>
    /// Heightmap samples along a block, and the blocks kept before all are dropped (65 × 65 samples each, about 8 KB).
    /// </summary>
    const int BlockSamples = 64, MaxBlocks = 4096;

    /// <summary>
    /// The heightmap (null: it could not be opened), the lock its reads take, the blocks read, and the stand-in.
    /// </summary>
    readonly TerrainHeightmap? _map;
    readonly Lock _read = new();
    readonly ConcurrentDictionary<(int X, int Z), HeightWindow> _blocks = new();
    readonly IWalkability _walk;

    /// <summary>
    /// Opens the heightmap of the game install (<see cref="GameInstall.Locate"/>); a failure is logged and the walkability's terrain used.
    /// </summary>
    public FullTerrain(IWalkability walk) : this(walk, true)
    {
    }

    /// <summary>
    /// Without <paramref name="open"/> the heightmap is not looked for: the walkability's terrain is used throughout.
    /// </summary>
    internal FullTerrain(IWalkability walk, bool open)
    {
        _walk = walk;
        if (!open) return;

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
    /// Every <see cref="RoughStep"/>-th sample of the whole heightmap (72 units apart, 34 MB), read once in the background from the
    /// first search on: the search across the world looks at hundreds of thousands of points all over it, and reading them block by
    /// block from the file took it seconds a search.
    /// </summary>
    const int RoughStep = 4;
    /// <summary>
    /// How far short of the last rough sample a lookup is clamped, so the sample after it exists for the interpolation.
    /// </summary>
    const float RoughEdge = 1.001f;
    Task<(ushort[] Samples, int Size)?>? _rough;

    public void WarmRough()
    {
        if (_map is null || _rough is not null) return;

        lock (_read) _rough ??= Task.Run(ReadRough);
    }

    (ushort[] Samples, int Size)? ReadRough()
    {
        try
        {
            lock (_read)
            {
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
                var samples = _map!.Downsample(RoughStep, out int size);
                RouteTrace.Write($"rough heights read in {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms ({size} a side)");
                return (samples, size);
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"vehicles  the rough heights could not be read, the searches read the heightmap as they go: {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// The world's waters (<see cref="SeaChart"/>), read once in the background from the first water vehicle's driver on.
    /// </summary>
    Task<SeaChart?>? _chart;

    public void WarmChart()
    {
        if (_map is null || _chart is not null) return;

        lock (_read) _chart ??= Task.Run(ReadChart);
    }

    SeaChart? ReadChart()
    {
        try
        {
            lock (_read)
            {
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
                var chart = SeaChart.Read(_map!);
                RouteTrace.Write($"sea chart read in {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms ({chart.Size} a side)");
                return chart;
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"vehicles  the sea chart could not be read, the hulls search near water only: {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// The chart, waiting for it to be read (null: there is none), and the chart when it is read already (the simulation's thread never waits).
    /// </summary>
    public SeaChart? Chart()
    {
        WarmChart();
        return _chart?.Result;
    }

    /// <summary>
    /// The terrain's height at a point from the rough heights (waiting for them to be read), good for a look at the lie of the land
    /// over hundreds of units; the full heightmap's where they could not be read.
    /// </summary>
    public float RoughHeightAt(float x, float z)
    {
        WarmRough();
        if (_rough?.Result is not { } rough) return HeightAt(x, z);

        float spacing = WorldLayout.SampleSpacing * RoughStep;
        float u = Math.Clamp((x + WorldLayout.HalfWorldSize) / spacing, 0, rough.Size - RoughEdge), v = Math.Clamp((z + WorldLayout.HalfWorldSize) / spacing, 0, rough.Size - RoughEdge);
        int c = (int)u, r = (int)v;
        float fu = u - c, fv = v - r;
        int at = r * rough.Size + c;
        float h = rough.Samples[at] * (1 - fu) * (1 - fv) + rough.Samples[at + 1] * fu * (1 - fv)
            + rough.Samples[at + rough.Size] * (1 - fu) * fv + rough.Samples[at + rough.Size + 1] * fu * fv;
        return h * (WorldLayout.MaxHeight / ushort.MaxValue);
    }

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

    public void Dispose()
    {
        lock (_read) _map?.Dispose();
    }
}
