using System.Numerics;
using Meitou.Data.World;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Paths for water vehicles: the navmesh keeps no boat off land, so they search the water themselves. The way across
/// the world comes from the <see cref="SeaChart"/> (it keeps off the shore where it can); where the chart cannot say that the hull is clear
/// (near the shore, in a channel, at both ends) the way is searched cell by cell over the terrain at full resolution and the buildings'
/// collision (a pier, a walkway, a stilt house), within a corridor round the chart's way; a stretch with no way through closes the chart
/// there and the chart is asked again. Then the corners a straight line can skip are dropped and the rest rounded. Without a chart, one
/// search cell by cell round the two ends. Pure reads, safe on any thread; buildings still being read count as none.
/// </summary>
internal static class WaterPaths
{
    /// <summary>
    /// The fine cells' edge (units), and how far past its two ends a search without a chart reaches.
    /// </summary>
    const float Cell = 16, Margin = 1000;
    /// <summary>
    /// The most fine cells along a side of a search without a chart.
    /// </summary>
    const int MaxSide = 400;
    /// <summary>
    /// How many cells round the start (at least, and in clearances of the hull), and round a goal on land, are searched for open water.
    /// </summary>
    const int StartReach = 12, StartClearances = 2, GoalReach = 80;
    /// <summary>
    /// How many chart cells each side of the chart's way a fine search may go, the fine cells one may look at, and how often the chart is
    /// asked again after a stretch had no way through.
    /// </summary>
    const int Corridor = 3, MostCells = 600_000, Tries = 40;
    /// <summary>
    /// How many times dearer a fine cell within <see cref="WallReach"/> cells of closed water is.
    /// </summary>
    const float WallCost = 2;
    const int WallReach = 2;
    /// <summary>
    /// How many points ahead a straight line is tried for, how far apart a line's samples are (units), and how much of a corner's legs
    /// its rounding cuts off, at most how far (units).
    /// </summary>
    const int PullReach = 64;
    const float Sample = 8, RoundShare = 0.25f, RoundMost = 200;
    /// <summary>
    /// How much dearer than the way it replaces a line may be to be taken (a share), the corner's share a hull too wide for a tight corner
    /// cuts, how many times a corner's cut is halved when blocked, and the cosine of the angle between a corner's legs below which it is a
    /// hairpin that is left as it is.
    /// </summary>
    const float PullSlack = 1.02f, WideRoundShare = 0.4f, HairpinDot = -0.995f;
    const int RoundTries = 3;
    /// <summary>
    /// How far apart the points are, at most, at which the bed under and round a hull is looked at (units).
    /// </summary>
    const float Sounding = 60;

    /// <summary>
    /// What a hull needs of a cell: the water's depth under it, the room round it (its clearance) and how far above the water its top reaches;
    /// and of a path: the radius it turns on at speed.
    /// </summary>
    public readonly record struct Hold(float Depth, float Clearance, float Top, float Turn = 0);

    /// <summary>
    /// Water closed for a search: a disc (a hull lying still, as a row of them).
    /// </summary>
    public readonly record struct Block(Vector2 At, float Radius);

    /// <summary>
    /// The nearest point within <paramref name="radius"/> of <paramref name="at"/> where the water holds the hull (at the water level), or null.
    /// </summary>
    public static Vector3? NearestWater(IWalkability walk, Ragdolls.IRagdollEnvironment? buildings, Vector3 at, Hold hold, float radius)
    {
        var grid = new Grid(walk.TerrainHeight, buildings, hold);
        return grid.Nearest(Grid.CellOf(at), (int)(radius / Cell)) is { } cell ? Grid.Point(cell) : null;
    }

