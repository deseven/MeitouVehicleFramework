using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A ground vehicle's way far ahead: A* over the terrain in cells of <see cref="Cell"/> units, a cell closed where the
/// terrain is steeper than a vehicle takes or the water too deep and costing more the steeper and wetter it is (<see cref="GroundMap"/>'s rules,
/// a walker's by its feet, <see cref="WalkerFooting"/>; without the buildings and the foliage, which the near searches meet); then the corners a
/// straight line over ground no worse can skip are dropped. The navmesh's way is one for people and goes down a cliff they can; this one finds
/// the way round it while it is still far off. A target no way leads to gets the way to the cell reached nearest it. Safe on any thread.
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
    const int MaxSide = 520;

    /// <summary>
    /// The map of the last far search (the dev console's view; null before the first).
    /// </summary>
    internal static Map? Latest;
    /// <summary>
    /// The fine map that search was checked against (<see cref="GroundMap.Far"/>).
    /// </summary>
    internal static GroundMap? LatestFine;

    /// <summary>
    /// The terrain's costs, worked out a block at a time and kept (one for all the vehicles that go through water as deep,
    /// <see cref="GroundMap.Wading"/>, and for the walkers whose <paramref name="feet"/> take the same; the terrain does not change).
    /// </summary>
    public sealed class Map(FullTerrain terrain, GroundKinds? types = null, float deep = GroundMap.Deep, WalkerFooting? feet = null)
    {
        /// <summary>
        /// How much steeper than a walker's feet take a cell is closed from: a way through one less steep may find ground they do take, and the
        /// fine map closes those that have none (<see cref="Window.Refine"/>).
        /// </summary>
        const float SheerFrom = 1.3f;

        /// <summary>
        /// Whether it is a walker's.
        /// </summary>
        public bool Walked => feet is not null;

        /// <summary>
        /// The ground's height: the terrain at full resolution (<see cref="FullTerrain"/>).
        /// </summary>
        float Ground(float x, float z) => terrain.HeightAt(x, z);

        /// <summary>
        /// A block's cells: each one's cost, its middle's height and its ground's type (<see cref="GroundType"/>; what a search's climb is
        /// measured by, <see cref="ClimbLimits"/>).
        /// </summary>
        public sealed record Block(byte[] Costs, float[] Heights, byte[] Types);

        readonly ConcurrentDictionary<(int X, int Z), Block> _blocks = new();

        public byte At(int x, int z) => BlockOf(x, z).Costs[Index(x, z)];

        public static int Index(int x, int z) => (z & (Side - 1)) * Side + (x & (Side - 1));

        /// <summary>
        /// The block holding cell (<paramref name="x"/>, <paramref name="z"/>), worked out when it is not kept; kept once the terrain's
        /// maps gave its ground types.
        /// </summary>
        public Block BlockOf(int x, int z)
        {
            if (_blocks.TryGetValue((x >> Shift, z >> Shift), out var block)) return block;
            if (_blocks.Count > Kept) _blocks.Clear();

            block = Build(x >> Shift, z >> Shift, out bool typed);
            if (typed) _blocks[(x >> Shift, z >> Shift)] = block;

            return block;
        }

        /// <summary>
        /// A block from the terrain at its cells' corners and middles; <paramref name="typed"/> false while the terrain's maps load (its
        /// ground counts as dirt).
        /// </summary>
        Block Build(int bx, int bz, out bool typed)
        {
            float x0 = (bx << Shift) * Cell, z0 = (bz << Shift) * Cell;
            var corners = new float[(Side + 1) * (Side + 1)];
            for (int k = 0; k <= Side; k++)
                for (int i = 0; i <= Side; i++) corners[k * (Side + 1) + i] = Ground(x0 + i * Cell, z0 + k * Cell);

            var block = new Block(new byte[Side * Side], new float[Side * Side], new byte[Side * Side]);
            typed = true;
            for (int k = 0; k < Side; k++)
            {
                for (int i = 0; i < Side; i++)
                {
                    int c = k * (Side + 1) + i;
                    float a = corners[c], b = corners[c + 1], d = corners[c + Side + 1], e = corners[c + Side + 2];
                    float x = x0 + (i + 0.5f) * Cell, z = z0 + (k + 0.5f) * Cell;
                    float middle = Ground(x, z);

                    // The steepest rise from the middle to a corner (half a diagonal) or between neighbouring corners (an edge).
                    float toCorner = MathF.Max(MathF.Max(MathF.Abs(a - middle), MathF.Abs(b - middle)), MathF.Max(MathF.Abs(d - middle), MathF.Abs(e - middle)));
                    float edge = MathF.Max(MathF.Max(MathF.Abs(b - a), MathF.Abs(e - d)), MathF.Max(MathF.Abs(d - a), MathF.Abs(e - b)));
                    float slope = MathF.Max(toCorner / (Cell * 0.70710678f), edge / Cell);
                    block.Heights[k * Side + i] = middle;

                    var type = middle < WorldWater.Height ? GroundType.Water : types is null ? GroundType.Dirt : types.At(x, z, slope);
                    block.Types[k * Side + i] = (byte)type;
                    block.Costs[k * Side + i] = feet is null ? GroundMap.Cost(slope, WorldWater.Height - middle, 1, deep)
                        : slope > feet[type] * SheerFrom || WorldWater.Height - middle > deep ? GroundMap.Closed
                        : (byte)MathF.Round(feet.Cost(slope / feet[type]) * (middle < WorldWater.Height ? GroundMap.ShallowCost : 1) * GroundMap.Unit);
                }
            }

            return block;
        }
    }

    /// <summary>
    /// A search's answer: the way's points from the vehicle on (empty: none), and whether it ends at the target.
    /// </summary>
    public readonly record struct Found(IReadOnlyList<Vector3> Points, bool Reached)
    {
        /// <summary>
        /// Diagnostics (<see cref="RouteTrace"/>): the rounds of checking against the fine map, whether they ran out with the way still
        /// changing, the way's cells, how many of them the fine map never checked whole (their collision not read), and the search's time.
        /// </summary>
        public int Rounds { get; init; }
        public bool Exhausted { get; init; }
        public int Cells { get; init; }
        public int Unchecked { get; init; }
        public double Millis { get; init; }

        /// <summary>
        /// Whether the way was driven ahead (<see cref="FarCheck"/>), how far from its start it got through (units), the ground it closed
        /// where it did not (kept for the vehicle's next far searches), and for diagnostics the legs driven and whether it stopped at ground
        /// not read yet.
        /// </summary>
        public bool Checked { get; init; }
        public float Driven { get; init; }
        public IReadOnlyList<(Vector2 At, float Radius)> Barriers { get; init; } = [];
        public int Legs { get; init; }
        public bool Unread { get; init; }
        /// <summary>
        /// What was driven ahead as it was driven, with each point's ground cost (empty: not checked): what a planned route is made of.
        /// </summary>
        public IReadOnlyList<Vector3> DrivenPoints { get; init; } = [];
        public IReadOnlyList<float> DrivenCosts { get; init; } = [];
    }

    /// <summary>
    /// What ground next to a closed cell costs more: one cell from it and two cells from it (narrow passes are taken when nothing wider leads
    /// there).
    /// </summary>
    const float NextToClosed = 4, NearClosed = 2;
    /// <summary>
    /// The rounds of search and check against the fine map (<see cref="Window.Refine"/>) a far search makes at most, the share of a cell's fine cells
    /// that closes it, and how much more a cell costs per share of them closed.
    /// </summary>
    const int RefineRounds = 6;
    const float ClosedShare = 0.5f, CrowdedCost = 6;
    /// <summary>
    /// What the cells of the way a vehicle is on cost (a share): a new way must be clearly better before it turns off this one.
    /// </summary>
    const float KeptShare = 0.75f;
    /// <summary>
    /// How many ways a far search drives ahead (<see cref="FarCheck"/>) at most, each round what stopped the last one, and how far round the
    /// vehicle no patch closes the ground (units: patches all round it left no way out, and the search answered with none).
    /// </summary>
    const int CheckRounds = 6;
    const float OpenRound = 150;
    /// <summary>
    /// A cell of the way counts as costing more (the way is searched again) from this times its old cost.
    /// </summary>
    const float RefineGain = 1.2f;
    /// <summary>
    /// Smoothing: how many cells past the farthest one reached it still looks for a straight line, and how much dearer than the worst skipped
    /// cell a cell on the line may be.
    /// </summary>
    const int SmoothLookahead = 30;
    const float SmoothTolerance = 1.05f;
    /// <summary>
    /// A walker's way off the closed ground it stands on (<see cref="Window.Search"/>): how far from it closed cells may be crossed (cells),
    /// what one costs, and what more per unit of rise along it (rise over run: down rather than up, as <see cref="GroundPaths"/> gets off it).
    /// </summary>
    const int LeaveReach = 8;
    const float LeaveCost = 10, LeaveUp = 40;

    /// <summary>
    /// The way from <paramref name="from"/> to <paramref name="target"/> (cut to <see cref="Reach"/>), the round patches of
    /// <paramref name="blocks"/> closed. The terrain alone does not see a field of rocks on the flat: each way found is checked against
    /// <paramref name="fine"/> (the buildings' and the foliage's collision too) cell by cell, and searched again round what it closes, for up
    /// to <see cref="RefineRounds"/> rounds. With <paramref name="check"/> the way is then driven ahead (<see cref="FarCheck"/>) and searched
    /// again round what stops it, for up to <see cref="CheckRounds"/> ways; the answer is the way as driven, then what of it was not.
    /// </summary>
    public static Found Find(Map map, GroundMap? fine, Vector3 from, Vector3 target, IReadOnlyList<(Vector2 At, float Radius)>? blocks = null,
        IReadOnlyList<Vector2>? kept = null, FarCheck.Ask? check = null)
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        var a = new Vector2(from.X, from.Z);
        var b = new Vector2(target.X, target.Z);
        if (Vector2.Distance(a, b) > Reach) b = a + Vector2.Normalize(b - a) * Reach;

        var window = new Window(map, fine, a, b);
        foreach (var (at, radius) in blocks ?? []) window.Close(at, radius, a);

        // A walker needs no room beside ground too steep for it, and its map has the slopes in its costs already.
        if (!map.Walked) window.Crowd();
        window.Keep(kept ?? []);
        if (check is { } limits && !map.Walked) window.Risk(limits.Climb);
        if (check?.Roads is { } roads) window.Roads(roads);
        int start = window.CellOf(a), goal = window.CellOf(b);

        // A walker shut in by steep ground where it stands gets off that first, as its near searches do.
        (List<int> Cells, bool Reached) Search()
        {
            var found = window.Search(start, goal);
            return map.Walked && !found.Reached && found.Cells.Count <= LeaveReach ? window.Search(start, goal, leave: true) : found;
        }

        var barriers = new List<(Vector2 At, float Radius)>();
        for (int way = 1; ; way++)
        {
            long farClock = PlanClock.Start();
            var (cells, reached) = Search();
            int rounds = 0;
            bool changed = false;
            for (; fine is not null && rounds < RefineRounds && (changed = window.Refine(fine, cells)); rounds++)
                (cells, reached) = Search();

            PlanClock.Stop(PlanClock.Work.Far, farClock);

            if (cells.Count < 2) return new Found([], false) { Barriers = barriers };

            var found = new Found(window.Smooth(cells, from), reached)
            {
                Rounds = rounds,
                Exhausted = changed,
                Cells = cells.Count,
                Unchecked = RouteTrace.On && fine is not null ? window.Unchecked(fine, cells) : 0,
                Barriers = barriers,
            };
            if (fine is null || check is not { } ask) return found with { Millis = Millis(began) };

            long driveClock = PlanClock.Start();
            var driven = FarCheck.Check(fine, found.Points, ask);
            PlanClock.Stop(PlanClock.Work.Drive, driveClock);
            found = found with
            {
                Checked = true, Driven = driven.Length, Legs = driven.Legs, Unread = driven.Unread, Millis = Millis(began),
                DrivenPoints = driven.Points, DrivenCosts = driven.Costs,
            };
            if (driven.Barrier is not { } barrier)
                return found with { Points = [.. driven.Points, .. FarCheck.Tail(found.Points, driven.Length).Skip(1)] };

            barriers.Add(barrier);
            window.Close(barrier.At, barrier.Radius, a);
            if (way < CheckRounds) continue;

            // Every way was stopped: what the last one got through, or, when that is nothing, the way as it is.
            return driven.Points.Count > 1 ? found with { Points = driven.Points, Reached = false, Millis = Millis(began) } : found with { Reached = false };
        }
    }

    static double Millis(long began) => System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;

    /// <summary>
    /// Diagnostics (<see cref="RouteTrace"/>): three pictures of the far map's cells within <paramref name="radius"/> cells of
    /// <paramref name="at"/>, north up. The terrain's cost alone (<c>.</c> open, <c>1</c>..<c>9</c> costlier, <c>#</c> closed); what the check
    /// against the fine map kept (<c>?</c> never checked, <c>X</c> closed by it); and the tenths of each cell's fine cells closed now
    /// (<c>#</c> all, <c>~</c> their collision not read). <c>*</c> marks the cells of <paramref name="way"/> in the first, <c>V</c> the vehicle.
    /// </summary>
    public static string Describe(Map map, GroundMap? fine, Vector2 at, IReadOnlyList<Vector3> way, int radius)
    {
        const int Side = (int)(Cell / GroundMap.Cell);
        int cx = (int)MathF.Floor(at.X / Cell), cz = (int)MathF.Floor(at.Y / Cell);
        var onWay = new HashSet<(int, int)>();
        for (int k = 0; k + 1 < way.Count; k++)
        {
            Vector2 a = new(way[k].X, way[k].Z), b = new(way[k + 1].X, way[k + 1].Z);
            int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(a, b) / (Cell / 2)));
            for (int i = 0; i <= steps; i++)
            {
                var p = Vector2.Lerp(a, b, i / (float)steps);
                onWay.Add(((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell)));
            }
        }

        static char Digit(float cost) => float.IsPositiveInfinity(cost) ? '#' : cost < 1.5f ? '.' : (char)('0' + Math.Clamp((int)MathF.Round(cost), 1, 9));

        var text = new System.Text.StringBuilder();
        text.Append(System.Globalization.CultureInfo.InvariantCulture,
            $"  far map round cell ({cx},{cz}), {Cell:0} units a cell: terrain and way | kept check | fine cells closed (tenths)\n");
        var costs = new byte[Side * Side];
        for (int z = cz + radius; z >= cz - radius; z--)
        {
            var terrain = new System.Text.StringBuilder("  ");
            var kept = new System.Text.StringBuilder(" | ");
            var share = new System.Text.StringBuilder(" | ");
            for (int x = cx - radius; x <= cx + radius; x++)
            {
                byte cost = map.At(x, z);
                bool here = x == cx && z == cz;
                terrain.Append(here ? 'V' : onWay.Contains((x, z)) ? '*' : cost == GroundMap.Closed ? '#' : Digit(cost / GroundMap.Unit));
                kept.Append(here ? 'V' : fine is null || !fine.Far.TryGetValue((x, z), out float refined) ? '?' : float.IsPositiveInfinity(refined) ? 'X' : Digit(refined));
                if (fine is null) continue;

                fine.Read(x * Side, z * Side, Side, costs);
                int closed = costs.Count(c => c == GroundMap.Closed);
                bool read = fine.TryAt((x + 0.5f) * Cell, (z + 0.5f) * Cell, out _);
                share.Append(here ? 'V' : !read ? '~' : closed == costs.Length ? '#' : closed == 0 ? '.' : (char)('0' + Math.Min(9, closed * 10 / costs.Length)));
            }

            text.Append(terrain).Append(kept).Append(share).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>
    /// The window a search runs in: its corner and size, the costs read into it, and the search's arrays.
    /// </summary>
    sealed class Window
    {
        readonly int _x, _z, _width, _height;
        readonly bool _walked;
        readonly float[] _cost, _ground;
        /// <summary>
        /// The cells of the patches closed for this search (<see cref="Close"/>), none of them crossed to leave closed ground.
        /// </summary>
        readonly HashSet<int> _shut = [];
        /// <summary>
        /// The ground's own costs, before what this search lays over them (<see cref="Crowd"/>, <see cref="Risk"/>, <see cref="Keep"/>).
        /// </summary>
        readonly float[] _bare;
        readonly byte[] _type;

        /// <summary>
        /// The steepest ground the vehicle drives up, by ground type (<see cref="ClimbLimits"/>; null: any the costs leave open).
        /// </summary>
        public float[]? Climb;
        /// <summary>
        /// The cells on a road, when the window holds any (null: none; ground off them costs <see cref="RoadCells.OffRoad"/> times more).
        /// </summary>
        bool[]? _road;

        /// <summary>
        /// The window round the box of <paramref name="a"/> and <paramref name="b"/> grown by <see cref="Margin"/>, at most
        /// <see cref="MaxSide"/> cells a side round its middle, its costs read from the map and what <paramref name="fine"/> made of them
        /// (<see cref="GroundMap.Far"/>; closed: infinite).
        /// </summary>
        public Window(Map map, GroundMap? fine, Vector2 a, Vector2 b)
        {
            var lo = Vector2.Min(a, b) - new Vector2(Margin);
            var hi = Vector2.Max(a, b) + new Vector2(Margin);
            _width = Math.Min(MaxSide, (int)MathF.Ceiling((hi.X - lo.X) / Cell));
            _height = Math.Min(MaxSide, (int)MathF.Ceiling((hi.Y - lo.Y) / Cell));
            var middle = (lo + hi) / 2;
            _x = (int)MathF.Floor(middle.X / Cell) - _width / 2;
            _z = (int)MathF.Floor(middle.Y / Cell) - _height / 2;
            _walked = map.Walked;
            _cost = new float[_width * _height];
            _bare = new float[_width * _height];
            _ground = new float[_width * _height];
            _type = new byte[_width * _height];
            for (int z = 0; z < _height; z++)
            {
                for (int x = 0; x < _width; x++)
                {
                    var block = map.BlockOf(_x + x, _z + z);
                    int at = Map.Index(_x + x, _z + z), c = z * _width + x;
                    byte cost = block.Costs[at];
                    (_ground[c], _type[c]) = (block.Heights[at], block.Types[at]);
                    _cost[c] = _bare[c] = fine is not null && fine.Far.TryGetValue((_x + x, _z + z), out float refined) ? refined
                        : cost == GroundMap.Closed ? float.PositiveInfinity : cost / GroundMap.Unit;
                }
            }
        }

        public void Roads(Meitou.Simulation.Towns.RoadNetwork roads)
        {
            var road = new bool[_cost.Length];
            var middle = new Vector2((_x + _width / 2f) * Cell, (_z + _height / 2f) * Cell);
            bool any = RoadCells.Visit(roads, middle, MathF.Max(_width, _height) * Cell, Cell / 2, p =>
            {
                int x = (int)MathF.Floor(p.X / Cell) - _x, z = (int)MathF.Floor(p.Y / Cell) - _z;
                if (x >= 0 && z >= 0 && x < _width && z < _height) road[z * _width + x] = true;
            });
            if (any) _road = road;
        }

        /// <summary>
        /// Sets the steepest ground the vehicle drives up (<see cref="Climb"/>); ground steeper than that (its fall line's grade, from the
        /// cells either side) costs <see cref="ClimbLimits.RiskCost"/> times more whichever way it is crossed.
        /// </summary>
        public void Risk(float[] climb)
        {
            Climb = climb;
            for (int z = 1; z < _height - 1; z++)
            {
                for (int x = 1; x < _width - 1; x++)
                {
                    int c = z * _width + x;
                    float alongX = (_ground[c + 1] - _ground[c - 1]) / (2 * Cell), alongZ = (_ground[c + _width] - _ground[c - _width]) / (2 * Cell);
                    float limit = climb[_type[c]];
                    if (alongX * alongX + alongZ * alongZ > limit * limit) _cost[c] *= ClimbLimits.RiskCost;

                    _cost[c] *= ClimbLimits.Bog(limit);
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
        /// closed; else its ground costs the most of its own cost and its fine cells' mean, times one and <see cref="CrowdedCost"/> per share
        /// closed, with what this search laid over it as before. The ground's cost is kept (<see cref="GroundMap.Far"/>) where the fine map was
        /// whole: kept with this search's own factors, each later one laid its own over them again and ground driven before grew ever
        /// dearer. Whether a cell of the way came to cost more (the way is searched again).
        /// </summary>
        public bool Refine(GroundMap fine, List<int> cells)
        {
            const int Side = (int)(Cell / GroundMap.Cell);
            var costs = new byte[Side * Side];
            bool changed = false;
            var way = new HashSet<int>(cells);
            foreach (int c in Corridor(cells))
            {
                var at = (X: _x + c % _width, Z: _z + c / _width);
                var known = fine.Far;
                if (known.ContainsKey(at) || float.IsPositiveInfinity(_cost[c])) continue;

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
                float bare = share >= ClosedShare ? float.PositiveInfinity : MathF.Max(_bare[c], mean) * (1 + CrowdedCost * share);
                float refined = bare * (_cost[c] / _bare[c]);
                var middle = Point(c);
                if (fine.TryAt(middle.X, middle.Y, out _)) known[at] = bare;

                changed |= way.Contains(c) && refined > _cost[c] * RefineGain;
                (_cost[c], _bare[c]) = (refined, bare);
            }

            return changed;
        }

        /// <summary>
        /// Diagnostics: how many of the way's cells the fine map never checked whole.
        /// </summary>
        public int Unchecked(GroundMap fine, List<int> cells) => cells.Count(c => !fine.Far.ContainsKey((_x + c % _width, _z + c / _width)));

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
        /// Closes the cells whose middle lies within <paramref name="radius"/> of <paramref name="at"/>, but those within
        /// <see cref="OpenRound"/> of <paramref name="start"/>.
        /// </summary>
        public void Close(Vector2 at, float radius, Vector2 start)
        {
            int reach = (int)MathF.Ceiling(radius / Cell);
            int cx = (int)MathF.Floor(at.X / Cell) - _x, cz = (int)MathF.Floor(at.Y / Cell) - _z;
            for (int z = Math.Max(0, cz - reach); z <= Math.Min(_height - 1, cz + reach); z++)
                for (int x = Math.Max(0, cx - reach); x <= Math.Min(_width - 1, cx + reach); x++)
                {
                    var p = Point(z * _width + x);
                    if (!(Vector2.DistanceSquared(p, at) <= radius * radius && Vector2.DistanceSquared(p, start) > OpenRound * OpenRound)) continue;

                    _cost[z * _width + x] = float.PositiveInfinity;
                    if (_walked) _shut.Add(z * _width + x);
                }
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

        Vector2 Point(int cell) => new((_x + cell % _width + 0.5f) * Cell, (_z + cell / _width + 0.5f) * Cell);

        /// <summary>
        /// A* from <paramref name="start"/> (taken as open: the vehicle stands there) to <paramref name="goal"/> over the open cells' 8 neighbours
        /// (a diagonal only between two open sides): the cells there, or to the cell reached nearest it; whether it got there. With
        /// <paramref name="leave"/> it also crosses the closed cells round the start, up to the first open one.
        /// </summary>
        public (List<int> Cells, bool Reached) Search(int start, int goal, bool leave = false)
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
                if (Heuristic(cell, goal) < Heuristic(best, goal) && !float.IsPositiveInfinity(_cost[cell])) best = cell;

                Expand(cell, goal, run, from, queue);
                if (leave && (cell == start || float.IsPositiveInfinity(_cost[cell]))) Leave(cell, start, goal, run, from, queue);
            }

            return (Trace(from, best), false);
        }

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

                    // Ground that rises this way more than the vehicle drives up is closed this way only.
                    float rise = _ground[next] - _ground[cell];
                    if (Climb is not null && rise > 0) cost *= ClimbLimits.Cost(rise / (Cell * (diagonal ? 1.4142135f : 1)), Climb[_type[next]]);
                    if (_road is not null && !_road[next]) cost *= RoadCells.OffRoad;
                    if (float.IsPositiveInfinity(cost)) continue;

                    float step = run[cell] + cost * (diagonal ? 1.4142135f : 1);
                    if (!(step < run[next])) continue;

                    (run[next], from[next]) = (step, cell);
                    queue.Enqueue(next, step + Heuristic(next, goal));
                }
            }
        }

        /// <summary>
        /// The steps from a cell of the closed ground round the start to the closed cells beside it.
        /// </summary>
        void Leave(int cell, int start, int goal, float[] run, int[] from, PriorityQueue<int, float> queue)
        {
            int cx = cell % _width, cz = cell / _width;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= _width || z >= _height || Math.Max(Math.Abs(x - start % _width), Math.Abs(z - start / _width)) > LeaveReach) continue;

                    int next = z * _width + x;
                    if (!float.IsPositiveInfinity(_cost[next]) || _shut.Contains(next)) continue;

                    float length = dx != 0 && dz != 0 ? 1.4142135f : 1;
                    float step = run[cell] + (LeaveCost + LeaveUp * MathF.Max(0, _ground[next] - _ground[cell]) / (Cell * length)) * length;
                    if (!(step < run[next])) continue;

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

                // Over the closed ground it gets off a walker goes cell by cell.
                bool leaves = _walked && float.IsPositiveInfinity(worst);
                for (int k = at + 2; !leaves && k < cells.Count && k <= far + SmoothLookahead; k++)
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
            float length = Vector2.Distance(a, b);
            int steps = (int)MathF.Ceiling(length / (Cell / 2));
            for (int i = 1; i < steps; i++)
            {
                int cell = CellOf(Vector2.Lerp(a, b, i / (float)steps));
                if (_cost[cell] > worst * SmoothTolerance) return false;
                if (Climb is null) continue;

                // The line's rise over the last two samples (a cell's length), as a step's is.
                int back = Math.Max(0, i - 2);
                float rise = _ground[cell] - _ground[CellOf(Vector2.Lerp(a, b, back / (float)steps))];
                if (rise > 0 && rise / ((i - back) * length / steps) > Climb[_type[cell]]) return false;
            }

            return true;
        }
    }
}
