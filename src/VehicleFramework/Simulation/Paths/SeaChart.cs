using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The world's waters for the hulls' far searches: one cell for every <see cref="Step"/> x <see cref="Step"/>
/// samples of the heightmap, holding the water's depth over the highest and over the lowest of all its samples, so a strip of land one
/// sample wide still shows (a decimated heightmap lost it), and how far the cell is from the shore. Read once from the whole heightmap;
/// not changed after, so safe on any thread.
/// </summary>
internal sealed class SeaChart
{
    /// <summary>
    /// Heightmap samples along a cell, and the cell's edge (units).
    /// </summary>
    public const int Step = 8;
    public const float Cell = Step * WorldLayout.SampleSpacing;
    /// <summary>
    /// The depths' steps (per unit) and the deepest one told apart (units): deeper water is all the same to a hull.
    /// </summary>
    const float PerUnit = 4;
    public const float Deepest = 255 / PerUnit;
    /// <summary>
    /// The depth over a cell's highest point under which it is shore (units), and the way a cell's distance from the shore is counted
    /// (a chamfer of 3 a step and 4 a diagonal one).
    /// </summary>
    const float Shore = 5;
    const int Straight = 3, Diagonal = 4;
    /// <summary>
    /// How far off the shore a hull would be (units), how many times dearer the water right at the shore is than open water, and how many
    /// times dearer a cell that is not deep enough all over.
    /// </summary>
    const float Offshore = 1500, CoastCost = 4, MixedCost = 2;
    /// <summary>
    /// How many cells round a goal on land are looked through for water, and how far past its two ends a search reaches at least (cells).
    /// </summary>
    const int GoalReach = 35, Margin = 60;
    /// <summary>
    /// How many cells from the chart's edge no way goes, and how many cells of open sea the chart has round the world: past the
    /// world's edge the water is taken as deep and clear (parts of the coast are reached only by going round outside).
    /// </summary>
    const int Edge = 4;
    public const int Pad = 40;
    /// <summary>
    /// The length of a diagonal step between two cells, and the slack a queued entry may have over its cell's best cost before it is
    /// dropped as old.
    /// </summary>
    const float DiagonalStep = 1.4142135f, StaleSlack = 1e-3f;
    /// <summary>
    /// After how many cells looked at a water search asks again whether it is cancelled.
    /// </summary>
    public const int CancelEvery = 1024;

    public readonly int Size;
    /// <summary>
    /// Each cell's depth over its highest and its lowest point (<see cref="PerUnit"/> steps) and its chamfer distance from the shore.
    /// </summary>
    readonly byte[] _least, _most, _offing;

    /// <summary>
    /// The chart last read, for the console's look at it.
    /// </summary>
    internal static SeaChart? Latest;

    internal SeaChart(int size, byte[] least, byte[] most, byte[] offing) => (Size, _least, _most, _offing) = (size, least, most, offing);

    public static SeaChart Read(TerrainHeightmap map)
    {
        int inner = (map.Size - 1) / Step, size = inner + 2 * Pad;
        var high = new ushort[size * size];
        var low = new ushort[size * size];
        Array.Fill(low, ushort.MaxValue);
        map.ForEachRow((r, row) =>
        {
            // A row on a cell's edge is both cells'.
            for (int cz = Math.Max(0, (r - 1) / Step); cz <= Math.Min(inner - 1, r / Step); cz++)
            {
                int at = (cz + Pad) * size + Pad;
                for (int cx = 0; cx < inner; cx++, at++)
                {
                    var samples = row.Slice(cx * Step, Step + 1);
                    ushort top = high[at], bottom = low[at];
                    foreach (ushort s in samples)
                    {
                        if (s > top) top = s;
                        if (s < bottom) bottom = s;
                    }

                    (high[at], low[at]) = (top, bottom);
                }
            }
        });

        var least = new byte[high.Length];
        var most = new byte[high.Length];
        for (int i = 0; i < high.Length; i++)
        {
            int x = i % size - Pad, z = i / size - Pad;
            bool world = x >= 0 && z >= 0 && x < inner && z < inner;
            least[i] = world ? Depth(high[i]) : byte.MaxValue;
            most[i] = world ? Depth(low[i]) : byte.MaxValue;
        }

        return Latest = new SeaChart(size, least, most, Offings(least, size));
    }

    /// <summary>
    /// The water's depth over a raw height, in the chart's steps (rounded down).
    /// </summary>
    static byte Depth(ushort raw) => (byte)Math.Clamp((WorldWater.Height - WorldLayout.RawToHeight(raw)) * PerUnit, 0, 255);

