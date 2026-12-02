using System.Numerics;
using Meitou.Simulation.Movement;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A convoy on its way (README.md "Columns", engine choice): the vehicles of one far move order whose player drivers keep group speed, in single
/// file, in an order given at the start (a manned turret at the head and one at the tail). The leader drives to the order's point as any vehicle
/// does, at a steady pace, and leaves a trail; the others set off one by one and follow the trail behind the vehicle ahead, at a gap that grows
/// with their speed. Once the leader is there, the others close up behind it and stop. A member that gets stuck, finds no way, breaks, loses its
/// driver or is stopped ends the order for all of them.
/// </summary>
internal sealed class VehicleColumn
{
    /// <summary>
    /// The members, the leader first, then the followers: those set off in the order they are along the trail, then those still waiting in
    /// their order.
    /// </summary>
    public readonly List<Vehicle> Members = [];
    /// <summary>
    /// Each member's goal as the order gave it (the leader's: the order's point), what tells a member sent elsewhere.
    /// </summary>
    public readonly Dictionary<Vehicle, Vector3> Places = [];
    /// <summary>
    /// What a follower keeps between ticks: the trail point it is at, whether it has set off, the seconds it still finds its own way back to
    /// the trail, its cap this tick, how far along the trail it is, how much farther behind the vehicle ahead it is than it should be (units;
    /// negative: closer), and, once the leader is there, the farthest along it got and the seconds since, and the spot beside the leader it
    /// pulls up at (null: it closes up on the trail).
    /// </summary>
    public sealed class Follower
    {
        public int At;
        public bool Started;
        public float Rejoin, Cap, Arc, Behind, Farthest = float.MinValue, Still;
        public Vector3? Parking;
    }

    public readonly Dictionary<Vehicle, Follower> Followers = [];
    /// <summary>
    /// The leader's trail: its points, the way along it to each and the ground's cost there (<see cref="GroundMap.Unit"/> a flat cell).
    /// </summary>
    public readonly List<Vector2> Trail = [];
    public readonly List<float> Arc = [], Cost = [];
    /// <summary>
    /// Whether the leader is there (the others pull up beside it), and whether their spots were given.
    /// </summary>
    public bool Finishing, Parked;
    /// <summary>
    /// The leader's cap this tick (it changes a little at a time; negative: not set yet), and whether it waits for the others.
    /// </summary>
    public float LeaderCap = -1;
    public bool Waiting;
    /// <summary>
    /// How much longer the column is than it should be (units: the followers' gaps past theirs, added up).
    /// </summary>
    public float Stretch;
}

