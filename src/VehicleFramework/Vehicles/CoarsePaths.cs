using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A ground vehicle's way far ahead (README.md "Planning"): A* over the terrain in cells of <see cref="Cell"/> units, a cell closed where the
/// terrain is steeper than a vehicle takes or the water too deep and costing more the steeper and wetter it is (<see cref="GroundMap"/>'s rules,
/// without the buildings and the foliage, which the near searches meet); then the corners a straight line over ground no worse can skip are
/// dropped. The navmesh's way is a walker's and goes down a cliff a walker can; this one finds the way round it while it is still far off. A
/// target no way leads to gets the way to the cell reached nearest it. Safe on any thread.
/// </summary>
internal static class CoarsePaths
{
    /// <summary>
    /// A cell's edge (units).
    /// </summary>
    public const float Cell = 50;
    /// <summary>
    /// How far from the vehicle a search's target may lie (units), and how far past the box of the vehicle and the target the window reaches.
    /// </summary>
    public const float Reach = 15000, Margin = 5000;
    /// <summary>
    /// Cells along a block's side of the kept costs (a power of two: <see cref="Shift"/>), and the blocks kept before all are dropped.
    /// </summary>
    const int Side = 16, Shift = 4, Kept = 16384;
    /// <summary>
    /// How many cells along the window's side at most.
    /// </summary>
    const int MaxSide = 520;

    /// <summary>
    /// The map of the last far search (the dev console's view; null before the first).
    /// </summary>
    internal static Map? Latest;

    /// <summary>
    /// The terrain's costs, worked out a block at a time and kept (one for all the vehicles; the terrain does not change).
    /// </summary>
    public sealed class Map(FullTerrain terrain)
    {
        /// <summary>
        /// The ground's height: the terrain at full resolution (<see cref="FullTerrain"/>).
        /// </summary>
        float Ground(float x, float z) => terrain.HeightAt(x, z);

        readonly ConcurrentDictionary<(int X, int Z), byte[]> _blocks = new();

        /// <summary>
        /// The cells checked against the fine map (<see cref="Refine"/>), by cell: their cost from it (infinite: closed). Kept only where the
        /// fine map was whole (its collision read).
        /// </summary>
        public readonly ConcurrentDictionary<(int X, int Z), float> Refined = new();

        /// <summary>
        /// The cost of cell (<paramref name="x"/>, <paramref name="z"/>).
        /// </summary>
        public byte At(int x, int z)
        {
            if (!_blocks.TryGetValue((x >> Shift, z >> Shift), out var block))
            {
                if (_blocks.Count > Kept) _blocks.Clear();

                block = _blocks[(x >> Shift, z >> Shift)] = Build(x >> Shift, z >> Shift);
            }

            return block[(z & (Side - 1)) * Side + (x & (Side - 1))];
        }

        /// <summary>
        /// A block's costs from the terrain at its cells' corners and middles.
        /// </summary>
        byte[] Build(int bx, int bz)
        {
            float x0 = (bx << Shift) * Cell, z0 = (bz << Shift) * Cell;
            var corners = new float[(Side + 1) * (Side + 1)];
            for (int k = 0; k <= Side; k++)
                for (int i = 0; i <= Side; i++) corners[k * (Side + 1) + i] = Ground(x0 + i * Cell, z0 + k * Cell);

            var block = new byte[Side * Side];
            for (int k = 0; k < Side; k++)
            {
                for (int i = 0; i < Side; i++)
                {
                    int c = k * (Side + 1) + i;
                    float a = corners[c], b = corners[c + 1], d = corners[c + Side + 1], e = corners[c + Side + 2];
                    float middle = Ground(x0 + (i + 0.5f) * Cell, z0 + (k + 0.5f) * Cell);

                    // The steepest rise from the middle to a corner (half a diagonal) or between neighbouring corners (an edge).
                    float toCorner = MathF.Max(MathF.Max(MathF.Abs(a - middle), MathF.Abs(b - middle)), MathF.Max(MathF.Abs(d - middle), MathF.Abs(e - middle)));
                    float edge = MathF.Max(MathF.Max(MathF.Abs(b - a), MathF.Abs(e - d)), MathF.Max(MathF.Abs(d - a), MathF.Abs(e - b)));
                    float slope = MathF.Max(toCorner / (Cell * 0.70710678f), edge / Cell);
                    block[k * Side + i] = GroundMap.Cost(slope, WorldWater.Height - middle);
                }
            }

            return block;
        }
    }

