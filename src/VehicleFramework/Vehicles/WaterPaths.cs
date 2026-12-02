using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Paths for water vehicles (README.md "Water"): the navmesh keeps no boat off land, so they search a grid of their own over the terrain:
/// a cell is open where the terrain at its middle and round it within the hull's clearance lies deeper under the water level than the hull's
/// draft, and no building's collision (a pier, a walkway, a stilt house) crosses the band from the hull's bottom to its top over the cell. A* over
/// the 8 neighbours, then the corners a straight line can skip are dropped. A goal on land ends at the nearest open cell to it. Pure reads of
/// <see cref="IWalkability.TerrainHeight"/> and <see cref="Ragdolls.IRagdollEnvironment.Buildings"/>, safe on any thread; buildings still being
/// read count as none.
/// </summary>
internal static class WaterPaths
{
    /// <summary>
    /// The grid's cell edge (units), the most cells along a side, and how far past its two ends the grid reaches.
    /// </summary>
    const float Cell = 16, Margin = 1000;
    /// <summary>
    /// The most cells along a side of the grid (the longest search covers about 6.4 km).
    /// </summary>
    const int MaxSide = 400;
    /// <summary>
    /// How many cells round the start, and round a goal on land, are searched for open water.
    /// </summary>
    const int StartReach = 12, GoalReach = 80;

    /// <summary>
    /// What a hull needs of a cell: the water's depth under it, the room round it (its clearance) and how far above the water its top reaches.
    /// </summary>
    public readonly record struct Hold(float Depth, float Clearance, float Top);

    /// <summary>
    /// The nearest point within <paramref name="radius"/> of <paramref name="at"/> where the water holds the hull (at the water level), or null.
    /// </summary>
    public static Vector3? NearestWater(IWalkability walk, Ragdolls.IRagdollEnvironment? buildings, Vector3 at, Hold hold, float radius)
    {
        var grid = new Grid(walk, buildings, at, at, hold, radius);
        return grid.Nearest(grid.CellOf(at), (int)(radius / Cell)) is { } cell ? grid.Point(cell) : null;
    }

    /// <summary>
    /// A path over water from <paramref name="from"/> to <paramref name="to"/> (points at the water level; empty when the start has no open water
    /// near it or no way leads there). With <paramref name="closest"/> (a hull that beaches) a goal no open water leads to gets the path to the
    /// open water nearest it that does.
    /// </summary>
    public static IReadOnlyList<Vector3> Find(IWalkability walk, Ragdolls.IRagdollEnvironment? buildings, Vector3 from, Vector3 to, Hold hold,
        bool closest = false)
    {
        float reach = MathF.Max(Margin, Vector2.Distance(new(from.X, from.Z), new(to.X, to.Z)) * 0.5f);
        var grid = new Grid(walk, buildings, from, to, hold, reach);
        var start = grid.Nearest(grid.CellOf(from), StartReach);
        var goal = grid.Nearest(grid.CellOf(to), GoalReach) ?? (closest ? grid.CellOf(to) : null);
        var cells = start is { } s && goal is { } g ? grid.Search(s, g, closest) : null;
        if (cells is null)
        {
            string failed = start is null ? "no open water at the start" : goal is null ? "no open water near the goal" : "no way over open water";
            Console.Error.WriteLine($"vehicles  water path from {from} to {to}: {failed}");
            return [];
        }

        return grid.Smooth(cells, from);
    }

    /// <summary>
    /// The search grid: its corner, size and each cell's open state (worked out on first use).
    /// </summary>
    internal sealed class Grid
    {
        /// <summary>
        /// The world's ground queries.
        /// </summary>
        readonly IWalkability _walk;
        /// <summary>
        /// The buildings' collision (null: none).
        /// </summary>
        readonly Ragdolls.IRagdollEnvironment? _buildings;
        /// <summary>
        /// What the hull needs of a cell.
        /// </summary>
        readonly Hold _hold;
        /// <summary>
        /// A scratch list of a cell's building triangles.
        /// </summary>
        readonly List<Vector3> _triangles = [];
        /// <summary>
        /// The grid's lowest corner (X, Z).
        /// </summary>
        readonly Vector2 _origin;
        /// <summary>
        /// The cells along X and Z.
        /// </summary>
        readonly int _width, _height;
        /// <summary>
        /// Each cell's state: 0 not worked out, 1 open, 2 closed.
        /// </summary>
        readonly byte[] _open;

