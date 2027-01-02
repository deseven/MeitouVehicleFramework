using System.Globalization;
using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A ground column on its way: the leader's trail, the followers along it, each a gap behind the one ahead, and everyone's caps; once the leader is
/// there, those that found no spot beside it (<see cref="ColumnParking"/>) close up on the trail.
/// </summary>
internal static class GroundColumn
{
    /// <summary>
    /// The trail's point spacing (units).
    /// </summary>
    const float Crumb = 30;

    /// <summary>
    /// The gap a follower keeps between its nose and the tail of the vehicle ahead at rest (units); under way <see cref="DriverHabits.Headway"/>
    /// seconds of its own speed more.
    /// </summary>
    internal const float RestGap = 60;

    /// <summary>
    /// The most faster or slower than the vehicle ahead a follower goes to come to its gap (units per second), and how far off it it may be before
    /// it does anything about it (units).
    /// </summary>
    const float MostFaster = 40, MostSlower = 40, Deadband = 15;

    /// <summary>
    /// The shares of its own top speed the leader keeps to and of the slowest follower's (the followers need the rest to close up: its driver
    /// already slows for the ground and the bends), how much longer than it should be the column may be before the leader slows (units), how
    /// much slower per unit past that (per second), and the least it keeps.
    /// </summary>
    const float LeadShare = 0.92f, FollowShare = 0.85f, Slack = 150, FallBack = 0.25f, Creep = 15;

    /// <summary>
    /// How much longer than it should be the column may get before the leader stops for the others, and how short it must be again before
    /// it goes on (units).
    /// </summary>
    const float WaitStretch = 600, GoStretch = 200;

    /// <summary>
    /// Forming up: the leader's forming point is the column's length along its way (its members' lengths and rest gaps), no farther than
    /// this share of the way to the target; it drives there at <see cref="FormSpeed"/> (units per second) and holds until every follower is
    /// out and within <see cref="ClosedGap"/> (units) of its gap, or <see cref="FormMost"/> seconds passed.
    /// </summary>
    internal const float FormShare = 0.3f;
    const float FormSpeed = 60, ClosedGap = 100, FormMost = 120;

    /// <summary>
    /// How fast the leader's cap changes (units per second squared).
    /// </summary>
    const float LeaderEase = 15;

    /// <summary>
    /// How far off the trail a follower finds its own way to it (units), how long after getting stuck (s), and how far ahead of it along the
    /// trail it then heads at least and at most.
    /// </summary>
    internal const float RejoinFar = 100;
    const float RejoinSeconds = 8, RejoinLeast = 100, RejoinAhead = 300;

    /// <summary>
    /// The trail points each way over which a follower's offset is eased (its narrowest room among them, then their mean): it leaves the trail
    /// gradually before an obstacle and comes back out after it, never farther out than the room at any point.
    /// </summary>
    const int EaseSpan = 4;

    /// <summary>
    /// How many trail points back a new one looks for a shortcut, how much longer than the straight line the trail between must be to be cut
    /// (a share, and units more), and the room the shortcut keeps for the widest body past its half width (units).
    /// </summary>
    const int ShortcutReach = 40;
    const float LoopShare = 1.5f, LoopMore = 50, ShortcutRoom = 10;

    /// <summary>
    /// The room a body keeps from closed or rough ground beside it when it keeps off the trail (units), and the ground cost past which ground
    /// counts as rough (<see cref="GroundMap.Unit"/> a flat cell).
    /// </summary>
    internal const float OffsetRoom = 10;
    const float RoughCost = 2.5f * GroundMap.Unit;