    /// <summary>
    /// Each cell's chamfer distance from the nearest shore cell (two sweeps).
    /// </summary>
    internal static byte[] Offings(byte[] least, int size)
    {
        var far = new byte[least.Length];
        for (int i = 0; i < far.Length; i++) far[i] = least[i] < Shore * PerUnit ? (byte)0 : (byte)255;

        void Near(int at, int x, int z, int dx, int dz, int step)
        {
            if (x + dx < 0 || x + dx >= size || z + dz < 0 || z + dz >= size) return;

            int through = far[(z + dz) * size + x + dx] + step;
            if (through < far[at]) far[at] = (byte)through;
        }

        for (int z = 0; z < size; z++)
        {
            for (int x = 0; x < size; x++)
            {
                int at = z * size + x;
                Near(at, x, z, -1, 0, Straight);
                Near(at, x, z, 0, -1, Straight);
                Near(at, x, z, -1, -1, Diagonal);
                Near(at, x, z, 1, -1, Diagonal);
            }
        }

        for (int z = size - 1; z >= 0; z--)
        {
            for (int x = size - 1; x >= 0; x--)
            {
                int at = z * size + x;
                Near(at, x, z, 1, 0, Straight);
                Near(at, x, z, 0, 1, Straight);
                Near(at, x, z, 1, 1, Diagonal);
                Near(at, x, z, -1, 1, Diagonal);
            }
        }

        return far;
    }

    /// <summary>
    /// The cell holding a point (clamped into the chart: the world and <see cref="Pad"/> cells round it).
    /// </summary>
    public int CellOf(float x, float z) =>
        Math.Clamp((int)MathF.Floor((z + WorldLayout.HalfWorldSize) / Cell) + Pad, 0, Size - 1) * Size
        + Math.Clamp((int)MathF.Floor((x + WorldLayout.HalfWorldSize) / Cell) + Pad, 0, Size - 1);

    public Vector2 Middle(int cell) =>
        new((cell % Size - Pad + 0.5f) * Cell - WorldLayout.HalfWorldSize, (cell / Size - Pad + 0.5f) * Cell - WorldLayout.HalfWorldSize);

    /// <summary>
    /// Whether some of the cell is <paramref name="depth"/> deep (a hull may get through it), and whether all of it is.
    /// </summary>
    public bool Passable(int cell, float depth) => _most[cell] >= MathF.Min(depth, Deepest) * PerUnit;
    public bool Deep(int cell, float depth) => _least[cell] >= MathF.Min(depth, Deepest) * PerUnit;

    /// <summary>
    /// How many cells off its own a hull that needs <paramref name="clearance"/> (units) round its middle may touch.
    /// </summary>
    public static int Reach(float clearance) => Math.Max(1, (int)MathF.Ceiling(clearance / Cell));

    /// <summary>
    /// Whether the cell and all those within <see cref="Reach"/> of it are <paramref name="depth"/> deep all over: a hull with that
    /// <paramref name="clearance"/> is clear of the ground anywhere in the cell, with no closer look.
    /// </summary>
    public bool Clear(int cell, float depth, float clearance)
    {
        int cx = cell % Size, cz = cell / Size, reach = Reach(clearance);
        if (cx < reach || cz < reach || cx >= Size - reach || cz >= Size - reach) return false;

        for (int dz = -reach; dz <= reach; dz++)
            for (int dx = -reach; dx <= reach; dx++)
                if (!Deep(cell + dz * Size + dx, depth)) return false;

        return true;
    }

    /// <summary>
    /// How far the cell is from the shore (units).
    /// </summary>
    public float Offing(int cell) => _offing[cell] * (Cell / Straight);

    /// <summary>
    /// How many times dearer than open water the cell is for the searches: 1 from <see cref="Offshore"/> off the shore on, rising to
    /// 1 + <see cref="CoastCost"/> at it.
    /// </summary>
    public float Coast(int cell)
    {
        float near = 1 - MathF.Min(1, Offing(cell) / Offshore);
        return 1 + CoastCost * near * near;
    }

