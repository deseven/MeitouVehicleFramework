using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The spot a plan really heads for: the goal as it was given when the vehicle (its whole convoy) fits there on
/// ground it can stand on, else the nearest spot round it where it does. A goal set on the map lands on a mountain top, in a rock or in
/// a lake as often as not, and the plan then had nowhere to end. Nor does it end under another vehicle's body or on another's spot
/// (<see cref="RoutePlanner.Ask.Taken"/>). A walker stands on any slope its map leaves open and needs room only from what stands there. A vehicle
/// that draws water, sent to the water, goes where it can (<see cref="Shore"/>). Whether the spot can be reached is the plan's to find out.
/// </summary>
internal static class GoalFit
{
    /// <summary>
    /// How far round the goal a spot is looked for (cells of the fine map, one after the other as long as none is found), and the ground
    /// cost past which ground is not even enough to stand on.
    /// </summary>
    static readonly int[] Reaches = [40, 100, 200, 320];
    const float MostCost = 3;

    /// <summary>
    /// The spot nearest <paramref name="goal"/> with <paramref name="room"/> units of even, open ground round it that the vehicle
    /// drives up (<paramref name="climb"/>, by ground type), outside <paramref name="blocks"/>; the goal itself when none is found.
    /// <paramref name="from"/>: where the vehicle stands.
    /// </summary>
    public static Vector3 Find(GroundMap map, Vector3 goal, float room, float[] climb, IReadOnlyList<GroundPaths.Block>? blocks = null, Vector3? from = null)
    {
        float need = room / GroundMap.Cell + 0.5f;
        foreach (int reach in Reaches)
        {
            int side = 2 * reach + 1, x0 = GroundMap.CellOf(goal.X) - reach, z0 = GroundMap.CellOf(goal.Z) - reach;
            var costs = new byte[side * side];
            var heights = new float[side * side];
            var types = new byte[side * side];
            var sheer = new bool[side * side];
            map.Read(x0, z0, side, costs, heights, types, sheer);
            // One that wades (a walker) stands in the water its map leaves open.
            var clear = Clearance(costs, heights, types, side, map.Feet is null ? climb : null, sheer, map.Depth > GroundMap.Deep, Blocked(blocks, x0, z0, side));
            var led = map.Feet is null ? null : Led([.. costs.Select(c => c != GroundMap.Closed)], side, 0, from is { } start ? (GroundMap.CellOf(start.X) - x0, GroundMap.CellOf(start.Z) - z0) : null);

            // The fitting cell nearest the middle.
            int best = -1;
            float bestDistance = float.MaxValue;
            for (int z = 0; z < side; z++)
            {
                for (int x = 0; x < side; x++)
                {
                    float distance = (x - reach) * (x - reach) + (z - reach) * (z - reach);
                    int cell = z * side + x;
                    if (clear[cell] >= need && !sheer[cell] && led?[cell] != false && distance < bestDistance) (best, bestDistance) = (cell, distance);
                }
            }

            if (best < 0) continue;
            if (bestDistance < 1) return goal;

            float wx = (x0 + best % side + 0.5f) * GroundMap.Cell, wz = (z0 + best / side + 0.5f) * GroundMap.Cell;
            return new Vector3(wx, heights[best], wz);
        }

        return goal;
    }

    /// <summary>
    /// How near the spot its front stops at the water deep enough for a vehicle that draws lies (units): it reaches
    /// <see cref="VehicleWater.Reach"/> past itself, and does not stop on the spot.
    /// </summary>
    const float DrawsWithin = 5;
    /// <summary>
    /// The places looked at along a cell's side for the spot: a steep bank has the depths for it within less than a cell.
    /// </summary>
    const int CellParts = 4;