    /// <summary>
    /// The followers behind one another (those out on the trail in the order they are along it, then the others in the order they set off
    /// or wait), their caps, and the leader's pace; once the leader is there, each follower that closed up is done.
    /// </summary>
    internal static void Drive(World world, VehicleColumn column, Vehicle leader, IReadOnlyList<Vehicle> all, GroundMap? map, float dt)
    {
        if (column.Finishing && !column.Parked) ColumnParking.Park(world, column, leader, map);

        var on = column.Members.Skip(1).Where(v => column.Followers[v].Started).OrderByDescending(v => column.Followers[v].Arc).ToList();
        var rest = column.Members.Skip(1).Where(v => !column.Followers[v].Started).ToList();
        column.Members.RemoveRange(1, column.Members.Count - 1);
        column.Members.AddRange(on);
        column.Members.AddRange(rest);

        float stretch = 0, aheadArc = column.Trail.Count == 0 ? 0 : column.Arc[^1] + Vector2.Distance(Flat(leader.Position), column.Trail[^1]);
        for (int i = 1; i < column.Members.Count; i++)
        {
            var v = column.Members[i];
            var ahead = column.Members[i - 1];
            var f = column.Followers[v];
            if (!column.Arrived.Contains(v) && f.Parking is null)
            {
                stretch += MathF.Max(0, Follow(column, v, ahead, aheadArc, all, map, dt));
                if (column.Finishing && f.Started) CloseUp(v, f, column.Arrived.Contains(ahead), dt);
            }

            aheadArc = f.Arc;
        }

        if (!column.Finishing) Pace(world, column, leader, stretch, dt);
    }

    /// <summary>
    /// The leader's cap: on its way out of the cluster <see cref="ColumnSetOff.ExitSpeed"/>; while the column forms up,
    /// <see cref="FormSpeed"/> to its forming point (<see cref="VehicleColumn.FormArc"/> along its trail), held there until every follower
    /// is out and closed up to within <see cref="ClosedGap"/> of its gap (or <see cref="FormMost"/> passed); then a steady pace
    /// (<see cref="LeadShare"/> of what it is taken at (<see cref="Vehicle.Ceiling"/>), <see cref="FollowShare"/> of the slowest follower's
    /// at most; its own driver slows for the ground and the bends), less the farther the column is stretched past <see cref="Slack"/>;
    /// stopped from <see cref="WaitStretch"/> until it is down to <see cref="GoStretch"/>. It starts at <see cref="Creep"/> and changes by
    /// <see cref="LeaderEase"/> a second at most.
    /// </summary>
    static void Pace(World world, VehicleColumn column, Vehicle leader, float stretch, float dt)
    {
        column.Stretch = stretch;
        if (!column.Departures[leader].Out)
        {
            column.LeaderCap = ColumnSetOff.ExitSpeed;
            return;
        }

        // Waiting for steam, its own or another's, it has not begun to form up.
        if (leader.Awaits) return;

        if (column.Forming)
        {
            column.FormSeconds += dt;
            bool closed = column.Followers.All(p => column.Departures[p.Key].Out && p.Value.Started && p.Value.Behind < ClosedGap);
            if (closed || column.FormSeconds > FormMost)
            {
                column.Forming = false;
                if (CombatTrace.On) CombatTrace.State(world, leader, "column-formed-up", string.Create(CultureInfo.InvariantCulture, $"{column.FormSeconds:0.0} s{(closed ? "" : " (timed out)")}"));
            }
        }

        float cruise = MathF.Min(leader.Ceiling * LeadShare, column.Members.Skip(1).Min(v => v.Ceiling) * FollowShare);
        float cap;
        if (column.Forming)
        {
            bool hold = column.Trail.Count > 0 && column.Arc[^1] + Vector2.Distance(Flat(leader.Position), column.Trail[^1]) >= column.FormArc;
            if (hold != column.Waiting && CombatTrace.On) CombatTrace.State(world, leader, hold ? "column-hold" : "column-go", $"forming, stretch {stretch:0}");
            column.Waiting = hold;
            cap = hold ? 0 : MathF.Min(cruise, FormSpeed);
        }
        else
        {
            bool waiting = column.Waiting ? stretch > GoStretch : stretch > WaitStretch;
            if (waiting != column.Waiting && CombatTrace.On) CombatTrace.State(world, leader, waiting ? "column-hold" : "column-go", $"stretch {stretch:0}");
            column.Waiting = waiting;
            cap = waiting ? 0 : stretch <= Slack ? cruise : MathF.Max(Creep, cruise - (stretch - Slack) * FallBack);
        }

        column.LeaderCap = column.LeaderCap < 0 ? Creep : column.LeaderCap + Math.Clamp(cap - column.LeaderCap, -LeaderEase * dt, LeaderEase * dt);
    }

