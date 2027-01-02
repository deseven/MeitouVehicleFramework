using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A ground vehicle's way over the ground near it: A* over a window of the <see cref="GroundMap"/> round the vehicle and
/// its target, the cells nearer a closed one than the body's half width closed too and those a little farther costing more, the ground the
/// vehicle cannot turn onto from where it heads (inside its turning circles, close behind it) costing more; then the corners a straight line over
/// ground no worse can skip are dropped. A target no way leads to gets the way to the cell reached nearest it. A walker keeps no room beside ground
/// closed for its slope alone: its map says of each cell what its feet stand on there (<see cref="GroundMap.CellAt"/>). Safe on any thread.
/// </summary>
internal static partial class GroundPaths
{
    /// <summary>
    /// How far from the vehicle a search's target may lie (units).
    /// </summary>
    public const float Reach = 800;

    /// <summary>
    /// Cells along the window's side, and how far toward the target its middle lies from the vehicle (a share of the way).
    /// </summary>
    const int Side = 128;
    const float Lean = 0.35f;
    /// <summary>
    /// The room kept round the body past its half width (units).
    /// </summary>
    internal const float Margin = 12;
    /// <summary>
    /// How much farther out than that the ground still costs more (units), and the most it costs there.
    /// </summary>
    const float Comfort = 40, ComfortCost = 4;
    /// <summary>
    /// What a step costs on the way out from too near a closed cell, and what ground the vehicle cannot turn onto costs.
    /// </summary>
    const float EscapeCost = 20, TurnCost = 20;
    /// <summary>
    /// The way off closed ground a start stands on (<see cref="Escape"/>): how far round it is looked for (cells), what a step costs more
    /// per unit of rise (rise over run), of fall past <see cref="EscapeFall"/> (45 degrees: a slope is driven down, a cliff is not) and of
    /// lean across it, how many times more on closed
    /// ground and through a closed patch, how many cells apart its points lie, and the ground cost it is driven at (a crawl: the driver
    /// goes its top speed over the root of it).
    /// </summary>
    const int EscapeReach = 40, EscapeStride = 3;
    const float EscapeUp = 40, EscapeFall = 1, EscapeDrop = 40, EscapeSide = 8, EscapeClosed = 2, EscapeBody = 50, EscapeGround = 64;
    /// <summary>
    /// How many cells round a closed target an open one is looked for, and how near the target (cells) a way that ends short of it still counts
    /// as reaching it.
    /// </summary>
    const int TargetReach = 15, NearEnough = 12;
    /// <summary>
    /// The least a way must bring the vehicle nearer its target to be worth driving (cells).
    /// </summary>
    const float Gain = 3;
    /// <summary>
    /// How many cells past the last skipped one the smoothing still tries.
    /// </summary>
    const int SkipTries = 40;
    /// <summary>
    /// The share of the squared turning radius inside which ground counts as in a turning circle, and the squared radius (in radii) within
    /// which ground close behind the vehicle counts as unreachable.
    /// </summary>
    const float CircleShare = 0.8f, BehindReachSquared = 2.25f;
    /// <summary>
    /// The length of a diagonal step between two cells, and the slack a queued entry may have over its cell's best cost before it is
    /// dropped as old.
    /// </summary>
    const float DiagonalStep = 1.4142135f, StaleSlack = 1e-3f;
    /// <summary>
    /// How much worse than the cells it skips a straight line's ground may cost and still be clear (a ratio).
    /// </summary>
    const float WorseTolerance = 1.05f;

    /// <summary>
    /// A round patch of ground closed for one search (a parked vehicle, a spot the vehicle got stuck at), or with a <paramref name="Cost"/> (over
    /// 1) only that many times dearer: a way another vehicle is about to drive.
    /// </summary>
    public readonly record struct Block(Vector2 At, float Radius, float Cost = 0);