    /// <summary>
    /// The cells from <paramref name="from"/> to <paramref name="to"/> for a hull that needs <paramref name="depth"/> of water, the cheapest
    /// by <see cref="Coast"/> (A* over 8 neighbours, a diagonal only between two passable sides), none of <paramref name="closed"/> but the
    /// first. A goal that is no water ends at the nearest passable cell within <see cref="GoalReach"/>, and when no way leads to that one
    /// (a pond, the far side of a spit) at the nearest one within it the search did reach. Null when there is none; with
    /// <paramref name="closest"/> then the cells to the one reached nearest the goal. Null too once it is <paramref name="cancelled"/>.
    /// </summary>
    public List<int>? Route(Vector3 from, Vector3 to, float depth, HashSet<int> closed, bool closest, Func<bool>? cancelled = null)
    {
        int start = CellOf(from.X, from.Z), wanted = CellOf(to.X, to.Z);
        // Not along the chart's edge: the chart vouches for no cell there, and in open water an edge is as short a way as any.
        bool Open(int cell)
        {
            int x = cell % Size, z = cell / Size;
            return cell == start || x >= Edge && z >= Edge && x < Size - Edge && z < Size - Edge && Passable(cell, depth) && !closed.Contains(cell);
        }


        int goal = Nearest(wanted, Open) ?? (closest ? wanted : -1);
        if (goal < 0) return null;

        // The search's window: the two ends' box grown by its longer side, at least Margin.
        int sx = start % Size, sz = start / Size, gx = goal % Size, gz = goal / Size;
        int grow = Math.Max(Margin, Math.Max(Math.Abs(sx - gx), Math.Abs(sz - gz)));
        int x0 = Math.Max(0, Math.Min(sx, gx) - grow), x1 = Math.Min(Size - 1, Math.Max(sx, gx) + grow);
        int z0 = Math.Max(0, Math.Min(sz, gz) - grow), z1 = Math.Min(Size - 1, Math.Max(sz, gz) + grow);
        int width = x1 - x0 + 1, height = z1 - z0 + 1;
        var cost = new float[width * height];
        var back = new int[width * height];
        Array.Fill(cost, float.MaxValue);
        int Local(int cell) => (cell / Size - z0) * width + cell % Size - x0;
        float Ahead(int cell)
        {
            int dx = Math.Abs(cell % Size - gx), dz = Math.Abs(cell / Size - gz);
            return Math.Max(dx, dz) + 0.41421356f * Math.Min(dx, dz);
        }

        float Price(int cell) => Coast(cell) * (Deep(cell, depth) ? 1 : MixedCost);

        var queue = new PriorityQueue<int, float>();
        cost[Local(start)] = 0;
        back[Local(start)] = -1;
        queue.Enqueue(start, Ahead(start));
        int best = start, looked = 0;
        while (queue.TryDequeue(out int cell, out float priority))
        {
            if (++looked % CancelEvery == 0 && cancelled?.Invoke() == true) return null;

            float here = cost[Local(cell)];
            if (priority > here + Ahead(cell) + StaleSlack) continue;
            if (cell == goal) return Trace(back, Local, goal);
            if (Ahead(cell) < Ahead(best)) best = cell;

            int cx = cell % Size, cz = cell / Size;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if ((dx | dz) == 0 || x < x0 || z < z0 || x > x1 || z > z1) continue;

                    int next = z * Size + x;
                    if (!Open(next) || dx != 0 && dz != 0 && (!Open(cz * Size + x) || !Open(z * Size + cx))) continue;

                    float step = here + (dx != 0 && dz != 0 ? DiagonalStep : 1) * (Price(cell) + Price(next)) / 2;
                    if (step >= cost[Local(next)]) continue;

                    (cost[Local(next)], back[Local(next)]) = (step, cell);
                    queue.Enqueue(next, step + Ahead(next));
                }
            }
        }

        // Water near the goal that the search got to, when not the nearest water.
        bool Reached(int cell)
        {
            int x = cell % Size, z = cell / Size;
            return x >= x0 && z >= z0 && x <= x1 && z <= z1 && cost[Local(cell)] < float.MaxValue;
        }

        if (goal != wanted && Nearest(wanted, Reached) is { } near) return Trace(back, Local, near);

        // The nearest water it got to counts only near the goal: a hull does not cross the sea for a goal it cannot come near.
        int bx = best % Size, bz = best / Size, wx = wanted % Size, wz = wanted / Size;
        return closest && Math.Max(Math.Abs(bx - wx), Math.Abs(bz - wz)) <= GoalReach ? Trace(back, Local, best) : null;
    }

    /// <summary>
    /// The cell nearest <paramref name="cell"/> within <see cref="GoalReach"/> that is <paramref name="open"/> (square rings outward), or null.
    /// </summary>
    int? Nearest(int cell, Func<int, bool> open)
    {
        int cx = cell % Size, cz = cell / Size;
        for (int r = 0; r <= GoalReach; r++)
        {
            int? best = null;
            int bestD = int.MaxValue;
            for (int dz = -r; dz <= r; dz++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r || x < 0 || z < 0 || x >= Size || z >= Size || !open(z * Size + x)) continue;
                    if (dx * dx + dz * dz < bestD) (best, bestD) = (z * Size + x, dx * dx + dz * dz);
                }
            }

            if (best is not null) return best;
        }

        return null;
    }

    static List<int> Trace(int[] back, Func<int, int> local, int goal)
    {
        var cells = new List<int>();
        for (int c = goal; c >= 0; c = back[local(c)]) cells.Add(c);

        cells.Reverse();
        return cells;
    }
}