/// <summary>
/// The convoys' forming, driving and ending (<see cref="VehicleColumn"/>). Serial phases.
/// </summary>
internal sealed class VehicleColumns
{
    /// <summary>
    /// How far from the target a move order must start to make a column (units).
    /// </summary>
    const float Far = 1500;
    /// <summary>
    /// The trail's point spacing (units).
    /// </summary>
    const float Crumb = 30;
    /// <summary>
    /// The gap a follower keeps between its nose and the tail of the vehicle ahead at rest (units), and the seconds of its own speed more, by
    /// vehicle (<see cref="Headway"/>).
    /// </summary>
    const float RestGap = 60, HeadwayLeast = 0.8f, HeadwayMost = 1.2f;
    /// <summary>
    /// How hard a follower is willing to brake when it closes up (units per second squared, by vehicle): it closes no faster than it could lose
    /// on that braking over the gap left, so it arrives without overshooting. The most faster or slower than the vehicle ahead it goes, and
    /// how far off its gap it may be before it does anything about it (units).
    /// </summary>
    const float EaseLeast = 8, EaseMost = 14, MostFaster = 40, MostSlower = 40, Deadband = 15;
    /// <summary>
    /// The shares of its own top speed the leader keeps to and of the slowest follower's (the followers need the rest to close up: its driver
    /// already slows for the ground and the bends), how much longer than it should be the column may be before the leader slows (units), how
    /// much slower per unit past that (per second), and the least it keeps.
    /// </summary>
    const float LeadShare = 0.92f, FollowShare = 0.85f, Slack = 300, FallBack = 0.15f, Creep = 15;
    /// <summary>
    /// How much longer than it should be the column may get before the leader stops for the others, and how short it must be again before
    /// it goes on (units).
    /// </summary>
    const float WaitStretch = 2000, GoStretch = 800;
    /// <summary>
    /// How fast the leader's cap changes (units per second squared).
    /// </summary>
    const float LeaderEase = 15;
    /// <summary>
    /// How far off the trail a follower finds its own way to it (units), how long after getting stuck (s), and how far ahead of it along the
    /// trail it then heads at least and at most.
    /// </summary>
    const float RejoinFar = 100, RejoinSeconds = 8, RejoinLeast = 100, RejoinAhead = 300;
    /// <summary>
    /// Once the leader is there: how near its gap a follower is done (units), the speed under which it counts as stopped (units per second),
    /// and the seconds without getting farther along the trail after which it is done wherever it is.
    /// </summary>
    const float DoneGap = 40, DoneSpeed = 5, DoneSeconds = 3;
    /// <summary>
    /// The spots the followers pull up at once the leader is there: the room between two bodies side by side and one behind the other (units),
    /// the rows behind the leader's tried, and the speed they drive there at (units per second).
    /// </summary>
    const float ParkSide = 30, ParkRow = 30, ParkSpeed = 60;
    const int ParkRows = 5;
    /// <summary>
    /// The sides tried in the row beside the leader (right, left) and in the rows behind it (right, left, straight behind).
    /// </summary>
    static readonly float[] Beside = [1, -1], Behind = [1, -1, 0];
    /// <summary>
    /// How far a follower keeps off the trail where the ground lets it (units): its own offset at most, and a slow drift about it, and the
    /// drift's wavelength (units of the way, by vehicle: up to twice this): a line of its own that bends too gently to slow it.
    /// </summary>
    const float OwnOffset = 8, Drift = 10, DriftWave = 1500;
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
    const float OffsetRoom = 10, RoughCost = 2.5f * GroundMap.Unit;

    /// <summary>
    /// The columns by convoy number.
    /// </summary>
    readonly Dictionary<int, VehicleColumn> _columns = [];

    /// <summary>
    /// The column <paramref name="v"/> is in, or null.
    /// </summary>
    public VehicleColumn? Of(Vehicle v) => _columns.TryGetValue(v.Convoy, out var column) && column.Places.ContainsKey(v) ? column : null;

    /// <summary>
    /// The cap of <paramref name="v"/> as a member of a column (null: it is in none, or it is the leader of one that is there).
    /// </summary>
    public float? Cap(Vehicle v)
    {
        if (Of(v) is not { } column) return null;
        if (column.Members[0] == v) return column.Finishing ? null : column.LeaderCap;
        if (!column.Followers.TryGetValue(v, out var f)) return null;

        return f.Parking is null ? f.Cap : ParkSpeed;
    }

    #region Forming