    /// <summary>
    /// A search: from where, heading where, to <paramref name="Target"/> (<paramref name="Final"/>: the goal itself, not a point on the way to
    /// it) or, when no way leads there, to <paramref name="Other"/>; the body's half width, its turning circle's radius (0: turns freely) and the
    /// closed patches.
    /// </summary>
    public sealed record Ask(Vector3 From, Vector2 Forward, Vector3 Target, bool Final, Vector3? Other, float HalfWidth, float Turn,
        IReadOnlyList<Block> Blocks)
    {
        /// <summary>
        /// The steepest ground the vehicle drives up, by ground type (<see cref="ClimbLimits"/>; null: any the map leaves open, as a walker's
        /// always is).
        /// </summary>
        public float[]? Climb { get; init; }
        /// <summary>
        /// The level's roads, which the way keeps to where they lead its way (<see cref="RoadCells"/>; null: none).
        /// </summary>
        public Meitou.Simulation.Towns.RoadNetwork? Roads { get; init; }
        /// <summary>
        /// The steepest the ground may lean across the way it is crossed (rise over run, <see cref="Stability.Across"/>; null: any).
        /// </summary>
        public float? Tilt { get; init; }
        /// <summary>
        /// Whether it gets round every bend of the way in one go, none tighter than its turning circle: one with something in tow can't back out of
        /// one (<see cref="Round"/>). Another turns so only as it sets off, and a bend too tight for it in several points.
        /// </summary>
        public bool InOneGo { get; init; }
        /// <summary>
        /// Whether, where no such way leads on, one with any bends will do.
        /// </summary>
        public bool OrAny { get; init; }
    }

    /// <summary>
    /// A search's answer: the way's points from the vehicle on (empty: none worth driving), whether it ends at the goal (or as near as the ground
    /// lets it), and each point's ground cost (1: open and flat).
    /// </summary>
    public readonly record struct Found(IReadOnlyList<Vector3> Points, bool Final, IReadOnlyList<float> Costs)
    {
        public static Found None => new([], false, []);

        /// <summary>
        /// Whether the way got to its target (or near enough), and whether the window's ground was all known (its collision read).
        /// </summary>
        public bool Reached { get; init; }
        public bool Whole { get; init; }
    }

    /// <summary>
    /// A thread's arrays for a search.
    /// </summary>
    internal sealed class Scratch
    {
        public readonly byte[] Ground = new byte[Side * Side], Type = new byte[Side * Side];
        public readonly float[] Height = new float[Side * Side];
        public float[]? Climb;
        public float Tilt;
        public readonly bool[] Road = new bool[Side * Side], Sheer = new bool[Side * Side];
        public readonly float[] Cost = new float[Side * Side], Near = new float[Side * Side], Run = new float[Side * Side], Dear = new float[Side * Side];
        public readonly int[] From = new int[Side * Side];
        public readonly PriorityQueue<int, float> Queue = new();
        /// <summary>
        /// <see cref="Run"/> and <see cref="From"/> of the cells by the way each is reached heading (<see cref="Round"/>; made when first needed).
        /// </summary>
        public float[]? RoundRun;
        public int[]? RoundFrom;
        public int X, Z;
        public float Need;
    }

    [ThreadStatic] static Scratch? s_scratch, s_lines;

    /// <summary>
    /// A window of the map round <paramref name="middle"/> filled as a search's (closed ground, the body's room, the climb and tilt rules, the
    /// closed patches), for straight lines read on the caller's thread (<see cref="Window.Free"/>): what a search would drive is what a line
    /// may cross. Valid until the thread's next window.
    /// </summary>
    public static Window Lines(GroundMap map, Vector2 middle, float halfWidth, float[]? climb, float? tilt, IReadOnlyList<Block> blocks)
    {
        var s = s_lines ??= new Scratch();
        (s.X, s.Z) = (GroundMap.CellOf(middle.X) - Side / 2, GroundMap.CellOf(middle.Y) - Side / 2);
        s.Need = (halfWidth + Margin) / GroundMap.Cell + 0.5f;
        var at = new Vector3(middle.X, 0, middle.Y);
        Fill(map, s, new Ask(at, Vector2.UnitY, at, false, null, halfWidth, 0, blocks) { Climb = climb, Tilt = tilt });
        return new Window(s);
    }

