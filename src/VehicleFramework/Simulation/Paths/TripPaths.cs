using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation.Towns;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A ground vehicle's way across the world: A* over the terrain in cells of <see cref="Cell"/> units, from the
/// vehicle to its goal however far, over as much of the world as it takes (it widens by itself: the cells are worked out as the search
/// reaches them, up to <see cref="MaxExpansions"/>). A cell costs more the more of it is steeper than the vehicle drives up, is closed
/// where most of it is cliff or deep water, is not entered where the ground rises into it more than the vehicle climbs, and costs less on
/// a road. A walker's costs by what its feet take (<see cref="WalkerFooting"/>), the same whichever way it goes. It gives the far searches
/// (<see cref="CoarsePaths"/>) the points to head for: the navmesh's way is one for people, up slopes no car takes. Safe on any thread.
/// </summary>
internal static class TripPaths
{
    /// <summary>
    /// A cell's edge (units), and the squares along it its steepness is sampled in.
    /// </summary>
    public const float Cell = 200;
    const int Sub = 4;
    /// <summary>
    /// The cells a search works out at most, how much the straight distance left counts for more than the way so far (a search that
    /// leans toward the goal reaches it sooner, by a way at most that much longer than the best), what a cell all too steep to drive up
    /// costs more, the share of cliff and deep water that closes a cell, and the steepest ground any vehicle takes (rise over run).
    /// </summary>
    const int MaxExpansions = 4_000_000;
    const float Lean = 1.2f, HardCost = 8, ClosedShare = 0.7f, Steep = 0.577f;
    /// <summary>
    /// What a cell another candidate's way took costs more (<see cref="Find"/>'s <c>taken</c>): the candidates of one plan go different
    /// ways where the ground offers any.
    /// </summary>
    const float TakenCost = 3;
    /// <summary>
    /// How many cells apart a search tells where it is at (<see cref="Find"/>'s <c>probe</c>).
    /// </summary>
    const int ProbeEvery = 600;
    /// <summary>
    /// A square's steepness as kept: rise over run times this, in a byte.
    /// </summary>
    const float Scale = 200;
    /// <summary>
    /// The steepest value a square's steepness takes as kept (255 marks deep water).
    /// </summary>
    const float MaxSlope = 254;
    /// <summary>
    /// A search looks at its <c>cancelled</c> every this many cells plus one (a power of two minus one, for a mask).
    /// </summary>
    const int CancelPollMask = 4095;

    /// <summary>
    /// A cell: its middle's height, its ground type there (as steep as its squares are on average), and its squares' steepness
    /// (<see cref="Scale"/>; 255: deep water).
    /// </summary>
    public readonly record struct Info(float Height, byte Type, ulong SlopesLow, ulong SlopesHigh)
    {
        /// <summary>
        /// How many of the squares are steeper than <paramref name="grade"/> (rise over run).
        /// </summary>
        public int Steeper(float grade)
        {
            byte limit = (byte)MathF.Min(MaxSlope, grade * Scale);
            int count = 0;
            for (int k = 0; k < 8; k++)
            {
                if ((byte)(SlopesLow >> (8 * k)) > limit) count++;
                if ((byte)(SlopesHigh >> (8 * k)) > limit) count++;
            }

            return count;
        }
    }

    /// <summary>
    /// What a cell costs a walker's <paramref name="feet"/>: the mean of its squares', <see cref="HardCost"/> more one steeper than they take;
    /// infinite where most are.
    /// </summary>
    static float Trodden(in Info info, WalkerFooting feet)
    {
        const int Squares = Sub * Sub;
        float limit = feet[(GroundType)info.Type], sum = 0;
        int sheer = 0;
        for (int k = 0; k < Squares; k++)
        {
            byte kept = (byte)((k < 8 ? info.SlopesLow : info.SlopesHigh) >> (8 * (k & 7)));
            float share = kept == 255 ? float.PositiveInfinity : kept / Scale / limit;
            if (share > 1) sheer++;
            sum += share > 1 ? 1 + HardCost : feet.Cost(share);
        }

        return sheer >= ClosedShare * Squares ? float.PositiveInfinity : sum / Squares;
    }

    /// <summary>
    /// The world's cells, worked out as they are asked for and kept (the terrain does not change), and the cells its roads cross.
    /// </summary>
    public sealed class Map(FullTerrain terrain, GroundKinds? types, RoadNetwork? roads, float deep = GroundMap.Deep)
    {
        readonly ConcurrentDictionary<(int X, int Z), Info> _cells = new();
        readonly Lazy<HashSet<(int X, int Z)>> _roads = new(() => RoadCellsOf(roads));

        /// <summary>
        /// Whether a road crosses cell (<paramref name="x"/>, <paramref name="z"/>), and whether the level has roads at all.
        /// </summary>
        public bool OnRoad(int x, int z) => _roads.Value.Contains((x, z));
        public bool HasRoads => _roads.Value.Count > 0;