    /// <summary>
    /// A move order's vehicles (nearest the target first) and their places: those on plain drives there whose player drivers keep group speed
    /// make a column when they are at least two of one medium and start <see cref="Far"/> from the target, in <see cref="Order"/>; its leader is
    /// sent to the target itself. The same vehicles sent again while they are a column stay one, with its trail.
    /// </summary>
    public void Form(World world, VehicleSystem system, IReadOnlyList<Vehicle> ordered, IReadOnlyDictionary<Vehicle, Vector3> places, Vector3 target,
        int convoy)
    {
        foreach (var medium in new[] { VehicleMedium.Ground, VehicleMedium.Water })
        {
            var members = ordered.Where(v => v.Definition.Medium == medium && Grouped(world, v) && places.TryGetValue(v, out var place)
                && v.Route.Goal == place && v.Route.Final is null && v.Route.Forced == 0).ToList();
            if (members.Count < 2 || Vector2.Distance(Flat(members[0].Position), Flat(target)) < Far) continue;

            var old = _columns.FirstOrDefault(c => !c.Value.Finishing && c.Value.Members.Count == members.Count && members.All(c.Value.Members.Contains));
            var column = old.Value ?? new VehicleColumn();
            if (old.Value is not null) _columns.Remove(old.Key);
            else
            {
                column.Members.AddRange(Order(members));
                foreach (var v in column.Members.Skip(1)) column.Followers[v] = new VehicleColumn.Follower();
            }

            column.Places.Clear();
            foreach (var v in column.Members) column.Places[v] = places[v];

            var leader = column.Members[0];
            VehicleDeckRoutes.Start(system, leader, target);
            column.Places[leader] = target;

            // One number per column: the convoy's own for the first medium.
            int key = convoy;
            while (_columns.ContainsKey(key)) key = -key - 1;
            foreach (var v in column.Members) v.Convoy = key;
            _columns[key] = column;
        }
    }

    /// <summary>
    /// The column's order from the vehicles nearest the target first: the foremost with a manned turret leads, the hindmost other one with a
    /// manned turret goes last, the rest in between as they stand.
    /// </summary>
    static List<Vehicle> Order(List<Vehicle> byFront)
    {
        var order = new List<Vehicle>(byFront);
        var armed = order.Where(Armed).ToList();
        if (armed.Count > 0)
        {
            order.Remove(armed[0]);
            order.Insert(0, armed[0]);
        }

        if (armed.Count > 1)
        {
            order.Remove(armed[^1]);
            order.Add(armed[^1]);
        }

        return order;
    }

    /// <summary>
    /// Whether a rider mans one of the vehicle's turret seats.
    /// </summary>
    static bool Armed(Vehicle v)
    {
        for (int s = 0; s < v.Riders.Length; s++)
            if (v.Definition.Seats[s].Turret is not null && !v.Riders[s].IsNone) return true;

        return false;
    }

    /// <summary>
    /// Whether a player's driver takes <paramref name="v"/> at group speed.
    /// </summary>
    static bool Grouped(World world, Vehicle v) =>
        world.Characters.TryResolveNext(v.Driver, out int slot) && world.Characters.Cold(slot) is { IsPlayer: true, RunSpeed: SpeedMode.Group };

    #endregion

    #region Driving

    /// <summary>
    /// Before the drivers drive: each column's members checked, its trail grown, its followers' paths and everyone's caps set; once the leader
    /// is there the followers close up and stop, and with all of them stopped the column is gone. A member that stopped on the way (it failed,
    /// its driver got out, or it was told to stop) stops the others too; the members that lost their driver so, for the player's message.
    /// </summary>
    public List<Vehicle> Step(World world, GroundMap? map, float dt)
    {
        var driverless = new List<Vehicle>();
        foreach (var (key, column) in _columns.ToArray())
        {
            if (Stopped(column) is { } stopped)
            {
                foreach (var v in column.Members) v.Route.Set(null);

                _columns.Remove(key);
                if (stopped.Driver.IsNone) driverless.Add(stopped);
                continue;
            }

            // A member sent elsewhere or out of group speed goes its own way; when the leader does, the next one leads.
            foreach (var gone in column.Members.Where(v => !Done(v) && (v.Route.Goal != column.Places[v] || !Grouped(world, v))).ToArray())
                Release(column, gone);

            if (column.Members.Count < 2 || column.Members.All(Done))
            {
                foreach (var v in column.Members.ToArray()) Release(column, v);

                _columns.Remove(key);
                continue;
            }

            var leader = column.Members[0];
            if (column.Followers.Remove(leader)) Lead(column, leader);
            column.Finishing |= Done(leader);
            Grow(column, leader, map);
            Drive(column, leader, map, dt);
        }

        return driverless;
    }