    /// <summary>
    /// A filled window (<see cref="Lines"/>).
    /// </summary>
    public readonly struct Window
    {
        readonly Scratch _s;

        internal Window(Scratch s) => _s = s;

        /// <summary>
        /// How far along <paramref name="dir"/> (a unit vector) from <paramref name="from"/> a straight line stays where a search may go, up to
        /// <paramref name="length"/> (units; the window's edge ends it), sampled as <see cref="Clear"/> does: room for the body, no closed patch,
        /// no tilt across it nor rise along it past the rules; from a start too near closed ground only while it gets no nearer. With the mean
        /// and the roughest ground cost on the way (1: open and flat; the roughest within <paramref name="rough"/>).
        /// </summary>
        public (float Free, float Cost, float Roughest) Free(Vector2 from, Vector2 dir, float length, float rough = float.MaxValue)
        {
            const int Base = 6;
            var s = _s;
            float step = GroundMap.Cell / 2, cost = 0, roughest = 1, near = s.Near[CellAt(s, from)];
            bool clear = near >= s.Need;
            int steps = (int)MathF.Ceiling(length / step), counted = 0;
            for (int i = 1; i <= steps; i++)
            {
                var p = from + dir * MathF.Min(i * step, length);
                int cx = GroundMap.CellOf(p.X) - s.X, cz = GroundMap.CellOf(p.Y) - s.Z;
                if (cx < 0 || cz < 0 || cx >= Side || cz >= Side) return ((i - 1) * step, counted > 0 ? cost / counted : 1, roughest);

                int cell = cz * Side + cx;
                bool blocked = float.IsPositiveInfinity(s.Cost[cell]) || (s.Near[cell] < s.Need && (clear || s.Near[cell] < near))
                    || s.Tilt < float.MaxValue && Across(s, cell, dir.X, dir.Y) > s.Tilt;
                if (!blocked && s.Climb is not null && i > 1)
                {
                    int back = Math.Max(0, i - Base);
                    float rise = s.Height[cell] - s.Height[CellAt(s, from + dir * (back * step))];
                    blocked = rise > 0 && rise / ((i - back) * step) > s.Climb[s.Type[cell]];
                }

                if (blocked) return ((i - 1) * step, counted > 0 ? cost / counted : 1, roughest);

                near = MathF.Max(near, s.Near[cell]);
                clear |= s.Near[cell] >= s.Need;
                float c = GroundCost(s, cell);
                (cost, counted) = (cost + c, counted + 1);
                if (i * step <= rough) roughest = MathF.Max(roughest, c);
            }

            return (length, counted > 0 ? cost / counted : 1, roughest);
        }
    }

    public static Found Find(GroundMap map, Ask ask)
    {
        var found = Look(map, ask);
        return found.Points.Count > 0 || found.Reached || !ask.InOneGo || !ask.OrAny ? found : Look(map, ask with { InOneGo = false });
    }

    static Found Look(GroundMap map, Ask ask)
    {
        var s = s_scratch ??= new Scratch();
        var from = Flat(ask.From);
        var way = Flat(ask.Target) - from;
        if (way.Length() > Reach) way *= Reach / way.Length();
        var middle = from + way * Lean;
        (s.X, s.Z) = (GroundMap.CellOf(middle.X) - Side / 2, GroundMap.CellOf(middle.Y) - Side / 2);
        s.Need = (ask.HalfWidth + Margin) / GroundMap.Cell + 0.5f;

        Fill(map, s, ask);
        bool whole = map.Known(s.X, s.Z, Side);
        int start = CellAt(s, from);

        // A start on closed ground (a slope past what the map takes, a spot closed for it) has no step a search takes: it gets off first
        // (Escape), and so does a start too near closed ground whose search finds nothing worth driving.
        var off = float.IsPositiveInfinity(s.Cost[start]) ? Escape(s, start) : null;
        var (cells, reached, worth) = Way(s, ask, off, start);
        if (!worth && off is null && s.Near[start] < s.Need && (off = Escape(s, start)) is not null) (cells, reached, worth) = Way(s, ask, off, start);

        bool final = ask.Final && reached;
        if (!worth || cells.Count < 2 && off is null) return Found.None with { Reached = reached, Whole = whole };

        int target = CellAt(s, Flat(ask.Target));
        var end = final && Roomy(s, target) ? ask.Target : (Vector3?)null;
        // A search that ended near the goal without reaching its cell: the goal is the way's last point only when the straight
        // leg to it is open (a goal with room behind a wall is not).
        if (end is not null && cells[^1] != target && !Clear(s, Point(s, cells[^1]), Flat(ask.Target), MathF.Max(s.Cost[cells[^1]], s.Cost[target])))
            end = null;
        if (off is null) return Smooth(map, s, ask, cells, ask.From, ask.Forward, end, final) with { Reached = reached, Whole = whole };

        var (points, costs) = Leave(map, s, off, ask.From);
        var on = Smooth(map, s, ask, cells, points[^1], Left(ask, off), end, final);
        return new Found([.. points, .. on.Points.Skip(1)], final, [.. costs, .. on.Costs.Skip(1)]) { Reached = reached, Whole = whole };
    }