    /// <summary>
    /// Where a vehicle that draws water, sent to the water (<paramref name="goal"/>: some within <paramref name="room"/> of it), goes on to from
    /// <paramref name="start"/>, the end of its way there as any other's: the spot nearest the goal where its front has water to draw in reach and none
    /// deeper than <see cref="GroundMap.Wade"/> under it, within <paramref name="half"/> its width. Only where it gets to, and back from:
    /// over ground with its body's room off what stands there and off dry slopes steeper than it drives up, and through no deeper water.
    /// Null: the goal is not at the water, or there is no such spot.
    /// </summary>
    public static Vector3? Shore(GroundMap map, Vector3 goal, Vector3 start, float room, float[] climb, IReadOnlyList<GroundPaths.Block> blocks, float half)
    {
        if (Deepest(map, goal.X, goal.Z, room) <= 0) return null;

        float need = (half + GroundPaths.Margin) / GroundMap.Cell + 0.5f;
        int offX = GroundMap.CellOf(start.X) - GroundMap.CellOf(goal.X), offZ = GroundMap.CellOf(start.Z) - GroundMap.CellOf(goal.Z);
        // The first window that holds the start, and one farther.
        foreach (int reach in Reaches.Where(r => r > Math.Max(Math.Abs(offX), Math.Abs(offZ))).Take(2))
        {
            int side = 2 * reach + 1, x0 = GroundMap.CellOf(goal.X) - reach, z0 = GroundMap.CellOf(goal.Z) - reach;
            var costs = new byte[side * side];
            var heights = new float[side * side];
            var types = new byte[side * side];
            var sheer = new bool[side * side];
            map.Read(x0, z0, side, costs, heights, types, sheer);
            for (int c = side + 1; c < side * (side - 1) - 1; c++)
                if (types[c] != (byte)GroundType.Water && Steeper(heights, side, c, climb[types[c]])) costs[c] = GroundMap.Closed;

            var clear = Clearance(costs, heights, types, side, null, sheer, true, Blocked(blocks, x0, z0, side));
            bool[] open = [.. clear.Select((free, c) => free >= need && WorldWater.Height - heights[c] <= GroundMap.Wade)];
            int Off(int c, int x, int z) => (c % side - x) * (c % side - x) + (c / side - z) * (c / side - z);
            int first = Enumerable.Range(0, side * side).Where(c => open[c]).DefaultIfEmpty(-1).MinBy(c => Off(c, reach + offX, reach + offZ));
            if (first < 0) continue;

            var led = Led(open, side, null, (first % side, first / side));
            foreach (int c in Enumerable.Range(0, side * side).Where(c => led[c] && types[c] == (byte)GroundType.Water).OrderBy(c => Off(c, reach, reach)))
            {
                for (int k = 0; k < CellParts * CellParts; k++)
                {
                    float x = (x0 + c % side + (k % CellParts + 0.5f) / CellParts) * GroundMap.Cell, z = (z0 + c / side + (k / CellParts + 0.5f) / CellParts) * GroundMap.Cell;
                    if (Drinks(map, x, z, half) && Deepest(map, x, z, room) <= GroundMap.Deep) return new Vector3(x, map.Height(x, z), z);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Whether a vehicle whose front stops at a point has water to draw in reach there, and none deeper than <see cref="GroundMap.Wade"/> under it,
    /// within <paramref name="half"/> its width.
    /// </summary>
    internal static bool Drinks(GroundMap map, float x, float z, float half) =>
        Deepest(map, x, z, DrawsWithin) >= VehicleWater.Sure && Deepest(map, x, z, half) <= GroundMap.Wade;

    /// <summary>
    /// The deepest water at a point and <paramref name="round"/> units round it (units; below 0: it is dry, by how much at least).
    /// </summary>
    static float Deepest(GroundMap map, float x, float z, float round)
    {
        const int Ways = 8;
        float lowest = map.Height(x, z);
        for (int k = 0; k < Ways; k++)
        {
            var (sin, cos) = MathF.SinCos(k * MathF.Tau / Ways);
            lowest = MathF.Min(lowest, map.Height(x + cos * round, z + sin * round));
        }

        return WorldWater.Height - lowest;
    }

    /// <summary>
    /// Each cell's distance (cells) to the nearest ground a vehicle does not stand on: closed, costlier than <see cref="MostCost"/>,
    /// under water, or steeper than it drives up; the window's edge counts as such (what lies past it is not known). For a walker (no
    /// <paramref name="climb"/>) only what is closed, and not for its feet alone (<paramref name="sheer"/>).
    /// </summary>
    static float[] Clearance(byte[] costs, float[] heights, byte[] types, int side, float[]? climb, bool[] sheer, bool wades, bool[]? blocked)
    {
        const float Far = 1e6f, Diagonal = 1.4142135f;
        var near = new float[side * side];
        for (int z = 0; z < side; z++)
        {
            for (int x = 0; x < side; x++)
            {
                int c = z * side + x;
                bool edge = x == 0 || z == 0 || x == side - 1 || z == side - 1;
                bool bad = edge || blocked is not null && blocked[c] || costs[c] == GroundMap.Closed && !sheer[c] || climb is not null && costs[c] / GroundMap.Unit > MostCost
                    || !wades && types[c] == (byte)GroundType.Water;
                near[c] = bad || climb is not null && Steeper(heights, side, c, climb[types[c]]) ? 0 : Far;
            }
        }

        for (int z = 1; z < side; z++)
        {
            for (int x = 1; x < side - 1; x++)
            {
                int c = z * side + x;
                near[c] = MathF.Min(MathF.Min(near[c], near[c - 1] + 1), MathF.Min(near[c - side] + 1, MathF.Min(near[c - side - 1] + Diagonal, near[c - side + 1] + Diagonal)));
            }
        }

        for (int z = side - 2; z >= 0; z--)
        {
            for (int x = side - 2; x >= 1; x--)
            {
                int c = z * side + x;
                near[c] = MathF.Min(MathF.Min(near[c], near[c + 1] + 1), MathF.Min(near[c + side] + 1, MathF.Min(near[c + side + 1] + Diagonal, near[c + side - 1] + Diagonal)));
            }
        }

        return near;
    }

    /// <summary>
    /// Whether the ground falls more steeply at a cell of the window (not one on its edge) than <paramref name="limit"/> (rise over run).
    /// </summary>
    static bool Steeper(float[] heights, int side, int c, float limit)
    {
        float fallX = (heights[c + 1] - heights[c - 1]) / (2 * GroundMap.Cell), fallZ = (heights[c + side] - heights[c - side]) / (2 * GroundMap.Cell);
        return fallX * fallX + fallZ * fallZ > limit * limit;
    }

    /// <summary>
    /// The <paramref name="open"/> cells of the window that open ones lead to from <paramref name="from"/> (a column and a row) and from those
    /// <paramref name="rim"/> cells inside its edge (null: not from there). A walker's are those from both: on a slope about as steep as its feet
    /// take, open ground lies in patches it can't get to.
    /// </summary>
    static bool[] Led(bool[] open, int side, int? rim, (int X, int Z)? from)
    {
        var led = new bool[side * side];
        var queue = new Queue<int>();
        void Reach(int x, int z)
        {
            if (x < 0 || z < 0 || x >= side || z >= side || led[z * side + x] || !open[z * side + x]) return;

            led[z * side + x] = true;
            queue.Enqueue(z * side + x);
        }

        for (int k = 0; rim is { } edge && k < side; k++)
        {
            Reach(k, edge);
            Reach(k, side - 1 - edge);
            Reach(edge, k);
            Reach(side - 1 - edge, k);
        }

        if (from is { } start) Reach(start.X, start.Z);
        while (queue.TryDequeue(out int cell))
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++) Reach(cell % side + dx, cell / side + dz);

        return led;
    }

    /// <summary>
    /// The cells of the window under <paramref name="blocks"/> (null: none).
    /// </summary>
    static bool[]? Blocked(IReadOnlyList<GroundPaths.Block>? blocks, int x0, int z0, int side)
    {
        if (blocks is not { Count: > 0 }) return null;

        var blocked = new bool[side * side];
        foreach (var block in blocks)
        {
            int r = (int)MathF.Ceiling(block.Radius / GroundMap.Cell), bx = GroundMap.CellOf(block.At.X) - x0, bz = GroundMap.CellOf(block.At.Y) - z0;
            for (int z = Math.Max(0, bz - r); z <= Math.Min(side - 1, bz + r); z++)
                for (int x = Math.Max(0, bx - r); x <= Math.Min(side - 1, bx + r); x++)
                {
                    var middle = new Vector2((x0 + x + 0.5f) * GroundMap.Cell, (z0 + z + 0.5f) * GroundMap.Cell);
                    if (Vector2.Distance(middle, block.At) <= block.Radius) blocked[z * side + x] = true;
                }
        }

        return blocked;
    }
}