    /// <summary>
    /// Once the leader is there, a follower is done (its goal dropped as reached, it holds) when the one ahead is done too and it stopped within
    /// <see cref="VehicleColumn.DoneGap"/> of its gap, or when it got no farther along the trail for <see cref="VehicleColumn.DoneSeconds"/>.
    /// </summary>
    static void CloseUp(Vehicle v, VehicleColumn.Follower f, bool aheadDone, float dt)
    {
        f.Count(dt);
        bool closed = aheadDone && f.Behind < VehicleColumn.DoneGap && v.GroundSpeed < VehicleColumn.DoneSpeed;
        if (closed || f.Still > VehicleColumn.DoneSeconds) v.Route.Arrive(v);
    }

    /// <summary>
    /// Adds the leader's place to the trail once it is <see cref="Crumb"/> past the last point, with the ground's cost there; not while it backs
    /// (getting unstuck, rolling back): that is no way for the others. Then the trail's loops are cut (<see cref="Shortcut"/>).
    /// </summary>
    internal static void Grow(VehicleColumn column, Vehicle leader, GroundMap? map)
    {
        var at = Flat(leader.Position);
        if (column.Trail.Count > 0 && Vector2.Distance(at, column.Trail[^1]) < Crumb) return;
        if (column.Trail.Count > 0 && (leader.Route.Reversing > 0 || leader.Speed < 0)) return;

        column.Arc.Add(column.Trail.Count == 0 ? 0 : column.Arc[^1] + Vector2.Distance(at, column.Trail[^1]));
        column.Trail.Add(at);
        column.Cost.Add(map is not null && map.TryAt(at.X, at.Y, out byte cost) && cost != GroundMap.Closed ? MathF.Max(1, cost / GroundMap.Unit) : 1);
        Shortcut(column, map);
    }

    /// <summary>
    /// The way the leader should have driven, not its mistakes: when the trail from a point up to <see cref="ShortcutReach"/> back to the new one
    /// is more than <see cref="LoopShare"/> times the straight line between them and <see cref="LoopMore"/> longer (it spun, looped or
    /// zigzagged there), and that line is clear for the widest body (<see cref="Clear(GroundMap, Vector2, Vector2, float)"/>), the points between
    /// are dropped, the farthest back first; a follower on them goes on from the shortcut's start. A loop it had to drive stays: no clear line.
    /// </summary>
    static void Shortcut(VehicleColumn column, GroundMap? map)
    {
        int last = column.Trail.Count - 1;
        if (map is null || last < 2) return;

        float half = column.Members.Max(TrainShape.HalfWidth) + ShortcutRoom;
        for (int j = Math.Max(0, last - ShortcutReach); j < last - 1; j++)
        {
            float straight = Vector2.Distance(column.Trail[j], column.Trail[last]);
            if (column.Arc[last] - column.Arc[j] <= straight * LoopShare + LoopMore) continue;
            if (!Clear(map, column.Trail[j], column.Trail[last], half)) continue;

            column.Trail.RemoveRange(j + 1, last - j - 1);
            column.Arc.RemoveRange(j + 1, last - j - 1);
            column.Cost.RemoveRange(j + 1, last - j - 1);
            column.Arc[j + 1] = column.Arc[j] + straight;
            foreach (var f in column.Followers.Values)
                if (f.At > j) f.At = j;
            return;
        }
    }

    /// <summary>
    /// Whether a band <paramref name="half"/> wide each side of the line from <paramref name="a"/> to <paramref name="b"/> crosses only ground
    /// that is worked out, open and not rough.
    /// </summary>
    static bool Clear(GroundMap map, Vector2 a, Vector2 b, float half)
    {
        var along = b - a;
        float length = along.Length();
        if (length < 1) return true;

        var side = new Vector2(along.Y, -along.X) / length;
        for (float d = 0; d <= length; d += GroundMap.Cell / 2)
        {
            var p = a + along * (d / length);
            for (float s = -half; s <= half; s += GroundMap.Cell / 2)
            {
                var q = p + side * s;
                if (!map.TryAt(q.X, q.Y, out byte cost) || cost > RoughCost) return false;
            }
        }

        return true;
    }