    /// <summary>
    /// The search from <paramref name="start"/>, or from the end of the way <paramref name="off"/> closed ground there, to the ask's target, or to its
    /// other point when the target is out of reach and that one is worth more.
    /// </summary>
    static (List<int> Cells, bool Reached, bool Worth) Way(Scratch s, Ask ask, List<int>? off, int start)
    {
        start = off?[^1] ?? start;
        (List<int> Cells, bool Reached, bool Worth) To(Vector3 target) =>
            ask.InOneGo ? Round(s, start, CellAt(s, Flat(target)), Left(ask, off), ask.Turn) : Search(s, start, CellAt(s, Flat(target)));

        var (cells, reached, worth) = To(ask.Target);
        if (!reached && ask.Other is { } other)
        {
            var (otherCells, _, otherWorth) = To(other);
            if (otherWorth || !worth) (cells, worth) = (otherCells, otherWorth);
        }

        return (cells, reached, worth);
    }

    /// <summary>
    /// Where the vehicle heads at the end of its way <paramref name="off"/> closed ground (null: where it starts).
    /// </summary>
    static Vector2 Left(Ask ask, List<int>? off) =>
        off is { Count: > 1 } ? Vector2.Normalize(new Vector2(off[^1] % Side - off[^2] % Side, off[^1] / Side - off[^2] / Side)) : ask.Forward;

    #region The window

    /// <summary>
    /// The window's costs: the map's, the closed patches, the ground the vehicle cannot turn onto, each cell's distance to the nearest closed
    /// one, and the cost of keeping too near one.
    /// </summary>
    static void Fill(GroundMap map, Scratch s, Ask ask)
    {
        map.Read(s.X, s.Z, Side, s.Ground, s.Height, s.Type, s.Sheer);
        s.Climb = map.Feet is null ? ask.Climb : null;
        s.Tilt = ask.Tilt ?? float.MaxValue;
        for (int c = 0; c < s.Cost.Length; c++) s.Cost[c] = s.Ground[c] == GroundMap.Closed ? float.PositiveInfinity : s.Ground[c] / GroundMap.Unit;

        if (s.Climb is not null) Risk(s);
        if (ask.Roads is not null) Roads(s, ask.Roads);
        Array.Fill(s.Dear, 1f);
        foreach (var block in ask.Blocks) Close(s, block);
        for (int c = 0; c < s.Cost.Length; c++) s.Cost[c] *= s.Dear[c];
        if (ask.Turn > 0 && !ask.InOneGo) Turning(s, Flat(ask.From), ask.Forward, ask.Turn);
        Distances(s);

        float comfort = Comfort / GroundMap.Cell;
        for (int c = 0; c < s.Cost.Length; c++)
        {
            float past = s.Near[c] - s.Need;
            if (past >= 0 && past < comfort) s.Cost[c] *= 1 + (ComfortCost - 1) * (1 - past / comfort);
        }
    }

    /// <summary>
    /// Ground steeper than the vehicle drives up (its fall line's grade, from the cells either side) costs <see cref="ClimbLimits.RiskCost"/>
    /// times more whichever way it is crossed.
    /// </summary>
    static void Risk(Scratch s)
    {
        for (int z = 1; z < Side - 1; z++)
        {
            for (int x = 1; x < Side - 1; x++)
            {
                int c = z * Side + x;
                float alongX = (s.Height[c + 1] - s.Height[c - 1]) / (2 * GroundMap.Cell), alongZ = (s.Height[c + Side] - s.Height[c - Side]) / (2 * GroundMap.Cell);
                float limit = s.Climb![s.Type[c]];
                if (alongX * alongX + alongZ * alongZ > limit * limit) s.Cost[c] *= ClimbLimits.RiskCost;

                s.Cost[c] *= ClimbLimits.Bog(limit);
            }
        }
    }

    /// <summary>
    /// Ground off the roads costs <see cref="RoadCells.OffRoad"/> times more, when the window holds a road.
    /// </summary>
    static void Roads(Scratch s, Meitou.Simulation.Towns.RoadNetwork roads)
    {
        Array.Clear(s.Road);
        int reach = (int)(RoadCells.HalfWidth / GroundMap.Cell);
        var middle = new Vector2((s.X + Side / 2) * GroundMap.Cell, (s.Z + Side / 2) * GroundMap.Cell);
        bool any = RoadCells.Visit(roads, middle, Side * GroundMap.Cell, GroundMap.Cell, p =>
        {
            int cx = GroundMap.CellOf(p.X) - s.X, cz = GroundMap.CellOf(p.Y) - s.Z;
            for (int z = Math.Max(0, cz - reach); z <= Math.Min(Side - 1, cz + reach); z++)
                for (int x = Math.Max(0, cx - reach); x <= Math.Min(Side - 1, cx + reach); x++) s.Road[z * Side + x] = true;
        });
        if (!any) return;

        for (int c = 0; c < s.Cost.Length; c++)
            if (!s.Road[c]) s.Cost[c] *= RoadCells.OffRoad;
    }