        /// <summary>
        /// The grid round the box of <paramref name="a"/> and <paramref name="b"/> grown by <paramref name="reach"/>, at most
        /// <see cref="MaxSide"/> cells a side round its middle.
        /// </summary>
        public Grid(IWalkability walk, Ragdolls.IRagdollEnvironment? buildings, Vector3 a, Vector3 b, Hold hold, float reach)
        {
            (_walk, _buildings, _hold) = (walk, buildings, hold);
            var lo = new Vector2(MathF.Min(a.X, b.X), MathF.Min(a.Z, b.Z)) - new Vector2(reach);
            var hi = new Vector2(MathF.Max(a.X, b.X), MathF.Max(a.Z, b.Z)) + new Vector2(reach);
            var middle = (lo + hi) / 2;
            _width = Math.Min(MaxSide, (int)MathF.Ceiling((hi.X - lo.X) / Cell));
            _height = Math.Min(MaxSide, (int)MathF.Ceiling((hi.Y - lo.Y) / Cell));
            _origin = middle - new Vector2(_width, _height) * Cell / 2;
            _open = new byte[_width * _height];
        }

        /// <summary>
        /// The cell holding a point (clamped into the grid).
        /// </summary>
        public int CellOf(Vector3 p) =>
            Index(Math.Clamp((int)((p.X - _origin.X) / Cell), 0, _width - 1), Math.Clamp((int)((p.Z - _origin.Y) / Cell), 0, _height - 1));

        /// <summary>
        /// A cell's middle at the water level.
        /// </summary>
        public Vector3 Point(int cell) => new(_origin.X + (cell % _width + 0.5f) * Cell, WorldWater.Height, _origin.Y + (cell / _width + 0.5f) * Cell);

        /// <summary>
        /// The cell index of a column and row.
        /// </summary>
        int Index(int x, int z) => z * _width + x;

        /// <summary>
        /// Whether a cell is open water: deep enough at its middle and at four points round it within the clearance, under no building.
        /// </summary>
        bool Open(int cell)
        {
            if (_open[cell] == 0) _open[cell] = Deep(Point(cell)) && !Built(Point(cell)) ? (byte)1 : (byte)2;

            return _open[cell] == 1;
        }

        /// <summary>
        /// Whether the water at a point and round it within the clearance is deep enough.
        /// </summary>
        bool Deep(Vector3 p)
        {
            float floor = WorldWater.Height - _hold.Depth;
            float c = _hold.Clearance;
            if (_walk.TerrainHeight(p.X, p.Z) > floor) return false;
            if (c <= 0) return true;

            return _walk.TerrainHeight(p.X + c, p.Z) <= floor && _walk.TerrainHeight(p.X - c, p.Z) <= floor
                && _walk.TerrainHeight(p.X, p.Z + c) <= floor && _walk.TerrainHeight(p.X, p.Z - c) <= floor;
        }

        /// <summary>
        /// Whether a building's collision triangle over the cell round <paramref name="p"/> reaches into the band from the hull's bottom to its top.
        /// </summary>
        bool Built(Vector3 p)
        {
            if (_buildings is null) return false;

            // The cell alone, not grown by the clearance: a walkway's posts would close the water between them (the body's collision keeps the
            // hull off what it meets).
            float half = Cell / 2;
            var min = new Vector3(p.X - half, 0, p.Z - half);
            var max = new Vector3(p.X + half, 0, p.Z + half);
            _triangles.Clear();
            if (!_buildings.Buildings(min, max, _triangles)) return false;

            float bottom = WorldWater.Height - _hold.Depth, top = WorldWater.Height + _hold.Top;
            var centre = new Vector3(p.X, (bottom + top) / 2, p.Z);
            var extent = new Vector3(half, (top - bottom) / 2, half);
            for (int i = 0; i + 2 < _triangles.Count; i += 3)
                if (TriangleOverlapsBox(_triangles[i] - centre, _triangles[i + 1] - centre, _triangles[i + 2] - centre, extent)) return true;

            return false;
        }