    /// <summary>
    /// A path over water from <paramref name="from"/> to <paramref name="to"/> (points at the water level; empty when the start has no open water
    /// near it or no way leads there). With <paramref name="closest"/> (a hull that beaches) a goal no open water leads to gets the path to the
    /// open water nearest it that does. <paramref name="terrain"/> gives the terrain's height at a point; without a
    /// <paramref name="chart"/> the search is one grid round the two ends. Empty too, without a word, once it is <paramref name="cancelled"/>.
    /// </summary>
    public static IReadOnlyList<Vector3> Find(SeaChart? chart, Func<float, float, float> terrain, Ragdolls.IRagdollEnvironment? buildings, Vector3 from,
        Vector3 to, Hold hold, bool closest = false, IReadOnlyList<Block>? blocks = null, Func<bool>? cancelled = null)
    {
        var grid = new Grid(terrain, buildings, hold, blocks, cancelled);
        var points = chart is null ? Near(grid, from, to, closest, out string failed) : Far(chart, grid, from, to, hold, closest, blocks ?? [], cancelled, out failed);
        if (cancelled?.Invoke() == true) return [];

        if (points is null)
        {
            Console.Error.WriteLine($"vehicles  water path from {from} to {to}: {failed}");
            return [];
        }

        return points;
    }

    /// <summary>
    /// One search over fine cells round the two ends (no chart): at most <see cref="MaxSide"/> cells a side.
    /// </summary>
    static List<Vector3>? Near(Grid grid, Vector3 from, Vector3 to, bool closest, out string failed)
    {
        float reach = MathF.Max(Margin, Vector2.Distance(Flat(from), Flat(to)) * 0.5f);
        var middle = (Flat(from) + Flat(to)) / 2;
        var half = Vector2.Min(Vector2.Abs(Flat(from) - Flat(to)) / 2 + new Vector2(reach), new Vector2(MaxSide * Cell / 2));
        bool Within(long cell)
        {
            var p = Grid.Point(cell);
            return MathF.Abs(p.X - middle.X) <= half.X && MathF.Abs(p.Z - middle.Y) <= half.Y;
        }

        var start = grid.Start(from);
        var goal = grid.Nearest(Grid.CellOf(to), GoalReach) ?? (closest ? Grid.CellOf(to) : null);
        var cells = start is { } s && goal is { } g ? grid.Search(s, g, closest, Within, _ => 1, MostCells, null) : null;
        failed = start is null ? "no open water at the start" : goal is null ? "no open water near the goal" : "no way over open water";
        if (cells is null) return null;

        var points = new List<Vector3> { Lift(Flat(from)) };
        foreach (long cell in cells.Skip(1)) points.Add(Grid.Point(cell));

        return Round(Pull(points, (a, b, _) => grid.Free(a, b)), grid.Free, 0);
    }