    static void Close(Scratch s, Block block)
    {
        int x0 = Math.Max(0, GroundMap.CellOf(block.At.X - block.Radius) - s.X), x1 = Math.Min(Side - 1, GroundMap.CellOf(block.At.X + block.Radius) - s.X);
        int z0 = Math.Max(0, GroundMap.CellOf(block.At.Y - block.Radius) - s.Z), z1 = Math.Min(Side - 1, GroundMap.CellOf(block.At.Y + block.Radius) - s.Z);
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
                if (Vector2.DistanceSquared(Point(s, z * Side + x), block.At) <= block.Radius * block.Radius)
                {
                    int c = z * Side + x;
                    if (block.Cost > 1) s.Dear[c] = MathF.Max(s.Dear[c], block.Cost);
                    else (s.Cost[c], s.Sheer[c]) = (float.PositiveInfinity, false);
                }
    }

    /// <summary>
    /// Raises the cost of the ground a vehicle heading <paramref name="forward"/> cannot turn onto: inside its two turning circles, and close
    /// behind it.
    /// </summary>
    static void Turning(Scratch s, Vector2 at, Vector2 forward, float radius)
    {
        var side = new Vector2(forward.Y, -forward.X);
        float reach = 2 * radius;
        int x0 = Math.Max(0, GroundMap.CellOf(at.X - reach) - s.X), x1 = Math.Min(Side - 1, GroundMap.CellOf(at.X + reach) - s.X);
        int z0 = Math.Max(0, GroundMap.CellOf(at.Y - reach) - s.Z), z1 = Math.Min(Side - 1, GroundMap.CellOf(at.Y + reach) - s.Z);
        for (int z = z0; z <= z1; z++)
        {
            for (int x = x0; x <= x1; x++)
            {
                var to = Point(s, z * Side + x) - at;
                float along = Vector2.Dot(to, forward), across = MathF.Abs(Vector2.Dot(to, side)) - radius;
                bool circle = across * across + along * along < CircleShare * radius * radius;
                bool behind = along < -GroundMap.Cell && to.LengthSquared() < BehindReachSquared * radius * radius;
                if (circle || behind) s.Cost[z * Side + x] *= TurnCost;
            }
        }
    }

    /// <summary>
    /// Each cell's distance to the nearest closed one but the sheer (cells; two chamfer passes).
    /// </summary>
    static void Distances(Scratch s)
    {
        const float Far = 1e6f, Diagonal = 1.4142135f;
        var near = s.Near;
        for (int c = 0; c < near.Length; c++) near[c] = float.IsPositiveInfinity(s.Cost[c]) && !s.Sheer[c] ? 0 : Far;

        for (int z = 0; z < Side; z++)
        {
            for (int x = 0; x < Side; x++)
            {
                int c = z * Side + x;
                float d = near[c];
                if (x > 0) d = MathF.Min(d, near[c - 1] + 1);
                if (z > 0) d = MathF.Min(d, near[c - Side] + 1);
                if (x > 0 && z > 0) d = MathF.Min(d, near[c - Side - 1] + Diagonal);
                if (x < Side - 1 && z > 0) d = MathF.Min(d, near[c - Side + 1] + Diagonal);
                near[c] = d;
            }
        }

        for (int z = Side - 1; z >= 0; z--)
        {
            for (int x = Side - 1; x >= 0; x--)
            {
                int c = z * Side + x;
                float d = near[c];
                if (x < Side - 1) d = MathF.Min(d, near[c + 1] + 1);
                if (z < Side - 1) d = MathF.Min(d, near[c + Side] + 1);
                if (x < Side - 1 && z < Side - 1) d = MathF.Min(d, near[c + Side + 1] + Diagonal);
                if (x > 0 && z < Side - 1) d = MathF.Min(d, near[c + Side - 1] + Diagonal);
                near[c] = d;
            }
        }
    }

    /// <summary>
    /// Whether the body has its room round <paramref name="cell"/>.
    /// </summary>
    static bool Roomy(Scratch s, int cell) => s.Near[cell] >= s.Need && !s.Sheer[cell];

    /// <summary>
    /// The window's cell holding a point (clamped into it).
    /// </summary>
    static int CellAt(Scratch s, Vector2 p) =>
        Math.Clamp(GroundMap.CellOf(p.Y) - s.Z, 0, Side - 1) * Side + Math.Clamp(GroundMap.CellOf(p.X) - s.X, 0, Side - 1);

