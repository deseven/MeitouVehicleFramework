using System.Collections.Concurrent;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The terrain's ground types for the vehicles' searches, safe on any thread: read from the host a square of
/// <see cref="Chunk"/> units at a time, every <see cref="Step"/> units, and kept. The host keeps a few of its terrain maps at a time and
/// answers nothing while one loads: a plan's workers, each asking about another part of the world, made it load the same maps over and
/// over and never got their answers. Here one thread at a time asks, for a whole square, and waits for the map.
/// </summary>
internal sealed class GroundKinds(IGroundTypes? types)
{
    /// <summary>
    /// A square's edge (units: one of the host's terrain maps), the samples along it and their spacing.
    /// </summary>
    const float Chunk = 36864;
    const int Side = 384;
    const float Step = Chunk / Side;
    /// <summary>
    /// How long a map is waited for between tries (ms), and how many tries.
    /// </summary>
    const int WaitMillis = 20, MaxWaits = 400;
    /// <summary>
    /// The squares warmed each way round a point, and the probes along a square's side that tell whether its map is loaded.
    /// </summary>
    const int WarmRadius = 2, ProbeSide = 5;
    /// <summary>
    /// How many single points of a loaded map may be waited for in all (a point without an answer is the sea or the world's edge).
    /// </summary>
    const int MaxPointWaits = 50;
    /// <summary>
    /// The steps the steepness (1 − the normal's up) is told apart in, and what a sample says whose slopes are of no other type.
    /// </summary>
    const int Steps = 200;
    const byte Never = 255;

    /// <summary>
    /// The ground at a point: its type where it is level and where it is steep, and from which step of <see cref="Steps"/> on it is steep.
    /// </summary>
    readonly record struct Sample(byte Level, byte Steep, byte From);

    readonly ConcurrentDictionary<(int X, int Z), Sample[]> _chunks = new();
    readonly Lock _fill = new();
    readonly ConcurrentDictionary<(int X, int Z), bool> _warming = new();

    /// <summary>
    /// The squares being read now, for the route map (each one's corner of least X and Z; all of <see cref="Chunk"/> units).
    /// </summary>
    static readonly ConcurrentDictionary<(int X, int Z), bool> s_reading = new();

    /// <summary>
    /// A square's edge (units), and the corners (X, Z) of those being read now.
    /// </summary>
    internal const float Square = Chunk;
    internal static System.Numerics.Vector2[] Reading() => [.. s_reading.Keys.Select(k => new System.Numerics.Vector2(k.X * Chunk, k.Z * Chunk))];

    /// <summary>
    /// Reads the squares round a point ahead of need, in the background, once: a plan from there then starts with its ground known
    /// instead of waiting some seconds for the host's maps.
    /// </summary>
    public void Warm(float x, float z)
    {
        if (types is null) return;

        var key = ((int)MathF.Floor(x / Chunk), (int)MathF.Floor(z / Chunk));
        if (!_warming.TryAdd(key, true)) return;

        Task.Run(() =>
        {
            for (int dz = -WarmRadius; dz <= WarmRadius; dz++)
                for (int dx = -WarmRadius; dx <= WarmRadius; dx++)
                    if (!_chunks.ContainsKey((key.Item1 + dx, key.Item2 + dz))) Fill((key.Item1 + dx, key.Item2 + dz));
        });
    }

    /// <summary>
    /// The terrain's type at a point where it rises <paramref name="slope"/> (rise over run), as a wheel meets it there (dirt without a host, or
    /// where the host's map could not be read).
    /// </summary>
    public GroundType At(float x, float z, float slope)
    {
        if (types is null) return GroundType.Dirt;

        var key = ((int)MathF.Floor(x / Chunk), (int)MathF.Floor(z / Chunk));
        if (!_chunks.TryGetValue(key, out var chunk)) chunk = Fill(key);

        int i = Math.Clamp((int)((x - key.Item1 * Chunk) / Step), 0, Side - 1), k = Math.Clamp((int)((z - key.Item2 * Chunk) / Step), 0, Side - 1);
        var sample = chunk[k * Side + i];
        return (GroundType)(sample.From != Never && (1 - 1 / MathF.Sqrt(1 + slope * slope)) * Steps >= sample.From ? sample.Steep : sample.Level);
    }

    /// <summary>
    /// Reads a square from the host, one thread at a time, waiting for its map to load; kept unless the map never came.
    /// </summary>
    Sample[] Fill((int X, int Z) key)
    {
        lock (_fill)
        {
            if (_chunks.TryGetValue(key, out var known)) return known;

            s_reading[key] = true;
            long began = System.Diagnostics.Stopwatch.GetTimestamp();

            // The map is loaded once any of a few points spread over the square answers; a point that then has no answer has none (the
            // sea, the world's edge), bar a short wait in case a neighbouring map was still coming.
            bool loaded = false;
            for (int waits = 0; !loaded && waits < MaxWaits; waits++)
            {
                for (int probe = 0; probe < ProbeSide * ProbeSide && !loaded; probe++)
                    loaded = types!.Terrain(key.X * Chunk + (probe % ProbeSide + 0.5f) * Chunk / ProbeSide, key.Z * Chunk + (probe / ProbeSide + 0.5f) * Chunk / ProbeSide) is not null;

                if (!loaded) Thread.Sleep(WaitMillis);
            }

            var chunk = new Sample[Side * Side];
            int spare = MaxPointWaits, from = Never;
            for (int k = 0; k < Side; k++)
            {
                for (int i = 0; i < Side; i++)
                {
                    float x = key.X * Chunk + (i + 0.5f) * Step, z = key.Z * Chunk + (k + 0.5f) * Step;
                    var type = types!.Terrain(x, z, 0);
                    while (type is null && loaded && spare-- > 0)
                    {
                        Thread.Sleep(WaitMillis);
                        type = types.Terrain(x, z, 0);
                    }

                    var (level, steep) = (type ?? GroundType.Dirt, type is null ? GroundType.Dirt : types.Terrain(x, z, 1) ?? type.Value);
                    if (steep != level) from = Turns(x, z, level, from);
                    chunk[k * Side + i] = new Sample((byte)level, (byte)steep, steep == level ? Never : (byte)from);
                }
            }

            _chunks[key] = chunk;
            s_reading.TryRemove(key, out _);
            RouteTrace.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"ground-types {key.X},{key.Z} read in {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms (loaded={loaded})"));
            if (!loaded) Console.Error.WriteLine($"vehicles  the ground types round {key.X * Chunk:0}, {key.Z * Chunk:0} could not be read: taken for dirt");

            return chunk;
        }
    }

    /// <summary>
    /// The first step of <see cref="Steps"/> at which the ground at a point is no longer of its <paramref name="level"/> type: tried first where
    /// it was at the point before (<paramref name="last"/>), as it is the same all over a biome.
    /// </summary>
    int Turns(float x, float z, GroundType level, int last)
    {
        bool Steep(int step) => types!.Terrain(x, z, step / (float)Steps) != level;
        if (last is > 0 and <= Steps && Steep(last) && !Steep(last - 1)) return last;

        var (before, turned) = (0, Steps);
        while (turned - before > 1)
        {
            int middle = (before + turned) / 2;
            if (Steep(middle)) turned = middle;
            else before = middle;
        }

        return turned;
    }
}