    /// <summary>
    /// The way by the chart, each stretch the chart cannot vouch for searched over fine cells (<see cref="Stretch"/>); a stretch with no way
    /// through closes the chart there (<see cref="Shut"/>) and the chart is asked again, <see cref="Tries"/> times at most.
    /// </summary>
    static List<Vector3>? Far(SeaChart chart, Grid grid, Vector3 from, Vector3 to, Hold hold, bool closest, IReadOnlyList<Block> blocks,
        Func<bool>? cancelled, out string failed)
    {
        float depth = hold.Depth;
        var closed = new HashSet<int>();

        // Where a hull lies the chart vouches for nothing: the water round it is searched cell by cell.
        var taken = new HashSet<int>();
        foreach (var block in blocks)
        {
            float reach = block.Radius + hold.Clearance;
            for (float z = block.At.Y - reach; z <= block.At.Y + reach + SeaChart.Cell; z += SeaChart.Cell)
                for (float x = block.At.X - reach; x <= block.At.X + reach + SeaChart.Cell; x += SeaChart.Cell)
                    taken.Add(chart.CellOf(MathF.Min(x, block.At.X + reach), MathF.Min(z, block.At.Y + reach)));
        }

        failed = "no way over open water";
        if (grid.Start(from) is not { } start)
        {
            failed = "no open water at the start";
            return null;
        }

        var clock = System.Diagnostics.Stopwatch.StartNew();
        double charted = 0, searched = 0;
        for (int attempt = 0; attempt < Tries && cancelled?.Invoke() != true; attempt++)
        {
            double before = clock.Elapsed.TotalMilliseconds;
            var way = chart.Route(from, to, depth, closed, closest, cancelled);
            charted += clock.Elapsed.TotalMilliseconds - before;
            if (way is null) return null;

            // The chart vouches for a cell that is deep enough all over, with those round it.
            bool Sure(int i) => chart.Clear(way[i], depth, hold.Clearance) && !taken.Contains(way[i]);
            bool there = way[^1] == chart.CellOf(to.X, to.Z);
            var end = to with { Y = WorldWater.Height };
            var points = new List<Vector3> { Lift(Flat(from)) };
            bool blocked = false;
            for (int i = 0; i < way.Count && !blocked;)
            {
                if (Sure(i))
                {
                    if (i > 0) points.Add(Lift(chart.Middle(way[i])));

                    i++;
                    continue;
                }

                int last = i;
                while (last + 1 < way.Count && !Sure(last + 1)) last++;

                // From where the way stands (the start, or the sure cell before) to the sure cell after, or to the goal.
                long first = i == 0 ? start : grid.Nearest(Grid.CellOf(points[^1]), StartReach) ?? Grid.CellOf(points[^1]);
                bool final = last == way.Count - 1;
                var target = final ? end : Lift(chart.Middle(way[last + 1]));

                // The last stretch ends at the goal when that is open water, else at the open water it reaches nearest the goal (a goal
                // on land, under a pier), which must lie by the chart's last cell: nearer water on the far side of a spit is not it.
                long? goal = final ? grid.Open(Grid.CellOf(target)) ? Grid.CellOf(target) : null : grid.Nearest(Grid.CellOf(target), StartReach);
                bool nearest = final && goal is null;
                before = clock.Elapsed.TotalMilliseconds;
                var cells = goal is null && !final ? null
                    : Stretch(chart, grid, way, Math.Max(0, i - 1), Math.Min(way.Count - 1, last + 1), first, goal ?? Grid.CellOf(target), nearest, hold.Clearance, closed);
                searched += clock.Elapsed.TotalMilliseconds - before;
                if (cells is null)
                {
                    if (goal is null && !final) closed.Add(way[last + 1]);

                    blocked = true;
                    break;
                }

                foreach (long cell in cells.Skip(1)) points.Add(Grid.Point(cell));

                // The search ended on the sure cell after: the chart's way goes on from it.
                i = final ? way.Count : last + 2;
            }

            if (blocked) continue;

            // A goal in sure water is the path's end as it was given.
            if (Sure(way.Count - 1)) points.Add(there ? end : Lift(chart.Middle(way[^1])));

            bool Free(Vector3 a, Vector3 b, float budget) => Open(chart, grid, hold, taken, a, b, budget);
            before = clock.Elapsed.TotalMilliseconds;
            var pulled = Round(Pull(points, Free, p => chart.Coast(chart.CellOf(p.X, p.Z))), (a, b) => Free(a, b, float.MaxValue), hold.Turn);
            RouteTrace.Write($"water-search tries {attempt + 1}, chart {charted:0} ms ({way.Count} cells), stretches {searched:0} ms, lines {clock.Elapsed.TotalMilliseconds - before:0} ms ({points.Count} -> {pulled.Count} points)");
            return pulled;
        }

        return null;
    }