    static Vector2 Point(Scratch s, int cell) => new((s.X + cell % Side + 0.5f) * GroundMap.Cell, (s.Z + cell / Side + 0.5f) * GroundMap.Cell);

    #endregion

    #region The search

    /// <summary>
    /// A* from <paramref name="start"/> to <paramref name="target"/> (a closed one: the open cell nearest it): the cells of the way there, or to
    /// the cell reached nearest it; whether it got there (or near enough), and whether the way is worth driving (it got there, or at least
    /// <see cref="Gain"/> cells nearer).
    /// </summary>
    static (List<int> Cells, bool Reached, bool Worth) Search(Scratch s, int start, int target)
    {
        int goal = Roomy(s, target) ? target : Nearest(s, target) ?? -1;
        int toward = goal >= 0 ? goal : target, best = start;
        Array.Fill(s.Run, float.MaxValue);
        s.Queue.Clear();
        s.Run[start] = 0;
        s.From[start] = -1;
        s.Queue.Enqueue(start, Heuristic(start, toward));
        while (s.Queue.TryDequeue(out int cell, out float priority))
        {
            if (cell == goal) return (Trace(s, goal), true, true);
            if (priority > s.Run[cell] + Heuristic(cell, toward) + StaleSlack) continue;   // an older entry of a cell reached cheaper since
            if (Heuristic(cell, toward) < Heuristic(best, toward)) best = cell;

            Expand(s, cell, toward);
        }

        float left = Heuristic(best, target);
        return (Trace(s, best), left <= NearEnough && best != start, Heuristic(start, target) - left >= Gain);
    }