    /// <summary>
    /// A member whose goal was dropped on the way (not one that got there), or null.
    /// </summary>
    static Vehicle? Stopped(VehicleColumn column) => column.Members.FirstOrDefault(v => v.Route.Goal is null && !v.Route.Reached);

    /// <summary>
    /// Whether a member got there (its goal reached and dropped).
    /// </summary>
    static bool Done(Vehicle v) => v.Route.Goal is null && v.Route.Reached;

    /// <summary>
    /// The followers behind one another (those set off in the order they are along the trail, then those waiting in theirs), their caps, and
    /// the leader's pace; once the leader is there, each follower that closed up is done.
    /// </summary>
    static void Drive(VehicleColumn column, Vehicle leader, GroundMap? map, float dt)
    {
        if (column.Finishing && !column.Parked) Park(column, leader, map);

        var started = column.Members.Skip(1).Where(v => column.Followers[v].Started).OrderByDescending(v => column.Followers[v].Arc).ToList();
        var waiting = column.Members.Skip(1).Where(v => !column.Followers[v].Started).ToList();
        column.Members.RemoveRange(1, column.Members.Count - 1);
        column.Members.AddRange(started);
        column.Members.AddRange(waiting);

        float stretch = 0, aheadArc = column.Arc[^1] + Vector2.Distance(Flat(leader.Position), column.Trail[^1]);
        for (int i = 1; i < column.Members.Count; i++)
        {
            var v = column.Members[i];
            var ahead = column.Members[i - 1];
            var f = column.Followers[v];
            if (!Done(v) && f.Parking is null)
            {
                stretch += MathF.Max(0, Follow(column, v, ahead, aheadArc, map, dt));
                if (column.Finishing) Close(v, f, ahead, dt);
            }

            aheadArc = f.Arc;
        }

        if (!column.Finishing) Pace(column, leader, stretch, dt);
    }

    /// <summary>
    /// The leader's cap: a steady pace (<see cref="LeadShare"/> of its own top speed, <see cref="FollowShare"/> of the slowest follower's at most;
    /// its own driver slows for the ground and the bends), less the farther the column is stretched past <see cref="Slack"/>; stopped from
    /// <see cref="WaitStretch"/> until it is down to <see cref="GoStretch"/>. It starts at <see cref="Creep"/> and changes by
    /// <see cref="LeaderEase"/> a second at most.
    /// </summary>
    static void Pace(VehicleColumn column, Vehicle leader, float stretch, float dt)
    {
        column.Stretch = stretch;
        column.Waiting = column.Waiting ? stretch > GoStretch : stretch > WaitStretch;
        float cruise = MathF.Min(leader.Definition.TopSpeed * LeadShare, column.Members.Skip(1).Min(v => v.Definition.TopSpeed) * FollowShare);
        float cap = column.Waiting ? 0 : stretch <= Slack ? cruise : MathF.Max(Creep, cruise - (stretch - Slack) * FallBack);
        column.LeaderCap = column.LeaderCap < 0 ? Creep : column.LeaderCap + Math.Clamp(cap - column.LeaderCap, -LeaderEase * dt, LeaderEase * dt);
    }

    /// <summary>
    /// Once the leader is there, a follower is done (its goal dropped as reached, it holds) when the one ahead is done too and it stopped within
    /// <see cref="DoneGap"/> of its gap, or when it got no farther along the trail for <see cref="DoneSeconds"/>.
    /// </summary>
    static void Close(Vehicle v, VehicleColumn.Follower f, Vehicle ahead, float dt)
    {
        if (f.Arc > f.Farthest + 5) (f.Farthest, f.Still) = (f.Arc, 0);
        else f.Still += dt;

        bool closed = Done(ahead) && f.Behind < DoneGap && v.GroundSpeed < DoneSpeed;
        if (closed || f.Still > DoneSeconds) v.Route.Arrive();
    }

