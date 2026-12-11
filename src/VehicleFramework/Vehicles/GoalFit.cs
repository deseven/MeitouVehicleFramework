using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The spot a plan really heads for: the goal as it was given when the vehicle (its whole convoy) fits there on
/// ground it can stand on, else the nearest spot round it where it does. A goal set on the map lands on a mountain top, in a rock or in
/// a lake as often as not, and the plan then had nowhere to end. Whether the spot can be reached is the plan's to find out.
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
    /// drives up (<paramref name="climb"/>, by ground type); the goal itself when none is found.
    /// </summary>
    public static Vector3 Find(GroundMap map, Vector3 goal, float room, float[] climb)
    {
        float need = room / GroundMap.Cell + 0.5f;
        foreach (int reach in Reaches)
        {
            int side = 2 * reach + 1, x0 = GroundMap.CellOf(goal.X) - reach, z0 = GroundMap.CellOf(goal.Z) - reach;
            var costs = new byte[side * side];
            var heights = new float[side * side];
            var types = new byte[side * side];
            map.Read(x0, z0, side, costs, heights, types);
            // One that wades (a walker) stands in the water its map leaves open.
            var clear = Clearance(costs, heights, types, side, climb, map.Depth > GroundMap.Deep);

            // The fitting cell nearest the middle.
            int best = -1;
            float bestDistance = float.MaxValue;
            for (int z = 0; z < side; z++)
            {
                for (int x = 0; x < side; x++)
                {
                    float distance = (x - reach) * (x - reach) + (z - reach) * (z - reach);
                    if (clear[z * side + x] >= need && distance < bestDistance) (best, bestDistance) = (z * side + x, distance);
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
    /// under water, or steeper than it drives up; the window's edge counts as such (what lies past it is not known).
    /// </summary>
    static float[] Clearance(byte[] costs, float[] heights, byte[] types, int side, float[] climb, bool wades)
    {
        const float Far = 1e6f, Diagonal = 1.4142135f;
        var near = new float[side * side];
        for (int z = 0; z < side; z++)
        {
            for (int x = 0; x < side; x++)
            {
                int c = z * side + x;
                bool edge = x == 0 || z == 0 || x == side - 1 || z == side - 1;
                bool bad = edge || costs[c] == GroundMap.Closed || costs[c] / GroundMap.Unit > MostCost || !wades && types[c] == (byte)GroundType.Water;
                if (!bad)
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
}