    /// <summary>
    /// A search's answer: the way's points from the vehicle on (empty: none), and whether it ends at the target.
    /// </summary>
    public readonly record struct Found(IReadOnlyList<Vector3> Points, bool Reached);

    /// <summary>
    /// What ground next to a closed cell costs more: one cell from it and two cells from it (narrow passes are taken when nothing wider leads
    /// there).
    /// </summary>
    const float NextToClosed = 4, NearClosed = 2;
    /// <summary>
    /// The rounds of search and check against the fine map (<see cref="Refine"/>) a far search makes at most, the share of a cell's fine cells
    /// that closes it, and how much more a cell costs per share of them closed.
    /// </summary>
    const int RefineRounds = 6;
    const float ClosedShare = 0.5f, CrowdedCost = 6;
    /// <summary>
    /// What the cells of the way a vehicle is on cost (a share): a new way must be clearly better before it turns off this one.
    /// </summary>
    const float KeptShare = 0.75f;

    /// <summary>
    /// The way from <paramref name="from"/> to <paramref name="target"/> (cut to <see cref="Reach"/>), the round patches of
    /// <paramref name="blocks"/> closed. The terrain alone does not see a field of rocks on the flat: each way found is checked against
    /// <paramref name="fine"/> (the buildings' and the foliage's collision too) cell by cell, and searched again round what it closes, for up
    /// to <see cref="RefineRounds"/> rounds.
    /// </summary>
    public static Found Find(Map map, GroundMap? fine, Vector3 from, Vector3 target, IReadOnlyList<(Vector2 At, float Radius)>? blocks = null,
        IReadOnlyList<Vector2>? kept = null)
    {
        var a = new Vector2(from.X, from.Z);
        var b = new Vector2(target.X, target.Z);
        if (Vector2.Distance(a, b) > Reach) b = a + Vector2.Normalize(b - a) * Reach;

        var window = new Window(map, a, b);
        foreach (var (at, radius) in blocks ?? []) window.Close(at, radius);

        window.Crowd();
        window.Keep(kept ?? []);
        int start = window.CellOf(a), goal = window.CellOf(b);
        var (cells, reached) = window.Search(start, goal);
        for (int round = 0; fine is not null && round < RefineRounds && window.Refine(map, fine, cells); round++)
            (cells, reached) = window.Search(start, goal);

        return cells.Count < 2 ? new Found([], false) : new Found(window.Smooth(cells, from), reached);
    }

    /// <summary>
    /// The window a search runs in: its corner and size, the costs read into it, and the search's arrays.
    /// </summary>
    sealed class Window
    {
        readonly int _x, _z, _width, _height;
        readonly float[] _cost;

        /// <summary>
        /// The window round the box of <paramref name="a"/> and <paramref name="b"/> grown by <see cref="Margin"/>, at most
        /// <see cref="MaxSide"/> cells a side round its middle, its costs read from the map (closed: infinite).
        /// </summary>
        public Window(Map map, Vector2 a, Vector2 b)
        {
            var lo = Vector2.Min(a, b) - new Vector2(Margin);
            var hi = Vector2.Max(a, b) + new Vector2(Margin);
            _width = Math.Min(MaxSide, (int)MathF.Ceiling((hi.X - lo.X) / Cell));
            _height = Math.Min(MaxSide, (int)MathF.Ceiling((hi.Y - lo.Y) / Cell));
            var middle = (lo + hi) / 2;
            _x = (int)MathF.Floor(middle.X / Cell) - _width / 2;
            _z = (int)MathF.Floor(middle.Y / Cell) - _height / 2;
            _cost = new float[_width * _height];
            for (int z = 0; z < _height; z++)
            {
                for (int x = 0; x < _width; x++)
                {
                    byte cost = map.At(_x + x, _z + z);
                    _cost[z * _width + x] = map.Refined.TryGetValue((_x + x, _z + z), out float refined) ? refined
                        : cost == GroundMap.Closed ? float.PositiveInfinity : cost / GroundMap.Unit;
                }
            }
        }