    /// <summary>
    /// One follower's tick behind <paramref name="ahead"/> (<paramref name="aheadArc"/> along the trail): its place on the trail, its path along
    /// it (or, far off it, before it set off or after getting stuck, a way of its own to it, no farther than behind the one ahead) and its cap:
    /// held until the one ahead set off and is its gap away, then the speed of the one ahead, faster or slower by how far its gap is off what it
    /// should be. That difference (units; negative: too close; 0 while it waits).
    /// </summary>
    static float Follow(VehicleColumn column, Vehicle v, Vehicle ahead, float aheadArc, IReadOnlyList<Vehicle> all, GroundMap? map, float dt)
    {
        bool planned = map is not null;
        var f = column.Followers[v];
        var route = v.Route;
        var trail = column.Trail;
        var at = Flat(v.Position);
        float lengths = (v.Definition.Size.Z + ahead.Definition.Size.Z) / 2 + TrainShape.Behind(ahead);
        float wanted = RestGap + DriverHabits.Headway(v) * MathF.Max(0, v.GroundSpeed);

        // Waiting its turn, on its way out, or out before the leader left a trail: no trail and no search of its own (its way out is
        // ColumnSetOff.Depart's); how far it is behind counts straight.
        var d = column.Departures[v];
        if (!d.Out || trail.Count == 0)
        {
            if (!d.Released || d.Out) ColumnSetOff.Hold(v);
            (f.Started, f.Arc, f.Cap) = (false, 0, d.Released && !d.Out ? ColumnSetOff.ExitSpeed : 0);
            f.Behind = Vector2.Distance(at, Flat(ahead.Position)) - lengths - wanted;
            return f.Behind;
        }

        f.Started = true;
        while (f.At < trail.Count - 1 && Vector2.DistanceSquared(at, trail[f.At + 1]) <= Vector2.DistanceSquared(at, trail[f.At])) f.At++;

        float off = Vector2.Distance(at, trail[f.At]);
        f.Rejoin = MathF.Max(0, f.Rejoin - dt);
        if (route.Reversing > 0) f.Rejoin = RejoinSeconds;
        else if (off > RejoinFar) f.Rejoin = MathF.Max(f.Rejoin, 1);
        bool own = planned && v.Definition.Medium == VehicleMedium.Ground && f.Rejoin > 0;

        // The gap between its nose and the tail of the one ahead: along the trail, and while it is off the trail no more than straight there.
        f.Arc = column.Arc[f.At] - off;
        float gap = aheadArc - f.Arc - lengths;
        if (off > RejoinFar / 2) gap = MathF.Min(gap, Vector2.Distance(at, Flat(ahead.Position)) - lengths);

        f.Behind = gap - wanted;
        f.Cap = MathF.Max(0, MathF.Max(0, ahead.GroundSpeed) + Closing(v, f.Behind));

        if (own) Rejoin(column, v, f, aheadArc - lengths - wanted, all);
        else Trail(column, v, f, map);

        return f.Behind;
    }

    /// <summary>
    /// A follower off the trail heads for the trail point <see cref="RejoinAhead"/> ahead of it, but no farther along than
    /// <paramref name="most"/> (behind the one ahead) and no nearer than <see cref="RejoinLeast"/> (a point beside it is no way to drive),
    /// with a search of its own; its cap keeps it behind the one ahead.
    /// </summary>
    static void Rejoin(VehicleColumn column, Vehicle v, VehicleColumn.Follower f, float most, IReadOnlyList<Vehicle> all)
    {
        float far = Math.Clamp(most - column.Arc[f.At], RejoinLeast, RejoinAhead);
        int to = f.At;
        while (to < column.Trail.Count - 1 && column.Arc[to + 1] - column.Arc[f.At] <= far) to++;
        while (to > f.At && Under(column.Trail[to], v, all)) to--;

        var route = v.Route;
        if (route.Trailing) (route.Path, route.Next, route.Costs) = ([], 0, []);
        (route.Trailing, route.Chase) = (false, new Vector3(column.Trail[to].X, v.Position.Y, column.Trail[to].Y));
    }

    /// <summary>
    /// Whether <paramref name="point"/> lies under another vehicle than <paramref name="v"/> and those it tows (within its footprint's radius and
    /// <paramref name="v"/>'s half width): no point to plan to.
    /// </summary>
    static bool Under(Vector2 point, Vehicle v, IReadOnlyList<Vehicle> all)
    {
        foreach (var other in all)
            if (other.Head != v && other.Carrier is null && Vector2.Distance(point, Flat(other.Position)) < other.Definition.Radius + v.Definition.HalfWidth) return true;

        return false;
    }

