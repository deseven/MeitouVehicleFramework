using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The spot a plan really heads for: the goal as it was given when the vehicle (its whole convoy) fits there on
/// ground it can stand on, else the nearest spot round it where it does. A goal set on the map lands on a mountain top, in a rock or in
/// a lake as often as not, and the plan then had nowhere to end. Nor does it end under another vehicle's body or on another's spot
/// (<see cref="RoutePlanner.Ask.Taken"/>). A walker stands on any slope its map leaves open and needs room only from what stands there. Whether
/// the spot can be reached is the plan's to find out.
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
            var led = map.Feet is null ? null : Led(costs, side, from is { } start ? (GroundMap.CellOf(start.X) - x0, GroundMap.CellOf(start.Z) - z0) : null);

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
                if (!bad && climb is not null)
                {
                    float fallX = (heights[c + 1] - heights[c - 1]) / (2 * GroundMap.Cell), fallZ = (heights[c + side] - heights[c - side]) / (2 * GroundMap.Cell);
                    float limit = climb[types[c]];
                    bad = fallX * fallX + fallZ * fallZ > limit * limit;
                }

                near[c] = bad ? 0 : Far;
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
    /// The cells of a walker's window that open ground leads to from the window's edge or from where the walker stands (<paramref name="from"/>, a
    /// column and a row): on a slope about as steep as its feet take, open ground lies in patches it can't get to.
    /// </summary>
    static bool[] Led(byte[] costs, int side, (int X, int Z)? from)
    {
        var led = new bool[side * side];
        var queue = new Queue<int>();
        void Reach(int x, int z)
        {
            if (x < 0 || z < 0 || x >= side || z >= side || led[z * side + x] || costs[z * side + x] == GroundMap.Closed) return;

            led[z * side + x] = true;
            queue.Enqueue(z * side + x);
        }

        for (int k = 0; k < side; k++)
        {
            Reach(k, 0);
            Reach(k, side - 1);
            Reach(0, k);
            Reach(side - 1, k);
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