    /// <summary>
    /// A new leader: the trail starts again where it is, and the others find their way to it.
    /// </summary>
    static void Lead(VehicleColumn column, Vehicle leader)
    {
        Free(leader);
        column.Trail.Clear();
        column.Arc.Clear();
        column.Cost.Clear();
        column.LeaderCap = -1;
        foreach (var f in column.Followers.Values) f.At = 0;
    }

    /// <summary>
    /// Adds the leader's place to the trail once it is <see cref="Crumb"/> past the last point, with the ground's cost there; not while it backs
    /// (getting unstuck, rolling back): that is no way for the others. Then the trail's loops are cut (<see cref="Shortcut"/>).
    /// </summary>
    static void Grow(VehicleColumn column, Vehicle leader, GroundMap? map)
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

        float half = column.Members.Max(m => m.Definition.Size.X) / 2 + ShortcutRoom;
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
    static float Follow(VehicleColumn column, Vehicle v, Vehicle ahead, float aheadArc, GroundMap? map, float dt)
    {
        bool planned = map is not null;
        var f = column.Followers[v];
        var route = v.Route;
        var trail = column.Trail;
        var at = Flat(v.Position);
        while (f.At < trail.Count - 1 && Vector2.DistanceSquared(at, trail[f.At + 1]) <= Vector2.DistanceSquared(at, trail[f.At])) f.At++;

        float off = Vector2.Distance(at, trail[f.At]);
        f.Rejoin = MathF.Max(0, f.Rejoin - dt);
        if (route.Reversing > 0) f.Rejoin = RejoinSeconds;
        else if (off > RejoinFar || !f.Started) f.Rejoin = MathF.Max(f.Rejoin, 1);
        bool own = planned && v.Definition.Medium == VehicleMedium.Ground && f.Rejoin > 0;

        // The gap between its nose and the tail of the one ahead: along the trail, and while it is off the trail no more than straight there.
        float lengths = (v.Definition.Size.Z + ahead.Definition.Size.Z) / 2;
        f.Arc = column.Arc[f.At] - off;
        float gap = aheadArc - f.Arc - lengths;
        if (off > RejoinFar / 2) gap = MathF.Min(gap, Vector2.Distance(at, Flat(ahead.Position)) - lengths);

        float wanted = RestGap + Headway(v) * MathF.Max(0, v.GroundSpeed);
        f.Behind = gap - wanted;

        // It sets off once the one ahead has and is its gap away.
        bool aheadGone = ahead == column.Members[0] || column.Followers[ahead].Started;
        if (!f.Started && aheadGone && f.Behind > 0) f.Started = true;

        f.Cap = f.Started ? MathF.Max(0, MathF.Max(0, ahead.GroundSpeed) + Close(v, f.Behind)) : 0;

        if (own) Rejoin(column, v, f, aheadArc - lengths - wanted);
        else Trail(column, v, f, map);

        return f.Started ? f.Behind : 0;
    }

    /// <summary>
    /// A follower off the trail heads for the trail point <see cref="RejoinAhead"/> ahead of it, but no farther along than
    /// <paramref name="most"/> (behind the one ahead) and no nearer than <see cref="RejoinLeast"/> (a point beside it is no way to drive),
    /// with a search of its own; its cap keeps it behind the one ahead.
    /// </summary>
    static void Rejoin(VehicleColumn column, Vehicle v, VehicleColumn.Follower f, float most)
    {
        float far = Math.Clamp(most - column.Arc[f.At], RejoinLeast, RejoinAhead);
        int to = f.At;
        while (to < column.Trail.Count - 1 && column.Arc[to + 1] - column.Arc[f.At] <= far) to++;

        var route = v.Route;
        if (route.Trailing) (route.Path, route.Next, route.Costs) = ([], 0, []);
        (route.Trailing, route.Chase) = (false, new Vector3(column.Trail[to].X, v.Position.Y, column.Trail[to].Y));
    }

