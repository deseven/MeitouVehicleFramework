using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Why a driver gave its order up.
/// </summary>
internal enum RouteFailure
{
    None,
    /// <summary>
    /// It got stuck too often.
    /// </summary>
    Stuck,
    /// <summary>
    /// No way leads on from where it is.
    /// </summary>
    NoWay,
    /// <summary>
    /// The search for its way ran out of time (<see cref="RoutePlanner.Ask.Limit"/>).
    /// </summary>
    NoTime,
    /// <summary>
    /// A hull ran aground on its way in a convoy.
    /// </summary>
    Aground,
    /// <summary>
    /// The player called its plan off.
    /// </summary>
    Cancelled,
}

/// <summary>
/// Where a driver takes its vehicle: the goal, the path the vehicle follows there and the state of the follower.
/// </summary>
internal sealed class VehicleRoute
{
    /// <summary>
    /// How long after the last of the held button's orders pressing it again goes on with direct control at once (seconds of the player's,
    /// <see cref="VehicleSystem.ClockSpeed"/>).
    /// </summary>
    public const float SteerGap = 0.5f;

    // The order.

    /// <summary>
    /// The goal (null: none, the vehicle stops and holds).
    /// </summary>
    public Vector3? Goal;
    /// <summary>
    /// The move order's own goal while it is reached in stages (<see cref="VehicleDeckRoutes"/>: off a deck, to a ramp's approach point, the
    /// leg on the deck), <see cref="Goal"/> being the stage's; null otherwise.
    /// </summary>
    public Vector3? Final;
    /// <summary>
    /// The way a leg on a deck is driven (1 forward, -1 backing; 0: the driver picks, as usual).
    /// </summary>
    public sbyte Forced;
    /// <summary>
    /// Its trip aboard, off or about a carrier's deck (<see cref="VehicleDeckRoutes"/>), kept with <see cref="Final"/>; null otherwise.
    /// </summary>
    public DeckTrip? Trip;
    /// <summary>
    /// Whether it is under direct control, by a held button's orders (<see cref="PlayerMoves"/>): the driver aims straight at the goal.
    /// </summary>
    public bool Steering;
    /// <summary>
    /// Whether the goal is its own place among several vehicles one order sent (<see cref="VehicleConvoys.Send"/>).
    /// </summary>
    public bool Group;
    /// <summary>
    /// Whether the goal is a spot already chosen with room for the vehicle (a column's parking spot): its plan ends there as it is
    /// (<see cref="GoalFit"/> moved one beside another's spot away, the others' spots being closed to it).
    /// </summary>
    public bool Placed;
    /// <summary>
    /// Whether a search that finds no way to the goal ends the move as reached, not as failed (a column's hull sent to its station or
    /// its mooring: it goes on with the column from where it is).
    /// </summary>
    public bool Lenient;
    /// <summary>
    /// The combat AI's steer (<see cref="VehicleCombat"/>): <see cref="Goal"/> is its point, driven straight at as direct control is, at the
    /// speed it gives (<see cref="TacticalDriver.Drive"/>); no search, no arrival. Null: not the AI's.
    /// </summary>
    public TacticalSteer? Tactic;
    /// <summary>
    /// The combat AI's speed for a leg it drives by near searches (<see cref="Seek"/>; units per second): the driver's cap besides its own.
    /// </summary>
    public float Pace = float.MaxValue;
    /// <summary>
    /// How the driver takes its path's ground on the combat AI's leg (<see cref="Seek"/>): its costs over <see cref="Roughness"/> (1: as
    /// planned; a fight's share, <see cref="GroundFeel.Fight"/>), and no slower for them than <see cref="RoughFloor"/> (units per second: pressed
    /// by hostiles). Tilt and crests are taken as ever.
    /// </summary>
    public float Roughness = 1, RoughFloor;

    // How it ended.