    /// <summary>
    /// A follower's path: the trail from where it is to the leader, each point off it by the follower's own line
    /// (<see cref="DriverHabits.Offset"/>) as far as the ground beside it lets it (<see cref="Roomy"/>: the whole offset, half, or none),
    /// eased over <see cref="EaseSpan"/> points each way so the line has no kinks to slow for; with the ground's costs. The same trail and
    /// ground give the same line every tick.
    /// </summary>
    static void Trail(VehicleColumn column, Vehicle v, VehicleColumn.Follower f, GroundMap? map)
    {
        var trail = column.Trail;
        int from = Math.Max(0, f.At - EaseSpan), count = trail.Count - from;
        var sides = new Vector2[count];
        var room = new float[count];
        var sign = new float[count];
        float half = TrainShape.HalfWidth(v);
        for (int j = 0; j < count; j++)
        {
            int k = from + j;
            var along = k + 1 < trail.Count ? trail[k + 1] - trail[k] : k > 0 ? trail[k] - trail[k - 1] : Flat(v.Forward);
            along = along.LengthSquared() > NoDirection ? Vector2.Normalize(along) : Vector2.UnitY;
            sides[j] = new Vector2(along.Y, -along.X);

            float wanted = map is null ? 0 : DriverHabits.Offset(v, column.Arc[k]);
            if (!Roomy(map, trail[k], sides[j], wanted, half)) wanted /= 2;
            if (!Roomy(map, trail[k], sides[j], wanted, half)) wanted = 0;
            (room[j], sign[j]) = (MathF.Abs(wanted), MathF.Sign(wanted));
        }

        // The narrowest room over the span, then the mean over it: no farther out anywhere than the room there, and no kinks.
        var narrow = new float[count];
        for (int j = 0; j < count; j++)
        {
            narrow[j] = float.MaxValue;
            for (int i = Math.Max(0, j - EaseSpan); i <= Math.Min(count - 1, j + EaseSpan); i++) narrow[j] = MathF.Min(narrow[j], room[i]);
        }

        var points = new List<Vector3>(trail.Count - f.At);
        var costs = new List<float>(trail.Count - f.At);
        for (int j = f.At - from; j < count; j++)
        {
            float sum = 0;
            int n = 0;
            for (int i = Math.Max(0, j - EaseSpan); i <= Math.Min(count - 1, j + EaseSpan); i++, n++) sum += sign[i] * narrow[i];

            var p = trail[from + j] + sides[j] * (sum / n);
            points.Add(new Vector3(p.X, v.Position.Y, p.Y));
            costs.Add(column.Cost[from + j]);
        }

        var route = v.Route;
        route.Trail(points, costs, route.Goal is { } goal ? Vector2.Distance(Flat(points[^1]), Flat(goal)) : 0);
    }

    /// <summary>
    /// Whether the ground from the trail point <paramref name="at"/> out to <paramref name="offset"/> along <paramref name="side"/>, and the
    /// body's half width and <see cref="OffsetRoom"/> past it, is worked out, open and not rough.
    /// </summary>
    static bool Roomy(GroundMap? map, Vector2 at, Vector2 side, float offset, float half)
    {
        if (map is null || offset == 0) return true;

        float reach = MathF.Abs(offset) + half + OffsetRoom;
        for (float d = -half - OffsetRoom; d <= reach; d += GroundMap.Cell / 2)
        {
            var p = at + side * (MathF.Sign(offset) * d);
            if (!map.TryAt(p.X, p.Y, out byte cost) || cost > RoughCost) return false;
        }

        return true;
    }

    /// <summary>
    /// How much faster than the one ahead a follower goes <paramref name="behind"/> units farther back than it should be (negative: slower, too
    /// close): nothing within <see cref="Deadband"/>, past it the speed it could brake away over the rest on its own ease
    /// (<see cref="DriverHabits.Ease"/>), at most <see cref="MostFaster"/> faster or <see cref="MostSlower"/> slower.
    /// </summary>
    static float Closing(Vehicle v, float behind)
    {
        float past = MathF.Abs(behind) - Deadband;
        if (past <= 0) return 0;

        float speed = MathF.Sqrt(2 * DriverHabits.Ease(v) * past);
        return behind > 0 ? MathF.Min(speed, MostFaster) : -MathF.Min(speed, MostSlower);
    }
}