    /// <summary>
    /// The fine cells from <paramref name="first"/> to <paramref name="goal"/> within <see cref="Corridor"/> chart cells of the chart's way
    /// from its cell <paramref name="a"/> to <paramref name="b"/>, dearer near the shore as the chart has it and beside closed water; null
    /// when none leads there, and the chart is then closed where the search ended (<see cref="Shut"/>).
    /// </summary>
    static List<long>? Stretch(SeaChart chart, Grid grid, List<int> way, int a, int b, long first, long goal, bool closest, float clearance, HashSet<int> closed)
    {
        var order = new Dictionary<int, int>();
        var corridor = new HashSet<int>();
        for (int i = a; i <= b; i++)
        {
            order[way[i]] = i;
            int cx = way[i] % chart.Size, cz = way[i] / chart.Size;
            for (int dz = -Corridor; dz <= Corridor; dz++)
                for (int dx = -Corridor; dx <= Corridor; dx++)
                    if (cx + dx >= 0 && cz + dz >= 0 && cx + dx < chart.Size && cz + dz < chart.Size) corridor.Add((cz + dz) * chart.Size + cx + dx);
        }

        int ChartCell(long cell)
        {
            var p = Grid.Point(cell);
            return chart.CellOf(p.X, p.Z);
        }

        var reached = new HashSet<int>();
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        int looked = 0;
        var cells = grid.Search(first, goal, closest, cell => corridor.Contains(ChartCell(cell)),
            cell => chart.Coast(ChartCell(cell)) * (grid.Walled(cell, WallReach) ? WallCost : 1), MostCells, cell =>
            {
                looked++;
                reached.Add(ChartCell(cell));
            });
        RouteTrace.Write($"water-stretch chart cells {a}..{b} of {way.Count} at {chart.Middle(way[a])}: {looked} cells looked at, {(cells is null ? "no way" : cells.Count + " cells")}, nearest {closest}, {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms");
        // To the nearest water: it must have got to the chart's last cell or beside it, a wide hull as near as its clearance lets it.
        if (cells is not null && closest)
        {
            int end = ChartCell(cells[^1]), last = way[b];
            if (Math.Max(Math.Abs(end % chart.Size - last % chart.Size), Math.Abs(end / chart.Size - last / chart.Size)) > SeaChart.Reach(clearance)) cells = null;
        }

        if (cells is not null) return cells;

        Shut(chart, way, a, b, order, reached, closed);
        return null;
    }

    /// <summary>
    /// Closes the chart where a fine search got no farther: round the first cell of the chart's way past the farthest one it reached, every
    /// cell of the corridor's width it did not get into (the cell itself when that closes none).
    /// </summary>
    static void Shut(SeaChart chart, List<int> way, int a, int b, Dictionary<int, int> order, HashSet<int> reached, HashSet<int> closed)
    {
        int farthest = a;
        foreach (int cell in reached)
            if (order.TryGetValue(cell, out int i)) farthest = Math.Max(farthest, i);

        int wall = way[Math.Min(b, farthest + 1)];
        int cx = wall % chart.Size, cz = wall / chart.Size, before = closed.Count;
        for (int dz = -Corridor; dz <= Corridor; dz++)
        {
            for (int dx = -Corridor; dx <= Corridor; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if (x < 0 || z < 0 || x >= chart.Size || z >= chart.Size || reached.Contains(z * chart.Size + x)) continue;

                closed.Add(z * chart.Size + x);
            }
        }

        if (closed.Count == before) closed.Add(wall);
    }

    /// <summary>
    /// Whether the hull passes along the straight line from <paramref name="a"/> to <paramref name="b"/> (every <see cref="Sample"/>: water
    /// the chart vouches for, or an open fine cell) at no more than <paramref name="budget"/>: its length, each part times what the chart
    /// makes of the shore's nearness there (<see cref="SeaChart.Coast"/>).
    /// </summary>
    static bool Open(SeaChart chart, Grid grid, Hold hold, HashSet<int> taken, Vector3 a, Vector3 b, float budget)
    {
        float length = Vector3.Distance(a, b), spent = 0;
        int steps = Math.Max(1, (int)MathF.Ceiling(length / Sample));
        int sure = -1;
        for (int i = 0; i <= steps; i++)
        {
            var p = Vector3.Lerp(a, b, i / (float)steps);
            int cell = chart.CellOf(p.X, p.Z);
            spent += chart.Coast(cell) * length / (steps + 1);
            if (spent > budget) return false;
            if (cell == sure) continue;

            if (chart.Clear(cell, hold.Depth, hold.Clearance) && !taken.Contains(cell)) sure = cell;
            else if (!grid.Open(Grid.CellOf(p))) return false;
        }

        return true;
    }