    /// <summary>
    /// A follower's path: the trail from where it is to the leader, each point off it by the follower's own line (<see cref="Offset"/>) as far
    /// as the ground beside it lets it (<see cref="Roomy"/>: the whole offset, half, or none), eased over <see cref="EaseSpan"/> points each
    /// way so the line has no kinks to slow for; with the ground's costs. The same trail and ground give the same line every tick.
    /// </summary>
    static void Trail(VehicleColumn column, Vehicle v, VehicleColumn.Follower f, GroundMap? map)
    {
        var trail = column.Trail;
        int from = Math.Max(0, f.At - EaseSpan), count = trail.Count - from;
        var sides = new Vector2[count];
        var room = new float[count];
        var sign = new float[count];
        float half = v.Definition.Size.X / 2;
        for (int j = 0; j < count; j++)
        {
            int k = from + j;
            var along = k + 1 < trail.Count ? trail[k + 1] - trail[k] : k > 0 ? trail[k] - trail[k - 1] : Flat(v.Forward);
            along = along.LengthSquared() > 1e-6f ? Vector2.Normalize(along) : Vector2.UnitY;
            sides[j] = new Vector2(along.Y, -along.X);

            float wanted = map is null ? 0 : Offset(v, column.Arc[k]);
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
        (route.Path, route.Costs, route.Next, route.Stale, route.Partial, route.Trailing, route.Chase, route.Request) = (points, costs, 0, false, true, true, null, 0);
        route.Beyond = route.Goal is { } goal ? Vector2.Distance(Flat(points[^1]), Flat(goal)) : 0;
    }

    /// <summary>
    /// A share between 0 and 1 that is the vehicle's own (by its id), for what differs a little from one driver to the next.
    /// </summary>
    static float Own(Vehicle v, uint salt)
    {
        uint h = (uint)v.Id.Value * 2654435761u ^ salt * 40503u;
        h ^= h >> 15;
        h *= 2246822519u;
        h ^= h >> 13;
        return (h & 0xFFFF) / 65535f;
    }

    static float Headway(Vehicle v) => HeadwayLeast + (HeadwayMost - HeadwayLeast) * Own(v, 1);

    /// <summary>
    /// How far off the trail a follower would drive <paramref name="arc"/> along it (units, to the trail's right): its own offset, and a slow
    /// drift of its own wavelength and phase about it, so no two drive the same line.
    /// </summary>
    static float Offset(Vehicle v, float arc)
    {
        float own = (Own(v, 3) * 2 - 1) * OwnOffset;
        return own + Drift * MathF.Sin(MathF.Tau * (arc / (DriftWave * (1 + Own(v, 4))) + Own(v, 5)));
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
    /// The leader is there: each follower not done gets a spot beside it, nearest first (<see cref="Spots"/>: a row beside it, then rows
    /// behind, right before left), on open ground under its whole body, and drives there on its own; one without a spot closes up on the trail.
    /// </summary>
    static void Park(VehicleColumn column, Vehicle leader, GroundMap? map)
    {
        column.Parked = true;
        var taken = new List<Vector2>();
        foreach (var v in column.Members.Skip(1))
        {
            var f = column.Followers[v];
            if (Done(v) || Spot(column, leader, v, map, taken) is not { } spot) continue;

            taken.Add(Flat(spot));
            Free(v);
            v.Route.Set(spot);
            (f.Parking, column.Places[v]) = (spot, spot);
        }
    }

    /// <summary>
    /// The first free spot for <paramref name="v"/> round the stopped <paramref name="leader"/>: beside it right and left, then in the rows
    /// behind it right, left and straight behind, each <see cref="ParkSide"/> from its neighbour and <see cref="ParkRow"/> from the row before,
    /// not taken and with open ground under the body; null when none of <see cref="ParkRows"/> rows has one.
    /// </summary>
    static Vector3? Spot(VehicleColumn column, Vehicle leader, Vehicle v, GroundMap? map, List<Vector2> taken)
    {
        var forward = Flat(leader.Forward);
        forward = forward.LengthSquared() > 1e-6f ? Vector2.Normalize(forward) : Vector2.UnitY;
        var right = new Vector2(forward.Y, -forward.X);
        float widest = column.Members.Max(m => m.Definition.Size.X), longest = column.Members.Max(m => m.Definition.Size.Z);
        float across = widest + ParkSide, back = longest + ParkRow;
        for (int row = 0; row < ParkRows; row++)
        {
            foreach (float side in row == 0 ? Beside : Behind)
            {
                var at = Flat(leader.Position) + right * (side * across) - forward * (row * back);
                if (taken.Any(t => Vector2.Distance(t, at) < across * 0.9f)) continue;
                if (!Clear(map, at, forward, right, v.Definition.Size)) continue;

                return new Vector3(at.X, leader.Position.Y, at.Y);
            }
        }

        return null;
    }

    /// <summary>
    /// Whether the ground under a body of <paramref name="size"/> at <paramref name="at"/> facing <paramref name="forward"/> (its corners, edge
    /// middles and middle, <see cref="OffsetRoom"/> wider) is worked out, open and not rough; any ground without a map.
    /// </summary>
    static bool Clear(GroundMap? map, Vector2 at, Vector2 forward, Vector2 right, Vector3 size)
    {
        if (map is null) return true;

        float halfLength = size.Z / 2 + OffsetRoom, halfWidth = size.X / 2 + OffsetRoom;
        for (int i = -1; i <= 1; i++)
        {
            for (int k = -1; k <= 1; k++)
            {
                var p = at + forward * (i * halfLength) + right * (k * halfWidth);
                if (!map.TryAt(p.X, p.Y, out byte cost) || cost > RoughCost) return false;
            }
        }

        return true;
    }

    /// <summary>
    /// How much faster than the one ahead a follower goes <paramref name="behind"/> units farther back than it should be (negative: slower, too
    /// close): nothing within <see cref="Deadband"/>, past it the speed it could brake away over the rest on its own ease (<see cref="EaseLeast"/>..
    /// <see cref="EaseMost"/>), at most <see cref="MostFaster"/> faster or <see cref="MostSlower"/> slower.
    /// </summary>
    static float Close(Vehicle v, float behind)
    {
        float past = MathF.Abs(behind) - Deadband;
        if (past <= 0) return 0;

        float ease = EaseLeast + (EaseMost - EaseLeast) * Own(v, 2);
        float speed = MathF.Sqrt(2 * ease * past);
        return behind > 0 ? MathF.Min(speed, MostFaster) : -MathF.Min(speed, MostSlower);
    }

    #endregion

    #region Ending

    /// <summary>
    /// Takes <paramref name="v"/> out of its column: it goes on its own way.
    /// </summary>
    static void Release(VehicleColumn column, Vehicle v)
    {
        column.Members.Remove(v);
        column.Places.Remove(v);
        column.Followers.Remove(v);
        Free(v);
    }

    /// <summary>
    /// <paramref name="v"/> no longer follows a trail: its searches find its way from here.
    /// </summary>
    static void Free(Vehicle v)
    {
        var route = v.Route;
        if (route.Trailing) (route.Path, route.Next, route.Costs, route.SinceAsk) = ([], 0, [], float.MaxValue);
        (route.Trailing, route.Chase) = (false, null);
    }

    /// <summary>
    /// Ends the order of every vehicle of <paramref name="failed"/>'s column (none: nothing); the vehicles it stopped, the failed one left out.
    /// </summary>
    public IReadOnlyList<Vehicle> Cancel(Vehicle failed)
    {
        if (Of(failed) is not { } column) return [];

        var others = column.Members.Where(v => v != failed && !Done(v)).ToList();
        foreach (var v in others) v.Route.Set(null);

        _columns.Remove(failed.Convoy);
        return others;
    }

    /// <summary>
    /// Forgets <paramref name="v"/> (it was removed).
    /// </summary>
    public void Forget(Vehicle v)
    {
        if (Of(v) is { } column) Release(column, v);
    }

    #endregion

    /// <summary>
    /// A point's X and Z.
    /// </summary>
    static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