    /// <summary>
    /// Whether the goal was dropped because it was reached (<see cref="Arrive"/>), not given up or stopped.
    /// </summary>
    public bool Reached;
    /// <summary>
    /// Whether a hull's driver (<see cref="HullHelm.Stop"/>) or an aircraft's pilot takes its way off now: direct control was let go or, of a
    /// hull, its order ended, at its goal (<see cref="Arrive"/>) or before it (<see cref="Halt"/>); decided by the user: it stops then with all it
    /// has. One on the ground needs none: without a goal its brakes are on.
    /// </summary>
    public bool Stopping;
    /// <summary>
    /// How long a hull has been <see cref="Stopping"/> (seconds).
    /// </summary>
    public float StoppingFor;
    /// <summary>
    /// Why the driver gave its order up this tick (<see cref="VehicleSystem"/> tells the player and clears it).
    /// </summary>
    public RouteFailure Failure;

    // The path.

    /// <summary>
    /// The path's points (empty while the first one is asked for or when none was found).
    /// </summary>
    public IReadOnlyList<Vector3> Path = [];
    /// <summary>
    /// The ground cost of the way to each point of <see cref="Path"/> (<see cref="GroundPaths.Found.Costs"/>; empty: unknown).
    /// </summary>
    public IReadOnlyList<float> Costs = [];
    /// <summary>
    /// The index of the path point the vehicle drives toward.
    /// </summary>
    public int Next;
    /// <summary>
    /// Whether <see cref="Path"/> was found for an earlier goal of the same order's kind: it is driven on, not braked for, until the goal's
    /// own is in.
    /// </summary>
    public bool Stale;
    /// <summary>
    /// Whether <see cref="Path"/> ends on the way to the goal, not at it, and how far its end is from the goal (units; 0 at it).
    /// </summary>
    public bool Partial;
    public float Beyond;

    // Its searches (VehiclePaths).

    /// <summary>
    /// A ground vehicle's planned way: the goal its <see cref="Path"/> was planned for (null: none yet, it waits), and the plan in flight
    /// (0: none).
    /// </summary>
    public Vector3? PlanFor;
    public long PlanRequest;
    /// <summary>
    /// A vehicle that first drives a way out of where it stands parked (<see cref="ColumnSetOff"/>): where that way ends and the heading
    /// there, from where its way to the goal is planned before it moves (null: nothing planned ahead), and the plan once it is in, driven when
    /// it is out.
    /// </summary>
    public (Vector3 At, Vector2 Heading)? Ahead;
    public (IReadOnlyList<Vector3> Path, IReadOnlyList<float> Costs)? Planned;
    /// <summary>
    /// Whether it must get back onto its planned path (pushed off it, or backed off something), and how many tries at that failed in a row.
    /// </summary>
    public bool Rejoin;
    public int RejoinFails;
    /// <summary>
    /// The path request in flight (0: none), and the goal it was made for.
    /// </summary>
    public long Request;
    public Vector3? Asked;
    /// <summary>
    /// The target of its near search in flight (a column's follower's, or its way back onto its path).
    /// </summary>
    public Vector3 NearTarget;
    /// <summary>
    /// The point its near searches head for instead of the goal (a column's follower finding its way back to the trail); null otherwise.
    /// </summary>
    public Vector3? Chase;
    /// <summary>
    /// Near searches in a row whose way turned off the one it drives (<see cref="VehiclePaths"/>: not taken until they agree).
    /// </summary>
    public int Disagree;
    /// <summary>
    /// Near searches in a row that found no way worth driving.
    /// </summary>
    public int Fails;
    /// <summary>
    /// Seconds since the last path request, and the player's seconds since the last move order given, taken or refused.
    /// </summary>
    public float SinceAsk = float.MaxValue, SinceOrder = float.MaxValue;

    // Its column's.

    /// <summary>
    /// Whether <see cref="Path"/> is laid by its column (<see cref="VehicleColumns"/>: the leader's trail, a hull's line, its way out of a
    /// cluster): no search is asked for it (<see cref="Trail"/>).
    /// </summary>
    public bool Trailing;
    /// <summary>
    /// A hull that lies still until its turn to set off in its column comes: closed water for the others' searches.
    /// </summary>
    public bool Lying;