        /// <summary>
        /// The cells of the way the vehicle is on cost <see cref="KeptShare"/> of what they would (sampled every half cell along it).
        /// </summary>
        public void Keep(IReadOnlyList<Vector2> way)
        {
            var seen = new HashSet<int>();
            for (int k = 0; k + 1 < way.Count; k++)
            {
                int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(way[k], way[k + 1]) / (Cell / 2)));
                for (int i = 0; i <= steps; i++)
                {
                    int c = CellOf(Vector2.Lerp(way[k], way[k + 1], i / (float)steps));
                    if (seen.Add(c) && !float.IsPositiveInfinity(_cost[c])) _cost[c] *= KeptShare;
                }
            }
        }

        /// <summary>
        /// Checks the way's cells not checked yet against the fine map: a cell <see cref="ClosedShare"/> or more of whose fine cells are closed is
        /// closed; else it costs the most of its own cost and its fine cells' mean, times one and <see cref="CrowdedCost"/> per share closed.
        /// Kept in the map where the fine map was whole. Whether a cell of the way came to cost more (the way is searched again).
        /// </summary>
        public bool Refine(Map map, GroundMap fine, List<int> cells)
        {
            const int Side = (int)(Cell / GroundMap.Cell);
            var costs = new byte[Side * Side];
            bool changed = false;
            var way = new HashSet<int>(cells);
            foreach (int c in Corridor(cells))
            {
                var at = (X: _x + c % _width, Z: _z + c / _width);
                if (map.Refined.ContainsKey(at) || float.IsPositiveInfinity(_cost[c])) continue;

                fine.Read(at.X * Side, at.Z * Side, Side, costs);
                int closed = 0;
                float sum = 0;
                foreach (byte cost in costs)
                {
                    if (cost == GroundMap.Closed) closed++;
                    else sum += cost / GroundMap.Unit;
                }

                float share = closed / (float)costs.Length;
                float mean = closed < costs.Length ? sum / (costs.Length - closed) : 1;
                float refined = share >= ClosedShare ? float.PositiveInfinity : MathF.Max(_cost[c], mean) * (1 + CrowdedCost * share);
                var middle = Point(c);
                if (fine.TryAt(middle.X, middle.Y, out _)) map.Refined[at] = refined;

                changed |= way.Contains(c) && refined > _cost[c] * 1.2f;
                _cost[c] = refined;
            }

            return changed;
        }

        /// <summary>
        /// The way's cells and their neighbours: what is checked against the fine map, so the ground beside the way is known before the way
        /// turns onto it.
        /// </summary>
        HashSet<int> Corridor(List<int> cells)
        {
            var corridor = new HashSet<int>();
            foreach (int c in cells)
            {
                int cx = c % _width, cz = c / _width;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (cx + dx >= 0 && cz + dz >= 0 && cx + dx < _width && cz + dz < _height) corridor.Add((cz + dz) * _width + cx + dx);
            }

            return corridor;
        }

        /// <summary>
        /// Closes the cells whose middle lies within <paramref name="radius"/> of <paramref name="at"/>.
        /// </summary>
        public void Close(Vector2 at, float radius)
        {
            int reach = (int)MathF.Ceiling(radius / Cell);
            int cx = (int)MathF.Floor(at.X / Cell) - _x, cz = (int)MathF.Floor(at.Y / Cell) - _z;
            for (int z = Math.Max(0, cz - reach); z <= Math.Min(_height - 1, cz + reach); z++)
                for (int x = Math.Max(0, cx - reach); x <= Math.Min(_width - 1, cx + reach); x++)
                    if (Vector2.DistanceSquared(Point(z * _width + x), at) <= radius * radius) _cost[z * _width + x] = float.PositiveInfinity;
        }

        /// <summary>
        /// Raises the cost of the open cells one (<see cref="NextToClosed"/>) and two (<see cref="NearClosed"/>) cells from a closed one.
        /// </summary>
        public void Crowd()
        {
            var near = new byte[_cost.Length];
            for (int z = 0; z < _height; z++)
            {
                for (int x = 0; x < _width; x++)
                {
                    if (!float.IsPositiveInfinity(_cost[z * _width + x])) continue;

                    for (int dz = -2; dz <= 2; dz++)
                    {
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            int nx = x + dx, nz = z + dz;
                            if (nx < 0 || nz < 0 || nx >= _width || nz >= _height) continue;

                            byte ring = (byte)Math.Max(Math.Abs(dx), Math.Abs(dz));
                            int n = nz * _width + nx;
                            if (near[n] == 0 || ring < near[n]) near[n] = ring;
                        }
                    }
                }
            }

            for (int c = 0; c < _cost.Length; c++)
            {
                if (float.IsPositiveInfinity(_cost[c])) continue;
                if (near[c] == 1) _cost[c] *= NextToClosed;
                else if (near[c] == 2) _cost[c] *= NearClosed;
            }
        }

        /// <summary>
        /// The window's cell holding a point (clamped into it).
        /// </summary>
        public int CellOf(Vector2 p) =>
            Math.Clamp((int)MathF.Floor(p.Y / Cell) - _z, 0, _height - 1) * _width + Math.Clamp((int)MathF.Floor(p.X / Cell) - _x, 0, _width - 1);

        /// <summary>
        /// A cell's middle (X, Z).
        /// </summary>
        Vector2 Point(int cell) => new((_x + cell % _width + 0.5f) * Cell, (_z + cell / _width + 0.5f) * Cell);

        /// <summary>
        /// A* from <paramref name="start"/> (taken as open: the vehicle stands there) to <paramref name="goal"/> over the open cells' 8 neighbours
        /// (a diagonal only between two open sides): the cells there, or to the cell reached nearest it; whether it got there.
        /// </summary>
        public (List<int> Cells, bool Reached) Search(int start, int goal)
        {
            var run = new float[_cost.Length];
            var from = new int[_cost.Length];
            Array.Fill(run, float.MaxValue);
            var queue = new PriorityQueue<int, float>();
            run[start] = 0;
            from[start] = -1;
            queue.Enqueue(start, Heuristic(start, goal));
            int best = start;
            while (queue.TryDequeue(out int cell, out float priority))
            {
                if (cell == goal) return (Trace(from, goal), true);
                if (priority > run[cell] + Heuristic(cell, goal) + 1e-3f) continue;
                if (Heuristic(cell, goal) < Heuristic(best, goal)) best = cell;

                Expand(cell, goal, run, from, queue);
            }

            return (Trace(from, best), false);
        }

        /// <summary>
        /// One cell's open neighbours offered to the search.
        /// </summary>
        void Expand(int cell, int goal, float[] run, int[] from, PriorityQueue<int, float> queue)
        {
            int cx = cell % _width, cz = cell / _width;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if ((dx | dz) == 0 || x < 0 || z < 0 || x >= _width || z >= _height) continue;

                    int next = z * _width + x;
                    float cost = _cost[next];
                    if (float.IsPositiveInfinity(cost)) continue;

                    bool diagonal = dx != 0 && dz != 0;
                    if (diagonal && (float.IsPositiveInfinity(_cost[cz * _width + x]) || float.IsPositiveInfinity(_cost[z * _width + cx]))) continue;

                    float step = run[cell] + cost * (diagonal ? 1.4142135f : 1);
                    if (step >= run[next]) continue;

                    (run[next], from[next]) = (step, cell);
                    queue.Enqueue(next, step + Heuristic(next, goal));
                }
            }
        }

        /// <summary>
        /// The octile distance between two cells.
        /// </summary>
        float Heuristic(int a, int b)
        {
            int dx = Math.Abs(a % _width - b % _width), dz = Math.Abs(a / _width - b / _width);
            return Math.Max(dx, dz) + 0.41421356f * Math.Min(dx, dz);
        }

        /// <summary>
        /// The cells from the start to <paramref name="end"/> by the search's links.
        /// </summary>
        static List<int> Trace(int[] from, int end)
        {
            var cells = new List<int>();
            for (int c = end; c >= 0; c = from[c]) cells.Add(c);

            cells.Reverse();
            return cells;
        }

        /// <summary>
        /// The way's points: from the vehicle, each next point the farthest cell a straight line reaches over open cells that cost no more than
        /// the cells it skips.
        /// </summary>
        public List<Vector3> Smooth(List<int> cells, Vector3 start)
        {
            var points = new List<Vector3> { start };
            int at = 0;
            while (at < cells.Count - 1)
            {
                int far = at + 1;
                float worst = MathF.Max(_cost[cells[at]], _cost[cells[at + 1]]);
                for (int k = at + 2; k < cells.Count && k <= far + 30; k++)
                {
                    worst = MathF.Max(worst, _cost[cells[k]]);
                    if (Clear(Point(cells[at]), Point(cells[k]), worst)) far = k;
                }

                var p = Point(cells[far]);
                points.Add(new Vector3(p.X, start.Y, p.Y));
                at = far;
            }

            return points;
        }

        /// <summary>
        /// Whether the straight line between two points crosses only open cells costing no more than <paramref name="worst"/> (every half cell).
        /// </summary>
        bool Clear(Vector2 a, Vector2 b, float worst)
        {
            int steps = (int)MathF.Ceiling(Vector2.Distance(a, b) / (Cell / 2));
            for (int i = 1; i < steps; i++)
            {
                float cost = _cost[CellOf(Vector2.Lerp(a, b, i / (float)steps))];
                if (cost > worst * 1.05f) return false;
            }

            return true;
        }
    }
}
