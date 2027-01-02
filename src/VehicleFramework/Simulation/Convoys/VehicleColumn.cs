using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A convoy on its way: the vehicles of one far move order going together (<see cref="VehicleConvoys.Together"/>). On the ground
/// (<see cref="GroundColumn"/>) in single file, in the order they set off in: the leader drives to the order's point as any vehicle does,
/// at a steady pace, and leaves a trail; the others set off one by one and follow the trail behind the vehicle ahead, at a gap that grows
/// with their speed. Once the leader is there, the others park about it or close up behind it. On the water (<see cref="HullColumn"/>) in a
/// formation along the route planned for the leader. A member that gets stuck, finds no way, breaks, loses its driver or is stopped ends
/// the order for all of them.
/// </summary>
internal sealed class VehicleColumn
{
    /// <summary>
    /// Once the leader is there: how near its place a follower is done (units), the speed under which it counts as stopped (units per second),
    /// and the seconds without getting farther along the trail after which it is done wherever it is.
    /// </summary>
    public const float DoneGap = 40, DoneSpeed = 5, DoneSeconds = 3;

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
    /// The members that got there: done, whatever their drivers do after (one who gets out drops the vehicle's goal).
    /// </summary>
    public readonly HashSet<Vehicle> Arrived = [];
    public readonly Dictionary<Vehicle, Follower> Followers = [];
    public bool Water => Members.Count > 0 && Members[0].Definition.Medium == VehicleMedium.Water;
    /// <summary>
    /// The leader's trail, or the hulls' route: its points and the way along it to each.
    /// </summary>
    public readonly List<Vector2> Trail = [];
    public readonly List<float> Arc = [];
    /// <summary>
    /// The leader's cap this tick (it changes a little at a time; negative: not set yet).
    /// </summary>
    public float LeaderCap = -1;
    /// <summary>
    /// How much longer the column is than it should be (units: the followers' gaps past theirs, added up; of hulls: how far the hindmost is
    /// behind).
    /// </summary>
    public float Stretch;
    /// <summary>
    /// Whether the leader is there.
    /// </summary>
    public bool Finishing;

    // A ground column.

    /// <summary>
    /// The ground's cost at each point of <see cref="Trail"/> (1: a flat cell).
    /// </summary>
    public readonly List<float> Cost = [];
    /// <summary>
    /// How each member sets off, and those let go in the order they were (the column's order).
    /// </summary>
    public readonly Dictionary<Vehicle, Departure> Departures = [];
    public readonly List<Vehicle> Departed = [];
    /// <summary>
    /// Whether it only sets its members off from their cluster one at a time and is gone once all are out (<see cref="ColumnSetOff.Scatter"/>):
    /// a group that makes no column, each then on its own way to its own place.
    /// </summary>
    public bool Scatter;
    /// <summary>
    /// The way out of the cluster (unit, toward the target), the seconds until the next look for who sets off, and the seconds nobody could
    /// while nobody moved.
    /// </summary>
    public Vector2 Way;
    public float Look, Idle;
    /// <summary>
    /// Whether it is still forming up (the leader holds at its forming point until all of them are out and closed up), how far along the trail
    /// that point is, and the seconds it has been forming.
    /// </summary>
    public bool Forming;
    public float FormArc, FormSeconds;
    /// <summary>
    /// Whether the leader waits for the others.
    /// </summary>
    public bool Waiting;
    /// <summary>
    /// Whether the followers were given their spots about the leader that is there (<see cref="ColumnParking"/>).
    /// </summary>
    public bool Parked;

    // A column of hulls.