    // How near it is.

    /// <summary>
    /// The nearest it got to the goal within the arrival slack (<see cref="Arrival"/>; units), and the seconds since it last got nearer;
    /// whether it was ever farther than the slack on this order (one that starts near gets less of it).
    /// </summary>
    public float Nearest = float.MaxValue, NoCloser;
    public bool CameIn;
    /// <summary>
    /// The least way it had left on this order (along its path) and the seconds since that last shrank by <see cref="Arrival"/>'s
    /// progress step.
    /// </summary>
    public float Best = float.MaxValue, SinceBest;

    // Its manoeuvres.

    /// <summary>
    /// Whether the driver is backing up to the goal.
    /// </summary>
    public bool Backing;
    /// <summary>
    /// How far it has backed up since it last faced its way (units; <see cref="VehicleDriver"/> lets it back only so far).
    /// </summary>
    public float Backed;
    /// <summary>
    /// Seconds left of the backing leg of a turn in several points (<see cref="TurningRound"/>: no room for a loop to a way behind it), and how far
    /// that leg has still to back (units).
    /// </summary>
    public float Swing, SwingLeft;
    /// <summary>
    /// Seconds the vehicle has stood though its driver wants it to go (<see cref="Pedals.Starting"/> opens the throttle by it).
    /// </summary>
    public float Stall;

    // Getting stuck (StuckWatch).

    /// <summary>
    /// Seconds the vehicle has pushed without getting anywhere.
    /// </summary>
    public float Stuck;
    /// <summary>
    /// Where the vehicle last got stuck (null: nowhere on this order).
    /// </summary>
    public Vector2? StuckAt;
    /// <summary>
    /// Path searches asked again for this goal after getting stuck.
    /// </summary>
    public int Retries;
    /// <summary>
    /// How often its way round another vehicle was asked for from about one spot (<see cref="StuckWatch.Round"/>), and that spot.
    /// </summary>
    public float Detours;
    public Vector2 DetourAt;
    /// <summary>
    /// Seconds left of backing off after getting stuck, at most, how far it has still to go for it (units), and the throttle's sign
    /// meanwhile (1 ahead, -1 back).
    /// </summary>
    public float Reversing, EscapeLeft, Escape = -1;
    /// <summary>
    /// The spots the vehicle got stuck at, closed for its searches until their tick, and one it got stuck at this tick, not yet among them (the
    /// driver knows no tick).
    /// </summary>
    public readonly List<(Vector2 At, float Radius, long Until)> Blocks = [];
    public (Vector2 At, float Radius)? Blocked;

    // A hull's.

    /// <summary>
    /// How a hull's helmsman takes the goal (<see cref="HelmZones"/>): decided once for an order to a hull sent alone, taken again every
    /// tick under direct control; null: not decided (an order not yet driven, or one for a group, a column or the combat AI, which navigate).
    /// </summary>
    public Helm? Helm;
    /// <summary>
    /// The heading a hull's slide keeps (radians, its <see cref="Vehicle.Yaw"/> as the slide started; null: not sliding) and whether its
    /// driver is bringing it back (<see cref="HullHelm"/>: past a few degrees off it, until it is near it again). An angle, not a rate
    /// (decided with the user: the way to the point comes first, not fighting the sea).
    /// </summary>
    public float? Heading;
    public bool Correcting;
    /// <summary>
    /// The side a hull comes round on toward an aim behind it (1 to starboard, -1 to port; 0: none chosen), kept until the aim is ahead
    /// (<see cref="HullCourse.TurnSide"/>: the side with open water).
    /// </summary>
    public float TurnSide;
    /// <summary>
    /// A hull's grounding on this order (<see cref="HullAground"/>): the seconds it has lain on the bed making no way, the seconds left of its
    /// helmsman's try to get it off (0: not trying), the way it tries (1 ahead, -1 astern) and the side it pushes to, where it went aground and
    /// how often on this order.
    /// </summary>
    public float Grounded, Refloat, RefloatWay, RefloatSide;
    public Vector2? GroundedAt;
    public int Groundings;

