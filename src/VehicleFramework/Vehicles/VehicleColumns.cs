using System.Numerics;
using Meitou.Simulation.Movement;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A convoy on its way: the vehicles of one far move order going together (<see cref="VehicleConvoys.Together"/>), in single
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
        /// <summary>
        /// A flanking hull's share of its place abreast now (1: at its side, 0: tucked in astern of the hull it flanks, in narrow water).
        /// </summary>
        public float Wide = 1;
        /// <summary>
        /// A hull: whether it finds its own way to its line, and whether it sails in its place.
        /// </summary>
        public bool Own, Joined;
        /// <summary>
        /// A hull in the outer lane at the formation's side, not abreast of its place: which side (1: right; 0: it is in its own
        /// lane); whether it is a flanker waiting astern of them all to cross to its side; and how far to the route's right its
        /// line is now (it slides toward its lane).
        /// </summary>
        public float Aside, Line;
        public bool Cross;
        /// <summary>
        /// A hull: whether its turn to set off has come (until then it lies still).
        /// </summary>
        public bool Released;
        /// <summary>
        /// A hull's place now, for the trace.
        /// </summary>
        public Vector2 Spot;
        /// <summary>
        /// A hull of the middle: how far off the route to its right it sails now, eased (its flankers keep their places by it).
        /// </summary>
        public float Drift;
        /// <summary>
        /// A hull's place across the trail now (units to its right).
        /// </summary>
        public float Across;
        /// <summary>
        /// How far along the column's route a hull's place is now (units).
        /// </summary>
        public float Place;
        public Vector3? Parking;
    }

    public readonly Dictionary<Vehicle, Follower> Followers = [];
    /// <summary>
    /// The leader's trail: its points, the way along it to each and the ground's cost there (<see cref="GroundMap.Unit"/> a flat cell).
    /// </summary>
    public readonly List<Vector2> Trail = [];
    public readonly List<float> Arc = [], Cost = [];
    /// <summary>
    /// A column of hulls: how far the water is open for all of them to the trail's left and right at each point (units).
    /// </summary>
    public readonly List<(float Left, float Right)> Room = [];
    public bool Water => Members.Count > 0 && Members[0].Definition.Medium == VehicleMedium.Water;
    /// <summary>
    /// A column of hulls: 0 while it has no route yet (the leader's way is searched), 2 once it has.
    /// </summary>
    public int Stage;
    /// <summary>
    /// A column of hulls: how far along its route (<see cref="Trail"/>) the formation's head is (units), the formation's speed, the
    /// share of its own speed the slowest member keeps to (less while one is behind its place), the seconds it has waited for one,
    /// whether the route is a line ahead of a leader steered by hand, whether the head is at the route's end, each member's place in
    /// the formation (null: not laid out yet), the leader's state, and the water's width beside the route as far as it was looked at.
    /// </summary>
    public float Reference, Speed, Share = AssemblyStart, Stranded, TraceClock, Clock, Close;
    public bool Pinned, Ending;
    /// <summary>
    /// A column of hulls: the pace's share it starts at, whether all its members have been in their places (until then they come
    /// together behind the leader), whether the leader has been in its own, and the hulls of the column itself in their order (the others flank it).
    /// </summary>
    const float AssemblyStart = 0.5f;
    public bool Formed, Led;
    internal List<Vehicle> Sequence = [];
    internal Dictionary<Vehicle, VehicleColumns.Slot>? Layout;
    public readonly Follower Head = new();
    public readonly Dictionary<int, (float Left, float Right)> Rooms = [];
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

    /// <summary>
    /// A ground member's setting off (<see cref="VehicleColumns.Depart"/>): whether its turn came, whether it is out of the cluster it stood
    /// in, the way out it drives until then (null: none, it finds its own): first backing straight from <see cref="From"/> against
    /// <see cref="Heading"/> for <see cref="Back"/> units (the path that does it while it does), then ahead along <see cref="Exit"/>; and the
    /// seconds it has been on it.
    /// </summary>
    public sealed class Departure
    {
        public bool Released, Out, Backed;
        public IReadOnlyList<Vector3>? Exit, Backing;
        public Vector2 From, Heading;
        public float Back, Seconds;
    }

    public readonly Dictionary<Vehicle, Departure> Departures = [];
    /// <summary>
    /// A ground column: the members in the order they set off (the column's order), whether it is still forming up (the leader holds at its
    /// forming point until all of them are out and closed up), the way out of the cluster (unit, toward the target), how far along the trail
    /// the leader holds, the seconds until the next look for who sets off, the seconds nobody could while nobody moved, and the seconds it
    /// has been forming.
    /// </summary>
    public readonly List<Vehicle> Departed = [];
    /// <summary>
    /// Whether it only sets its members off from their cluster one at a time and is gone once all are out (<see cref="VehicleColumns.SetOff"/>):
    /// a group that makes no column, each then on its own way to its own place.
    /// </summary>
    public bool Scatter;
    /// <summary>
    /// The members that got there: done, whatever their drivers do after (one who gets out drops the vehicle's goal).
    /// </summary>
    public readonly HashSet<Vehicle> Arrived = [];
    public bool Forming;
    public Vector2 Way;
    public float FormArc, Look, Idle, FormSeconds;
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
    const float FormShare = 0.3f, FormSpeed = 60, ClosedGap = 100, FormMost = 120;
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
    /// the rows behind the leader's tried, and the speed they pull up at (units per second; one farther off comes on faster, braking down
    /// to it on <see cref="EaseLeast"/>).
    /// </summary>
    const float ParkSide = 30, ParkRow = 30, ParkSpeed = 60;
    const int ParkRows = 5;
    /// <summary>
    /// The places across tried in the row beside the leader (right, left, then one farther out each side) and in the rows behind it (right,
    /// left, straight behind, then farther out): a block as wide as it is deep, its farthest member nearer the point than a long tail of rows.
    /// </summary>
    static readonly float[] Beside = [1, -1, 2, -2], Behind = [1, -1, 0, 2, -2];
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
    /// How much farther along the trail (units) a follower must get to count as moving again, and the squared length under which a
    /// stretch has no direction.
    /// </summary>
    const float FarthestStep = 5, NoDirection = 1e-6f;
    /// <summary>
    /// The share of the room between two spots (<see cref="ParkSide"/> apart) within which a spot counts as taken.
    /// </summary>
    const float TakenShare = 0.9f;

    readonly Dictionary<int, VehicleColumn> _columns = [];
    /// <summary>
    /// Every vehicle, as of this tick's step.
    /// </summary>
    IReadOnlyList<Vehicle> _all = [];

    /// <summary>
    /// The column <paramref name="v"/> is in, or null.
    /// </summary>
    public VehicleColumn? Of(Vehicle v) => _columns.TryGetValue(v.Convoy, out var column) && column.Places.ContainsKey(v) ? column : null;

    /// <summary>
    /// What is left of the route of the column of hulls <paramref name="v"/> sails in, from where it is on it: its own path is only the piece of
    /// that it steers by. For a vehicle on its way out of a cluster, the way planned from there on. Else empty, also until the column has the
    /// route of its last order.
    /// </summary>
    public IReadOnlyList<Vector3> RouteAhead(Vehicle v)
    {
        if (v.Route.Planned is { } planned) return planned.Path;
        if (Of(v) is not { Water: true, Stage: 2, Trail.Count: > 1 } column) return [];

        float arc = State(column, v).Arc;
        var ahead = new List<Vector3>();
        for (int k = 0; k < column.Trail.Count; k++)
            if (column.Arc[k] > arc) ahead.Add(new Vector3(column.Trail[k].X, v.Position.Y, column.Trail[k].Y));

        return ahead;
    }

    /// <summary>
    /// Whether <paramref name="v"/> is on its way out of its ground column's cluster (<see cref="Depart"/>).
    /// </summary>
    public bool Exiting(Vehicle v) => Of(v) is { Water: false } column && column.Departures.TryGetValue(v, out var d) && d is { Released: true, Out: false };

    /// <summary>
    /// Whether <paramref name="v"/> and <paramref name="other"/> are on one ground column's trail (its leader or followers out of the cluster
    /// and not parking): the column keeps them apart, not <see cref="GroundAvoidance"/>.
    /// </summary>
    public bool Together(Vehicle v, Vehicle other)
    {
        if (v.Convoy != other.Convoy || Of(v) is not { Water: false, Scatter: false } column || Of(other) != column) return false;

        return OnTrail(column, v) && OnTrail(column, other);
    }

    static bool OnTrail(VehicleColumn column, Vehicle v) =>
        column.Departures.TryGetValue(v, out var d) && d.Out && (!column.Followers.TryGetValue(v, out var f) || f.Parking is null);

    /// <summary>
    /// The least tip of the members of the ground column <paramref name="v"/> is in (<see cref="Stability"/>; null: it is in none): the whole
    /// column takes its bends and tilted ground as its least stable member can, so the pace is one all of them hold.
    /// </summary>
    public float? Tip(Vehicle v) => Of(v) is { Water: false, Scatter: false } column ? column.Members.Min(m => Stability.Tip(m.Definition)) : null;

    /// <summary>
    /// The cap of <paramref name="v"/> as a member of a column (null: it is in none, or it is the leader of one that is there).
    /// </summary>
    public float? Cap(Vehicle v)
    {
        if (Of(v) is not { } column) return null;
        if (column.Scatter)
            return column.Departures.TryGetValue(v, out var setting) ? !setting.Released ? 0 : !setting.Out ? ExitSpeed : null : null;
        if (column.Members[0] == v) return column.Finishing ? null : column.LeaderCap;
        if (!column.Followers.TryGetValue(v, out var f)) return null;

        if (f.Parking is not { } spot) return f.Cap;

        // Far back when the leader got there, it comes on as fast as it brakes down to its parking speed over the way left.
        float left = Vector2.Distance(Flat(v.Position), Flat(spot));
        return MathF.Sqrt(ParkSpeed * ParkSpeed + 2 * EaseLeast * left);
    }

    /// <summary>
    /// Whether <paramref name="v"/> comes after <paramref name="other"/> in their column and keeps clear of it: later in the column's
    /// order, or by the hulls' rules.
    /// </summary>
    public static bool After(VehicleColumn column, Vehicle v, Vehicle other)
    {
        if (!column.Water || column.Stage != 2) return column.Members.IndexOf(v) > column.Members.IndexOf(other);

        // One on its way to its place (on a way of its own, or in an outer lane) keeps clear of one that sails in its own; a flanker of the hulls of the middle (the large ones
        // hold their course, the small ones about them keep out of their way); else the one whose place is behind.
        var (mine, theirs) = (State(column, v), State(column, other));
        if (mine.Joined != theirs.Joined) return theirs.Joined;
        if (column.Layout is { } layout && layout.TryGetValue(v, out var slot) && layout.TryGetValue(other, out var their) && slot.Side == 0 != (their.Side == 0))
            return slot.Side != 0;

        return mine.Place < theirs.Place;
    }

    /// <summary>
    /// <paramref name="v"/>'s part in its column (null: in none): lead, wait (its turn has not come), exit (on its way out), follow or done.
    /// </summary>
    public string? Role(Vehicle v)
    {
        if (Of(v) is not { } column) return null;
        if (v.Route.Reached) return "done";
        if (column.Departures.TryGetValue(v, out var d) && !d.Released) return "wait";
        if (d is { Out: false }) return "exit";
        if (column.Scatter) return "out";

        return column.Members[0] == v ? "lead" : "follow";
    }

    /// <summary>
    /// <paramref name="v"/>'s state in its column for the console and the traces (null: in none).
    /// </summary>
    public string? Describe(Vehicle v)
    {
        if (Of(v) is not { } column || Role(v) is not { } role) return null;
        if (role == "done") return role;
        if (column.Scatter) return $"set-off {role} #{column.Departed.IndexOf(v) + 1}";

        int place = column.Members.IndexOf(v);
        if (column.Members[0] == v)
            return $"lead{(role == "exit" ? " exit" : "")} {column.Stretch:0}{(column.Forming ? " forming" : "")}{(column.Waiting ? " waiting" : "")}{(column.Finishing ? " finishing" : "")} c{column.LeaderCap:0}";
        if (role is "wait" or "exit") return $"{(role == "wait" ? "waiting" : "exit")} #{place}";

        var f = column.Followers[v];
        if (!f.Started) return $"waiting #{place}";

        return $"{(v.Route.Trailing ? "trail" : "rejoin")} {f.Behind:0} #{place} c{f.Cap:0}{(column.Water ? $" {(f.Own ? "own" : "line")} wide {f.Wide:0.00}" : "")}";
    }

    #region Forming

    /// <summary>
    /// A move order's vehicles (nearest the target first) and their places: those on plain drives there that go together (<see cref="Grouped"/>)
    /// make a column when they are at least two of one medium and start <see cref="Far"/> from the target, a ground column in the order its
    /// members get out of their cluster (<see cref="Gather"/>), a sea column by <see cref="SeaLeader"/>; its leader is sent to the target itself. The same vehicles sent again while they are a column stay one, with its trail.
    /// </summary>
    public void Form(World world, VehicleSystem system, IReadOnlyList<Vehicle> ordered, IReadOnlyDictionary<Vehicle, Vector3> places, Vector3 target,
        int convoy, bool steer)
    {
        foreach (var medium in new[] { VehicleMedium.Ground, VehicleMedium.Water })
        {
            var members = ordered.Where(v => v.Definition.Medium == medium && Grouped(world, v, system.CharacterSpeeds) && places.TryGetValue(v, out var place)
                && v.Route.Goal == place && v.Route.Final is null && v.Route.Forced == 0 && !VehicleDeckRoutes.Aboard(system, v)).ToList();
            if (members.Count < 2 || Vector2.Distance(Flat(members[0].Position), Flat(target)) < Far)
            {
                if (medium == VehicleMedium.Ground) SetOff(world, system, ordered, places, target, convoy);
                continue;
            }

            // Only a column is taken on: vehicles still setting off one at a time (Scatter) have no file to keep.
            var old = _columns.FirstOrDefault(c => !c.Value.Finishing && !c.Value.Scatter && c.Value.Members.Count == members.Count && members.All(c.Value.Members.Contains));
            var column = old.Value ?? new VehicleColumn();
            if (old.Value is not null) _columns.Remove(old.Key);
            else if (medium == VehicleMedium.Water)
            {
                column.Members.AddRange(members.OrderByDescending(v => v == SeaLeader(members)));
                foreach (var v in column.Members.Skip(1)) column.Followers[v] = new VehicleColumn.Follower();
            }
            else
            {
                Gather(world, system, column, members, target);
                foreach (var v in column.Members.Skip(1)) column.Followers[v] = new VehicleColumn.Follower();
            }

            column.Places.Clear();
            column.Arrived.Clear();
            foreach (var v in column.Members) column.Places[v] = places[v];
            column.Stage = 0;   // hulls: the route is taken anew from the leader's way to this order's point

            var leader = column.Members[0];
            VehicleDeckRoutes.Start(world, system, leader, target, steer);
            column.Places[leader] = target;
            if (medium == VehicleMedium.Ground && !steer && column.Departures[leader] is { Out: false, Exit: { } exit }) PlanAhead(leader, exit);

            // Hulls whose turn to set off has not come lie still, and the leader's way is searched round them.
            if (medium == VehicleMedium.Water && !steer)
                foreach (var v in column.Members.Skip(1)) v.Route.Lying = !column.Followers[v].Released;

            // One number per column: the convoy's own for the first medium.
            int key = convoy;
            while (_columns.ContainsKey(key)) key = -key - 1;
            foreach (var v in column.Members) v.Convoy = key;
            _columns[key] = column;
            if (CombatTrace.On)
                CombatTrace.State(world, leader, "column-formed", $"{(medium == VehicleMedium.Water ? "water" : "ground")} order {string.Join(",", column.Members.Select(m => m.Id.Value))}");
        }
    }

    /// <summary>
    /// A new ground column's members as they stand, nearest the target first, and the one that sets off first in front as the leader: the
    /// one whose way out of their cluster is the shortest (<see cref="Depart"/>); when nobody has a clear way out, the foremost with a
    /// manned turret, or the foremost, and it finds its own. The others wait their turn.
    /// </summary>
    void Gather(World world, VehicleSystem system, VehicleColumn column, List<Vehicle> byFront, Vector3 target)
    {
        var middle = byFront.Aggregate(Vector2.Zero, (sum, v) => sum + Flat(v.Position)) / byFront.Count;
        var way = Flat(target) - middle;
        column.Way = way.LengthSquared() > 1 ? Vector2.Normalize(way) : Vector2.UnitY;
        column.Forming = true;
        column.FormArc = MathF.Min(byFront.Sum(v => v.Definition.Size.Z) + (byFront.Count - 1) * RestGap, way.Length() * FormShare);
        column.Members.AddRange(byFront);
        foreach (var v in byFront) column.Departures[v] = new VehicleColumn.Departure();

        var first = Next(column, system.All, system.GroundMap);
        if (first is null)
        {
            var leader = byFront.FirstOrDefault(Armed) ?? byFront[0];
            LetGo(world, column, leader, null);
            return;
        }

        LetGo(world, column, first.Value.Vehicle, first.Value.Way);
    }

    /// <summary>
    /// Has <paramref name="v"/>'s way to its goal planned from the end of <paramref name="exit"/>, its way out, while it stands
    /// (<see cref="VehicleRoute.Ahead"/>): the player sees the plan, or that there is no way, before anything moves.
    /// </summary>
    static void PlanAhead(Vehicle v, IReadOnlyList<Vector3> exit)
    {
        v.Route.Ahead = (exit[^1], Flat(exit[^1]) - Flat(exit[^2]));
        Hold(v);
    }

    /// <summary>
    /// Whether <paramref name="v"/>'s way from its way out on is still being planned.
    /// </summary>
    static bool Planning(Vehicle v) => v.Route is { Ahead: not null, Planned: null };

    /// <summary>
    /// Whether somebody is at one of the vehicle's armed weapon stations.
    /// </summary>
    static bool Armed(Vehicle v)
    {
        for (int i = 0; i < v.Stations.Length; i++)
            if (v.Stations[i].Armed && VehicleWeapons.Seat(v, i) >= 0) return true;

        return false;
    }

    /// <summary>
    /// Whether <paramref name="v"/>'s driver takes it along with the others of its order (<see cref="VehicleConvoys.Together"/>).
    /// </summary>
    static bool Grouped(World world, Vehicle v, bool characters) =>
        world.Characters.TryResolveNext(v.Driver, out int slot) && world.Characters.Cold(slot) is { } driver && VehicleConvoys.Together(driver, characters);

    #endregion

    #region Setting off

    /// <summary>
    /// A ground column setting off from where its members stand (engine choice): one at a time manoeuvres among the others. Those whose turn
    /// has not come stand still, search nothing and are closed ground for everyone else. The next one is let go once nobody released is
    /// still within <see cref="ClusterGap"/> of those waiting (looked at every <see cref="LookSeconds"/>): of those waiting, the one with the
    /// shortest way out (<see cref="ColumnExits"/>: ahead, its swept body clear of every body round it and of what those still on their way
    /// out will sweep), and so the column's order is the order they set off in. When none has a clear way out and nothing of the column
    /// moves for <see cref="IdleSeconds"/>, the foremost along the way is let go to find its own. Seconds of game time: the same in every run.
    /// </summary>
    const float LookSeconds = 0.5f, ClusterGap = 40, IdleSeconds = 3;
    /// <summary>
    /// The speed a member drives its way out at (units per second), the most seconds it may take before it finds its own way on, and how
    /// near its way's end (units past half its length) it is out.
    /// </summary>
    const float ExitSpeed = 40, ExitSeconds = 40, ExitEnd = 10;
    /// <summary>
    /// How near the backing leg's end (units) it goes ahead, and the seconds after it is let go within which the path it is given is its
    /// own still (later, a path gone means it backed off something).
    /// </summary>
    const float BackEnd = 10, ExitStart = 0.2f;
    /// <summary>
    /// How far round a member another vehicle's body counts for its way out (units).
    /// </summary>
    const float ExitReach = 1500;
    /// <summary>
    /// The ground cost past which a way out does not go (<see cref="GroundMap.Unit"/> a flat cell; about 20 degrees of slope).
    /// </summary>
    const float ExitRough = 6 * GroundMap.Unit;
    /// <summary>
    /// The speed under which a member stands (units per second).
    /// </summary>
    const float StandSpeed = 3;

    /// <summary>
    /// Each tick of a ground column: the members on their way out checked (out at their way's end, when backing off something cleared it
    /// or after <see cref="ExitSeconds"/>: then a leader drives its way to its goal and a follower finds its to the trail), and the next one let
    /// go. Nobody moves until the ways planned from their ways out are in (<see cref="PlanAhead"/>), nor while they wait for steam
    /// (<see cref="Vehicle.Awaits"/>).
    /// </summary>
    void Depart(World world, VehicleColumn column, GroundMap? map, float dt)
    {
        if (column.Members.Any(v => Planning(v) || v.Awaits))
        {
            // Sent elsewhere while on its way out, it stands until its new way is in and then goes on out as it was.
            foreach (var v in column.Members)
                if (column.Departures[v] is { Released: true, Out: false } waits)
                {
                    Hold(v);
                    (waits.Seconds, waits.Backing) = (0, waits.Backed ? null : waits.Backing);
                }

            return;
        }

        foreach (var v in column.Members)
        {
            var d = column.Departures[v];
            if (!d.Released || d.Out) continue;

            d.Seconds += dt;
            if (Exiting(v, d) is not { } why) continue;

            d.Out = true;
            Free(v);
            // Out before its way's end, it finds its way onto the one planned from there.
            v.Route.Rejoin = why != AtEnd && v.Route.PlanFor is not null;
            if (CombatTrace.On) CombatTrace.State(world, v, "column-out", $"{why} after {d.Seconds:0.0} s");
        }

        if (column.Departures.Values.All(d => d.Released)) return;
        if ((column.Look -= dt) > 0) return;

        column.Look = LookSeconds;
        if (Next(column, _all, map) is { } next)
        {
            column.Idle = 0;
            LetGo(world, column, next.Vehicle, next.Way);
            return;
        }

        bool still = column.Members.All(m => m.GroundSpeed < StandSpeed);
        column.Idle = still ? column.Idle + LookSeconds : 0;
        if (column.Idle < IdleSeconds) return;

        column.Idle = 0;
        var foremost = column.Members.Where(m => !column.Departures[m].Released).MaxBy(m => Vector2.Dot(Flat(m.Position), column.Way))!;
        LetGo(world, column, foremost, null);
    }

    /// <summary>
    /// Why a member is out when it got to the end of its way out (<see cref="Exiting(Vehicle, VehicleColumn.Departure)"/>).
    /// </summary>
    const string AtEnd = "end";

    /// <summary>
    /// Keeps <paramref name="v"/> on its way out (its backing leg's path, then the way ahead); why it is out (null: it is not): at the end,
    /// its path cleared (it got stuck and backed off something) or <see cref="ExitSeconds"/> passed.
    /// </summary>
    static string? Exiting(Vehicle v, VehicleColumn.Departure d)
    {
        var route = v.Route;
        if (d.Exit is not { } exit) return "no way";
        if (d.Seconds >= ExitSeconds) return "time";
        if (route.Reversing > 0) return null;

        if (d.Backing is { } backing && !d.Backed && Vector2.Dot(Flat(v.Position) - d.From, -d.Heading) < d.Back - BackEnd)
        {
            if (ReferenceEquals(route.Path, backing)) return null;
            if (d.Seconds > ExitStart) return "path gone";   // it backed off something: it finds its own way

            Give(route, backing);
            return null;
        }

        d.Backed = true;
        if (Ended(v, exit)) return AtEnd;
        if (ReferenceEquals(route.Path, exit)) return null;
        if (!ReferenceEquals(route.Path, d.Backing) && (d.Backing is not null || d.Seconds > ExitStart)) return "path gone";

        Give(route, exit);
        return null;
    }

    static void Give(VehicleRoute route, IReadOnlyList<Vector3> path) =>
        (route.Path, route.Costs, route.Next, route.Stale, route.Partial, route.Trailing, route.Chase, route.Request) = (path, [], 0, false, true, true, null, 0);

    /// <summary>
    /// Whether <paramref name="v"/> is at the end of its way out: within half its length and <see cref="ExitEnd"/> of its last point, or past
    /// the line across it there.
    /// </summary>
    static bool Ended(Vehicle v, IReadOnlyList<Vector3> exit)
    {
        var end = Flat(exit[^1]);
        var along = end - Flat(exit[^2]);
        float reach = v.Definition.Size.Z / 2 + ExitEnd;
        if (Vector2.Distance(Flat(v.Position), end) < reach) return true;

        return along.LengthSquared() > NoDirection && Vector2.Dot(Flat(v.Position) - end, Vector2.Normalize(along)) >= 0;
    }

    /// <summary>
    /// The next one to set off and its way out, or null: nobody while one let go is still among those waiting (on its way out or past its end),
    /// else as <see cref="Depart"/> says. The ways out of those still on theirs block it, whichever order sent them:
    /// two groups sent at once from one cluster set off into each other's ways. As if those of <paramref name="gone"/> had left already.
    /// </summary>
    (Vehicle Vehicle, ColumnExits.Way Way)? Next(VehicleColumn column, IReadOnlyList<Vehicle> all, GroundMap? map, HashSet<Vehicle>? gone = null)
    {
        var waiting = column.Members.Where(m => !column.Departures[m].Released && gone?.Contains(m) != true).ToList();
        if (waiting.Count == 0) return null;

        var waitingDiscs = new List<ColumnExits.Disc>();
        foreach (var w in waiting) ColumnExits.Discs(ColumnExits.Body.Of(w), waitingDiscs);
        foreach (var m in column.Members)
        {
            var d = column.Departures[m];
            // Out at a short way's end or with none, it still drives through the others on its own way: the next one's way out, found past
            // its body, had them meet.
            if (d.Released && ColumnExits.Gap(ColumnExits.Body.Of(m), waitingDiscs) < ClusterGap) return null;
        }

        Func<Vector2, bool>? open = map is null ? null : p =>
        {
            var cell = map.CellAt(GroundMap.CellOf(p.X), GroundMap.CellOf(p.Y));
            return cell.Cost != GroundMap.Closed && cell.Cost <= ExitRough;
        };

        (Vehicle Vehicle, ColumnExits.Way Way, float Front)? best = null;
        foreach (var v in waiting)
        {
            var blocks = new List<ColumnExits.Disc>();
            foreach (var other in all)
            {
                if (other == v || other.Carrier is not null || gone?.Contains(other) == true) continue;
                if (Vector2.Distance(Flat(other.Position), Flat(v.Position)) > ExitReach) continue;

                ColumnExits.Discs(ColumnExits.Body.Of(other), blocks);
                if ((Of(other) ?? column).Departures.TryGetValue(other, out var d) && d is { Released: true, Out: false, Exit: { } exit })
                    ColumnExits.Sweep([.. exit.Select(Flat)], ReferenceEquals(other.Route.Path, exit) ? other.Route.Next : 0, other.Definition.Size.Z,
                        2 * other.Definition.HalfWidth, blocks);
            }

            // Past the front of those still waiting; the last to go, or one alone, past the parked ones it stands among.
            var cluster = waiting.Count > 1 ? waiting.Where(w => w != v) : Parked(v, all);
            float front = cluster.Select(w => Vector2.Dot(Flat(w.Position), column.Way) + w.Definition.Radius).DefaultIfEmpty(float.MinValue).Max();
            var body = ColumnExits.Body.Of(v);
            var found = ColumnExits.Find(body, VehicleDriver.TurningCircle(v.Definition), column.Way, front, blocks, open, out int bodies, out int ground);
            if (RouteTrace.On)
                RouteTrace.Write($"column-exit {v.Definition.Id}#{v.Id.Value} turning {VehicleDriver.TurningCircle(v.Definition):0}: {(found is null ? "none" : $"{found.Length:0} back {found.Back:0}")} (ways met a body {bodies}, bad ground {ground})");
            if (found is null) continue;

            float ahead = Vector2.Dot(body.At, column.Way);
            if (best is { } b && (found.Length > b.Way.Length || found.Length == b.Way.Length && ahead <= b.Front)) continue;

            best = (v, found, ahead);
        }

        return best is { } chosen ? (chosen.Vehicle, chosen.Way) : null;
    }

    /// <summary>
    /// <paramref name="v"/>'s turn to set off came: on <paramref name="exit"/> (null: none, it is out at once and finds its own way), next
    /// in the column's order after those let go before it; the first is the leader.
    /// </summary>
    static void LetGo(World world, VehicleColumn column, Vehicle v, ColumnExits.Way? way)
    {
        var d = column.Departures[v];
        (d.Released, d.Out, d.Backed, d.Seconds, d.Exit, d.Backing, d.Back) = (true, way is null, false, 0, null, null, 0);
        if (way is not null)
        {
            float y = v.Position.Y;
            var body = ColumnExits.Body.Of(v);
            (d.From, d.Heading, d.Back) = (body.At, body.Forward, way.Back);
            d.Exit = Points(v, way);
            // The backing leg's path runs half a body on past its end: the driver holds that far short of a path's end.
            var end = body.At - body.Forward * (way.Back + body.Length / 2);
            if (way.Back > 0) d.Backing = [v.Position, new Vector3(end.X, y, end.Y)];
        }

        column.Departed.Add(v);
        Arrange(column);
        if (way is null)
        {
            v.Route.Planned = null;   // planned from a way out it does not have
            Free(v);
        }

        if (CombatTrace.On)
            CombatTrace.State(world, v, "column-set-off", $"#{column.Departed.Count} {(way is null ? "own way" : $"way out {way.Length / 10:0} m, back {way.Back / 10:0.#} m")}");
    }

    static List<Vector3> Points(Vehicle v, ColumnExits.Way way) => way.Points.Select(p => new Vector3(p.X, v.Position.Y, p.Y)).ToList();

    /// <summary>
    /// The members in the column's order: those let go in the order they were, then those waiting as they were.
    /// </summary>
    static void Arrange(VehicleColumn column)
    {
        var order = column.Departed.Where(column.Members.Contains).Concat(column.Members.Where(m => !column.Departed.Contains(m))).ToList();
        column.Members.Clear();
        column.Members.AddRange(order);
        foreach (var m in column.Members.Skip(1))
            if (!column.Followers.ContainsKey(m)) column.Followers[m] = new VehicleColumn.Follower();
    }

    /// <summary>
    /// A group sent by one order that makes no column (a short way, or not going together): those of its ground vehicles parked in a cluster
    /// (<see cref="ClusterGap"/> of each other) set off one at a time as a column's do (<see cref="Depart"/>), each on its way out and then
    /// on its own to its own place; the others wait still. Two or more, or one sent alone from among parked vehicles, else nothing is done.
    /// All their ways are planned before the first moves, each from the way out it would have with those before it gone.
    /// </summary>
    internal void SetOff(World world, VehicleSystem system, IReadOnlyList<Vehicle> ordered, IReadOnlyDictionary<Vehicle, Vector3> places, Vector3 target, int convoy)
    {
        var sent = ordered.Where(v => v.Definition.Medium == VehicleMedium.Ground && v.Definition.Walker is null && places.TryGetValue(v, out var place)
            && v.Route.Goal == place && v.Route.Final is null && v.Route.Forced == 0 && !v.Route.Steering && v.GroundSpeed < StandSpeed).ToList();
        var bodies = sent.ToDictionary(v => v, v => { var discs = new List<ColumnExits.Disc>(); ColumnExits.Discs(ColumnExits.Body.Of(v), discs); return discs; });
        var members = sent.Where(v => sent.Any(o => o != v && ColumnExits.Gap(ColumnExits.Body.Of(v), bodies[o]) < ClusterGap)).ToList();
        // One sent alone from among parked ones sets off on a way out too: squeezing out on its own way, it pushed against them.
        if (sent.Count == 1 && Parked(sent[0], system.All).Any()) members = sent;
        if (members.Count == 0 || members.Count < 2 && sent.Count > 1) return;

        var column = new VehicleColumn { Scatter = true };
        var middle = members.Aggregate(Vector2.Zero, (sum, v) => sum + Flat(v.Position)) / members.Count;
        var way = Flat(target) - middle;
        column.Way = way.LengthSquared() > 1 ? Vector2.Normalize(way) : Vector2.UnitY;
        column.Members.AddRange(members);
        foreach (var v in members)
        {
            column.Departures[v] = new VehicleColumn.Departure();
            column.Places[v] = places[v];
        }

        int key = convoy;
        while (_columns.ContainsKey(key)) key = -key - 1;
        foreach (var v in members) v.Convoy = key;
        _columns[key] = column;

        var first = Next(column, system.All, system.GroundMap);
        var gone = new HashSet<Vehicle>();
        for (var next = first; next is { } leaves; next = Next(column, system.All, system.GroundMap, gone))
        {
            PlanAhead(leaves.Vehicle, Points(leaves.Vehicle, leaves.Way));
            gone.Add(leaves.Vehicle);
        }

        if (first is null) LetGo(world, column, members[0], null);
        else LetGo(world, column, first.Value.Vehicle, first.Value.Way);
        foreach (var v in members)
            if (!column.Departures[v].Released) Hold(v);
        if (CombatTrace.On) CombatTrace.State(world, column.Departed[0], "column-formed", $"set-off {string.Join(",", members.Select(m => m.Id.Value))}");
    }

    /// <summary>
    /// The standing ground vehicles <paramref name="v"/> stands among (within <see cref="ClusterGap"/>), none it rides on or that rides.
    /// </summary>
    static IEnumerable<Vehicle> Parked(Vehicle v, IReadOnlyList<Vehicle> all)
    {
        var body = ColumnExits.Body.Of(v);
        foreach (var other in all)
        {
            if (other == v || other.Carrier is not null || v.Carrier is not null || other.Aloft || other.Definition.Medium != VehicleMedium.Ground
                || other.GroundSpeed >= StandSpeed || other.Id.Value == v.Under) continue;

            var discs = new List<ColumnExits.Disc>();
            ColumnExits.Discs(ColumnExits.Body.Of(other), discs);
            if (ColumnExits.Gap(body, discs) < ClusterGap) yield return other;
        }
    }

    /// <summary>
    /// A setting-off group's tick (<see cref="SetOff"/>): one sent elsewhere or stopped leaves it, the others go on setting off; whether it
    /// is still setting any off.
    /// </summary>
    bool Scattering(World world, int key, VehicleColumn column, GroundMap? map, float dt)
    {
        foreach (var gone in column.Members.Where(v => v.Route.Goal != column.Places[v]).ToArray()) Release(column, gone);
        if (column.Members.Count == 0) return false;

        Depart(world, column, map, dt);
        foreach (var v in column.Members)
            if (!column.Departures[v].Released) Hold(v);

        if (column.Members.Any(v => column.Departures[v] is { Released: false } or { Out: false })) return true;

        if (CombatTrace.On) CombatTrace.State(world, column.Members[0], "column-done", $"set off, {column.Members.Count} left");
        foreach (var v in column.Members.ToArray()) Release(column, v);
        return false;
    }

    /// <summary>
    /// A member that waits its turn: it stands where it is and searches nothing.
    /// </summary>
    static void Hold(Vehicle v)
    {
        var route = v.Route;
        if (route.Trailing && route.Path.Count == 0 && route.Chase is null) return;

        (route.Path, route.Costs, route.Next, route.Stale, route.Partial, route.Trailing, route.Chase, route.Request) = ([], [], 0, false, true, true, null, 0);
    }

    #endregion

    #region Driving

    /// <summary>
    /// Before the drivers drive: each column's members checked, a ground column's next member let go (<see cref="Depart"/>), its trail grown,
    /// its followers' paths and everyone's caps set; once the leader is there the followers close up and stop, and with all of them stopped
    /// the column is gone. A column's member that was told to stop on the way stops the others too (<see cref="Cancel"/>); one that can't go on
    /// stopped them before (<see cref="VehicleConvoys.Check"/>). <paramref name="characters"/>: the drivers' own speed modes hold
    /// (<see cref="SetSpeedControl"/>).
    /// </summary>
    public void Step(World world, IReadOnlyList<Vehicle> all, GroundMap? map, Func<float, float, float>? terrain, float dt, bool characters)
    {
        _all = all;
        foreach (var (key, column) in _columns.ToArray())
        {
            foreach (var v in column.Members)
                if (Done(v)) column.Arrived.Add(v);

            // Vehicles only setting off together go on without one that was told to stop (Scattering lets it go).
            if (!column.Scatter && Stopped(column) is { } stopped)
            {
                Cancel(world, key, column, stopped, "stopped");
                continue;
            }

            if (column.Scatter)
            {
                if (!Scattering(world, key, column, map, dt)) _columns.Remove(key);
                continue;
            }

            // A member sent elsewhere or no longer going with the others (Grouped) goes its own way; when the leader does, the next one leads.
            foreach (var gone in column.Members.Where(v => !column.Arrived.Contains(v) && (v.Route.Goal != column.Places[v] || !Grouped(world, v, characters))).ToArray())
            {
                if (CombatTrace.On) CombatTrace.State(world, gone, "column-left", "sent elsewhere");
                Release(column, gone);
            }

            if (column.Members.Count < 2 || column.Members.All(column.Arrived.Contains))
            {
                if (CombatTrace.On && column.Members.Count > 0) CombatTrace.State(world, column.Members[0], "column-done", $"{column.Members.Count} left");
                foreach (var v in column.Members.ToArray()) Release(column, v);

                _columns.Remove(key);
                continue;
            }

            var leader = column.Members[0];
            if (column.Followers.Remove(leader, out var was)) Lead(world, column, leader, was);
            column.Finishing |= column.Arrived.Contains(leader);
            if (column.Water)
            {
                Sail(column, leader, terrain, dt);
                continue;
            }

            Depart(world, column, map, dt);
            leader = column.Members[0];
            if (column.Followers.Remove(leader, out was)) Lead(world, column, leader, was);
            if (column.Departures[leader].Out) Grow(column, leader, map);
            Drive(world, column, leader, map, dt);
        }
    }

    /// <summary>
    /// A member whose goal was dropped on the way (not one that got there), or null.
    /// </summary>
    static Vehicle? Stopped(VehicleColumn column) => column.Members.FirstOrDefault(v => v.Route.Goal is null && !v.Route.Reached && !column.Arrived.Contains(v));

    /// <summary>
    /// Whether a member got there (its goal reached and dropped).
    /// </summary>
    static bool Done(Vehicle v) => v.Route.Goal is null && v.Route.Reached;

    /// <summary>
    /// The followers behind one another (those out on the trail in the order they are along it, then the others in the order they set off
    /// or wait), their caps, and the leader's pace; once the leader is there, each follower that closed up is done.
    /// </summary>
    void Drive(World world, VehicleColumn column, Vehicle leader, GroundMap? map, float dt)
    {
        if (column.Finishing && !column.Parked) Park(world, column, leader, map);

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
                stretch += MathF.Max(0, Follow(column, v, ahead, aheadArc, map, dt));
                if (column.Finishing && f.Started) Close(v, f, column.Arrived.Contains(ahead), dt);
            }

            aheadArc = f.Arc;
        }

        if (!column.Finishing) Pace(world, column, leader, stretch, dt);
    }

    /// <summary>
    /// The leader's cap: on its way out of the cluster <see cref="ExitSpeed"/>; while the column forms up, <see cref="FormSpeed"/> to its
    /// forming point (<see cref="VehicleColumn.FormArc"/> along its trail), held there until every follower is out and closed up to within
    /// <see cref="ClosedGap"/> of its gap (or <see cref="FormMost"/> passed); then a steady pace (<see cref="LeadShare"/> of what it is taken
    /// at (<see cref="Vehicle.Ceiling"/>), <see cref="FollowShare"/> of the slowest follower's at most; its own driver slows for the ground and the bends), less the farther the
    /// column is stretched past <see cref="Slack"/>; stopped from <see cref="WaitStretch"/> until it is down to <see cref="GoStretch"/>. It
    /// starts at <see cref="Creep"/> and changes by <see cref="LeaderEase"/> a second at most.
    /// </summary>
    static void Pace(World world, VehicleColumn column, Vehicle leader, float stretch, float dt)
    {
        column.Stretch = stretch;
        if (!column.Departures[leader].Out)
        {
            column.LeaderCap = ExitSpeed;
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
                if (CombatTrace.On) CombatTrace.State(world, leader, "column-formed-up", $"{column.FormSeconds:0.0} s{(closed ? "" : " (timed out)")}");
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
    /// <see cref="DoneGap"/> of its gap, or when it got no farther along the trail for <see cref="DoneSeconds"/>.
    /// </summary>
    static void Close(Vehicle v, VehicleColumn.Follower f, bool aheadDone, float dt)
    {
        if (f.Arc > f.Farthest + FarthestStep) (f.Farthest, f.Still) = (f.Arc, 0);
        else f.Still += dt;

        bool closed = aheadDone && f.Behind < DoneGap && v.GroundSpeed < DoneSpeed;
        if (closed || f.Still > DoneSeconds) v.Route.Arrive(v);
    }

    /// <summary>
    /// A new leader (<paramref name="was"/>: its state as a follower). On the trail with the others behind it, the trail is kept up to where it
    /// is and goes on from there; else it starts again where it is, and the others find their way to it. Either way it finds its own way
    /// to its goal from here.
    /// </summary>
    static void Lead(World world, VehicleColumn column, Vehicle leader, VehicleColumn.Follower was)
    {
        bool keep = !column.Water && was.Started && leader.Route.Trailing && column.Trail.Count > 1
            && Vector2.Distance(Flat(leader.Position), column.Trail[Math.Min(was.At, column.Trail.Count - 1)]) < RejoinFar;
        Free(leader);
        if (keep)
        {
            int count = Math.Min(was.At + 1, column.Trail.Count);
            column.Trail.RemoveRange(count, column.Trail.Count - count);
            column.Arc.RemoveRange(count, column.Arc.Count - count);
            column.Cost.RemoveRange(count, column.Cost.Count - count);
            foreach (var f in column.Followers.Values) f.At = Math.Min(f.At, count - 1);
        }
        else
        {
            column.Trail.Clear();
            column.Arc.Clear();
            column.Cost.Clear();
            column.Room.Clear();
            (column.LeaderCap, column.Stage, column.Layout) = (-1, 0, null);
            foreach (var f in column.Followers.Values) f.At = 0;
        }

        if (CombatTrace.On) CombatTrace.State(world, leader, "column-lead", keep ? "trail kept" : "trail anew");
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

        float half = column.Members.Max(m => m.Definition.HalfWidth) + ShortcutRoom;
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
    float Follow(VehicleColumn column, Vehicle v, Vehicle ahead, float aheadArc, GroundMap? map, float dt)
    {
        bool planned = map is not null;
        var f = column.Followers[v];
        var route = v.Route;
        var trail = column.Trail;
        var at = Flat(v.Position);
        float lengths = (v.Definition.Size.Z + ahead.Definition.Size.Z) / 2;
        float wanted = RestGap + Headway(v) * MathF.Max(0, v.GroundSpeed);

        // Waiting its turn, on its way out, or out before the leader left a trail: no trail and no search of its own (its way out is
        // Depart's); how far it is behind counts straight.
        var d = column.Departures[v];
        if (!d.Out || trail.Count == 0)
        {
            if (!d.Released || d.Out) Hold(v);
            (f.Started, f.Arc, f.Cap) = (false, 0, d.Released && !d.Out ? ExitSpeed : 0);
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
        f.Cap = MathF.Max(0, MathF.Max(0, ahead.GroundSpeed) + Close(v, f.Behind));

        if (own) Rejoin(column, v, f, aheadArc - lengths - wanted);
        else Trail(column, v, f, map);

        return f.Behind;
    }

    /// <summary>
    /// A follower off the trail heads for the trail point <see cref="RejoinAhead"/> ahead of it, but no farther along than
    /// <paramref name="most"/> (behind the one ahead) and no nearer than <see cref="RejoinLeast"/> (a point beside it is no way to drive),
    /// with a search of its own; its cap keeps it behind the one ahead.
    /// </summary>
    void Rejoin(VehicleColumn column, Vehicle v, VehicleColumn.Follower f, float most)
    {
        float far = Math.Clamp(most - column.Arc[f.At], RejoinLeast, RejoinAhead);
        int to = f.At;
        while (to < column.Trail.Count - 1 && column.Arc[to + 1] - column.Arc[f.At] <= far) to++;
        while (to > f.At && Under(column.Trail[to], v)) to--;

        var route = v.Route;
        if (route.Trailing) (route.Path, route.Next, route.Costs) = ([], 0, []);
        (route.Trailing, route.Chase) = (false, new Vector3(column.Trail[to].X, v.Position.Y, column.Trail[to].Y));
    }

    /// <summary>
    /// Whether <paramref name="point"/> lies under another vehicle than <paramref name="v"/> (within its footprint's radius and
    /// <paramref name="v"/>'s half width): no point to plan to.
    /// </summary>
    bool Under(Vector2 point, Vehicle v)
    {
        foreach (var other in _all)
            if (other != v && other.Carrier is null && Vector2.Distance(point, Flat(other.Position)) < other.Definition.Radius + v.Definition.HalfWidth) return true;

        return false;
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
        float half = v.Definition.HalfWidth;
        for (int j = 0; j < count; j++)
        {
            int k = from + j;
            var along = k + 1 < trail.Count ? trail[k + 1] - trail[k] : k > 0 ? trail[k] - trail[k - 1] : Flat(v.Forward);
            along = along.LengthSquared() > NoDirection ? Vector2.Normalize(along) : Vector2.UnitY;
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

    /// <summary>
    /// A slow wave between -1 and 1 that is the hull's own (two sines of its own periods and phases): what its distances in a
    /// column of hulls sway by, so the formation breathes and no two hulls move alike.
    /// </summary>
    static float Wave(Vehicle v, uint salt, float seconds) =>
        WaveMain * MathF.Sin(MathF.Tau * (seconds / (SwayLong * (1 + Own(v, salt))) + Own(v, salt + 1)))
        + WaveSecond * MathF.Sin(MathF.Tau * (seconds / (SwayShort * (1 + Own(v, salt + 2))) + Own(v, salt + 3)));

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
    /// The leader is there: each follower not done gets a spot beside it not on one that is, nearest first (<see cref="Spots"/>: a row beside it, then rows
    /// behind, right before left), on open ground under its whole body, and drives there on its own; one without a spot closes up on the trail.
    /// </summary>
    static void Park(World world, VehicleColumn column, Vehicle leader, GroundMap? map)
    {
        column.Parked = true;
        // One already stopped where its order ended (right behind the leader) holds the spot it stands on.
        var taken = column.Members.Skip(1).Where(Done).Select(v => Flat(v.Position)).ToList();
        int parked = 0, waiting = 0;
        foreach (var v in column.Members.Skip(1))
        {
            var f = column.Followers[v];
            if (Done(v)) continue;
            if (Spot(column, leader, v, map, taken) is not { } spot)
            {
                waiting++;
                continue;
            }

            taken.Add(Flat(spot));
            Free(v);
            v.Route.Set(spot);
            v.Route.Placed = true;
            (f.Parking, column.Places[v]) = (spot, spot);
            parked++;
        }

        if (CombatTrace.On) CombatTrace.State(world, leader, "column-park", $"{parked} to spots, {waiting} close up on the trail");
    }

    /// <summary>
    /// The first free spot for <paramref name="v"/> round the stopped <paramref name="leader"/>: beside it, then in the rows behind it, across
    /// as <see cref="Beside"/> and <see cref="Behind"/> say, each <see cref="ParkSide"/> from its neighbour and <see cref="ParkRow"/> from the row before,
    /// not taken and with open ground under the body; null when none of <see cref="ParkRows"/> rows has one.
    /// </summary>
    static Vector3? Spot(VehicleColumn column, Vehicle leader, Vehicle v, GroundMap? map, List<Vector2> taken)
    {
        var forward = Flat(leader.Forward);
        forward = forward.LengthSquared() > NoDirection ? Vector2.Normalize(forward) : Vector2.UnitY;
        var right = new Vector2(forward.Y, -forward.X);
        float widest = column.Members.Max(m => 2 * m.Definition.HalfWidth), longest = column.Members.Max(m => m.Definition.Size.Z);
        float across = widest + ParkSide, back = longest + ParkRow;
        for (int row = 0; row < ParkRows; row++)
        {
            foreach (float side in row == 0 ? Beside : Behind)
            {
                var at = Flat(leader.Position) + right * (side * across) - forward * (row * back);
                if (taken.Any(t => Vector2.Distance(t, at) < across * TakenShare)) continue;
                if (!Clear(map, at, forward, right, v.Definition.Size)) continue;

                return new Vector3(at.X, leader.Position.Y, at.Y);
            }
        }

        return null;
    }

    /// <summary>
    /// Whether the ground under a body of <paramref name="size"/> at <paramref name="at"/> facing <paramref name="forward"/> (its corners, edge
    /// middles and middle, <see cref="OffsetRoom"/> wider) is open and not too rough to drive onto (<see cref="ExitRough"/>: a spot on a
    /// hillside's slope is one), its blocks worked out now if they are not yet (asked only once, as the leader gets there); any ground without
    /// a map.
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
                if (map.CellAt(GroundMap.CellOf(p.X), GroundMap.CellOf(p.Y)).Cost > ExitRough) return false;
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

    #region Hulls

    /// <summary>
    /// A column of hulls. Along the route: the samples' spacing (units), how far ahead a hull's path is laid
    /// (units, and seconds of its speed), and how far the water beside the route is looked at past the formation's half width.
    /// </summary>
    const float RouteStep = 40, PathAhead = 500, PathSeconds = 15, RoomMore = 40;
    /// <summary>
    /// The formation: the water between two hulls one behind the other (units), between a flanker and the hull it flanks past half
    /// the width of the column's widest hull (a flanker clears that one too when it is the next or the one before), and between a
    /// tucked-in flanker and the one ahead of it. The distances sway (<see cref="Wave"/>): by this share at most, each hull its own
    /// way, over these seconds (two waves, each period between its least and twice that).
    /// </summary>
    const float AsternGap = 300, FlankGap = 100, TuckGap = 60, Sway = 0.15f, SwayLong = 60, SwayShort = 25;
    /// <summary>
    /// The weights of a <see cref="Wave"/>'s two sines.
    /// </summary>
    const float WaveMain = 0.6f, WaveSecond = 0.4f;
    /// <summary>
    /// How fast a flanker tucks in astern of its hull where the water is narrow and comes out again (per second), how far ahead it
    /// looks for that (seconds of the formation's speed, and units), how much more water it wants before it comes out (units), how
    /// much water past its own width a hull keeps to its side, and how far along the route a hull's own place is off its slot (a share
    /// of the gap astern).
    /// </summary>
    const float WideRate = 0.1f, WideSeconds = 12, WideAhead = 150, WideMore = 20, SeaRoom = 10;
    /// <summary>
    /// The pace: how far behind its place a hull may be, past what its own speed makes up in <see cref="CatchSeconds"/>, before the
    /// slowest one eases off (units), over how much more it comes down to
    /// <see cref="LagShare"/> of its speed, from how far behind it slows further and where it waits, how fast its share changes (per
    /// second), and the seconds it waits before the one behind counts as stuck.
    /// </summary>
    const float LagFree = 60, LagSpan = 400, LagShare = 0.5f, LagWait = 1000, LagStop = 1500, ShareRate = 0.05f, StrandSeconds = 120, CatchSeconds = 10;
    /// <summary>
    /// Keeping its place: how much faster than the formation a hull goes per unit behind its place (per second), no faster than it
    /// stops for its place again on this braking (units per second squared: far behind it makes all the speed it has), how much
    /// slower ahead of it at most (units per second), the share of the formation's speed it keeps ahead of its place, the gap it keeps behind another of its column in its
    /// water (units) and how much faster than that one it may close per unit of gap past it (per second).
    /// </summary>
    const float StationGain = 0.12f, CloseEase = 2, MostCloser = 60, AheadShare = 0.5f, ClearGap = 40, ClearRate = 0.3f;
    /// <summary>
    /// Coming to its place: how far off its line a hull finds a way of its own to it (units past its half width) and how near it
    /// follows the line again, how far ahead of it along the line it heads at least (or 1.5 of its length), the seconds of the formation's speed it heads
    /// ahead of its place, how far that point moves before it searches again, and the seconds
    /// it finds its own way after backing off something.
    /// </summary>
    const float JoinFar = 120, JoinNear = 50, JoinAhead = 200, JoinSeconds = 8, JoinMove = 120, JoinAfterStuck = 8;
    /// <summary>
    /// How near the route's end the formation's head counts as there, and how far past its last place and half its length a hull's
    /// path is laid (units).
    /// </summary>
    const float EndNear = 150, PastEnd = 40;
    /// <summary>
    /// The lanes (<see cref="Lane"/>): how far behind its place along the route past its own length a flanker takes the outer lane
    /// (units), how near its place it comes in, how near its place astern a crossing flanker goes over, and how fast a hull's line
    /// slides sideways (a share of its speed, and the least speed counted).
    /// </summary>
    const float WaitOut = 150, WaitIn = 60, CrossNear = 50, LaneShare = 0.3f, LaneLeast = 20;
    /// <summary>
    /// Coming together: the share of the slowest member's speed the leader keeps to until all are in their places, and how near
    /// its place a hull counts as in it (units). Arriving: how hard a hull brakes to its last place (units per second squared), how
    /// near it the slowest speed it comes in at applies, that speed, the water between two hulls of the column at the route's end,
    /// and over how much of the way to it they close up to that (units).
    /// </summary>
    const float AssemblyShare = 0.5f, FormedGap = 80, ArriveEase = 2, ArriveNear = 8, ArriveCreep = 4, ArriveGap = 150, CloseOver = 1500;
    /// <summary>
    /// How far off the route a hull of the column takes its flankers with it at most (units), over how long (s), and how near the
    /// route its line must be for its flankers to come in beside it.
    /// </summary>
    const float DriftMost = 250, DriftSeconds = 3, SettledNear = 30;
    /// <summary>
    /// The length (units) of the line laid ahead of a leader steered by hand, and the seconds over which the formation's speed follows its
    /// head's.
    /// </summary>
    const float PinnedLine = 5000, SpeedSeconds = 2;
    /// <summary>
    /// The stretches ahead (<see cref="Along"/>) looked at for the nearest.
    /// </summary>
    const int AlongReach = 3;
    /// <summary>
    /// How near its place across the route (units) a flanker is abreast of it, the share of the slowest member's speed under which the
    /// formation counts as stalled, the share of its own speed a hull finding its own way at least keeps to, how far ahead along the
    /// line it heads at least (its lengths), the seconds between trace lines, and the distance (units) that stands for no end to a path.
    /// </summary>
    const float AbreastNear = 5, StrandShare = 0.02f, OwnCapShare = 0.3f, JoinLengths = 1.5f, TraceEvery = 5, FarBeyond = 1e6f;

    /// <summary>
    /// A hull's place in the formation: how far to the route's right and how far behind the formation's head its middle is (units),
    /// how much farther back it lies tucked in astern of the hull it flanks, its row from the head, and the open water between it
    /// and the hull it flanks (what its distance to that one sways by).
    /// </summary>
    internal readonly record struct Slot(float Side, float Back, float Tuck, int Rank, float Play = 0);

    /// <summary>
    /// How many turrets a hull has (manned or not: what it can do, which does not change from one order to the next), and its class.
    /// </summary>
    static int Guns(Vehicle v) => v.Definition.Stations.Sum(s => s.Weapons.Count);
    static HullClass ClassOf(Vehicle v) => (v.Definition.Hull ?? new WaterHull()).Class;

    /// <summary>
    /// The hull that leads (engine choice): the one with the most turrets among the large ones, else among the medium ones, the small
    /// ones, the carriers; with no turret anywhere, the first of those classes that has a hull. Of equals, the first given.
    /// </summary>
    static Vehicle SeaLeader(List<Vehicle> members)
    {
        HullClass[] classes = [HullClass.Large, HullClass.Medium, HullClass.Small, HullClass.Carrier];
        foreach (bool armed in new[] { true, false })
            foreach (var cls in classes)
                if (members.Where(v => ClassOf(v) == cls && (!armed || Guns(v) > 0)).OrderByDescending(Guns).FirstOrDefault() is { } best) return best;

        return members[0];
    }

    /// <summary>
    /// The formation (engine choice): one column and its flankers. The column: the leader; then the carriers and the hulls without a
    /// turret; then the medium and large ones with turrets; within each group as they lie along the route, the foremost first
    /// (<paramref name="arcs"/>; none: as they are). The small ones with turrets flank the column's rows after the leader's, one to the
    /// left and one to the right of each, the carriers' first (the heaviest first), each on the side it lies on where it can; those
    /// left over sail two abreast astern. With no medium or large one with turrets to close the column, the hindmost small one does. The column's hulls
    /// in their order, for setting off.
    /// </summary>
    static (Dictionary<Vehicle, Slot> Slots, List<Vehicle> Sequence) Layout(VehicleColumn column, IReadOnlyDictionary<Vehicle, float> across, IReadOnlyDictionary<Vehicle, float>? arcs)
    {
        static float Length(Vehicle v) => v.Definition.Size.Z;
        static float Beam(Vehicle v) => v.Definition.Size.X;
        float Arc(Vehicle v) => arcs?.GetValueOrDefault(v) ?? 0;

        var lead = column.Members[0];
        var rest = column.Members.Skip(1).OrderByDescending(Arc).ToList();
        var small = rest.Where(v => Guns(v) > 0 && ClassOf(v) == HullClass.Small).ToList();
        var guarded = rest.Where(v => ClassOf(v) == HullClass.Carrier || Guns(v) == 0).ToList();
        var guards = rest.Except(small).Except(guarded).ToList();
        var sequence = new List<Vehicle> { lead };
        sequence.AddRange(guarded);
        sequence.AddRange(guards);
        if (guards.Count == 0 && guarded.Count > 0 && small.Count > 0)
        {
            sequence.Add(small[^1]);
            small.RemoveAt(small.Count - 1);
        }

        var slots = new Dictionary<Vehicle, Slot> { [lead] = new Slot(0, 0, 0, 0) };
        float back = 0;
        int rank = 0;
        float Astern(Vehicle a, Vehicle b) => (Length(a) + Length(b)) / 2 + AsternGap;
        for (int k = 1; k < sequence.Count; k++)
        {
            back += Astern(sequence[k - 1], sequence[k]);
            slots[sequence[k]] = new Slot(0, back, 0, ++rank);
        }

        // The flankers go to the carriers first, the heaviest first, then to the column's other rows in their order: to each the two
        // nearest along the route, the one farther to the right on its right; one alone on the side it lies on.
        float widest = sequence.Max(Beam);
        foreach (var row in sequence.Skip(1).OrderByDescending(v => ClassOf(v) == HullClass.Carrier).ThenByDescending(v => ClassOf(v) == HullClass.Carrier ? v.Mass : 0))
        {
            var flankers = small.OrderBy(v => MathF.Abs(Arc(v) - Arc(row))).Take(2).OrderByDescending(v => across.GetValueOrDefault(v)).ToList();
            small.RemoveAll(flankers.Contains);
            float tuck = 0;
            var tucked = row;
            for (int j = 0; j < flankers.Count; j++)
            {
                var v = flankers[j];
                float side = flankers.Count == 1 ? MathF.Sign(across.GetValueOrDefault(v) - across.GetValueOrDefault(row) + 0.001f) : j == 0 ? 1 : -1;
                float play = FlankGap + widest / 2;
                tuck += (Length(tucked) + Length(v)) / 2 + TuckGap;
                tucked = v;
                slots[v] = new Slot(side * ((Beam(row) + Beam(v)) / 2 + play), slots[row].Back, tuck, slots[row].Rank, play);
            }
        }

        // The small ones left over: two abreast astern of the column, about the route.
        var last = sequence[^1];
        for (int k = 0; k < small.Count; k += 2)
        {
            var pair = small.Skip(k).Take(2).OrderByDescending(v => across.GetValueOrDefault(v)).ToList();
            back += Astern(last, pair[0]);
            last = pair[0];
            rank++;
            for (int j = 0; j < pair.Count; j++)
            {
                float side = pair.Count == 1 ? 0 : (j == 0 ? 1 : -1) * (pair.Max(Beam) + FlankGap) / 2;
                slots[pair[j]] = new Slot(side, back, j == 0 ? 0 : (Length(pair[0]) + Length(pair[1])) / 2 + TuckGap, rank, pair.Count == 1 ? 0 : FlankGap / 2);
            }
        }

        return (slots, sequence);
    }

    static float Depth(VehicleColumn column) => column.Members.Max(m => VehiclePaths.HoldOf(m).Depth);

    /// <summary>
    /// The member the others keep their places by: the slowest (of several, the largest), which sails the route as fast as it goes.
    /// </summary>
    static Vehicle Slowest(VehicleColumn column) =>
        column.Members.OrderBy(v => v.Ceiling).ThenByDescending(v => v.Definition.Size.X * v.Definition.Size.Z).ThenBy(v => v.Id.Value).First();

    /// <summary>
    /// The point <paramref name="arc"/> along the column's route and the way the route goes there; past either end, on along its first
    /// or last stretch.
    /// </summary>
    static (Vector2 At, Vector2 Along) On(VehicleColumn column, float arc)
    {
        var (route, arcs) = (column.Trail, column.Arc);
        int k = arcs.BinarySearch(arc);
        k = Math.Clamp(k >= 0 ? k : ~k - 1, 0, route.Count - 2);
        var along = route[k + 1] - route[k];
        along = along.LengthSquared() > NoDirection ? Vector2.Normalize(along) : Vector2.UnitY;
        return (route[k] + along * (arc - arcs[k]), along);
    }

    /// <summary>
    /// How far along the route <paramref name="at"/> is and how far to its right, by the nearest of the stretches from
    /// <paramref name="from"/> on (a few ahead: a hull does not jump to a later part of a route that comes back past it); the stretch
    /// taken is kept in <paramref name="from"/>.
    /// </summary>
    static (float Arc, float Across) Along(VehicleColumn column, Vector2 at, ref int from)
    {
        var (route, arcs) = (column.Trail, column.Arc);
        float best = float.MaxValue, arc = 0, across = 0;
        int taken = from;
        for (int k = Math.Clamp(from, 0, route.Count - 2); k <= Math.Min(from + AlongReach, route.Count - 2); k++)
        {
            var leg = route[k + 1] - route[k];
            float length = MathF.Max(leg.Length(), 1e-3f);
            var along = leg / length;
            float t = Vector2.Dot(at - route[k], along);

            // The ends go on as lines; between, a stretch is its own length.
            float held = Math.Clamp(t, k == 0 ? float.MinValue : 0, k == route.Count - 2 ? float.MaxValue : length);
            float distance = Vector2.Distance(at, route[k] + along * held);
            if (distance >= best) continue;

            (best, taken, arc, across) = (distance, k, arcs[k] + held, Vector2.Dot(at - route[k], new Vector2(along.Y, -along.X)));
        }

        from = taken;
        return (arc, across);
    }

    /// <summary>
    /// How far the water is deep enough for every member to the route's left and right at <paramref name="arc"/> (the terrain at every
    /// heightmap sample out to <paramref name="most"/>; kept per <see cref="RouteStep"/>).
    /// </summary>
    static (float Left, float Right) Room(VehicleColumn column, Func<float, float, float> terrain, float arc, float depth, float most)
    {
        int key = (int)MathF.Floor(arc / RouteStep);
        if (column.Rooms.TryGetValue(key, out var known)) return known;

        var (at, along) = On(column, key * RouteStep);
        var right = new Vector2(along.Y, -along.X);
        float Reach(Vector2 side)
        {
            const float step = Meitou.Data.World.WorldLayout.SampleSpacing;
            for (float d = 0; d <= most; d += step)
            {
                var p = at + side * d;
                if (terrain(p.X, p.Y) > Meitou.Data.World.WorldWater.Height - depth) return MathF.Max(0, d - step);
            }

            return most;
        }

        return column.Rooms[key] = (Reach(-right), Reach(right));
    }

    /// <summary>
    /// A member's state: the leader's, or a follower's.
    /// </summary>
    static VehicleColumn.Follower State(VehicleColumn column, Vehicle v) =>
        column.Followers.TryGetValue(v, out var f) ? f : column.Head;

    /// <summary>
    /// Whether <paramref name="v"/> sails on its line in a column of hulls (not on a way of its own to it).
    /// </summary>
    public bool Stationed(Vehicle v) => Of(v) is { Water: true, Stage: 2 } column && State(column, v).Joined;

    /// <summary>
    /// A hull's place in its column and how it comes to it, for the trace; null in none.
    /// </summary>
    public (Vector2 Spot, string Mode)? Traced(Vehicle v)
    {
        if (Of(v) is not { Water: true, Stage: 2 } column) return null;

        var f = State(column, v);
        return (f.Spot, Mode(f));
    }

    /// <summary>
    /// Whether <paramref name="v"/> is in a column of hulls on its way (not at its route's end, where a hull may beach).
    /// </summary>
    public bool Sailing(Vehicle v) => Of(v) is { Water: true, Stage: 2, Pinned: false, Ending: false };

    /// <summary>
    /// The column's route taken from the leader's own way once that is found (again after each new order), or, while the leader is
    /// steered by hand, a line ahead of it; false while there is none yet (everyone lies still, and nobody searches a way of its own).
    /// With a new route the formation is laid out.
    /// </summary>
    static bool Routed(VehicleColumn column, Vehicle leader)
    {
        var route = leader.Route;
        column.Pinned = route.Steering && route.Goal is not null;
        if (column.Pinned)
        {
            var at = Flat(leader.Position);
            var ahead = Vector2.Normalize(Flat(leader.Forward) + new Vector2(0, 1e-6f));
            Take(column, [at, at + ahead * PinnedLine]);
            column.Stage = 0;
            if (column.Layout is null) (column.Layout, column.Sequence) = Layout(column, column.Members.ToDictionary(v => v, _ => 0f), null);
            foreach (var state in column.Followers.Values) state.At = 0;

            return true;
        }

        // The leader let go of the helm and lies where it was brought: so do the others.
        if (column.Stage == 0 && Done(leader))
        {
            foreach (var v in column.Members.Skip(1))
                if (!Done(v)) v.Route.Arrive(v);

            return false;
        }

        bool fresh = !route.Trailing && route.Chase is null && route.Path.Count > 1 && !route.Stale && route.Request == 0;
        if (!fresh && column.Stage == 2) return true;
        if (!fresh)
        {
            foreach (var v in column.Members.Skip(1))
            {
                var waiting = v.Route;
                (waiting.Path, waiting.Costs, waiting.Next, waiting.Partial, waiting.Trailing, waiting.Chase, waiting.Request, waiting.Beyond) = ([v.Position], [], 0, true, true, null, 0, FarBeyond);
                column.Followers[v].Cap = 0;
            }

            return false;
        }

        Take(column, [.. route.Path.Skip(Math.Max(0, route.Next - 1)).Select(Flat)]);
        var across = new Dictionary<Vehicle, float>();
        var arcs = new Dictionary<Vehicle, float>();
        foreach (var v in column.Members)
        {
            var state = State(column, v);
            state.At = 0;
            (arcs[v], across[v]) = Along(column, Flat(v.Position), ref state.At);
            (state.Started, state.Own, state.Joined, state.Cross, state.Aside, state.Farthest, state.Still) = (false, false, false, false, 0, float.MinValue, 0);
        }

        (column.Layout, column.Sequence) = Layout(column, across, arcs);
        (column.Stage, column.Speed, column.Stranded) = (2, 0, 0);
        RouteTrace.Write($"column route {column.Trail.Count} points, {column.Arc[^1]:0} long; "
            + string.Join(", ", column.Members.Select(v => $"{v.Definition.Id}#{v.Id.Value} side {column.Layout[v].Side:0} back {column.Layout[v].Back:0} makes {v.Ceiling:0}")));
        return true;
    }

    static void Take(VehicleColumn column, List<Vector2> points)
    {
        column.Trail.Clear();
        column.Arc.Clear();
        column.Rooms.Clear();
        foreach (var p in points)
        {
            if (column.Trail.Count > 0 && Vector2.Distance(p, column.Trail[^1]) < 1) continue;

            column.Arc.Add(column.Trail.Count == 0 ? 0 : column.Arc[^1] + Vector2.Distance(p, column.Trail[^1]));
            column.Trail.Add(p);
        }

        if (column.Trail.Count == 1)
        {
            column.Trail.Add(column.Trail[0] + Vector2.UnitY);
            column.Arc.Add(1);
        }
    }

    /// <summary>
    /// A column of hulls for one tick. The members share the leader's planned route and one formation,
    /// measured back along the route from its head. They set off one at a time (<see cref="SetOff"/>): the leader at once; each
    /// next hull of the column once the one before it is in its place and its own has come up to it; a flanker once the hull it
    /// flanks is in its place. Each makes all the speed it has until it is in its place (the leader's: the foremost, far enough
    /// ahead for the next one's place to have reached that one); from then the leader keeps to <see cref="AssemblyShare"/> of the
    /// slowest member's speed. Those whose turn has not come lie still, closed water for the others' ways (the route was searched round
    /// them). A hull under way comes to its place and keeps it (<see cref="Keep"/>); none runs up on another
    /// (<see cref="Clear(VehicleColumn)"/>). Once all are in their places the formation is formed: from then on its head is where
    /// the slowest member is, which sails as fast as it goes, eases off while one is behind its place, and waits for one far behind
    /// (<see cref="Pace"/>). At the route's end each hull stops at its own place. While they wait for steam (<see cref="Vehicle.Awaits"/>)
    /// nothing of this goes on, nor any of its clocks: only the route is taken.
    /// </summary>
    static void Sail(VehicleColumn column, Vehicle leader, Func<float, float, float>? terrain, float dt)
    {
        if (leader.Awaits && column.Stage == 2 || !Routed(column, leader) || leader.Awaits) return;

        if (column.Layout is null || column.Layout.Count != column.Members.Count || column.Members.Any(v => !column.Layout.ContainsKey(v)))
            (column.Layout, column.Sequence) = Layout(column, column.Members.ToDictionary(v => v, v => State(column, v).Across),
                column.Pinned ? null : column.Members.ToDictionary(v => v, v => State(column, v).Arc));

        var layout = column.Layout;
        float length = column.Pinned ? float.MaxValue : column.Arc[^1], depth = Depth(column);
        float most = layout.Values.Max(s => MathF.Abs(s.Side)) + column.Members.Max(m => m.Definition.Size.X) / 2 + SeaRoom + RoomMore;
        (float Left, float Right) Water(float arc) => terrain is null ? (most, most) : Room(column, terrain, arc, depth, most);

        // Where each is, and whether a flanker has the water for its side over the stretch ahead.
        var stretch = new float[layout.Values.Max(s => s.Rank) + 1];
        var drift = new float[stretch.Length];
        foreach (var v in column.Members)
        {
            var f = State(column, v);
            var slot = layout[v];
            (f.Arc, f.Across) = Along(column, Flat(v.Position), ref f.At);
            if (slot.Side != 0)
            {
                float room = float.MaxValue, needed = MathF.Abs(slot.Side) + v.Definition.Size.X / 2 + SeaRoom + (f.Wide < 1 ? WideMore : 0);
                for (float arc = f.Arc; arc <= f.Arc + WideAhead + column.Speed * WideSeconds; arc += RouteStep)
                    room = MathF.Min(room, slot.Side > 0 ? Water(arc).Right : Water(arc).Left);

                float wide = room >= needed ? 1 : 0;
                f.Wide = f.Started ? f.Wide + Math.Clamp(wide - f.Wide, -WideRate * dt, WideRate * dt) : wide;
            }
            else f.Wide = 1;

            // Its line starts where it is, as far as the formation's lanes go.
            if (!f.Started || !f.Released) f.Line = Math.Clamp(f.Across, -most - FlankGap, most + FlankGap);
            f.Started = true;
            stretch[slot.Rank] = MathF.Max(stretch[slot.Rank], (1 - f.Wide) * slot.Tuck);

            // The flankers of a hull of the column keep their places by where it sails, not by where it should: beside the route by
            // as much as it is.
            if (slot.Side == 0 && slot.Rank > 0 && f.Released)
            {
                f.Drift += (Math.Clamp(f.Across, -DriftMost, DriftMost) - f.Drift) * MathF.Min(1, dt / DriftSeconds);
                drift[slot.Rank] = f.Drift;
            }
        }

        // A row lies farther back by what the rows ahead of it are stretched: their flankers tucked in astern.
        var slowest = Slowest(column);
        float deepest = layout.Values.Max(s => s.Back) + stretch.Sum() + column.Members.Max(m => m.Definition.Size.Z) + TuckGap;
        float Back(Vehicle v)
        {
            var slot = layout[v];
            if (State(column, v).Cross) return deepest + v.Definition.Size.Z / 2;   // crossing to its side: astern of them all

            // Coming to the route's end they close up: each gap of the column down to ArriveGap.
            float back = slot.Back + (1 - State(column, v).Wide) * slot.Tuck - slot.Rank * (AsternGap - ArriveGap) * column.Close;
            for (int r = 0; r < slot.Rank; r++) back += stretch[r];

            // Its distance to the one ahead sways, its own way; not the slowest one's, by which the others keep their places (they
            // would all sway as one).
            return v != slowest ? back + Sway / 2 * AsternGap * Wave(v, 6, column.Clock) : back;
        }

        // A flanker's distance to the hull it flanks sways too.
        float Side(Vehicle v, VehicleColumn.Follower f)
        {
            var slot = layout[v];
            return slot.Side == 0 ? 0 : (slot.Side + MathF.Sign(slot.Side) * Sway * slot.Play * Wave(v, 9, column.Clock)) * f.Wide + drift[slot.Rank];
        }

        column.Clock += dt;

        // The formation's head: the leader while they come together, then the slowest (steered by hand: the leader).
        var pace = column.Pinned || !column.Formed ? leader : slowest;
        if (Done(pace)) (column.Reference, column.Speed) = (length, 0);
        else
        {
            column.Reference = MathF.Min(length, State(column, pace).Arc + Back(pace));
            column.Speed += (MathF.Max(0, pace.GroundSpeed) - column.Speed) * MathF.Min(1, dt / SpeedSeconds);
        }

        column.Ending = length - column.Reference < EndNear;
        column.Close = Math.Clamp(1 - (length - column.Reference - EndNear) / CloseOver, 0, 1);

        // The leader's place: the foremost of them all, with the next one's place come up to that one (its turn comes at once).
        // Until it is there it makes its own speed: it has not joined the column yet either.
        var second = column.Sequence.Skip(1).FirstOrDefault(v => column.Members.Contains(v) && !Done(v));
        column.Led |= column.Formed || column.Members.All(v => v == leader || State(column, v).Arc < State(column, leader).Arc)
            && (second is null || State(column, second).Arc <= column.Reference - Back(second) + WaitIn);
        bool leads = column.Led;
        foreach (var v in column.Members)
        {
            if (layout[v].Side == 0 || Done(v)) continue;

            // The hull it flanks is still sliding over to the column's line: the flanker keeps to the outer lane until it is there.
            var flanked = column.Sequence.FirstOrDefault(m => layout[m].Rank == layout[v].Rank);
            bool settled = flanked is null || Done(flanked) || MathF.Abs(State(column, flanked).Line) < SettledNear;
            Lane(column, v, State(column, v), drift[layout[v].Rank], Back, settled);
        }

        SetOff(column, Back, leads);

        float worst = 0;
        bool formed = true;
        Vehicle? hindmost = null;
        foreach (var v in column.Members)
        {
            var f = State(column, v);
            if (Done(v)) continue;

            // Steered by hand, the leader is the formation's head and goes as it is steered.
            if (column.Pinned && v == leader)
            {
                (f.Cap, f.Behind, f.Place, f.Joined, f.Own) = (float.MaxValue, 0, 0, true, false);
                continue;
            }

            float back = Back(v);
            v.Route.Lying = !f.Released;
            if (!f.Released)
            {
                // Its turn has not come: it lies where it is.
                var route = v.Route;
                (route.Path, route.Costs, route.Next, route.Stale, route.Partial, route.Trailing, route.Chase, route.Request, route.Beyond) = ([v.Position], [], 0, false, true, true, null, 0, FarBeyond);
                (f.Cap, f.Place, f.Behind, f.Own, f.Joined, f.Still, formed) = (0, column.Reference - back, column.Reference - back - f.Arc, false, false, 0, false);
                if (RouteTrace.On) f.Spot = Flat(v.Position);
                continue;
            }

            // Its lane, and its line: it slides over to the lane as it goes, it does not turn across.
            // (The outer lane too lies beside where the flanked hull sails, not where it should.)
            float wanted = f.Aside != 0 ? f.Aside * (most - RoomMore + FlankGap + v.Definition.Size.X / 2) + drift[layout[v].Rank]
                : Side(v, f);
            // On a way of its own it is on its line again as soon as it is within the formation's lanes: from there it slides in.
            if (f.Own && f.Rejoin <= 0) f.Line = Math.Clamp(f.Across, -most - FlankGap, most + FlankGap);
            float slide = LaneShare * MathF.Max(v.GroundSpeed, LaneLeast) * dt;
            f.Line += Math.Clamp(wanted - f.Line, -slide, slide);
            float lag = Keep(column, v, f, column.Reference - back, length - back, f.Line, Water, dt);
            formed &= f.Joined && MathF.Abs(f.Behind) < FormedGap;
            if (v == pace) f.Cap = leads ? slowest.Ceiling * column.Share : v.Ceiling;
            else
            {
                // What it makes up by itself within CatchSeconds is nothing to slow for.
                lag -= MathF.Max(0, v.Ceiling - slowest.Ceiling) * CatchSeconds;
                if (lag > worst) (worst, hindmost) = (lag, v);
            }

            // To its last place it comes in slowly, and is done there, or where it got no farther once the head is there.
            float left = length - back - f.Arc;
            f.Cap = MathF.Min(f.Cap, left > ArriveNear ? MathF.Sqrt(2 * ArriveEase * left) : left > 0 ? ArriveCreep : 0);
            if (f.Arc > f.Farthest + FarthestStep) (f.Farthest, f.Still) = (f.Arc, 0);
            else f.Still += dt;

            bool there = MathF.Abs(left) < DoneGap && !f.Own, stopped = column.Ending && f.Still > DoneSeconds;
            if ((there || stopped) && v.GroundSpeed < DoneSpeed) v.Route.Arrive(v);
        }

        Clear(column);
        column.Formed |= formed;
        column.LeaderCap = column.Head.Cap;
        column.Stretch = worst;
        if (!column.Pinned) Pace(column, worst, hindmost, dt);

        if (RouteTrace.On && (column.TraceClock += dt) >= TraceEvery)
        {
            column.TraceClock = 0;
            RouteTrace.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"column head {column.Reference:0}/{length:0} speed {column.Speed:0.0} share {column.Share:0.00}{(column.Formed ? " formed" : "")}{(column.Ending ? " ending" : "")}: ")
                + string.Join(", ", column.Members.Select(v => { var f = State(column, v); return string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"{v.Definition.Id}#{v.Id.Value}{(v == pace ? "*" : "")} {(Done(v) ? "done" : Mode(f))} behind {f.Behind:0} off {f.Across - f.Line:0} v{v.GroundSpeed:0.0} c{MathF.Min(f.Cap, 999):0}"); })));
        }
    }

    /// <summary>
    /// How a hull comes to its place now, for the trace.
    /// </summary>
    static string Mode(VehicleColumn.Follower f) => !f.Released ? "wait" : f.Own ? "own" : f.Cross ? "cross" : f.Aside != 0 ? "aside" : "line";

    /// <summary>
    /// Whose turn it is to set off (engine choice): the leader at once; each next hull of the column once the one before it is in
    /// its place (the leader: the foremost of them all, <paramref name="leads"/>) and its own place has come up to within
    /// <see cref="WaitIn"/> of it (one that lies ahead of its place waits for it: under way it would cut in ahead of the one before;
    /// one that lies behind sets off at once and makes all the speed it has), so they leave the others in the column's order and
    /// nobody has to pass anybody; a flanker once the hull it flanks is in its place and its own place has come up to within
    /// <see cref="WaitIn"/> of it (one that lies ahead waits for it, one that lies behind sets off at once). Steered by hand, or with the head at the route's end, all of them.
    /// </summary>
    static void SetOff(VehicleColumn column, Func<Vehicle, float> back, bool leads)
    {
        var sequence = column.Sequence.Where(column.Members.Contains).ToList();
        bool all = column.Pinned || column.Ending;
        for (int k = 0; k < sequence.Count; k++)
        {
            var f = State(column, sequence[k]);
            if (k == 0 || all || Done(sequence[k])) f.Released = true;
            if (f.Released) continue;

            // The one before it is in its place (the leader: the foremost of them all), and its own place has come up to it.
            var before = State(column, sequence[k - 1]);
            bool placed = Done(sequence[k - 1]) || before.Released && (k == 1 ? leads : before.Joined && MathF.Abs(before.Behind) < FormedGap);
            if (!placed || f.Arc > column.Reference - back(sequence[k]) + WaitIn) break;

            f.Released = true;
        }

        // A flanker: once the hull it flanks is in its place (one of those astern of the column: once all of the column is under way).
        bool under = sequence.All(v => State(column, v).Released);
        foreach (var v in column.Members)
        {
            var f = State(column, v);
            if (sequence.Contains(v) || f.Released) continue;

            var flanked = sequence.FirstOrDefault(m => column.Layout![m].Rank == column.Layout[v].Rank);
            bool ready = flanked is null ? under : Done(flanked) || State(column, flanked) is { Released: true, Joined: true } row && MathF.Abs(row.Behind) < FormedGap;
            f.Released = all || ready && f.Arc <= column.Reference - back(v) + WaitIn;
        }
    }

    /// <summary>
    /// Which lane a flanker sails in (engine choice): its own, beside its place, or the outer one at the formation's side
    /// (<see cref="VehicleColumn.Follower.Aside"/>), where nothing of the formation lies in its way. Behind its place by more than its
    /// length + <see cref="WaitOut"/> it comes up in the outer lane, and comes in when its place is within <see cref="WaitIn"/>
    /// abreast; it keeps to the outer lane too while the hull it flanks is not on the column's line yet (not <paramref name="settled"/>). One on the wrong side of the hull it flanks takes that side when its other side is free, changes places with its
    /// fellow when both are, and else crosses astern of them all: its place lies there (<paramref name="back"/> says so) until the
    /// formation has passed it, then it goes over to its own side's outer lane and comes up.
    /// </summary>
    static void Lane(VehicleColumn column, Vehicle v, VehicleColumn.Follower f, float beside, Func<Vehicle, float> back, bool settled)
    {
        var layout = column.Layout!;
        var slot = layout[v];
        float rel = f.Across - beside, here = rel >= 0 ? 1 : -1;
        float ahead = f.Arc - (column.Reference - back(v));
        if (f.Cross)
        {
            if (ahead < CrossNear || here == MathF.Sign(slot.Side)) (f.Cross, f.Aside) = (false, MathF.Sign(slot.Side));
            return;
        }

        if (!settled) f.Aside = f.Aside != 0 ? f.Aside : here;
        else if (MathF.Abs(ahead) < WaitIn) f.Aside = 0;
        else if (f.Aside == 0 && ahead < -(v.Definition.Size.Z + WaitOut)) f.Aside = here;

        if (MathF.Abs(rel) < AbreastNear || here == MathF.Sign(slot.Side) || f.Aside == MathF.Sign(slot.Side)) return;

        var fellow = column.Members.FirstOrDefault(m => m != v && layout[m].Rank == slot.Rank && layout[m].Side * slot.Side < 0);
        if (fellow is null) layout[v] = slot with { Side = -slot.Side };
        else if (!State(column, fellow).Cross && MathF.Sign(State(column, fellow).Across - beside) == MathF.Sign(slot.Side))
            (layout[v], layout[fellow]) = (slot with { Side = -slot.Side }, layout[fellow] with { Side = -layout[fellow].Side });
        else (f.Cross, f.Aside) = (true, here);
    }

    /// <summary>
    /// The share of the slowest member's speed the formation's head keeps to:
    /// <see cref="AssemblyShare"/> while they come together; formed, all of it with nobody behind its place, less the farther the
    /// hindmost is behind past <see cref="LagFree"/>, down to <see cref="LagShare"/>. For one behind by <see cref="LagWait"/> and
    /// more it slows further and waits. The share changes slowly: nobody's speed swings with it. Once it has waited
    /// <see cref="StrandSeconds"/>, the one behind is not coming: its order ends as stuck, which stops the convoy.
    /// </summary>
    static void Pace(VehicleColumn column, float worst, Vehicle? hindmost, float dt)
    {
        float wanted = worst < LagWait
            ? 1 - (1 - LagShare) * Math.Clamp((worst - LagFree) / LagSpan, 0, 1)
            : LagShare * Math.Clamp(1 - (worst - LagWait) / (LagStop - LagWait), 0, 1);
        if (!column.Formed) wanted = MathF.Min(wanted, AssemblyShare);
        column.Share += Math.Clamp(wanted - column.Share, -ShareRate * dt, ShareRate * dt);
        column.Stranded = column.Share < StrandShare && !column.Ending ? column.Stranded + dt : 0;
        if (column.Stranded < StrandSeconds || hindmost is null) return;

        RouteTrace.GiveUp(hindmost, "left behind by its convoy");
        hindmost.Route.Set(null);
        hindmost.Route.Failure = RouteFailure.Stuck;
    }

    /// <summary>
    /// One hull's tick. Its place is <paramref name="place"/> along the route (at the route's end: <paramref name="last"/>) and
    /// <paramref name="side"/> to its right. Near its line it follows the route ahead of it, off to its side as far as the water lets
    /// it, at the formation's speed, faster or slower by how far it is off its place. Farther than <see cref="JoinFar"/> off its
    /// line (until within <see cref="JoinNear"/>), behind the route's start, or after backing off something, it searches a way of its own to a point of its
    /// line ahead of its place and sails that as fast as it goes. How far behind its place it is, with its way to its line (units):
    /// what the slowest eases off for.
    /// </summary>
    static float Keep(VehicleColumn column, Vehicle v, VehicleColumn.Follower f, float place, float last, float side,
        Func<float, (float Left, float Right)> water, float dt)
    {
        var route = v.Route;
        float half = v.Definition.Size.X / 2;
        float off = MathF.Abs(f.Across - side);
        (f.Place, f.Behind) = (place, place - f.Arc);

        Vector3 Line(float arc)
        {
            var (on, along) = On(column, arc);
            var (left, right) = water(arc);
            float room = MathF.Max(0, (side > 0 ? right : left) - half - SeaRoom);
            var p = on + new Vector2(along.Y, -along.X) * (MathF.Sign(side) * MathF.Min(MathF.Abs(side), room));
            return new Vector3(p.X, v.Position.Y, p.Y);
        }

        f.Rejoin = MathF.Max(0, f.Rejoin - dt);
        if (route.Reversing > 0) f.Rejoin = JoinAfterStuck;
        if (RouteTrace.On) f.Spot = Flat(Line(place));

        // Behind the route's start there is no route, only the line its first stretch lies on, which nobody searched: from there
        // a hull finds its own way to the route.
        f.Own = off > half + (f.Own ? JoinNear : JoinFar) || f.Rejoin > 0 || f.Arc < 0;
        f.Joined = !f.Own && f.Aside == 0 && !f.Cross;
        if (f.Own)
        {
            float to = MathF.Min(MathF.Max(f.Arc + MathF.Max(JoinAhead, JoinLengths * v.Definition.Size.Z), place + (f.Behind > 0 ? column.Speed * JoinSeconds : 0)), last);
            to = MathF.Max(to, MathF.Min(RouteStep, last));
            var point = Line(to);
            if (route.Trailing) (route.Path, route.Next, route.Costs, route.SinceAsk) = ([], 0, [], float.MaxValue);
            if (route.Chase is not { } chased || Vector3.Distance(chased, point) > JoinMove)
            {
                route.Chase = point;
                route.Stale = route.Path.Count > 0;
            }

            route.Trailing = false;
            f.Cap = f.Behind > 0 ? float.MaxValue : MathF.Max(column.Speed * AheadShare, v.Ceiling * OwnCapShare);
            return MathF.Max(0, f.Behind) + off / 2;
        }

        // Behind its place it closes as fast as it can stop for it again: it has not joined the column until it is there.
        float closing = f.Behind > 0 ? MathF.Min(f.Behind * StationGain, MathF.Sqrt(2 * CloseEase * f.Behind)) : MathF.Max(f.Behind * StationGain, -MostCloser);
        f.Cap = MathF.Max(column.Speed * AheadShare, column.Speed + closing);
        if (column.Speed < 1) f.Cap = MathF.Max(0, closing);

        // The path ends past its last place: the driver holds half a length short of a path's end, the column stops it at the place.
        float end = MathF.Min(f.Arc + RouteStep + MathF.Max(PathAhead, v.GroundSpeed * PathSeconds), last + v.Definition.Size.Z / 2 + PastEnd);
        var points = new List<Vector3>();
        for (float arc = MathF.Min(f.Arc + RouteStep, end); ; arc = MathF.Min(arc + RouteStep, end))
        {
            points.Add(Line(arc));
            if (arc >= end) break;
        }

        (route.Path, route.Costs, route.Next, route.Stale, route.Partial, route.Trailing, route.Chase, route.Request) = (points, [], 0, false, true, true, null, 0);
        route.Beyond = FarBeyond;
        return MathF.Max(0, f.Behind);
    }

    /// <summary>
    /// No hull runs up on another of its column: behind one that is ahead of it along the route and in its water across it (both half
    /// widths and <see cref="SeaRoom"/>) and near it in fact, it goes no faster than that one, plus <see cref="ClearRate"/> of the gap
    /// between them past <see cref="ClearGap"/>. Not behind one whose place is behind its own, nor behind one whose turn has not come: that
    /// one lies still until the others have passed it, closed water their ways are searched round (queued behind it, the leader stopped
    /// for good and with it the column).
    /// </summary>
    static void Clear(VehicleColumn column)
    {
        foreach (var v in column.Members)
        {
            var f = State(column, v);
            if (Done(v)) continue;

            foreach (var other in column.Members)
            {
                if (other == v) continue;

                var ahead = State(column, other);
                if (!ahead.Released && !Done(other)) continue;

                float gap = ahead.Arc - f.Arc - (other.Definition.Size.Z + v.Definition.Size.Z) / 2;
                // Not behind one in its own lane whose place is behind its own (it waits there for its place to come up, and is gone
                // round, HullEvasion: or the two wait for each other); behind one still on its way out of the lane, it waits.
                bool queued = f.Aside != 0 && ahead.Aside == f.Aside;   // one outer lane: as they come
                if (ahead.Place < f.Place && !Done(other) && !queued && ahead.Joined) continue;
                if (ahead.Arc <= f.Arc || MathF.Abs(ahead.Across - f.Across) > (other.Definition.Size.X + v.Definition.Size.X) / 2 + SeaRoom) continue;
                if (Vector2.Distance(Flat(v.Position), Flat(other.Position)) > gap + other.Definition.Size.Z + v.Definition.Size.Z) continue;

                f.Cap = MathF.Min(f.Cap, MathF.Max(0, other.GroundSpeed + (gap - ClearGap) * ClearRate));
            }
        }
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
        column.Departures.Remove(v);
        column.Departed.Remove(v);
        Free(v);
    }

    /// <summary>
    /// <paramref name="v"/> no longer follows a trail: it drives the way planned ahead for it (<see cref="VehicleRoute.Planned"/>), or its searches
    /// find its way from here.
    /// </summary>
    static void Free(Vehicle v)
    {
        var route = v.Route;
        if (route.Trailing) (route.Path, route.Next, route.Costs, route.SinceAsk) = ([], 0, [], float.MaxValue);
        (route.Trailing, route.Chase) = (false, null);
        if (route.Planned is { } planned && route.Goal is { } goal) route.Drive(goal, planned.Path, planned.Costs);
        route.Ahead = null;
    }

    /// <summary>
    /// Ends the order of every vehicle of <paramref name="failed"/>'s column, which does not go on for <paramref name="why"/> (its own order is
    /// the caller's): a convoy stops as a whole (<see cref="VehicleConvoys.Halt"/>: the others one order sent). Members the combat AI took over
    /// left the column before and fight on. Whether it stopped any.
    /// </summary>
    public bool Cancel(World world, Vehicle failed, string why) => Of(failed) is { } column && Cancel(world, failed.Convoy, column, failed, why);

    bool Cancel(World world, int key, VehicleColumn column, Vehicle failed, string why)
    {
        if (CombatTrace.On) CombatTrace.State(world, failed, "column-cancel", why);
        var others = column.Members.Where(v => v != failed && !Done(v) && !column.Arrived.Contains(v)).ToList();
        foreach (var v in others) v.Route.Halt(v);

        _columns.Remove(key);
        return others.Count > 0;
    }

    /// <summary>
    /// Forgets <paramref name="v"/> (it was removed).
    /// </summary>
    public void Forget(Vehicle v)
    {
        if (Of(v) is { } column) Release(column, v);
    }

    #endregion

    static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