    const float AssemblyStart = 0.5f;
    /// <summary>
    /// Whether it has its route (until then the leader's way is searched, and for a leader steered by hand it is laid anew each tick).
    /// </summary>
    public bool Routed;
    /// <summary>
    /// The leader's state (the others': <see cref="Followers"/>).
    /// </summary>
    public readonly Follower Head = new();
    /// <summary>
    /// Each member's place in the formation (null: not laid out yet), and the hulls of the column itself in their order (the others flank them).
    /// </summary>
    public Dictionary<Vehicle, HullFormation.Slot>? Layout;
    public List<Vehicle> Sequence = [];
    /// <summary>
    /// How far along the route the formation's head is (units) and its speed.
    /// </summary>
    public float Reference, Speed;
    /// <summary>
    /// The share of its own speed the slowest member keeps to (less while one is behind its place), and the seconds it has waited for one.
    /// </summary>
    public float Share = AssemblyStart, Stranded;
    /// <summary>
    /// Whether the leader has been in its place, and whether all members have been in theirs (until then they come together behind the leader).
    /// </summary>
    public bool Led, Formed;
    /// <summary>
    /// Whether the route is a line ahead of a leader steered by hand, whether the head is at the route's end, and how far they have closed up for
    /// that (0..1).
    /// </summary>
    public bool Pinned, Ending;
    public float Close;
    /// <summary>
    /// The seconds it has sailed, by which its distances sway, and those since it was last traced.
    /// </summary>
    public float Clock, TraceClock;
    /// <summary>
    /// The water's width beside the route as far as it was looked at (<see cref="HullRoute.Room"/>).
    /// </summary>
    public readonly Dictionary<int, (float Left, float Right)> Rooms = [];

    /// <summary>
    /// A member's state: the leader's, or a follower's.
    /// </summary>
    public Follower State(Vehicle v) => Followers.TryGetValue(v, out var f) ? f : Head;

    /// <summary>
    /// What a follower keeps between ticks.
    /// </summary>
    public sealed class Follower
    {
        /// <summary>
        /// How much farther along the trail (units) a follower must get to count as moving again.
        /// </summary>
        const float FarthestStep = 5;

        /// <summary>
        /// The trail point it is at, and how far along the trail it is.
        /// </summary>
        public int At;
        public float Arc;
        /// <summary>
        /// Whether it has set off along the trail.
        /// </summary>
        public bool Started;
        /// <summary>
        /// The seconds it still finds its own way back to the trail.
        /// </summary>
        public float Rejoin;
        /// <summary>
        /// Its cap this tick, and how much farther behind the vehicle ahead (a hull: behind its place) it is than it should be (units;
        /// negative: closer).
        /// </summary>
        public float Cap, Behind;
        /// <summary>
        /// The farthest along the trail it got once the leader was there, and the seconds since.
        /// </summary>
        public float Farthest = float.MinValue, Still;
        /// <summary>
        /// The spot about the leader it pulls up at (null: it closes up on the trail).
        /// </summary>
        public Vector3? Parking;

        // A hull.

        /// <summary>
        /// Whether its turn to set off has come (until then it lies still), whether it finds its own way to its line, and whether it sails in
        /// its place.
        /// </summary>
        public bool Released, Own, Joined;
        /// <summary>
        /// How far along the route its place is now, and how far across the route it is itself (units to its right).
        /// </summary>
        public float Place, Across;
        /// <summary>
        /// How far to the route's right its line is now (it slides toward its lane).
        /// </summary>
        public float Line;
        /// <summary>
        /// One of the column itself: how far off the route to its right it sails now, eased (its flankers keep their places by it).
        /// </summary>
        public float Drift;
        /// <summary>
        /// A flanker's share of its place abreast now (1: at its side, 0: tucked in astern of the hull it flanks, in narrow water).
        /// </summary>
        public float Wide = 1;
        /// <summary>
        /// A flanker in the outer lane at the formation's side, not abreast of its place: which side (1: right; 0: it is in its own lane); and
        /// whether it waits astern of them all to cross to its side.
        /// </summary>
        public float Aside;
        public bool Cross;
        /// <summary>
        /// Its place now, for the trace.
        /// </summary>
        public Vector2 Spot;

        /// <summary>
        /// Counts the seconds since it last got farther along the trail.
        /// </summary>
        public void Count(float dt)
        {
            if (Arc > Farthest + FarthestStep) (Farthest, Still) = (Arc, 0);
            else Still += dt;
        }
    }

    /// <summary>
    /// A ground member's setting off (<see cref="ColumnSetOff.Depart"/>): whether its turn came, whether it is out of the cluster it stood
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
}