    // For the trace (RouteTrace).

    /// <summary>
    /// The point the driver steers for now.
    /// </summary>
    public Vector2 Aim;
    /// <summary>
    /// Seconds since the driver's speed was last logged.
    /// </summary>
    public float TraceClock;

    /// <summary>
    /// Sets the combat AI's point and how it is driven (<see cref="Tactic"/>), the rest of the route dropped when it was not the AI's already.
    /// </summary>
    public void Steer(Vector3 point, TacticalSteer steer)
    {
        if (Tactic is null) Set(null);
        (Goal, Tactic) = (point, steer);
    }

    /// <summary>
    /// Sets the combat AI's point to be reached by near searches (<see cref="Chase"/>) and followed as a path: a new route when it was not one
    /// already, else the point moved on once it moved further than <paramref name="moved"/>. Lenient: a way that gets nowhere ends without a
    /// failure.
    /// </summary>
    public void Seek(Vector3 point, float moved)
    {
        if (Tactic is not null || Chase is not { } chased)
        {
            Set(point);
            (Chase, Lenient) = (point, true);
            return;
        }

        if (Vector3.Distance(chased, point) <= moved) return;

        (Goal, Chase, Stale) = (point, point, Path.Count > 0);
    }

    /// <summary>
    /// Sets a new goal (null: none) and drops the old path, the order's stages and everything the driver kept for them: a new field is set
    /// back here. Kept: what counts over orders (<see cref="SinceAsk"/>, <see cref="SinceOrder"/>), <see cref="Failure"/>, which its reader
    /// clears, what means something only beside a field set back here (<see cref="SwingLeft"/>, <see cref="EscapeLeft"/>,
    /// <see cref="DetourAt"/>, <see cref="NearTarget"/>) and the trace's.
    /// </summary>
    public void Set(Vector3? goal)
    {
        (Goal, Final, Forced, Trip, Steering, Group, Placed, Lenient) = (goal, null, 0, null, false, false, false, false);
        (Tactic, Pace, Roughness, RoughFloor) = (null, float.MaxValue, 1, 0);
        (Reached, Stopping, StoppingFor) = (false, false, 0);
        (Path, Costs, Next, Stale, Partial, Beyond) = ([], [], 0, false, false, 0);
        (PlanFor, PlanRequest, Ahead, Planned, Rejoin, RejoinFails) = (null, 0, null, null, false, 0);
        (Request, Asked, Chase, Disagree, Fails) = (0, null, null, 0, 0);
        (Trailing, Lying) = (false, false);
        (Nearest, NoCloser, CameIn, Best, SinceBest) = (float.MaxValue, 0, false, float.MaxValue, 0);
        (Backing, Backed, Swing, Stall) = (false, 0, 0, 0);
        (Stuck, StuckAt, Retries, Detours, Reversing, Escape, Blocked) = (0, null, 0, 0, 0, -1, null);
        Blocks.Clear();
        (Helm, Heading, Correcting, TurnSide) = (null, null, false, 0);
        (Grounded, Refloat, RefloatWay, RefloatSide, GroundedAt, Groundings) = (0, 0, 0, 0, null, 0);
    }

    /// <summary>
    /// The order ends without having got there, for <paramref name="why"/>.
    /// </summary>
    public void Fail(RouteFailure why)
    {
        Set(null);
        Failure = why;
    }

    /// <summary>
    /// Follows a path its column lays (<see cref="Trailing"/>; none: it stands), <paramref name="beyond"/> what is left past its end
    /// (<see cref="Beyond"/>). No search of its own is asked or waited for.
    /// </summary>
    public void Trail(IReadOnlyList<Vector3> path, IReadOnlyList<float> costs, float beyond) =>
        (Path, Costs, Next, Stale, Partial, Beyond, Trailing, Chase, Request) = (path, costs, 0, false, true, beyond, true, null, 0);