    /// <summary>
    /// One cell's neighbours offered to the search.
    /// </summary>
    static void Expand(Scratch s, int cell, int toward)
    {
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                float step = (dx | dz) == 0 ? float.PositiveInfinity : Step(s, cell, dx, dz);
                if (float.IsPositiveInfinity(step)) continue;

                int next = cell + dz * Side + dx;
                float run = s.Run[cell] + step;
                if (!(run < s.Run[next])) continue;

                (s.Run[next], s.From[next]) = (run, cell);
                s.Queue.Enqueue(next, run + Heuristic(next, toward));
            }
        }
    }

    /// <summary>
    /// What the step from <paramref name="cell"/> to its neighbour by (<paramref name="dx"/>, <paramref name="dz"/>) costs (infinite: it is not taken): to an
    /// open one far enough from the closed ones, or, from a cell too near them (the vehicle stands by a wall), one no nearer them; a diagonal only
    /// between two sides that are not closed.
    /// </summary>
    static float Step(Scratch s, int cell, int dx, int dz)
    {
        int cx = cell % Side, cz = cell / Side, x = cx + dx, z = cz + dz;
        if (x < 0 || z < 0 || x >= Side || z >= Side) return float.PositiveInfinity;

        int next = z * Side + x;
        float cost = s.Cost[next];
        if (float.IsPositiveInfinity(cost)) return cost;
        if (s.Near[next] < s.Need)
        {
            if (!(s.Near[cell] < s.Need) || s.Near[next] < s.Near[cell]) return float.PositiveInfinity;

            cost *= EscapeCost;
        }

        if (dx != 0 && dz != 0 && (float.IsPositiveInfinity(s.Cost[cz * Side + x]) || float.IsPositiveInfinity(s.Cost[z * Side + cx]))) return float.PositiveInfinity;
        if (s.Climb is not null && (cost *= Climb(s, cx, cz, dx, dz)) == float.PositiveInfinity) return cost;
        if (s.Tilt < float.MaxValue && Across(s, next, dx, dz) > s.Tilt) return float.PositiveInfinity;

        return cost * (dx != 0 && dz != 0 ? DiagonalStep : 1);
    }

    /// <summary>
    /// What the step from cell (<paramref name="cx"/>, <paramref name="cz"/>) by (<paramref name="dx"/>, <paramref name="dz"/>) costs more
    /// for the ground's rise that way (<see cref="ClimbLimits.Cost"/>; infinite: too steep to drive up), measured from the cell behind to
    /// the cell past it (about a wheelbase: a bump of one cell is no grade).
    /// </summary>
    static float Climb(Scratch s, int cx, int cz, int dx, int dz)
    {
        int x = cx + dx, z = cz + dz;
        var (fromX, fromZ, toX, toZ) = (cx - dx, cz - dz, x + dx, z + dz);
        if (fromX < 0 || fromZ < 0 || fromX >= Side || fromZ >= Side) (fromX, fromZ) = (cx, cz);
        if (toX < 0 || toZ < 0 || toX >= Side || toZ >= Side) (toX, toZ) = (x, z);

        float run = MathF.Sqrt((toX - fromX) * (toX - fromX) + (toZ - fromZ) * (toZ - fromZ)) * GroundMap.Cell;
        float grade = (s.Height[toZ * Side + toX] - s.Height[fromZ * Side + fromX]) / run;
        return grade <= 0 ? 1 : ClimbLimits.Cost(grade, s.Climb![s.Type[z * Side + x]]);
    }

    /// <summary>
    /// How steep the ground at <paramref name="cell"/> leans across the way (<paramref name="dx"/>, <paramref name="dz"/>) (rise over run, from
    /// the cells either side as <see cref="Risk"/> measures its fall line, on the window's edge the cell inside).
    /// </summary>
    static float Across(Scratch s, int cell, float dx, float dz)
    {
        int x = cell % Side, z = cell / Side;
        int x0 = Math.Max(x - 1, 0), x1 = Math.Min(x + 1, Side - 1), z0 = Math.Max(z - 1, 0), z1 = Math.Min(z + 1, Side - 1);
        float alongX = (s.Height[z * Side + x1] - s.Height[z * Side + x0]) / ((x1 - x0) * GroundMap.Cell);
        float alongZ = (s.Height[z1 * Side + x] - s.Height[z0 * Side + x]) / ((z1 - z0) * GroundMap.Cell);
        return MathF.Abs(alongX * dz - alongZ * dx) / MathF.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>
    /// The way off closed ground from <paramref name="start"/>: the cheapest cells to the nearest open one far enough from the closed ones,
    /// within <see cref="EscapeReach"/> cells, each step costing more for the rise along it, for a fall steeper than a slope,
    /// for the lean across it, more again on closed ground and far more through a closed patch (a body); so it goes down the fall line
    /// off a slope it stands on, the shortest way off ground it can't take, and never up. Null: none within reach.
    /// </summary>
    static List<int>? Escape(Scratch s, int start)
    {
        int sx = start % Side, sz = start / Side;
        Array.Fill(s.Run, float.MaxValue);
        s.Queue.Clear();
        (s.Run[start], s.From[start]) = (0, -1);
        s.Queue.Enqueue(start, 0);
        while (s.Queue.TryDequeue(out int cell, out float run))
        {
            if (run > s.Run[cell] + StaleSlack) continue;
            if (cell != start && !float.IsPositiveInfinity(s.Cost[cell]) && s.Near[cell] >= s.Need) return Trace(s, cell);

            int cx = cell % Side, cz = cell / Side;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if ((dx | dz) == 0 || x < 0 || z < 0 || x >= Side || z >= Side || Math.Abs(x - sx) > EscapeReach || Math.Abs(z - sz) > EscapeReach) continue;

                    int next = z * Side + x;
                    float step = dx != 0 && dz != 0 ? DiagonalStep : 1;
                    float rise = (s.Height[next] - s.Height[cell]) / (step * GroundMap.Cell);
                    float toll = 1 + EscapeUp * MathF.Max(0, rise) + EscapeDrop * MathF.Max(0, -rise - EscapeFall) + EscapeSide * Across(s, next, dx, dz);
                    if (s.Ground[next] == GroundMap.Closed) toll *= EscapeClosed;
                    else if (float.IsPositiveInfinity(s.Cost[next])) toll *= EscapeBody;

                    float reached = run + toll * step;
                    if (!(reached < s.Run[next])) continue;

                    (s.Run[next], s.From[next]) = (reached, cell);
                    s.Queue.Enqueue(next, reached);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The way off closed ground (<see cref="Escape"/>) as points from <paramref name="start"/>, every <see cref="EscapeStride"/> cells and its
    /// last, each at the ground cost of a crawl (<see cref="EscapeGround"/>).
    /// </summary>
    static (List<Vector3> Points, List<float> Costs) Leave(GroundMap map, Scratch s, List<int> cells, Vector3 start)
    {
        var points = new List<Vector3> { start };
        var costs = new List<float> { 1 };
        for (int k = EscapeStride; k < cells.Count + EscapeStride - 1; k += EscapeStride)
        {
            var p = Point(s, cells[Math.Min(k, cells.Count - 1)]);
            points.Add(new Vector3(p.X, map.Height(p.X, p.Y), p.Y));
            costs.Add(EscapeGround);
        }

        return (points, costs);
    }

    /// <summary>
    /// The open cell far enough from the closed ones nearest <paramref name="cell"/> within <see cref="TargetReach"/> cells, or null.
    /// </summary>
    static int? Nearest(Scratch s, int cell)
    {
        int cx = cell % Side, cz = cell / Side;
        int? best = null;
        float bestD = float.MaxValue;
        for (int dz = -TargetReach; dz <= TargetReach; dz++)
        {
            for (int dx = -TargetReach; dx <= TargetReach; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if (x < 0 || z < 0 || x >= Side || z >= Side || !Roomy(s, z * Side + x)) continue;
                if (dx * dx + dz * dz < bestD) (best, bestD) = (z * Side + x, dx * dx + dz * dz);
            }
        }

        return best;
    }

    /// <summary>
    /// The octile distance between two cells.
    /// </summary>
    static float Heuristic(int a, int b)
    {
        int dx = Math.Abs(a % Side - b % Side), dz = Math.Abs(a / Side - b / Side);
        return Math.Max(dx, dz) + 0.41421356f * Math.Min(dx, dz);
    }

    static List<int> Trace(Scratch s, int end)
    {
        var cells = new List<int>();
        for (int c = end; c >= 0; c = s.From[c]) cells.Add(c);

        cells.Reverse();
        return cells;
    }

    #endregion

    #region Smoothing

    /// <summary>
    /// The way's points: from the vehicle, each next point the farthest cell a straight line reaches over ground no worse than the cells it
    /// skips; then <paramref name="end"/> itself when given. Each with the worst ground cost on the way to it (the map's: slope and water, not
    /// the search's own room and turning penalties, which only steer the way; the driver slows by this one).
    /// </summary>
    static Found Smooth(GroundMap map, Scratch s, Ask ask, List<int> cells, Vector3 start, Vector2 forward, Vector3? end, bool final)
    {
        if (ask.InOneGo) return Eased(map, s, cells, start, forward, ask.Turn, end, final);

        var points = new List<Vector3> { start };
        var costs = new List<float> { 1 };
        int at = 0;
        while (at < cells.Count - 1)
        {
            int far = at + 1;
            float worst = MathF.Max(s.Cost[cells[at]], s.Cost[cells[at + 1]]);
            float ground = MathF.Max(GroundCost(s, cells[at]), GroundCost(s, cells[at + 1])), kept = ground;
            for (int k = at + 2; k < cells.Count && k <= far + SkipTries; k++)
            {
                worst = MathF.Max(worst, s.Cost[cells[k]]);
                ground = MathF.Max(ground, GroundCost(s, cells[k]));
                if (Clear(s, Point(s, cells[at]), Point(s, cells[k]), worst)) (far, kept) = (k, ground);
            }

            var p = Point(s, cells[far]);
            points.Add(new Vector3(p.X, map.Height(p.X, p.Y), p.Y));
            costs.Add(kept);
            at = far;
        }

        if (end is { } last)
        {
            points.Add(last);
            costs.Add(costs[^1]);
        }

        return new Found(points, final, costs);
    }

    /// <summary>
    /// A cell's ground cost from the map (1: open and flat).
    /// </summary>
    static float GroundCost(Scratch s, int cell) => s.Ground[cell] == GroundMap.Closed ? 1 : MathF.Max(1, s.Ground[cell] / GroundMap.Unit);

    /// <summary>
    /// Whether the straight line between two points crosses only cells far enough from the closed ones that cost no more than
    /// <paramref name="worst"/> (sampled every half cell).
    /// </summary>
    static bool Clear(Scratch s, Vector2 a, Vector2 b, float worst)
    {
        // The line's rise is measured over this many samples (three cells), as a step's is (Climb).
        const int Base = 6;
        float length = Vector2.Distance(a, b);
        int steps = (int)MathF.Ceiling(length / (GroundMap.Cell / 2));
        for (int i = 1; i < steps; i++)
        {
            int cell = CellAt(s, Vector2.Lerp(a, b, i / (float)steps));
            if (s.Near[cell] < s.Need || s.Cost[cell] > worst * WorseTolerance) return false;
            if (s.Tilt < float.MaxValue && Across(s, cell, b.X - a.X, b.Y - a.Y) > s.Tilt) return false;
            if (s.Climb is null) continue;

            int back = Math.Max(0, i - Base);
            float rise = s.Height[cell] - s.Height[CellAt(s, Vector2.Lerp(a, b, back / (float)steps))];
            if (rise > 0 && rise / ((i - back) * length / steps) > s.Climb[s.Type[cell]]) return false;
        }

        return true;
    }

    #endregion
}