    /// <summary>
    /// The path with the points a straight line can skip dropped: from each point the farthest of the next <see cref="PullReach"/> the
    /// line to which is <paramref name="free"/> at no more than the way it replaces costs (its length, each part times
    /// <paramref name="coast"/> there: a line that cuts a corner nearer the shore than the search went is not taken).
    /// </summary>
    internal static List<Vector3> Pull(List<Vector3> points, Func<Vector3, Vector3, float, bool> free, Func<Vector3, float>? coast = null)
    {
        var spent = new float[points.Count];
        for (int k = 1; k < points.Count; k++)
            spent[k] = spent[k - 1] + Vector3.Distance(points[k - 1], points[k]) * ((coast?.Invoke(points[k - 1]) ?? 1) + (coast?.Invoke(points[k]) ?? 1)) / 2;

        var pulled = new List<Vector3> { points[0] };
        int at = 0;
        while (at < points.Count - 1)
        {
            int far = at + 1, most = Math.Min(points.Count - 1, at + PullReach);
            for (int k = most; k > at + 1; k--)
            {
                if (!free(points[at], points[k], (spent[k] - spent[at]) * PullSlack)) continue;

                far = k;
                break;
            }

            pulled.Add(points[far]);
            at = far;
        }

        return pulled;
    }

    /// <summary>
    /// The path with its corners rounded, twice: each corner replaced by two points <see cref="RoundShare"/> of its legs (at most
    /// <see cref="RoundMost"/>, or the hull's turning radius <paramref name="turn"/> when that is more: a large hull cannot follow a
    /// tighter corner and runs wide of it) before and after it, where the line between them is <paramref name="free"/>; where it is
    /// not, half and a quarter of that are tried.
    /// </summary>
    internal static List<Vector3> Round(List<Vector3> points, Func<Vector3, Vector3, bool> free, float turn)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            var rounded = new List<Vector3> { points[0] };
            for (int i = 1; i < points.Count - 1; i++)
            {
                var into = points[i - 1] - points[i];
                var out_ = points[i + 1] - points[i];
                float cut = MathF.Min(MathF.Max(RoundMost, turn) / (pass + 1), MathF.Min(into.Length(), out_.Length()) * (turn > RoundMost ? WideRoundShare : RoundShare));
                bool cutOff = false;
                for (int half = 0; half < RoundTries && !cutOff && cut >= Cell && Vector3.Dot(Vector3.Normalize(into), Vector3.Normalize(out_)) >= HairpinDot; half++, cut /= 2)
                {
                    var before = points[i] + Vector3.Normalize(into) * cut;
                    var after = points[i] + Vector3.Normalize(out_) * cut;
                    if (!free(before, after)) continue;

                    rounded.AddRange([before, after]);
                    cutOff = true;
                }

                if (!cutOff) rounded.Add(points[i]);
            }