    /// <summary>
    /// Drops the path its column laid, if it follows one: its searches find its way from here, the first at once.
    /// </summary>
    public void LeaveTrail()
    {
        if (Trailing) (Path, Next, Costs, SinceAsk) = ([], 0, [], float.MaxValue);
        Trailing = false;
    }

    /// <summary>
    /// Drives the way planned for <paramref name="goal"/> from here on, as it is.
    /// </summary>
    public void Drive(Vector3 goal, IReadOnlyList<Vector3> path, IReadOnlyList<float> costs)
    {
        (Path, Costs, Next, Stale, Partial, Beyond) = (path, costs, 0, false, false, 0);
        (PlanFor, Rejoin, RejoinFails, Fails) = (goal, false, 0, 0);
        (Ahead, Planned) = (null, null);

        // Its headway is measured along this path from here on.
        (Best, SinceBest) = (float.MaxValue, 0);
    }

    /// <summary>
    /// The path a move order keeps driving on (<see cref="Resume"/>): the path, the point it heads for, the search in flight and its goal, and
    /// the helm's zone, the slide's heading and whether it backs.
    /// </summary>
    public readonly record struct Kept(IReadOnlyList<Vector3> Path, int Next, long Request, Vector3? Asked, bool Partial,
        float Beyond, IReadOnlyList<float> Costs, Helm? Helm, float? Heading, bool Correcting, bool Backing);

    /// <summary>
    /// What <see cref="Resume"/> takes back after a move order set its goal.
    /// </summary>
    public Kept Keep() => new(Path, Next, Request, Asked, Partial, Beyond, Costs, Helm, Heading, Correcting, Backing);

    /// <summary>
    /// After a move order set a plain new goal: the old path is driven on as <see cref="Stale"/>, so the driver does not brake for the new
    /// search. A search in flight goes on only when it is for this same goal; else it is dropped, and the new goal's does not wait for it.
    /// Under direct control (<paramref name="steer"/>) it steers, with the helm's zone and the slide's heading it had, and backs on if it did.
    /// </summary>
    public void Resume(Kept kept, bool steer)
    {
        (Path, Next, Partial, Beyond, Costs) = (kept.Path, kept.Next, kept.Partial, kept.Beyond, kept.Costs);
        if (kept.Asked == Goal) (Request, Asked) = (kept.Request, kept.Asked);
        Stale = Path.Count > 0;
        Steering = steer;
        // Steered by hand, a hull keeps the zone it took (HelmZones holds it a little past its border) and any other backs on past a right angle.
        Helm = Steering ? kept.Helm : null;
        Backing = Steering && kept.Backing;
        (Heading, Correcting) = Steering ? (kept.Heading, kept.Correcting) : (null, false);
        if (steer) SinceOrder = 0;
    }

    /// <summary>
    /// Ends the order of <paramref name="v"/> before its goal, to stop where it is: a hull that does not lie at anchor takes its way off
    /// (<see cref="Stopping"/>), where <see cref="Set"/> leaves it to the water.
    /// </summary>
    public void Halt(Vehicle v)
    {
        Set(null);
        Stopping = v.Definition.Medium == VehicleMedium.Water && !VehicleAnchors.Holding(v);
    }

    /// <summary>
    /// The stage's goal of <paramref name="v"/> reached: no goal until the next stage is planned (the order's own goal kept), and it stops there as
    /// it does before a goal (<see cref="Halt"/>). Left to the water at its goal, a hull ran on with the way it had and on what its screws still
    /// pushed as they wound down, a boat backed to a point close by for 100 m.
    /// </summary>
    public void Arrive(Vehicle v)
    {
        var (final, trip) = (Final, Trip);
        Halt(v);
        (Final, Trip, Reached) = (final, trip, true);
    }
}