        /// <summary>
        /// Whether a triangle (relative to the box's middle) meets an axis-aligned box of half sizes <paramref name="e"/>: the separating axis test
        /// over the box's three axes, the triangle's normal and the nine crossings of their edges (a triangle's bounding box alone closed every
        /// cell under a long diagonal walkway).
        /// </summary>
        internal static bool TriangleOverlapsBox(Vector3 a, Vector3 b, Vector3 c, Vector3 e)
        {
            if (MathF.Min(a.X, MathF.Min(b.X, c.X)) > e.X || MathF.Max(a.X, MathF.Max(b.X, c.X)) < -e.X) return false;
            if (MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) > e.Y || MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) < -e.Y) return false;
            if (MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) > e.Z || MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) < -e.Z) return false;

            var normal = Vector3.Cross(b - a, c - a);
            if (Separates(normal, a, b, c, e)) return false;

            Span<Vector3> edges = [b - a, c - b, a - c];
            foreach (var edge in edges)
            {
                if (Separates(Vector3.Cross(Vector3.UnitX, edge), a, b, c, e)) return false;
                if (Separates(Vector3.Cross(Vector3.UnitY, edge), a, b, c, e)) return false;
                if (Separates(Vector3.Cross(Vector3.UnitZ, edge), a, b, c, e)) return false;
            }

            return true;
        }

        /// <summary>
        /// Whether <paramref name="axis"/> separates the triangle from the box (their projections on it do not meet).
        /// </summary>
        static bool Separates(Vector3 axis, Vector3 a, Vector3 b, Vector3 c, Vector3 e)
        {
            if (axis.LengthSquared() < 1e-12f) return false;

            float pa = Vector3.Dot(axis, a), pb = Vector3.Dot(axis, b), pc = Vector3.Dot(axis, c);
            float r = e.X * MathF.Abs(axis.X) + e.Y * MathF.Abs(axis.Y) + e.Z * MathF.Abs(axis.Z);
            return MathF.Min(pa, MathF.Min(pb, pc)) > r || MathF.Max(pa, MathF.Max(pb, pc)) < -r;
        }

        /// <summary>
        /// The open cell nearest <paramref name="cell"/> within <paramref name="reach"/> cells (square rings outward), or null.
        /// </summary>
        public int? Nearest(int cell, int reach)
        {
            int cx = cell % _width, cz = cell / _width;
            for (int r = 0; r <= reach; r++)
            {
                int? best = null;
                float bestD = float.MaxValue;
                for (int dz = -r; dz <= r; dz++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r) continue;
                        int x = cx + dx, z = cz + dz;
                        if (x < 0 || z < 0 || x >= _width || z >= _height || !Open(Index(x, z))) continue;
                        if (dx * dx + dz * dz < bestD) (best, bestD) = (Index(x, z), dx * dx + dz * dz);
                    }
                }

                if (best is not null) return best;
            }

            return null;
        }

        /// <summary>
        /// A* from <paramref name="start"/> to <paramref name="goal"/> over the open cells' 8 neighbours (a diagonal only between two open sides);
        /// the cells from start to goal, or when none leads there null, or with <paramref name="closest"/> the cells to the one reached nearest it.
        /// </summary>
        public List<int>? Search(int start, int goal, bool closest = false)
        {
            int best = start;
            var cost = new float[_open.Length];
            var from = new int[_open.Length];
            Array.Fill(cost, float.MaxValue);
            var queue = new PriorityQueue<int, float>();
            cost[start] = 0;
            from[start] = -1;
            queue.Enqueue(start, Heuristic(start, goal));
            while (queue.TryDequeue(out int cell, out _))
            {
                if (cell == goal) return Trace(from, goal);
                if (Heuristic(cell, goal) < Heuristic(best, goal)) best = cell;

                Expand(cell, goal, cost, from, queue);
            }

            return closest ? Trace(from, best) : null;
        }

        /// <summary>
        /// One cell's neighbours offered to the search.
        /// </summary>
        void Expand(int cell, int goal, float[] cost, int[] from, PriorityQueue<int, float> queue)
        {
            int cx = cell % _width, cz = cell / _width;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if ((dx | dz) == 0 || x < 0 || z < 0 || x >= _width || z >= _height) continue;
                    int next = Index(x, z);
                    if (!Open(next) || dx != 0 && dz != 0 && (!Open(Index(cx + dx, cz)) || !Open(Index(cx, cz + dz)))) continue;

                    float step = cost[cell] + (dx != 0 && dz != 0 ? 1.4142135f : 1);
                    if (step >= cost[next]) continue;

                    (cost[next], from[next]) = (step, cell);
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
        /// The cells from the start to <paramref name="goal"/> by the search's links.
        /// </summary>
        static List<int> Trace(int[] from, int goal)
        {
            var cells = new List<int>();
            for (int c = goal; c >= 0; c = from[c]) cells.Add(c);

            cells.Reverse();
            return cells;
        }

        /// <summary>
        /// The path's points: from the vehicle, each next point the farthest cell a straight line over open water still reaches.
        /// </summary>
        public List<Vector3> Smooth(List<int> cells, Vector3 start)
        {
            var points = new List<Vector3> { start with { Y = WorldWater.Height } };
            int at = 0;
            while (at < cells.Count - 1)
            {
                int far = at + 1;
                for (int k = cells.Count - 1; k > at + 1; k--)
                {
                    if (!Clear(Point(cells[at]), Point(cells[k]))) continue;

                    far = k;
                    break;
                }

                points.Add(Point(cells[far]));
                at = far;
            }

            return points;
        }

        /// <summary>
        /// Whether the straight line between two points crosses only open cells (sampled every half cell).
        /// </summary>
        bool Clear(Vector3 a, Vector3 b)
        {
            int steps = (int)MathF.Ceiling(Vector3.Distance(a, b) / (Cell / 2));
            for (int i = 1; i < steps; i++)
                if (!Open(CellOf(Vector3.Lerp(a, b, i / (float)steps)))) return false;

            return true;
        }
    }
}