            rounded.Add(points[^1]);
            points = rounded;
        }

        return points;
    }
    static Vector3 Lift(Vector2 p) => new(p.X, WorldWater.Height, p.Y);

    /// <summary>
    /// The fine cells of the world (anchored at its origin, <see cref="Cell"/> a side), each one's open state worked out on first use.
    /// </summary>
    internal sealed class Grid(Func<float, float, float> terrain, Ragdolls.IRagdollEnvironment? buildings, Hold hold, IReadOnlyList<Block>? blocks = null,
        Func<bool>? cancelled = null)
    {
        readonly List<Vector3> _triangles = [];
        readonly Vector2[] _round = Round(hold.Clearance);
        /// <summary>
        /// The cells worked out: whether each is open.
        /// </summary>
        readonly Dictionary<long, bool> _open = [];

        /// <summary>
        /// The cell holding a point, the cell of a column and row, and a cell's column and row.
        /// </summary>
        public static long CellOf(Vector3 p) => Key((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Z / Cell));
        static long Key(int x, int z) => (long)z << 32 | (uint)x;
        static int X(long cell) => (int)(uint)cell;
        static int Z(long cell) => (int)(cell >> 32);

        /// <summary>
        /// A cell's middle at the water level.
        /// </summary>
        public static Vector3 Point(long cell) => new((X(cell) + 0.5f) * Cell, WorldWater.Height, (Z(cell) + 0.5f) * Cell);

        /// <summary>
        /// The points round a hull's middle at which the bed is looked at: rings from its clearance inward, on each at least four, the points
        /// and the rings no farther apart than <see cref="Sounding"/>. With four points at the clearance alone a wide hull's way led
        /// over the shoals between them.
        /// </summary>
        static Vector2[] Round(float clearance)
        {
            if (clearance <= 0) return [];

            var points = new List<Vector2>();
            int rings = (int)MathF.Ceiling(clearance / Sounding);
            for (int ring = rings; ring > 0; ring--)
            {
                float radius = clearance * ring / rings;
                int count = Math.Max(4, (int)MathF.Ceiling(MathF.PI / MathF.Asin(MathF.Min(1, Sounding / (2 * radius)))));
                for (int k = 0; k < count; k++) points.Add(new Vector2(MathF.Cos(k * MathF.Tau / count), MathF.Sin(k * MathF.Tau / count)) * radius);
            }

            return [.. points];
        }

        /// <summary>
        /// Whether a cell is open water: deep enough at its middle and round it within the clearance, under no building.
        /// </summary>
        public bool Open(long cell)
        {
            if (_open.TryGetValue(cell, out bool open)) return open;

            return _open[cell] = Deep(Point(cell)) && !Built(Point(cell)) && !Taken(Point(cell));
        }

        /// <summary>
        /// Whether a hull lying still is within the clearance of a point.
        /// </summary>
        bool Taken(Vector3 p)
        {
            if (blocks is null) return false;

            foreach (var block in blocks)
                if (Vector2.Distance(new Vector2(p.X, p.Z), block.At) < block.Radius + hold.Clearance) return true;

            return false;
        }

        /// <summary>
        /// Whether closed water lies <paramref name="reach"/> cells from the cell, straight or diagonally.
        /// </summary>
        public bool Walled(long cell, int reach)
        {
            for (int dz = -reach; dz <= reach; dz += reach)
                for (int dx = -reach; dx <= reach; dx += reach)
                    if ((dx | dz) != 0 && !Open(Key(X(cell) + dx, Z(cell) + dz))) return true;

            return false;
        }

        /// <summary>
        /// Whether the straight line between two points crosses only open cells (sampled every half cell).
        /// </summary>
        public bool Free(Vector3 a, Vector3 b)
        {
            int steps = (int)MathF.Ceiling(Vector3.Distance(a, b) / (Cell / 2));
            for (int i = 1; i < steps; i++)
                if (!Open(CellOf(Vector3.Lerp(a, b, i / (float)steps)))) return false;

            return true;
        }

        /// <summary>
        /// Whether the water at a point and round it within the clearance is deep enough.
        /// </summary>
        bool Deep(Vector3 p)
        {
            float floor = WorldWater.Height - hold.Depth;
            if (terrain(p.X, p.Z) > floor) return false;

            foreach (var d in _round)
                if (terrain(p.X + d.X, p.Z + d.Y) > floor) return false;

            return true;
        }

        /// <summary>
        /// Whether a building's collision triangle over the cell round <paramref name="p"/> reaches into the band from the hull's bottom to
        /// its top.
        /// </summary>
        bool Built(Vector3 p)
        {
            if (buildings is null) return false;

            // The cell alone, not grown by the clearance: a walkway's posts would close the water between them (the body's collision keeps the
            // hull off what it meets).
            float half = Cell / 2;
            var min = new Vector3(p.X - half, 0, p.Z - half);
            var max = new Vector3(p.X + half, 0, p.Z + half);
            _triangles.Clear();
            if (!buildings.Buildings(min, max, _triangles)) return false;

            float bottom = WorldWater.Height - hold.Depth, top = WorldWater.Height + hold.Top;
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
        /// The open cell nearest a hull's place at the start of its way (it may lie closer to a shore than its way is laid), or null.
        /// </summary>
        public long? Start(Vector3 from) => Nearest(CellOf(from), Math.Max(StartReach, (int)MathF.Ceiling(StartClearances * hold.Clearance / Cell)));

        /// <summary>
        /// The open cell nearest <paramref name="cell"/> within <paramref name="reach"/> cells (square rings outward), or null.
        /// </summary>
        public long? Nearest(long cell, int reach)
        {
            int cx = X(cell), cz = Z(cell);
            for (int r = 0; r <= reach; r++)
            {
                long? best = null;
                float bestD = float.MaxValue;
                for (int dz = -r; dz <= r; dz++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r || !Open(Key(cx + dx, cz + dz))) continue;
                        if (dx * dx + dz * dz < bestD) (best, bestD) = (Key(cx + dx, cz + dz), dx * dx + dz * dz);
                    }
                }

                if (best is not null) return best;
            }

            return null;
        }

        /// <summary>
        /// A* from <paramref name="start"/> to <paramref name="goal"/> over the open cells' 8 neighbours (a diagonal only between two open
        /// sides) that are <paramref name="within"/> the search's bounds, each step times its cell's <paramref name="price"/> (1 or more),
        /// looking at no more than <paramref name="most"/> cells; <paramref name="visit"/> hears of each cell looked at. The cells from start
        /// to goal, or when none leads there null, or with <paramref name="closest"/> the cells to the one reached nearest it. Null once
        /// the grid's search is cancelled.
        /// </summary>
        public List<long>? Search(long start, long goal, bool closest, Func<long, bool> within, Func<long, float> price, int most, Action<long>? visit)
        {
            long best = start;
            var cost = new Dictionary<long, float> { [start] = 0 };
            var from = new Dictionary<long, long>();
            var queue = new PriorityQueue<long, float>();
            queue.Enqueue(start, Heuristic(start, goal));
            int seen = 0;
            while (queue.TryDequeue(out long cell, out float priority) && seen++ < most)
            {
                if (seen % SeaChart.CancelEvery == 0 && cancelled?.Invoke() == true) return null;

                float here = cost[cell];
                if (priority > here + Heuristic(cell, goal) + 1e-3f) continue;

                visit?.Invoke(cell);
                if (cell == goal) return Trace(from, start, goal);
                if (Heuristic(cell, goal) < Heuristic(best, goal)) best = cell;

                int cx = X(cell), cz = Z(cell);
                for (int dz = -1; dz <= 1; dz++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if ((dx | dz) == 0) continue;

                        long next = Key(cx + dx, cz + dz);
                        if (!Open(next) || !within(next) || dx != 0 && dz != 0 && (!Open(Key(cx + dx, cz)) || !Open(Key(cx, cz + dz)))) continue;

                        float step = here + (dx != 0 && dz != 0 ? 1.4142135f : 1) * price(next);
                        if (cost.TryGetValue(next, out float known) && step >= known) continue;

                        (cost[next], from[next]) = (step, cell);
                        queue.Enqueue(next, step + Heuristic(next, goal));
                    }
                }
            }

            return closest ? Trace(from, start, best) : null;
        }

        /// <summary>
        /// The octile distance between two cells.
        /// </summary>
        static float Heuristic(long a, long b)
        {
            int dx = Math.Abs(X(a) - X(b)), dz = Math.Abs(Z(a) - Z(b));
            return Math.Max(dx, dz) + 0.41421356f * Math.Min(dx, dz);
        }

        /// <summary>
        /// The cells from <paramref name="start"/> to <paramref name="goal"/> by the search's links.
        /// </summary>
        static List<long> Trace(Dictionary<long, long> from, long start, long goal)
        {
            var cells = new List<long> { goal };
            for (long c = goal; c != start; cells.Add(c)) c = from[c];

            cells.Reverse();
            return cells;
        }
    }
}