        /// <summary>
        /// Cell (<paramref name="x"/>, <paramref name="z"/>); kept once the terrain's maps gave its ground type.
        /// </summary>
        public Info At(int x, int z)
        {
            if (_cells.TryGetValue((x, z), out var known)) return known;

            Span<float> heights = stackalloc float[(Sub + 1) * (Sub + 1)];
            float step = Cell / Sub, x0 = x * Cell, z0 = z * Cell;
            for (int k = 0; k <= Sub; k++)
                for (int i = 0; i <= Sub; i++) heights[k * (Sub + 1) + i] = terrain.RoughHeightAt(x0 + i * step, z0 + k * step);

            ulong low = 0, high = 0;
            float slopes = 0;
            for (int k = 0; k < Sub; k++)
            {
                for (int i = 0; i < Sub; i++)
                {
                    int c = k * (Sub + 1) + i;
                    float a = heights[c], b = heights[c + 1], d = heights[c + Sub + 1], e = heights[c + Sub + 2];
                    float rise = MathF.Max(MathF.Max(MathF.Abs(b - a), MathF.Abs(e - d)), MathF.Max(MathF.Abs(d - a), MathF.Abs(e - b)));
                    slopes += rise / step;
                    bool drowned = WorldWater.Height - (a + b + d + e) / 4 > deep;
                    ulong slope = drowned ? 255UL : (ulong)MathF.Min(MaxSlope, rise / step * Scale);
                    int square = k * Sub + i;
                    if (square < 8) low |= slope << (8 * square);
                    else high |= slope << (8 * (square - 8));
                }
            }

            float middle = heights[Sub / 2 * (Sub + 1) + Sub / 2];
            var type = middle < WorldWater.Height ? GroundType.Water : types is null ? GroundType.Dirt : types.At(x0 + Cell / 2, z0 + Cell / 2, slopes / (Sub * Sub));
            var info = new Info(middle, (byte)type, low, high);
            _cells[(x, z)] = info;
            return info;
        }

        static HashSet<(int X, int Z)> RoadCellsOf(RoadNetwork? roads)
        {
            var cells = new HashSet<(int X, int Z)>();
            for (int road = 0; roads is not null && road < roads.Count; road++)
            {
                var points = roads.PointsOf(road);
                for (int k = 0; k + 1 < points.Length; k++)
                {
                    int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(points[k], points[k + 1]) / (Cell / 2)));
                    for (int i = 0; i <= steps; i++)
                    {
                        var p = Vector2.Lerp(points[k], points[k + 1], i / (float)steps);
                        cells.Add(((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell)));
                    }
                }
            }

