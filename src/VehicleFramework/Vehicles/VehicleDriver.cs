using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How a driver takes its vehicle along a path: it steers toward a point a look-ahead distance along the path (pure
/// pursuit: the turn that would arc the vehicle through that point), slows for tight turns, for the ground and the bends its path has ahead and
/// to stop at the goal, and is there once any part of the body touches the goal (or, for a path that ends short of it, its last point). A goal
/// close behind is backed up to; one farther behind is reached by a loop at full lock (a skid-steered vehicle stands and turns on the spot instead). A vehicle pushing without getting anywhere backs off, the
/// other way each time, and the ground it pushed at is closed for its next searches. A straight leg along a deck's lane
/// (<see cref="VehicleRoute.Forced"/>) is driven the way it is given at a crawl, and ends once the body's middle reaches its end.
/// </summary>
internal static class VehicleDriver
{
    /// <summary>
    /// The share of gravity a turn may ask of the tyres sideways before the driver slows for it.
    /// </summary>
    internal const float CornerGrip = 0.5f;
    /// <summary>
    /// The speed the driver keeps while it turns round toward a point behind it, and the fastest it backs up (units per second).
    /// </summary>
    const float TurningSpeed = 35, BackingSpeed = 30;
    /// <summary>
    /// The crawl of a straight leg along a deck's lane (units per second, <see cref="VehicleRoute.Forced"/>).
    /// </summary>
    const float LegSpeed = 25;
    /// <summary>
    /// How far round the body the goal counts as touched (units).
    /// </summary>
    const float Touch = 4;
    /// <summary>
    /// The angle off the nose past which a near goal is backed up to, and the one under which backing stops (radians: about 110 and 60 degrees).
    /// </summary>
    const float BackAngle = 1.92f, ForwardAngle = 1.05f;
    /// <summary>
    /// How many body lengths away a goal behind is still backed up to (a farther one is looped round to).
    /// </summary>
    const float BackLengths = 4;
    /// <summary>
    /// The ground cost past which a cell gives a loop no room (<see cref="GroundMap.Unit"/> a flat cell).
    /// </summary>
    const float LoopRough = 4 * GroundMap.Unit;
    /// <summary>
    /// The backing leg of a turn in several points: how far it goes, a share of the body's length and at least the least (units), the
    /// seconds it may take, those plus the way at half its speed, and its speed (units per second). A fixed 2 s backed a 30 m truck a metre or two.
    /// </summary>
    const float SwingShare = 0.5f, LeastSwing = 30, SwingSeconds = 2, SwingSpeed = 20;
    /// <summary>
    /// The speed under which a pushing vehicle counts as not getting anywhere (units per second), and the seconds of that before it backs off.
    /// </summary>
    const float StuckSpeed = 3, StuckSeconds = 2.5f;
    /// <summary>
    /// The seconds of that while the body touches something (it pushes against it and only takes damage).
    /// </summary>
    const float TouchSeconds = 1;
    /// <summary>
    /// How far past the body's end, and round it past its half width, the ground it got stuck at is closed for its searches (units), and how far
    /// from the spot it last got stuck its tries start over.
    /// </summary>
    const float BlockAhead = 6, BlockRound = 6, Unstuck = 300;
    /// <summary>
    /// How far a stuck vehicle gets away: a share of its body's length, at least the least (units); and the seconds it may take, those
    /// plus the way at half <see cref="BackingSpeed"/>. A fixed 2 s took a 30 m truck 2.5 m off the bush it was stuck on, too little to turn.
    /// </summary>
    const float EscapeShare = 0.5f, LeastEscape = 40, ReverseSeconds = 2;
    /// <summary>
    /// The stuck tries after which the driver gives the goal up.
    /// </summary>
    const int MaxRetries = 4;
    /// <summary>
    /// How hard the throttle and the brake answer a speed difference (per unit per second).
    /// </summary>
    const float SpeedGain = 1 / 20f;
    /// <summary>
    /// The throttle's answer when the speed wanted is the vehicle's own top speed (nothing else limits it): full to within 2 units
    /// per second of it. On <see cref="SpeedGain"/> the throttle eased off 20 under it, and the vehicle settled where that share
    /// of its power held it, well under the figure it is given.
    /// </summary>
    const float TopGain = 1 / 2f;
    /// <summary>
    /// How fast the throttle grows while the vehicle stands though it wants to go (per second: full after 2 s).
    /// </summary>
    const float StallGain = 0.5f;
    /// <summary>
    /// How hard the driver brakes per unit per second over the speed it wants (full brake 6 over): a brake that only grew over 20 units per second
    /// let gravity outrun it downhill.
    /// </summary>
    const float BrakeGain = 1 / 6f;
    /// <summary>
    /// How far under the speed it wants (units per second) the driver already holds a downhill's pull with the brakes.
    /// </summary>
    const float SlopeBand = 5;
    /// <summary>
    /// How far over a column's cap (<see cref="Vehicle.SoftCap"/>) the driver still only lets the vehicle roll (units per second), and the cap
    /// under which it is not soft (one told to stop, or to close up slowly, brakes).
    /// </summary>
    internal const float SoftSlack = 12, SoftLeast = 30;

    /// <summary>
    /// How near the goal (units) the driver is done once the goal lies more than <see cref="SlackAngle"/> off its nose (it went past) or it got no
    /// nearer for <see cref="SlackSeconds"/> (blocked, or circling round it), how much nearer counts, and that angle (radians, about 60
    /// degrees).
    /// </summary>
    const float ArriveSlack = 500, SlackGain = 5, SlackSeconds = 2, SlackAngle = 1.05f;
    /// <summary>
    /// How much less way left counts as progress (units).
    /// </summary>
    internal const float ProgressStep = 500;
    /// <summary>
    /// The seconds without progress after which the order is given up, and the speed under which it is not driving (units per second;
    /// waiting for a column, held).
    /// </summary>
    const float ProgressSeconds = 90, DrivingSpeed = 3;
    /// <summary>
    /// The slack (units) and seconds of an order that starts within <see cref="ArriveSlack"/> (a short move, behind the vehicle too).
    /// </summary>
    const float ShortSlack = 80, ShortSeconds = 4;
    /// <summary>
    /// Direct control: how far from the body the point stops the vehicle and from where it asks for its full
    /// speed (units: 1 and 10 m; in between, the share of the way from one to the other), which is also how near a point behind is
    /// backed up to and how near the last point ends the move when the orders stop. Backing starts with the point past a right angle
    /// off the nose and ends once it is within <see cref="DirectAhead"/> (radians, about 80 degrees). A hull backs at
    /// <see cref="HelmAstern"/> of its top speed and gives its full turn from <see cref="HelmTurn"/> off its way.
    /// </summary>
    const float DirectStop = 10, DirectFull = 100, DirectAhead = 1.4f, HelmAstern = 0.5f, HelmTurn = 0.6f;
    /// <summary>
    /// A hull's turns: the angle off its bow from which it slows for the turn and the one from which it is down to its turning share of
    /// its top speed (radians: about 30 and 85 degrees).
    /// </summary>
    const float HullTurnFrom = 0.5f, HullTurnFull = 1.5f, HullTurnShare = 0.4f;
    /// <summary>
    /// How near a goal a hull is done at least, as <see cref="Near"/> has it (body lengths).
    /// </summary>
    const float HullSlack = 1.5f;
    /// <summary>
    /// How many times harder than a car's a hull's throttle answers the speed it lacks.
    /// </summary>
    const float HullGain = 5;
    /// <summary>
    /// A skid-steered vehicle (<see cref="SkidSteering"/>): how fast it turns toward its aim per radian off it (per second, up to its turn
    /// rate), the angle off its nose from which it slows for the turn and the one from which it stands and turns on the spot (radians:
    /// about 10 and 30 degrees: setting off further off its way, it drove a wide arc back onto it).
    /// </summary>
    const float SkidGain = 2, SkidSlowFrom = 0.15f, SkidPivot = 0.5f;
    /// <summary>
    /// How far ahead the driver looks along its path (seconds of its speed, at least its body's length).
    /// </summary>
    const float LookAheadSeconds = 0.8f;
    /// <summary>
    /// How many times the aim is brought nearer to clear closed ground, and the share of its distance it keeps each time.
    /// </summary>
    const int ClearTries = 5;
    const float ClearShrink = 0.6f;
    /// <summary>
    /// The least steering lock (radians) a turning circle is counted with, and the least bend (radians) of a path that is a bend at all.
    /// </summary>
    const float MinLock = 0.05f, MinBend = 0.05f;
    /// <summary>
    /// The widest bend (radians) a bend's radius is counted for, and the turn (radians of steering) under which a vehicle counts as going straight.
    /// </summary>
    const float MaxBend = 3, StraightTurn = 0.02f;
    /// <summary>
    /// The share of its brakes a vehicle counts on to stop, and the least share left after a downhill's pull.
    /// </summary>
    const float BrakeShare = 0.5f, MinBrakeShare = 0.2f;
    /// <summary>
    /// The speed (units per second) allowed on top of the one that stops at the goal.
    /// </summary>
    const float StopLead = 5;
    /// <summary>
    /// How many points of a loop at full lock are looked at for room.
    /// </summary>
    const int LoopSamples = 12;
    /// <summary>
    /// The throttle (share) over which a pushing vehicle counts as trying to move, and the one a stuck vehicle backs off with at most.
    /// </summary>
    const float StuckThrottle = 0.5f, BackOffThrottle = 0.7f;
    /// <summary>
    /// The seconds between the speed trace's lines.
    /// </summary>
    const float TraceSeconds = 2;

    /// <summary>
    /// What the driver does this tick: brakes held without a goal or a path, else the throttle, brake and steering that follow the path, a stale
    /// one too while the goal's own is searched; under direct control (<see cref="Direct"/>) straight at the goal. A goal touched ends the route.
    /// </summary>
    public static DriveInput Drive(Vehicle v, float dt, GroundMap? map)
    {
        var route = v.Route;
        route.SinceOrder += dt;
        route.SinceAsk += dt;
        bool water = v.Definition.Medium == VehicleMedium.Water;
        // A column's follower is done when its column says so (it closes up behind the one ahead).
        bool following = route.Trailing || route.Chase is not null;
        if (route.Steering && route.SinceOrder > VehicleRoute.SteerGap)
        {
            route.Steering = false;
            if (route.Goal is { } last && !following && route.Forced == 0)
            {
                // The button let go: a point near the body is where it is; a farther one is driven to as any order's.
                if (Outside(v, last) <= DirectFull)
                {
                    route.Arrive();
                    return DriveInput.Hold;
                }

                (route.Path, route.Costs, route.Next, route.Stale, route.Request, route.SinceAsk) = ([], [], 0, false, 0, float.MaxValue);
                (route.Backing, route.Stall, route.Stuck) = (false, 0, 0);
            }
        }

        if (route.Goal is not { } goal) return DriveInput.Hold;
        if (route.Steering && !following && route.Forced == 0) return Direct(v, route, goal, dt);

        if (route.Forced != 0 ? Passed(v, route, goal) : !following && (Touches(v, goal) || Near(v, route, goal, dt)))
        {
            route.Arrive();
            return DriveInput.Hold;
        }

        if (Wanders(v, route, goal, dt))
        {
            RouteTrace.GiveUp(v, "no progress");
            if (route.Lenient) route.Arrive();   // a column's spot: it stays where it got to
            else
            {
                route.Set(null);
                route.Failure = RouteFailure.NoWay;
            }

            return DriveInput.Hold;
        }

        if (route.Reversing > 0) return BackOff(v, route, dt);
        if (route.Path.Count == 0) return DriveInput.Hold;

        var at = Flat(v.Position);
        Advance(route.Path, ref route.Next, at, v.Definition.Radius);
        float left = Left(route, at);
        if (route.StuckAt is { } spot && Vector2.Distance(at, spot) > Unstuck) (route.StuckAt, route.Retries) = (null, 0);

        // A path that ends short of the goal (a boat's goal on land: its last point is the nearest water; a car's in a rock: the nearest open
        // ground) ends at its last point; a stale one's end is not the goal's, nor is the end of one on the way to it.
        if (route.Forced == 0 && route.Chase is null && route.Next == route.Path.Count - 1 && left - route.Beyond < v.Definition.Size.Z / 2 + Touch)
        {
            if (route.Stale || route.Partial) return DriveInput.Hold;

            route.Arrive();
            return DriveInput.Hold;
        }
        var aim = Aim(route.Path, route.Next, at, MathF.Max(v.Definition.Size.Z, MathF.Abs(v.Speed) * LookAheadSeconds));
        if (map is not null && route.Forced == 0) aim = ClearAim(v, route, map, at, aim);
        route.Aim = aim;
        var (angle, turn) = Pursuit(v, at, aim);
        if (Swings(v, route, angle, left, map)) return Swing(v, route, angle, dt);

        bool backing = Backing(v, route, angle, left, dt);
        return backing ? Back(v, route, angle, aim, at, left, dt) : Ahead(v, route, angle, turn, left, dt);
    }

    /// <summary>
    /// Direct control: straight at <paramref name="goal"/>, whatever lies between, turning toward it. The speed
    /// is by how far the point is from the body: none (the brakes) within <see cref="DirectStop"/>, the full speed from
    /// <see cref="DirectFull"/> on, a share of it in between. A point behind (past a right angle off the nose) within
    /// <see cref="DirectFull"/> is backed up to, the rear turned toward it; a farther one is turned round to going ahead. No path, no
    /// arrival, no stuck handling: the player drives.
    /// </summary>
    static DriveInput Direct(Vehicle v, VehicleRoute route, Vector3 goal, float dt)
    {
        var d = v.Definition;
        bool hull = d.Medium == VehicleMedium.Water;
        route.Steered += dt;
        (route.Reversing, route.Swing, route.Stuck) = (0, 0, 0);

        float far = Outside(v, goal);
        var at = Flat(v.Position);
        var to = Flat(goal) - at;
        float off = MathF.Abs(Pursuit(v, at, at + to).Angle);
        route.Backing = far <= DirectFull && off > (route.Backing ? DirectAhead : MathF.PI / 2);
        float way = route.Backing ? -1 : 1, speed = v.Speed * way;
        float share = Math.Clamp((far - DirectStop) / (DirectFull - DirectStop), 0, 1);
        if (share <= 0)
        {
            route.Stall = 0;
            return new DriveInput(0, hull && MathF.Abs(v.Speed) <= StuckSpeed ? 0 : 1, 0);
        }

        // The turn is that of a point no farther than the driver looks along a path: toward a far point the pursuit's arc hardly turned.
        float reach = MathF.Max(d.Size.Z, MathF.Abs(v.Speed) * LookAheadSeconds), length = to.Length();
        var aim = length > reach ? at + to * (reach / length) : at + to;
        route.Aim = aim;
        var (angle, turn) = Pursuit(v, at, aim);
        float rear = angle - MathF.PI * MathF.Sign(angle);
        float full, steer;
        if (hull)
        {
            // The nose's turn: toward the point ahead, away from it astern (the stern swings to it); the rudder works the other way
            // round going astern, whichever way it wants to go.
            full = route.Backing ? d.TopSpeed * HelmAstern : d.TopSpeed;
            steer = Math.Clamp((route.Backing ? rear : angle) / HelmTurn, -1, 1) * (MathF.Abs(v.Speed) > 1 ? MathF.Sign(v.Speed) : way);
        }
        else if (d.Turning is { } skid)
        {
            full = route.Backing ? BackingSpeed : SkidSpeed(d, skid, angle);
            steer = SkidSteer(skid, route.Backing ? rear : angle);
        }
        else if (route.Backing)
        {
            float back = MathF.Atan(2 * Wheelbase(d) * MathF.Sin(rear) / MathF.Max(Vector2.Distance(aim, at), 1));
            full = BackingSpeed;
            steer = -Math.Clamp(back / d.MaxSteer, -1, 1);
        }
        else
        {
            bool behind = MathF.Abs(angle) > MathF.PI / 2;
            full = MathF.Min(MathF.Min(d.TopSpeed, CornerSpeed(d, turn)), behind ? TurningSpeed : float.MaxValue);
            steer = behind ? MathF.Sign(angle) : Math.Clamp(turn / d.MaxSteer, -1, 1);
        }

        float wanted = MathF.Min(MathF.Min(d.TopSpeed * share, full), Cap(v));

        // Rolling the other way than it wants: the brakes stop it first.
        if (speed < -StuckSpeed) return new DriveInput(0, 1, steer);

        // The top's band only with room to stop for the point from there: nearer, it eases off as it does for any other speed.
        float hold = wanted > StuckSpeed ? Climbing(v, speed, way) : 0;
        float throttle = Math.Clamp(hold + (wanted - speed) * Gain(hull, wanted >= d.TopSpeed && StopSpeed(v, far, way) >= d.TopSpeed), 0, 1);
        float brake = hull ? Math.Clamp((speed - wanted - SlopeBand) * BrakeGain, 0, 1) : Brake(v, speed, wanted, way);
        route.Stall = MathF.Abs(v.Speed) < StuckSpeed && wanted > StuckSpeed && brake <= 0 ? route.Stall + dt : 0;
        throttle = MathF.Max(throttle, MathF.Min(1, route.Stall * StallGain));
        return new DriveInput(brake > 0 ? 0 : way * throttle, brake, steer);
    }

    /// <summary>
    /// The throttle that holds a ground vehicle's speed up the grade it faces the way it goes (0 level or downhill): the grade's pull on its
    /// mass over the drive's push at that speed (<see cref="TopSpeeds.PullSpeed"/> at least). On the speed it lacks alone, a 39 t truck
    /// with a 3 m/s pull speed crawled up 5° at 0.5 m/s and stalled at 9°.
    /// </summary>
    static float Climbing(Vehicle v, float speed, float way)
    {
        var d = v.Definition;
        float grade = v.Forward.Y * way;
        if (d.Medium != VehicleMedium.Ground || !(v.Watts > 0) || grade <= 0) return 0;

        float push = v.Watts * VehicleDynamics.UnitsPerWatt / MathF.Max(MathF.Abs(speed), TopSpeeds.PullSpeed(d));
        return Math.Clamp(v.Mass * VehiclePhysics.Gravity * grade / push, 0, 1);
    }

    /// <summary>
    /// How hard the throttle answers the speed it lacks going ahead; <paramref name="top"/>: the speed wanted is its top speed.
    /// </summary>
    static float Gain(bool hull, bool top) => hull ? SpeedGain * HullGain : top ? TopGain : SpeedGain;

    /// <summary>
    /// How far <paramref name="point"/> lies from the body's footprint (units, in the vehicle's own X and Z; 0 over it).
    /// </summary>
    static float Outside(Vehicle v, Vector3 point)
    {
        var local = Vector3.Transform(point - v.Position, Quaternion.Conjugate(v.Rotation));
        var half = v.Definition.Size / 2;
        return new Vector2(MathF.Max(0, MathF.Abs(local.X) - half.X), MathF.Max(0, MathF.Abs(local.Z) - half.Z)).Length();
    }

    /// <summary>
    /// Whether the goal lies within the body's footprint grown by <see cref="Touch"/> (in the vehicle's own X and Z).
    /// </summary>
    static bool Touches(Vehicle v, Vector3 goal)
    {
        var local = Vector3.Transform(goal - v.Position, Quaternion.Conjugate(v.Rotation));
        var half = v.Definition.Size / 2;
        return MathF.Abs(local.X) <= half.X + Touch && MathF.Abs(local.Z) <= half.Z + Touch;
    }

    /// <summary>
    /// Whether the vehicle gets nowhere: <see cref="ProgressSeconds"/> passed without its way left
    /// (<see cref="PlanLeft"/>, along its path) getting <see cref="ProgressStep"/> shorter than it ever was on this order. The time counts
    /// while it drives, and on a planned path while it stands too, unless a column holds it back. Not a column's follower (its leader
    /// answers for it), nor on a deck's lane.
    /// </summary>
    static bool Wanders(Vehicle v, VehicleRoute route, Vector3 goal, float dt)
    {
        if (route.Forced != 0 || route.Final is not null || route.Trailing || route.Chase is not null) return false;

        bool driving = v.GroundSpeed > DrivingSpeed || route.PlanFor is not null && Cap(v) > SoftLeast && !v.Held;
        float left = PlanLeft(v, goal);
        if (left < route.Best - ProgressStep || route.Best == float.MaxValue) (route.Best, route.SinceBest) = (left, 0);
        else if (driving) route.SinceBest += dt;

        return route.SinceBest > ProgressSeconds;
    }

    /// <summary>
    /// The way <paramref name="v"/> has left to <paramref name="goal"/>: along its path, or straight there while it has none.
    /// </summary>
    internal static float PlanLeft(Vehicle v, Vector3 goal)
    {
        var route = v.Route;
        var at = Flat(v.Position);
        return route.Path.Count > 0 && route.Next < route.Path.Count ? Left(route, at) : Vector2.Distance(at, Flat(goal));
    }

    /// <summary>
    /// Whether the driver is done short of the goal (engine choice): within <see cref="ArriveSlack"/> of it, with the goal
    /// more than <see cref="SlackAngle"/> off the nose or no nearer for <see cref="SlackSeconds"/>; an order that started within it, within
    /// <see cref="ShortSlack"/> and <see cref="ShortSeconds"/>. Not on the way to a deck's lane (its lead-in point must be met), nor for a hull
    /// that beaches (it lands on the shore), nor while steering.
    /// </summary>
    static bool Near(Vehicle v, VehicleRoute route, Vector3 goal, float dt)
    {
        if (route.Final is not null || route.Steering || v.Definition.Hull is { Beaches: true }) return false;

        float distance = Vector2.Distance(Flat(v.Position), Flat(goal));
        float slack = route.CameIn ? ArriveSlack : ShortSlack, seconds = route.CameIn ? SlackSeconds : ShortSeconds;

        // A hull's arc is wider than a short move's slack: it circled a spot beside it that it could not turn onto.
        if (v.Definition.Medium == VehicleMedium.Water) slack = MathF.Max(slack, HullSlack * v.Definition.Size.Z);

        if (distance > ArriveSlack) route.CameIn = true;
        if (distance > slack)
        {
            (route.Nearest, route.NoCloser) = (float.MaxValue, 0);
            return false;
        }

        if (distance < route.Nearest - SlackGain) (route.Nearest, route.NoCloser) = (distance, 0);
        else route.NoCloser += dt;

        var (angle, _) = Pursuit(v, Flat(v.Position), Flat(goal));
        return MathF.Abs(angle) > SlackAngle || route.NoCloser > seconds;
    }

    /// <summary>
    /// Whether a straight leg's end is reached: the body's middle within <see cref="Touch"/> of the line across the leg's last stretch at its end,
    /// or past it.
    /// </summary>
    static bool Passed(Vehicle v, VehicleRoute route, Vector3 goal)
    {
        var path = route.Path;
        var end = Flat(goal);
        var along = path.Count > 1 ? end - Flat(path[^2]) : end - Flat(v.Position);
        if (along.LengthSquared() < 1e-6f) return true;

        return Vector2.Dot(Flat(v.Position) - end, Vector2.Normalize(along)) >= -Touch;
    }

    /// <summary>
    /// Passes every path point (but the last) the vehicle is already beyond: past the line across the path's way in at that point (the first point,
    /// the search's start, once the vehicle is within its own radius of it). A point slid past is not driven back to.
    /// </summary>
    internal static void Advance(IReadOnlyList<Vector3> path, ref int next, Vector2 at, float radius)
    {
        while (next < path.Count - 1)
        {
            // The first point (where the vehicle was when the path was asked for) is passed within the radius, or once the vehicle is past it
            // along the first leg: a path that came in while it drove on started behind it, and it turned back for it.
            var point = Flat(path[next]);
            // A later point is passed once the body is over it too: beside a point where the path turns back sharply the vehicle was
            // never past its line, and kept trying to turn onto it on the spot.
            bool passed = next == 0
                ? Vector2.Distance(at, point) < radius || Vector2.Dot(at - point, Flat(path[1]) - point) > 0
                : Vector2.Dot(at - point, point - Flat(path[next - 1])) >= 0 || Vector2.Distance(at, point) < radius;
            if (!passed) break;

            next++;
        }
    }

    /// <summary>
    /// The way <paramref name="v"/> has left to its goal: along its path, or straight there while it has none (0 without a goal).
    /// </summary>
    internal static float Remaining(Vehicle v)
    {
        if (v.Route.Goal is not { } goal) return 0;

        var at = Flat(v.Position);
        return v.Route.Path.Count > 0 && v.Route.Next < v.Route.Path.Count ? Left(v.Route, at) : Vector2.Distance(at, Flat(goal));
    }

    /// <summary>
    /// The distance left along the path: to its next point, then along the rest, then from its end to the goal (<see cref="VehicleRoute.Beyond"/>).
    /// </summary>
    static float Left(VehicleRoute route, Vector2 at)
    {
        float left = route.Beyond + Vector2.Distance(at, Flat(route.Path[route.Next]));
        for (int k = route.Next; k < route.Path.Count - 1; k++) left += Vector2.Distance(Flat(route.Path[k]), Flat(route.Path[k + 1]));

        return left;
    }

    /// <summary>
    /// The point <paramref name="reach"/> along the path from the vehicle (through its next point; the last point when the path is shorter).
    /// </summary>
    internal static Vector2 Aim(IReadOnlyList<Vector3> path, int next, Vector2 at, float reach)
    {
        var from = at;
        for (int k = next; k < path.Count; k++)
        {
            var to = Flat(path[k]);
            float length = Vector2.Distance(from, to);
            if (length >= reach) return from + (to - from) * (reach / length);

            reach -= length;
            from = to;
        }

        return from;
    }

    /// <summary>
    /// The aim brought nearer along the path until the body's width passes clear of closed ground on the straight line to it (pure pursuit
    /// cuts a path's corners, and the line to a far aim crossed the rock the path went round); no nearer than half the body's length.
    /// </summary>
    static Vector2 ClearAim(Vehicle v, VehicleRoute route, GroundMap map, Vector2 at, Vector2 aim)
    {
        float reach = Vector2.Distance(at, aim), least = v.Definition.Size.Z / 2;
        for (int k = 0; k < ClearTries && reach > least && !Clear(map, at, aim, v.Definition.HalfWidth); k++)
        {
            reach = MathF.Max(least, reach * ClearShrink);
            aim = Aim(route.Path, route.Next, at, reach);
        }

        return aim;
    }

    /// <summary>
    /// Whether a band <paramref name="half"/> wide each side of the line from <paramref name="a"/> to <paramref name="b"/> crosses no closed cell
    /// (cells not worked out yet count as open).
    /// </summary>
    static bool Clear(GroundMap map, Vector2 a, Vector2 b, float half)
    {
        var along = b - a;
        float length = along.Length();
        if (length < 1) return true;

        // Lanes a cell apart at most: three lines across a wide body let a tree between them through.
        var side = new Vector2(along.Y, -along.X) / length * half;
        int steps = (int)MathF.Ceiling(length / (GroundMap.Cell / 2)), lanes = Math.Max(1, (int)MathF.Ceiling(half / GroundMap.Cell));
        for (int i = 1; i <= steps; i++)
        {
            var p = a + along * (i / (float)steps);
            for (int s = -lanes; s <= lanes; s++)
            {
                var q = p + side * (s / (float)lanes);
                if (map.TryAt(q.X, q.Y, out byte cost) && cost == GroundMap.Closed) return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The aim's angle off the nose (positive toward the vehicle's +x) and the steering turn that arcs the vehicle through it (pure pursuit:
    /// atan(2 L sin a / d), L the wheelbase, d the distance).
    /// </summary>
    static (float Angle, float Turn) Pursuit(Vehicle v, Vector2 at, Vector2 aim)
    {
        var forward = Vector2.Normalize(Flat(v.Forward) + new Vector2(0, 1e-6f));
        var side = new Vector2(forward.Y, -forward.X);
        var to = aim - at;
        float angle = MathF.Atan2(Vector2.Dot(to, side), Vector2.Dot(to, forward));
        float distance = MathF.Max(to.Length(), 1);
        return (angle, MathF.Atan(2 * Wheelbase(v.Definition) * MathF.Sin(angle) / distance));
    }

    /// <summary>
    /// Whether the driver backs up to the aim: it starts when the aim is more than <see cref="BackAngle"/> off the nose with the goal within
    /// <see cref="BackLengths"/> body lengths along the path, and goes on until the aim is within <see cref="ForwardAngle"/> of the nose, or it
    /// has backed <see cref="BackLengths"/> body lengths (<see cref="VehicleRoute.Backed"/>): then it turns round, and backs again only after
    /// it has faced its way. A path's end that moves on ahead of it (a hull's way back to its column's route) is near for ever: without the
    /// limit it went the whole way stern first. A hull that beaches never does: it lands bow first (its ramp there), turning round on the water.
    /// </summary>
    internal static bool Backing(Vehicle v, VehicleRoute route, float angle, float left, float dt)
    {
        if (route.Forced != 0) return route.Backing = route.Forced < 0;
        if (v.Definition.Hull is { Beaches: true }) return route.Backing = false;

        float off = MathF.Abs(angle), near = BackLengths * v.Definition.Size.Z;
        if (off <= ForwardAngle) route.Backed = 0;
        route.Backing = route.Backed < near && (route.Backing ? off > ForwardAngle : off > BackAngle && left < near);
        if (route.Backing) route.Backed += MathF.Abs(v.Speed) * dt;
        else if (route.Backed > 0) route.Backed = near;   // spent until it has faced its way
        return route.Backing;
    }

    /// <summary>
    /// Whether the driver turns round in several points: a way that goes on behind it (the aim more than
    /// <see cref="BackAngle"/> off the nose, the goal farther than it backs up to) where the loop at full lock round to it has no room
    /// (<see cref="LoopRoom"/>) starts a backing leg (<see cref="SwingShare"/>) (a car in a hollow drove that loop in circles), and so does
    /// a path's next point more than a right angle off inside that loop (a long truck circled round it for good); the leg ends early once
    /// the aim is within a right angle of the nose and that point outside the loop, and the driver goes on ahead.
    /// </summary>
    internal static bool Swings(Vehicle v, VehicleRoute route, float angle, float left, GroundMap? map)
    {
        if (route.Swing > 0) return true;
        if (route.Forced != 0 || route.Backing || map is null || v.Definition.Hull is { Beaches: true } || v.Definition.Turning is not null) return false;
        if (MathF.Abs(angle) <= MathF.PI / 2 || left < BackLengths * v.Definition.Size.Z) return false;
        bool within = WithinLoop(v, Flat(route.Path[route.Next]), MathF.Sign(angle));
        if (!within && (MathF.Abs(angle) <= BackAngle || LoopRoom(v, map, MathF.Sign(angle)))) return false;

        route.SwingLeft = MathF.Max(LeastSwing, SwingShare * v.Definition.Size.Z);
        route.Swing = SwingSeconds + route.SwingLeft / (SwingSpeed / 2);
        return true;
    }

    /// <summary>
    /// The backing leg of a turn in several points: full lock away from the aim while backing (the nose swings toward it), no faster than
    /// <see cref="SwingSpeed"/>, braking first while it still rolls ahead; over once the aim is within a right angle of the nose and the path's
    /// next point outside the loop toward it (<see cref="WithinLoop"/>), or its way or its time is up.
    /// </summary>
    internal static DriveInput Swing(Vehicle v, VehicleRoute route, float angle, float dt)
    {
        route.Swing -= dt;
        if (v.Speed < 0) route.SwingLeft += v.Speed * dt;
        if (MathF.Abs(angle) < MathF.PI / 2 && !WithinLoop(v, Flat(route.Path[route.Next]), MathF.Sign(angle)) || route.SwingLeft <= 0) route.Swing = 0;

        float steer = -MathF.Sign(angle);
        if (v.Speed > StuckSpeed) return new DriveInput(0, 1, steer);

        float throttle = -Math.Clamp((SwingSpeed + v.Speed) * SpeedGain * 2, 0, 1);
        return new DriveInput(throttle, 0, steer);
    }

    /// <summary>
    /// Whether <paramref name="point"/> lies inside the loop at full lock toward <paramref name="side"/>.
    /// </summary>
    static bool WithinLoop(Vehicle v, Vector2 point, float side)
    {
        float radius = TurningCircle(v.Definition);
        var forward = Vector2.Normalize(Flat(v.Forward) + new Vector2(0, 1e-6f));
        return Vector2.Distance(point, Flat(v.Position) + new Vector2(forward.Y, -forward.X) * (side * radius)) < radius;
    }

    /// <summary>
    /// Whether the ground holds the loop at full lock toward <paramref name="side"/> (1: the vehicle's right): the circle its middle drives and
    /// those of its sides (the turning radius and half the body's width each way), sampled every twelfth of a turn, cross no closed or rough
    /// cell; ground not worked out yet counts as room.
    /// </summary>
    static bool LoopRoom(Vehicle v, GroundMap map, float side)
    {
        var d = v.Definition;
        float radius = Wheelbase(d) / MathF.Tan(MathF.Max(d.MaxSteer, MinLock));
        var forward = Vector2.Normalize(Flat(v.Forward) + new Vector2(0, 1e-6f));
        var right = new Vector2(forward.Y, -forward.X);
        var centre = Flat(v.Position) + right * (side * radius);
        for (int k = 0; k < LoopSamples; k++)
        {
            float a = MathF.Tau * k / LoopSamples;
            var spoke = new Vector2(MathF.Cos(a), MathF.Sin(a));
            foreach (float r in (ReadOnlySpan<float>)[radius - d.HalfWidth, radius, radius + d.HalfWidth])
            {
                var p = centre + spoke * r;
                if (map.TryAt(p.X, p.Y, out byte cost) && cost > LoopRough) return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Drives toward the aim at the speed the turn and the goal allow (a point behind: a loop at full lock), watching for getting stuck.
    /// </summary>
    static DriveInput Ahead(Vehicle v, VehicleRoute route, float angle, float turn, float left, float dt)
    {
        var definition = v.Definition;
        bool hull = definition.Medium == VehicleMedium.Water;

        // A hull heads off its way to keep clear of another (HullEvasion), and steers by the angle to its aim: it has no wheels to lock.
        if (hull) angle = Math.Clamp(angle + v.EvadeTurn, -MathF.PI, MathF.PI);

        bool behind = MathF.Abs(angle) > MathF.PI / 2;
        float steer = behind ? MathF.Sign(angle) : hull ? Math.Clamp(angle / HelmTurn, -1, 1) : Math.Clamp(turn / definition.MaxSteer, -1, 1);
        float corner = hull ? HullTurnSpeed(definition, angle) : CornerSpeed(definition, turn);
        if (definition.Turning is { } skid) (steer, corner) = (SkidSteer(skid, angle), SkidSpeed(definition, skid, angle));
        float wanted = MathF.Min(MathF.Min(definition.TopSpeed, corner), StopSpeed(v, left, 1));
        wanted = MathF.Min(wanted, Anticipated(v, route, out float ground, out float bend));
        if (behind && !hull) wanted = MathF.Min(wanted, TurningSpeed);
        if (RouteTrace.On && (route.TraceClock += dt) >= TraceSeconds)
        {
            route.TraceClock = 0;
            RouteTrace.Speed(v, wanted, corner, StopSpeed(v, left, 1), ground, bend, behind);
        }

        // A column's cap: the throttle eases off over it, the brakes only come on well past it.
        float cap = Cap(v);
        float braked = v.SoftCap && cap > SoftLeast ? MathF.Min(wanted, cap + SoftSlack) : MathF.Min(wanted, cap);
        wanted = MathF.Min(wanted, cap);

        // Rolling back while it wants ahead (down a slope it lost): the brakes stop it first; the engine's pull, power over speed, is weak at speed.
        if (v.Speed < -StuckSpeed) return new DriveInput(0, 1, steer);

        // A hull's drive is the power over the speed against the water's drag: on a car's gain it held a third of its throttle a
        // quarter under the speed it wanted and never made its own speed.
        float throttle = Math.Clamp((wanted - v.Speed) * Gain(hull, wanted >= definition.TopSpeed), 0, 1);
        float brake = Brake(v, v.Speed, braked, 1);

        // Standing while it wants to go: more throttle the longer it stands. The throttle is a share of the speed it lacks, and for a
        // slow turn at full lock that share did not move it through water: it stood for minutes, not even counted as stuck.
        route.Stall = MathF.Abs(v.Speed) < StuckSpeed && wanted > StuckSpeed && brake <= 0 ? route.Stall + dt : 0;
        throttle = MathF.Max(throttle, MathF.Min(1, route.Stall * StallGain));
        WatchStuck(v, route, throttle, v.Speed, 1, dt);
        return new DriveInput(brake > 0 ? 0 : throttle, brake, steer);
    }

    /// <summary>
    /// Backs up toward the aim: the pursuit turn of the vehicle's rear, steered the other way (going backwards a turn of the wheels swings the rear
    /// the opposite way); it brakes first while still rolling forward.
    /// </summary>
    static DriveInput Back(Vehicle v, VehicleRoute route, float angle, Vector2 aim, Vector2 at, float left, float dt)
    {
        var definition = v.Definition;
        float rear = angle - MathF.PI * MathF.Sign(angle);
        float distance = MathF.Max(Vector2.Distance(aim, at), 1);
        float turn = MathF.Atan(2 * Wheelbase(definition) * MathF.Sin(rear) / distance);
        float steer = definition.Medium == VehicleMedium.Water ? -Math.Clamp(rear / HelmTurn, -1, 1) : -Math.Clamp(turn / definition.MaxSteer, -1, 1);
        if (definition.Turning is { } skid) steer = SkidSteer(skid, rear);
        float wanted = MathF.Min(MathF.Min(BackingSpeed, StopSpeed(v, left, -1)), Cap(v));

        if (v.Speed > StuckSpeed) return new DriveInput(0, 1, steer);

        float throttle = -Math.Clamp((wanted + v.Speed) * SpeedGain, 0, 1);
        float brake = Brake(v, -v.Speed, wanted, -1);
        WatchStuck(v, route, -throttle, -v.Speed, -1, dt);
        return new DriveInput(brake > 0 ? 0 : throttle, brake, steer);
    }

    /// <summary>
    /// The fastest the vehicle may go now for what its path has ahead: each stretch's ground (the top speed over the
    /// root of its cost: steep or wet ground is taken slower) and each bend (the speed of <see cref="CornerGrip"/> g sideways on its radius,
    /// <see cref="BendRadius"/>), reached by braking from here on half its brakes less what the slope pulls it on downhill (at least a fifth
    /// of its brakes: on a long descent the brakes it counted on were not there and it ran wide at the bend below). No cap without a path of
    /// known costs.
    /// </summary>
    static float Anticipated(Vehicle v, VehicleRoute route, out float byGround, out float byBend)
    {
        (byGround, byBend) = (float.MaxValue, float.MaxValue);
        var path = route.Path;
        if (route.Costs.Count != path.Count || route.Next >= path.Count) return float.MaxValue;

        var d = v.Definition;
        float braking = MathF.Max(d.Braking * BrakeShare - Downhill(v, 1), d.Braking * MinBrakeShare), grip = CornerGrip * VehiclePhysics.Gravity;
        float look = v.Speed * v.Speed / (2 * braking) + d.Size.Z, far = 0;
        var from = Flat(v.Position);
        for (int k = route.Next; k < path.Count && far <= look; k++)
        {
            // A walker's legs take a slope as it comes: its own power slows it there (WalkerDynamics.Drive).
            if (d.Walker is null) byGround = MathF.Min(byGround, Reached(d.TopSpeed / MathF.Sqrt(MathF.Max(1, route.Costs[k])), braking, far));
            var to = Flat(path[k]);
            far += Vector2.Distance(from, to);
            if (k + 1 < path.Count && BendRadius(from, to, Flat(path[k + 1]), d.Size.Z) is { } radius)
                byBend = MathF.Min(byBend, Reached(MathF.Sqrt(grip * radius), braking, far));

            from = to;
        }

        return MathF.Min(byGround, byBend);
    }

    /// <summary>
    /// The radius the vehicle turns on through point <paramref name="b"/> between <paramref name="a"/> and <paramref name="c"/>: the arc that
    /// meets both legs at half the shorter one (no more than two body lengths, a long leg's turn is driven close to the corner), so a curve of
    /// close points gives its own radius and a sharp corner a tight one; null for a bend under 0.05 rad.
    /// </summary>
    internal static float? BendRadius(Vector2 a, Vector2 b, Vector2 c, float length)
    {
        var first = b - a;
        var second = c - b;
        float bend = Bend(first, second);
        if (bend < MinBend) return null;

        float leg = MathF.Min(MathF.Min(first.Length(), second.Length()), 2 * length) / 2;
        return leg / MathF.Tan(MathF.Min(bend, MaxBend) / 2);
    }

    /// <summary>
    /// The speed now that brakes down to <paramref name="speed"/> over <paramref name="far"/> units.
    /// </summary>
    static float Reached(float speed, float braking, float far) => MathF.Sqrt(speed * speed + 2 * braking * far);

    /// <summary>
    /// The angle between two legs of a path (radians; 0 for one without length).
    /// </summary>
    static float Bend(Vector2 a, Vector2 b)
    {
        float lengths = a.Length() * b.Length();
        return lengths < 1e-3f ? 0 : MathF.Acos(Math.Clamp(Vector2.Dot(a, b) / lengths, -1, 1));
    }

    /// <summary>
    /// The cap on the driver's speed this tick: the convoy's (<see cref="Vehicle.SpeedCap"/>), and on a straight leg <see cref="LegSpeed"/>.
    /// </summary>
    static float Cap(Vehicle v) => v.Route.Forced != 0 ? MathF.Min(v.SpeedCap, LegSpeed) : v.SpeedCap;

    /// <summary>
    /// The fastest the vehicle takes a turn of <paramref name="turn"/> radians of steering: the speed whose sideways pull on its arc is
    /// <see cref="CornerGrip"/> g.
    /// </summary>
    static float CornerSpeed(VehicleDefinition definition, float turn)
    {
        if (MathF.Abs(turn) < StraightTurn) return float.MaxValue;

        // The wheels turn no further than their lock: the turn asked for an aim close beside the vehicle is far past it, and its
        // speed, counted for that turn, was a crawl too slow to move the vehicle at all (it stood beside a path point, going back
        // and forth by a hand's width).
        float radius = Wheelbase(definition) / MathF.Tan(MathF.Min(MathF.Abs(turn), MathF.Max(definition.MaxSteer, MinLock)));
        return MathF.Sqrt(CornerGrip * VehiclePhysics.Gravity * radius);
    }

    /// <summary>
    /// A skid-steered vehicle's steering toward an aim <paramref name="angle"/> off the way it faces it with (its nose, or backing its
    /// rear): the share of its turn rate that turns it there at <see cref="SkidGain"/>. The same going either way: it asks for the
    /// body's turn, not for a wheel's.
    /// </summary>
    static float SkidSteer(SkidSteering skid, float angle) => Math.Clamp(angle * SkidGain / skid.TurnRate, -1, 1);

    /// <summary>
    /// The fastest a skid-steered vehicle goes toward an aim <paramref name="angle"/> off its nose: the speed whose sideways pull at the
    /// turn rate it asks for is <see cref="CornerGrip"/> g, less from <see cref="SkidSlowFrom"/> on and none from <see cref="SkidPivot"/>
    /// on (it stands and turns on the spot).
    /// </summary>
    internal static float SkidSpeed(VehicleDefinition d, SkidSteering skid, float angle)
    {
        float off = MathF.Abs(angle), rate = MathF.Abs(SkidSteer(skid, angle)) * skid.TurnRate;
        float share = Math.Clamp((SkidPivot - off) / (SkidPivot - SkidSlowFrom), 0, 1);
        return MathF.Min(d.TopSpeed * share, rate > 0 ? CornerGrip * VehiclePhysics.Gravity / rate : float.MaxValue);
    }

    /// <summary>
    /// The fastest a hull takes a turn toward an aim <paramref name="angle"/> off its bow: its top speed up to
    /// <see cref="HullTurnFrom"/>, down to <see cref="HullTurnShare"/> of it from <see cref="HullTurnFull"/> on (slow, with the engine
    /// pushing, it turns short on the screw's wash; fast, it would run a wide arc).
    /// </summary>
    static float HullTurnSpeed(VehicleDefinition d, float angle)
    {
        float sharp = Math.Clamp((MathF.Abs(angle) - HullTurnFrom) / (HullTurnFull - HullTurnFrom), 0, 1);
        return d.TopSpeed * (1 - (1 - HullTurnShare) * sharp);
    }

    /// <summary>
    /// The fastest the vehicle may go <paramref name="way"/> (1 ahead, -1 backing) with <paramref name="left"/> units to the goal and stop there on
    /// half its brakes, less what the slope pulls it on downhill (at least a fifth of its brakes).
    /// </summary>
    static float StopSpeed(Vehicle v, float left, float way)
    {
        float braking = MathF.Max(v.Definition.Braking * BrakeShare - Downhill(v, way), v.Definition.Braking * MinBrakeShare);
        return MathF.Sqrt(2 * braking * left) + StopLead;
    }

    /// <summary>
    /// The brake for going <paramref name="speed"/> the way <paramref name="way"/> (1 ahead, -1 backing) when it wants <paramref name="wanted"/>:
    /// <see cref="BrakeGain"/> of the excess, and from close under the wanted speed on, what holds the slope's pull downhill.
    /// </summary>
    static float Brake(Vehicle v, float speed, float wanted, float way)
    {
        float excess = speed - wanted;
        if (excess < -SlopeBand) return 0;

        float hold = Downhill(v, way) / MathF.Max(v.Definition.Braking, 1);
        return Math.Clamp(excess * BrakeGain + hold, 0, 1);
    }

    /// <summary>
    /// How hard gravity pulls the vehicle along the way it goes (<paramref name="way"/>: 1 ahead, -1 backing; units per second squared, 0
    /// uphill).
    /// </summary>
    static float Downhill(Vehicle v, float way) => MathF.Max(0, -v.Forward.Y * way * VehiclePhysics.Gravity);

    /// <summary>
    /// The front-to-back distance of the wheels (the body's length when they share an axle).
    /// </summary>
    internal static float Wheelbase(VehicleDefinition definition)
    {
        float min = float.MaxValue, max = float.MinValue;
        foreach (var wheel in definition.Wheels) (min, max) = (MathF.Min(min, wheel.Mount.Z), MathF.Max(max, wheel.Mount.Z));

        return max - min > 1 ? max - min : definition.Size.Z;
    }

    /// <summary>
    /// The radius of the tightest turn a vehicle of <paramref name="d"/> drives (units).
    /// </summary>
    internal static float TurningCircle(VehicleDefinition d) => d.Turning is not null ? 0 : Wheelbase(d) / MathF.Tan(MathF.Max(d.MaxSteer, MinLock));

    /// <summary>
    /// The radius of the vehicle's tightest turn (units), for a search whose goal is too far to back up to (0: near enough, or it backs now:
    /// the search lets it turn freely).
    /// </summary>
    internal static float TurnRadius(Vehicle v, Vector3 goal)
    {
        var d = v.Definition;
        if (d.Turning is not null || v.Route.Backing || v.Speed < -StuckSpeed || Vector2.Distance(Flat(v.Position), Flat(goal)) < BackLengths * d.Size.Z) return 0;

        return Wheelbase(d) / MathF.Tan(MathF.Max(d.MaxSteer, MinLock));
    }

    /// <summary>
    /// Counts the seconds a vehicle pushes <paramref name="way"/> (1 ahead, -1 back) without moving; past <see cref="StuckSeconds"/>
    /// (<see cref="TouchSeconds"/> while its body touches something) it backs off and the ground at that end of it is closed for its searches,
    /// which then lead round it; after <see cref="MaxRetries"/> tries near one spot the order is given up. Not while its body is held (its
    /// engine starting, its ground not there yet): it cannot move then, and backed off from nothing once let go.
    /// </summary>
    static void WatchStuck(Vehicle v, VehicleRoute route, float throttle, float speed, float way, float dt)
    {
        if (v.Held)
        {
            route.Stuck = 0;
            return;
        }

        route.Stuck = throttle > StuckThrottle && MathF.Abs(speed) < StuckSpeed ? route.Stuck + dt : MathF.Max(0, route.Stuck - dt);
        if (route.Stuck < (v.Touching ? TouchSeconds : StuckSeconds)) return;

        route.Stuck = 0;
        var at = Flat(v.Position);
        route.StuckAt = at;
        RouteTrace.Stuck(v, route.Retries + 1);
        if (++route.Retries > MaxRetries)
        {
            RouteTrace.GiveUp(v, "stuck too often");
            if (route.Lenient) route.Arrive();
            else
            {
                route.Set(null);
                route.Failure = RouteFailure.Stuck;
            }

            return;
        }

        var d = v.Definition;
        var ahead = Vector2.Normalize(Flat(v.Forward) + new Vector2(0, 1e-6f)) * way;
        float round = d.HalfWidth + BlockRound;
        if (route.Forced == 0) route.Blocked = (at + ahead * (d.Size.Z / 2 + BlockAhead + round / 2), round);
        route.EscapeLeft = MathF.Max(LeastEscape, EscapeShare * d.Size.Z);
        (route.Reversing, route.Escape, route.Backing) = (ReverseSeconds + route.EscapeLeft / (BackingSpeed / 2), -way, false);
    }

    /// <summary>
    /// Gets away from what it got stuck on (<see cref="VehicleRoute.EscapeLeft"/>, or until its time is up), the other way of its push (back
    /// when it pushed ahead, ahead when it backed), its wheels turned so the nose swings toward the aim on odd tries and away from it on even
    /// ones, no faster than <see cref="BackingSpeed"/> (braking past it: down a slope a fixed throttle ran away); at the end the path is asked
    /// again from where the vehicle got to.
    /// </summary>
    static DriveInput BackOff(Vehicle v, VehicleRoute route, float dt)
    {
        route.Reversing -= dt;
        route.EscapeLeft -= MathF.Abs(v.Speed) * dt;
        if (route.EscapeLeft <= 0) route.Reversing = 0;

        var toward = route.Path.Count > 0 ? route.Path[route.Next] : route.Goal ?? v.Position;
        var (angle, _) = Pursuit(v, Flat(v.Position), Flat(toward));
        // Backed off: a planned path is got back onto round the spot (VehiclePaths.Rejoin); any other is asked for again from here.
        if (route.Reversing <= 0 && route.Forced == 0 && route.PlanFor is not null && route.Chase is null) (route.Rejoin, route.SinceAsk) = (true, float.MaxValue);
        else if (route.Reversing <= 0 && route.Forced == 0) (route.Path, route.Next, route.Request, route.Stale, route.SinceAsk) = ([], 0, 0, false, float.MaxValue);

        float swing = route.Retries % 2 == 1 ? MathF.Sign(angle) : -MathF.Sign(angle);
        float speed = v.Speed * route.Escape;
        float brake = Brake(v, speed, BackingSpeed, route.Escape);
        float throttle = brake > 0 ? 0 : BackOffThrottle * Math.Clamp((BackingSpeed - speed) * SpeedGain * 4, 0, 1);
        // A skid-steered one's steering is the nose's turn whichever way it goes.
        return new DriveInput(throttle * route.Escape, brake, v.Definition.Turning is null ? swing * route.Escape : swing);
    }

    static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
