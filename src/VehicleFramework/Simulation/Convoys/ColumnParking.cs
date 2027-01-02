using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where the followers of a ground column stop once its leader is there: beside it, then in rows behind it.
/// </summary>
internal static class ColumnParking
{
    /// <summary>
    /// The spots the followers pull up at once the leader is there: the room between two bodies side by side and one behind the other (units),
    /// the rows behind the leader's tried, and the speed they pull up at (units per second; one farther off comes on faster, braking down
    /// to it on <see cref="DriverHabits.EaseLeast"/>).
    /// </summary>
    const float ParkSide = 30, ParkRow = 30, ParkSpeed = 60;
    const int ParkRows = 5;

    /// <summary>
    /// The places across tried in the row beside the leader (right, left, then one farther out each side) and in the rows behind it (right,
    /// left, straight behind, then farther out): a block as wide as it is deep, its farthest member nearer the point than a long tail of rows.
    /// </summary>
    static readonly float[] Beside = [1, -1, 2, -2], Behind = [1, -1, 0, 2, -2];

    /// <summary>
    /// The share of the room between two spots (<see cref="ParkSide"/> apart) within which a spot counts as taken.
    /// </summary>
    const float TakenShare = 0.9f;

    /// <summary>
    /// The leader is there: each follower not done gets a spot beside it not on one that is, nearest first (<see cref="Spot"/>: a row
    /// beside it, then rows behind, right before left), on open ground under its whole body, and drives there on its own; one without a
    /// spot closes up on the trail.
    /// </summary>
    internal static void Park(World world, VehicleColumn column, Vehicle leader, GroundMap? map)
    {
        column.Parked = true;
        // One already stopped where its order ended (right behind the leader) holds the spot it stands on.
        var taken = column.Members.Skip(1).Where(VehicleColumns.Done).Select(v => Flat(v.Position)).ToList();
        int parked = 0, waiting = 0;
        foreach (var v in column.Members.Skip(1))
        {
            var f = column.Followers[v];
            if (VehicleColumns.Done(v)) continue;
            if (Spot(column, leader, v, map, taken) is not { } spot)
            {
                waiting++;
                continue;
            }

            taken.Add(Flat(spot));
            VehicleColumns.Free(v);
            v.Route.Set(spot);
            v.Route.Placed = true;
            (f.Parking, column.Places[v]) = (spot, spot);
            parked++;
        }

        if (CombatTrace.On) CombatTrace.State(world, leader, "column-park", $"{parked} to spots, {waiting} close up on the trail");
    }

    /// <summary>
    /// The cap of <paramref name="v"/> on its way to <paramref name="spot"/>: far back when the leader got there, it comes on as fast as it
    /// brakes down to its parking speed over the way left.
    /// </summary>
    internal static float Cap(Vehicle v, Vector3 spot)
    {
        float left = Vector2.Distance(Flat(v.Position), Flat(spot));
        return MathF.Sqrt(ParkSpeed * ParkSpeed + 2 * DriverHabits.EaseLeast * left);
    }

    /// <summary>
    /// The first free spot for <paramref name="v"/> round the stopped <paramref name="leader"/>: beside it, then in the rows behind it, across
    /// as <see cref="Beside"/> and <see cref="Behind"/> say, each <see cref="ParkSide"/> from its neighbour and <see cref="ParkRow"/> from
    /// the row before, not taken and with open ground under the body and what it tows; null when none of <see cref="ParkRows"/> rows has one.
    /// </summary>
    static Vector3? Spot(VehicleColumn column, Vehicle leader, Vehicle v, GroundMap? map, List<Vector2> taken)
    {
        var forward = Flat(leader.Forward);
        forward = forward.LengthSquared() > NoDirection ? Vector2.Normalize(forward) : Vector2.UnitY;
        var right = new Vector2(forward.Y, -forward.X);
        float widest = column.Members.Max(m => 2 * TrainShape.HalfWidth(m)), longest = column.Members.Max(TrainShape.Length), behind = TrainShape.Behind(v);
        float across = widest + ParkSide, back = longest + ParkRow;
        for (int row = 0; row < ParkRows; row++)
        {
            foreach (float side in row == 0 ? Beside : Behind)
            {
                var at = Flat(leader.Position) + right * (side * across) - forward * (row * back);
                if (taken.Any(t => Vector2.Distance(t, at) < across * TakenShare)) continue;
                if (!Fits(map, at - forward * (behind / 2), forward, right, v.Definition.Size with { Z = v.Definition.Size.Z + behind })) continue;

                return new Vector3(at.X, leader.Position.Y, at.Y);
            }
        }

        return null;
    }

    /// <summary>
    /// Whether the ground under a body of <paramref name="size"/> at <paramref name="at"/> facing <paramref name="forward"/> (its corners, edge
    /// middles and middle, <see cref="GroundColumn.OffsetRoom"/> wider) is open and not too rough to drive onto
    /// (<see cref="ColumnSetOff.ExitRough"/>: a spot on a hillside's slope is one), its blocks worked out now if they are not yet (asked
    /// only once, as the leader gets there); any ground without a map.
    /// </summary>
    static bool Fits(GroundMap? map, Vector2 at, Vector2 forward, Vector2 right, Vector3 size)
    {
        if (map is null) return true;

        float halfLength = size.Z / 2 + GroundColumn.OffsetRoom, halfWidth = size.X / 2 + GroundColumn.OffsetRoom;
        for (int i = -1; i <= 1; i++)
        {
            for (int k = -1; k <= 1; k++)
            {
                var p = at + forward * (i * halfLength) + right * (k * halfWidth);
                if (map.CellAt(GroundMap.CellOf(p.X), GroundMap.CellOf(p.Y)).Cost > ColumnSetOff.ExitRough) return false;
            }
        }

        return true;
    }
}