            return cells;
        }
    }

    /// <summary>
    /// A search's answer: the way's points from the vehicle on (the cells' middles, then the goal when it got there), whether it got
    /// there, and the cells it worked out.
    /// </summary>
    public readonly record struct Found(List<Vector3> Points, bool Reached, int Expanded);

    /// <summary>
    /// The way from <paramref name="from"/> to <paramref name="goal"/> for a vehicle that drives up <paramref name="climb"/> (rise over
    /// run by ground type), or a walker with these <paramref name="feet"/>, the round patches of <paramref name="closed"/> shut; to the cell
    /// reached nearest the goal when none leads there. Given up (empty) once <paramref name="cancelled"/>.
    /// </summary>
    public static Found Find(Map map, Vector3 from, Vector3 goal, float[] climb, IReadOnlyList<(Vector2 At, float Radius)> closed, Func<bool> cancelled,
        IReadOnlySet<(int X, int Z)>? taken = null, int most = MaxExpansions, Action<List<Vector3>>? probe = null, WalkerFooting? feet = null)
    {
        var start = CellOf(from);
        var end = CellOf(goal);
        var run = new Dictionary<(int X, int Z), float> { [start] = 0 };
        var came = new Dictionary<(int X, int Z), (int X, int Z)>();
        var done = new HashSet<(int X, int Z)>();
        var queue = new PriorityQueue<(int X, int Z), float>();
        queue.Enqueue(start, 0);
        var best = start;
        float bestLeft = Left(start, end);
        bool roads = map.HasRoads;
        int expanded = 0;
        while (queue.TryDequeue(out var cell, out _))
        {
            if (cell == end) return new Found(Trace(map, came, cell, from, goal), true, expanded);
            if (!done.Add(cell)) continue;
            if (++expanded > most || (expanded & CancelPollMask) == 0 && cancelled()) break;

            float left = Left(cell, end);
            if (left < bestLeft) (best, bestLeft) = (cell, left);

            // Where the search is at, for the map: the way to the cell it works out now.
            if (probe is not null && expanded % ProbeEvery == 0) probe(Trace(map, came, cell, from, null));

            var here = map.At(cell.X, cell.Z);
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if ((dx | dz) == 0) continue;

                    var next = (X: cell.X + dx, Z: cell.Z + dz);
                    if (done.Contains(next)) continue;

                    float cost = Cost(map, here, next, dx != 0 && dz != 0, climb, closed, roads, feet, next == end);
                    if (float.IsPositiveInfinity(cost)) continue;
                    if (taken is not null && taken.Contains(next)) cost *= TakenCost;

                    float to = run[cell] + cost;
                    if (run.TryGetValue(next, out float known) && known <= to) continue;

                    (run[next], came[next]) = (to, cell);
                    queue.Enqueue(next, to + Lean * Left(next, end));
                }
            }
        }

        return cancelled() ? new Found([], false, expanded) : new Found(Trace(map, came, best, from, null), false, expanded);
    }

    /// <summary>
    /// How much open ground round a walker's goal is looked through for the walker before the goal counts as not shut in (cells: a mountain's top).
    /// </summary>
    const int ShutCells = 20_000;

    /// <summary>
    /// Whether ground too steep for a walker's <paramref name="feet"/> shuts <paramref name="goal"/> in, away from <paramref name="from"/>. Its
    /// cells are open or closed whichever way it goes, so the ground round the goal tells; a search from the other side looked through all the
    /// world for a way first (half a minute).
    /// </summary>
    public static bool Shut(Map map, Vector3 from, Vector3 goal, float[] climb, WalkerFooting feet)
    {
        var start = CellOf(from);
        var end = CellOf(goal);
        var seen = new HashSet<(int X, int Z)> { end };
        var queue = new Queue<(int X, int Z)>([end]);
        while (queue.TryDequeue(out var cell))
        {
            if (cell == start || seen.Count > ShutCells) return false;

            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    var next = (X: cell.X + dx, Z: cell.Z + dz);
                    if (seen.Contains(next)) continue;

                    // The goal is entered however steep the ground is there (Cost), so it is left as well.
                    var here = cell == end ? map.At(next.X, next.Z) : map.At(cell.X, cell.Z);
                    if (float.IsPositiveInfinity(Cost(map, here, next, dx != 0 && dz != 0, climb, [], false, feet, next == start))) continue;

                    seen.Add(next);
                    queue.Enqueue(next);
                }
            }
        }

        return true;
    }

    /// <summary>
    /// What the step into <paramref name="next"/> costs from the cell <paramref name="here"/> (infinite: not taken). A walker's goal
    /// (<paramref name="last"/>) is entered however steep the ground round it is: the near searches find its feet the way there.
    /// </summary>
    static float Cost(Map map, Info here, (int X, int Z) next, bool diagonal, float[] climb, IReadOnlyList<(Vector2 At, float Radius)> closed, bool roads,
        WalkerFooting? feet, bool last)
    {
        var info = map.At(next.X, next.Z);
        const float Squares = Sub * Sub;
        if (feet is null && info.Steeper(Steep) / Squares >= ClosedShare) return float.PositiveInfinity;

        float limit = climb[info.Type], length = diagonal ? 1.4142135f : 1, grade = (info.Height - here.Height) / (Cell * length);
        float uphill = feet is null ? ClimbLimits.Cost(grade, limit) : last ? 1 + HardCost : MathF.Abs(grade) > limit ? float.PositiveInfinity : Trodden(info, feet);
        if (float.IsPositiveInfinity(uphill)) return float.PositiveInfinity;

        var middle = new Vector2((next.X + 0.5f) * Cell, (next.Z + 0.5f) * Cell);
        foreach (var (at, radius) in closed)
            if (Vector2.DistanceSquared(middle, at) <= radius * radius) return float.PositiveInfinity;

        float cost = feet is null ? (1 + HardCost * info.Steeper(limit) / Squares) * uphill * ClimbLimits.Bog(limit) : uphill;
        if (roads && !map.OnRoad(next.X, next.Z)) cost *= RoadCells.OffRoad;

        return cost * length;
    }

    /// <summary>
    /// The points from <paramref name="from"/> through the cells' middles to <paramref name="cell"/>, then <paramref name="goal"/>.
    /// </summary>
    static List<Vector3> Trace(Map map, Dictionary<(int X, int Z), (int X, int Z)> came, (int X, int Z) cell, Vector3 from, Vector3? goal)
    {
        var points = new List<Vector3>();
        if (goal is { } last) points.Add(last);

        for (var c = cell; came.ContainsKey(c); c = came[c])
            points.Add(new Vector3((c.X + 0.5f) * Cell, map.At(c.X, c.Z).Height, (c.Z + 0.5f) * Cell));

        points.Add(from);
        points.Reverse();
        return points;
    }

    internal static (int X, int Z) CellOf(Vector3 p) => ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Z / Cell));

    /// <summary>
    /// The straight distance between two cells (cells).
    /// </summary>
    static float Left((int X, int Z) a, (int X, int Z) b) => MathF.Sqrt((a.X - b.X) * (float)(a.X - b.X) + (a.Z - b.Z) * (float)(a.Z - b.Z));
}
