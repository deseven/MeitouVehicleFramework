using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How a driver takes its vehicle along a path (README.md "Driving"): it steers toward a point a look-ahead distance along the path (pure
/// pursuit: the turn that would arc the vehicle through that point), slows for tight turns, for the ground and the bends its path has ahead and
/// to stop at the goal, and is there once any part of the body touches the goal (or, for a path that ends short of it, its last point). A goal
/// close behind is backed up to; one farther behind is reached by a loop at full lock. A vehicle pushing without getting anywhere backs off, the
/// other way each time, and the ground it pushed at is closed for its next searches. A straight leg along a deck's lane
/// (<see cref="VehicleRoute.Forced"/>) is driven the way it is given at a crawl, and ends once the body's middle reaches its end.
/// </summary>
internal static class VehicleDriver
{
    /// <summary>
    /// The share of gravity a turn may ask of the tyres sideways before the driver slows for it.
    /// </summary>
    const float CornerGrip = 0.5f;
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
    /// The longest backing leg of a turn in several points (seconds), and its speed (units per second).
    /// </summary>
    const float SwingSeconds = 2, SwingSpeed = 20;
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
    /// Seconds a stuck vehicle spends getting away.
    /// </summary>
    const float ReverseSeconds = 2;
    /// <summary>
    /// The stuck tries after which the driver gives the goal up.
    /// </summary>
    const int MaxRetries = 4;
    /// <summary>
    /// How hard the throttle and the brake answer a speed difference (per unit per second).
    /// </summary>
    const float SpeedGain = 1 / 20f;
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
    /// The seconds of driving without progress after which the order is given up (it wanders: a way it hoped for closed, another one too), and
    /// the speed under which it is not driving (units per second; waiting for a column, held).
    /// </summary>
    const float ProgressSeconds = 90, DrivingSpeed = 3;
    /// <summary>
    /// The seconds of driving without getting <see cref="ProgressStep"/> nearer the goal in a straight line after which the order is given up
    /// whatever its plans say (they kept changing and none led on).
    /// </summary>
    const float StraightSeconds = 300;
    /// <summary>
    /// The seconds of driving without progress after which its far way is closed where it tries to go and searched again (the first time at
    /// this, then at twice this), before it gives up at <see cref="ProgressSeconds"/>.
    /// </summary>
    const float RerouteSeconds = 30;
    /// <summary>
    /// The slack (units) and seconds of an order that starts within <see cref="ArriveSlack"/> (a short move, behind the vehicle too).
    /// </summary>
    const float ShortSlack = 80, ShortSeconds = 4;

    /// <summary>
    /// How near a goal the driver aims straight at it while steering (units; README.md "Driving").
    /// </summary>
    const float SteerReach = 1000;

    /// <summary>
    /// What the driver does this tick: brakes held without a goal or a path, else the throttle, brake and steering that follow the path, a stale
    /// one too while the goal's own is searched; straight at the goal (<see cref="Toward"/>) on the ground while steering at a near goal. A goal
    /// touched ends the route.
    /// </summary>
    public static DriveInput Drive(Vehicle v, float dt, GroundMap? map)
    {
        var route = v.Route;
        route.SinceOrder += dt;
        route.SinceAsk += dt;
        route.SinceGuide += dt;
        route.SinceCoarse += dt;
        if (route.SinceOrder > VehicleRoute.SteerGap) route.Steering = false;

        if (route.Goal is not { } goal) return DriveInput.Hold;
        // A column's follower is done when its column says so (it closes up behind the one ahead).
        bool following = route.Trailing || route.Chase is not null;
        if (route.Forced != 0 ? Passed(v, route, goal) : !following && (Touches(v, goal) || Near(v, route, goal, dt)))
        {
            route.Arrive();
            return DriveInput.Hold;
        }

        if (Wanders(v, route, goal, dt))
        {
            route.Set(null);
            route.Failure = RouteFailure.NoWay;
            return DriveInput.Hold;
        }

        if (route.Reversing > 0) return BackOff(v, route, dt);

        bool ground = v.Definition.Medium == VehicleMedium.Ground && route.Forced == 0;
        bool near = Vector2.Distance(Flat(v.Position), Flat(goal)) <= SteerReach;
        if (ground && route.Steering && near) return Toward(v, route, goal, dt);
        if (route.Path.Count == 0) return DriveInput.Hold;

        var at = Flat(v.Position);
        Advance(route.Path, ref route.Next, at, v.Definition.Radius);
        float left = Left(route, at);
        if (route.StuckAt is { } spot && Vector2.Distance(at, spot) > Unstuck) (route.StuckAt, route.Retries) = (null, 0);

        // A path that ends short of the goal (a boat's goal on land: its last point is the nearest water; a car's in a rock: the nearest open
        // ground) ends at its last point; a stale one's end is not the goal's, nor is the end of one on the way to it.
        if (route.Forced == 0 && route.Next == route.Path.Count - 1 && left - route.Beyond < v.Definition.Size.Z / 2 + Touch)
        {
            if (route.Stale || route.Partial) return DriveInput.Hold;

            route.Arrive();
            return DriveInput.Hold;
        }
        var aim = Aim(route.Path, route.Next, at, MathF.Max(v.Definition.Size.Z, MathF.Abs(v.Speed) * 0.8f));
        if (map is not null && route.Forced == 0) aim = ClearAim(v, route, map, at, aim);
        var (angle, turn) = Pursuit(v, at, aim);
        if (Swings(v, route, angle, left, map)) return Swing(v, route, angle, dt);

        bool backing = Backing(v, route, angle, left);
        return backing ? Back(v, route, angle, aim, at, left, dt) : Ahead(v, route, angle, turn, left, dt, planned: true);
    }

    /// <summary>
    /// Drives straight at <paramref name="goal"/>, backing up to it when it lies behind and near, as a path's aim is driven, but without the
    /// path's forecast (<see cref="Anticipated"/>): steered by hand, the path the searches keep finding is not the way it goes.
    /// </summary>
    static DriveInput Toward(Vehicle v, VehicleRoute route, Vector3 goal, float dt)
    {
        var at = Flat(v.Position);
        var aim = Flat(goal);
        float left = Vector2.Distance(at, aim);
        var (angle, turn) = Pursuit(v, at, aim);
        bool backing = Backing(v, route, angle, left);
        return backing ? Back(v, route, angle, aim, at, left, dt) : Ahead(v, route, angle, turn, left, dt, planned: false);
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
    /// Whether the vehicle wanders (README.md "Failed orders"): it drove <see cref="ProgressSeconds"/> without its way left
    /// (<see cref="PlanLeft"/>: along its plan, a canyon that first leads away counts) getting <see cref="ProgressStep"/> shorter than it ever
    /// was on this order, or <see cref="StraightSeconds"/> without getting that much nearer in a straight line. It gives the order up rather
    /// than wander; before, at <see cref="RerouteSeconds"/> and twice that, the far search is made to go round where it tries to go. Not a column's follower (its leader answers for it), nor on a deck's lane; the time counts only while it drives.
    /// </summary>
    static bool Wanders(Vehicle v, VehicleRoute route, Vector3 goal, float dt)
    {
        if (route.Forced != 0 || route.Final is not null || route.Trailing || route.Chase is not null) return false;

        bool driving = v.GroundSpeed > DrivingSpeed;
        float left = PlanLeft(v, goal), straight = Vector2.Distance(Flat(v.Position), Flat(goal));
        if (left < route.Best - ProgressStep || route.Best == float.MaxValue) (route.Best, route.SinceBest, route.Reroutes) = (left, 0, 0);
        else if (driving) route.SinceBest += dt;

        // No progress: the spot it tries to reach is closed for the far search, which must find another way (a car shuffled in front of a
        // strip too rough to drive that the far search took for a way in).
        if (route.SinceBest > RerouteSeconds * (route.Reroutes + 1) && route.Reroutes < 2)
        {
            route.Reroutes++;
            route.CoarseBlocks.Add(Flat(route.NearTarget));
            route.SinceCoarse = float.MaxValue;
        }

        if (straight < route.BestStraight - ProgressStep || route.BestStraight == float.MaxValue) (route.BestStraight, route.SinceStraight) = (straight, 0);
        else if (driving) route.SinceStraight += dt;

        return route.SinceBest > ProgressSeconds || route.SinceStraight > StraightSeconds;
    }

    /// <summary>
    /// The way <paramref name="v"/> has left to <paramref name="goal"/>: along its way far ahead (<see cref="VehicleRoute.Coarse"/>) from the
    /// point it heads for, then straight from its end; straight there without one.
    /// </summary>
    internal static float PlanLeft(Vehicle v, Vector3 goal)
    {
        var route = v.Route;
        var at = Flat(v.Position);
        if (route.CoarseFor != goal || route.Coarse.Count < 2 || route.CoarseNext >= route.Coarse.Count) return Vector2.Distance(at, Flat(goal));

        float left = Vector2.Distance(at, Flat(route.Coarse[route.CoarseNext]));
        for (int k = route.CoarseNext; k + 1 < route.Coarse.Count; k++) left += Vector2.Distance(Flat(route.Coarse[k]), Flat(route.Coarse[k + 1]));

        return left + Vector2.Distance(Flat(route.Coarse[^1]), Flat(goal));
    }

    /// <summary>
    /// Whether the driver is done short of the goal (README.md "Driving", engine choice): within <see cref="ArriveSlack"/> of it, with the goal
    /// more than <see cref="SlackAngle"/> off the nose or no nearer for <see cref="SlackSeconds"/>; an order that started within it, within
    /// <see cref="ShortSlack"/> and <see cref="ShortSeconds"/>. Not on the way to a deck's lane (its lead-in point must be met), nor for a hull
    /// that beaches (it lands on the shore), nor while steering.
    /// </summary>
    static bool Near(Vehicle v, VehicleRoute route, Vector3 goal, float dt)
    {
        if (route.Final is not null || route.Steering || v.Definition.Hull is { Beaches: true }) return false;

        float distance = Vector2.Distance(Flat(v.Position), Flat(goal));
        float slack = route.CameIn ? ArriveSlack : ShortSlack, seconds = route.CameIn ? SlackSeconds : ShortSeconds;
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
            bool passed = next == 0
                ? Vector2.Distance(at, point) < radius || Vector2.Dot(at - point, Flat(path[1]) - point) > 0
                : Vector2.Dot(at - point, point - Flat(path[next - 1])) >= 0;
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
        for (int k = 0; k < 5 && reach > least && !Clear(map, at, aim, v.Definition.Size.X / 2); k++)
        {
            reach = MathF.Max(least, reach * 0.6f);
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

        var side = new Vector2(along.Y, -along.X) / length * half;
        int steps = (int)MathF.Ceiling(length / (GroundMap.Cell / 2));
        for (int i = 1; i <= steps; i++)
        {
            var p = a + along * (i / (float)steps);
            for (int s = -1; s <= 1; s++)
            {
                var q = p + side * s;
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
    /// <see cref="BackLengths"/> body lengths along the path, and goes on until the aim is within <see cref="ForwardAngle"/> of the nose. A hull that
    /// beaches never does: it lands bow first (its ramp there), turning round on the water.
    /// </summary>
    static bool Backing(Vehicle v, VehicleRoute route, float angle, float left)
    {
        if (route.Forced != 0) return route.Backing = route.Forced < 0;
        if (v.Definition.Hull is { Beaches: true }) return route.Backing = false;

        float off = MathF.Abs(angle);
        route.Backing = route.Backing ? off > ForwardAngle : off > BackAngle && left < BackLengths * v.Definition.Size.Z;
        return route.Backing;
    }

    /// <summary>
    /// Whether the driver turns round in several points (README.md "Driving"): a way that goes on behind it (the aim more than
    /// <see cref="BackAngle"/> off the nose, the goal farther than it backs up to) where the loop at full lock round to it has no room
    /// (<see cref="LoopRoom"/>) starts a backing leg of <see cref="SwingSeconds"/> (a car in a hollow drove that loop in circles); the leg ends
    /// early once the aim is within a right angle of the nose, and the driver goes on ahead.
    /// </summary>
    static bool Swings(Vehicle v, VehicleRoute route, float angle, float left, GroundMap? map)
    {
        if (route.Swing > 0) return true;
        if (route.Forced != 0 || route.Backing || map is null || v.Definition.Hull is { Beaches: true }) return false;
        if (MathF.Abs(angle) <= BackAngle || left < BackLengths * v.Definition.Size.Z) return false;
        if (LoopRoom(v, map, MathF.Sign(angle))) return false;

        route.Swing = SwingSeconds;
        return true;
    }

    /// <summary>
    /// The backing leg of a turn in several points: full lock away from the aim while backing (the nose swings toward it), no faster than
    /// <see cref="SwingSpeed"/>, braking first while it still rolls ahead; over once the aim is within a right angle of the nose or its time is up.
    /// </summary>
    static DriveInput Swing(Vehicle v, VehicleRoute route, float angle, float dt)
    {
        route.Swing -= dt;
        if (MathF.Abs(angle) < MathF.PI / 2) route.Swing = 0;

        float steer = -MathF.Sign(angle);
        if (v.Speed > StuckSpeed) return new DriveInput(0, 1, steer);

        float throttle = -Math.Clamp((SwingSpeed + v.Speed) * SpeedGain * 2, 0, 1);
        return new DriveInput(throttle, 0, steer);
    }

    /// <summary>
    /// Whether the ground holds the loop at full lock toward <paramref name="side"/> (1: the vehicle's right): the circle its middle drives and
    /// those of its sides (the turning radius and half the body's width each way), sampled every twelfth of a turn, cross no closed or rough
    /// cell; ground not worked out yet counts as room.
    /// </summary>
    static bool LoopRoom(Vehicle v, GroundMap map, float side)
    {
        var d = v.Definition;
        float radius = Wheelbase(d) / MathF.Tan(MathF.Max(d.MaxSteer, 0.05f));
        var forward = Vector2.Normalize(Flat(v.Forward) + new Vector2(0, 1e-6f));
        var right = new Vector2(forward.Y, -forward.X);
        var centre = Flat(v.Position) + right * (side * radius);
        for (int k = 0; k < 12; k++)
        {
            float a = MathF.Tau * k / 12;
            var spoke = new Vector2(MathF.Cos(a), MathF.Sin(a));
            foreach (float r in (ReadOnlySpan<float>)[radius - d.Size.X / 2, radius, radius + d.Size.X / 2])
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
    static DriveInput Ahead(Vehicle v, VehicleRoute route, float angle, float turn, float left, float dt, bool planned)
    {
        var definition = v.Definition;
        bool behind = MathF.Abs(angle) > MathF.PI / 2;
        float steer = behind ? MathF.Sign(angle) : Math.Clamp(turn / definition.MaxSteer, -1, 1);
        float wanted = MathF.Min(MathF.Min(definition.TopSpeed, CornerSpeed(definition, turn)), StopSpeed(v, left, 1));
        if (planned) wanted = MathF.Min(wanted, Anticipated(v, route));
        if (behind) wanted = MathF.Min(wanted, TurningSpeed);

        // A column's cap: the throttle eases off over it, the brakes only come on well past it.
        float cap = Cap(v);
        float braked = v.SoftCap && cap > SoftLeast ? MathF.Min(wanted, cap + SoftSlack) : MathF.Min(wanted, cap);
        wanted = MathF.Min(wanted, cap);

        // Rolling back while it wants ahead (down a slope it lost): the brakes stop it first; the engine's pull, power over speed, is weak at speed.
        if (v.Speed < -StuckSpeed) return new DriveInput(0, 1, steer);

        float throttle = Math.Clamp((wanted - v.Speed) * SpeedGain, 0, 1);
        float brake = Brake(v, v.Speed, braked, 1);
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
        float steer = -Math.Clamp(turn / definition.MaxSteer, -1, 1);
        float wanted = MathF.Min(MathF.Min(BackingSpeed, StopSpeed(v, left, -1)), Cap(v));

        if (v.Speed > StuckSpeed) return new DriveInput(0, 1, steer);

        float throttle = -Math.Clamp((wanted + v.Speed) * SpeedGain, 0, 1);
        float brake = Brake(v, -v.Speed, wanted, -1);
        WatchStuck(v, route, -throttle, -v.Speed, -1, dt);
        return new DriveInput(brake > 0 ? 0 : throttle, brake, steer);
    }

    /// <summary>
    /// The fastest the vehicle may go now for what its path has ahead (README.md "Planning"): each stretch's ground (the top speed over the
    /// root of its cost: steep or wet ground is taken slower) and each bend (the speed of <see cref="CornerGrip"/> g sideways on its radius,
    /// <see cref="BendRadius"/>), reached by braking from here on half its brakes less what the slope pulls it on downhill (at least a fifth
    /// of its brakes: on a long descent the brakes it counted on were not there and it ran wide at the bend below). No cap without a path of
    /// known costs.
    /// </summary>
    static float Anticipated(Vehicle v, VehicleRoute route)
    {
        var path = route.Path;
        if (route.Costs.Count != path.Count || route.Next >= path.Count) return float.MaxValue;

        var d = v.Definition;
        float braking = MathF.Max(d.Braking * 0.5f - Downhill(v, 1), d.Braking * 0.2f), grip = CornerGrip * VehiclePhysics.Gravity;
        float look = v.Speed * v.Speed / (2 * braking) + d.Size.Z, cap = float.MaxValue, far = 0;
        var from = Flat(v.Position);
        for (int k = route.Next; k < path.Count && far <= look; k++)
        {
            cap = MathF.Min(cap, Reached(d.TopSpeed / MathF.Sqrt(MathF.Max(1, route.Costs[k])), braking, far));
            var to = Flat(path[k]);
            far += Vector2.Distance(from, to);
            if (k + 1 < path.Count && BendRadius(from, to, Flat(path[k + 1]), d.Size.Z) is { } radius)
                cap = MathF.Min(cap, Reached(MathF.Sqrt(grip * radius), braking, far));

            from = to;
        }

        return cap;
    }

    /// <summary>
    /// The radius the vehicle turns on through point <paramref name="b"/> between <paramref name="a"/> and <paramref name="c"/>: the arc that
    /// meets both legs at half the shorter one (no more than two body lengths, a long leg's turn is driven close to the corner), so a curve of
    /// close points gives its own radius and a sharp corner a tight one; null for a bend under 0.05 rad.
    /// </summary>
    static float? BendRadius(Vector2 a, Vector2 b, Vector2 c, float length)
    {
        var first = b - a;
        var second = c - b;
        float bend = Bend(first, second);
        if (bend < 0.05f) return null;

        float leg = MathF.Min(MathF.Min(first.Length(), second.Length()), 2 * length) / 2;
        return leg / MathF.Tan(MathF.Min(bend, 3) / 2);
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
        if (MathF.Abs(turn) < 0.02f) return float.MaxValue;

        float radius = Wheelbase(definition) / MathF.Tan(MathF.Abs(turn));
        return MathF.Sqrt(CornerGrip * VehiclePhysics.Gravity * radius);
    }

    /// <summary>
    /// The fastest the vehicle may go <paramref name="way"/> (1 ahead, -1 backing) with <paramref name="left"/> units to the goal and stop there on
    /// half its brakes, less what the slope pulls it on downhill (at least a fifth of its brakes).
    /// </summary>
    static float StopSpeed(Vehicle v, float left, float way)
    {
        float braking = MathF.Max(v.Definition.Braking * 0.5f - Downhill(v, way), v.Definition.Braking * 0.2f);
        return MathF.Sqrt(2 * braking * left) + 5;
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
    static float Wheelbase(VehicleDefinition definition)
    {
        float min = float.MaxValue, max = float.MinValue;
        foreach (var wheel in definition.Wheels) (min, max) = (MathF.Min(min, wheel.Mount.Z), MathF.Max(max, wheel.Mount.Z));

        return max - min > 1 ? max - min : definition.Size.Z;
    }

    /// <summary>
    /// The radius of the vehicle's tightest turn (units), for a search whose goal is too far to back up to (0: near enough, or it backs now:
    /// the search lets it turn freely).
    /// </summary>
    internal static float TurnRadius(Vehicle v, Vector3 goal)
    {
        var d = v.Definition;
        if (v.Route.Backing || v.Speed < -StuckSpeed || Vector2.Distance(Flat(v.Position), Flat(goal)) < BackLengths * d.Size.Z) return 0;

        return Wheelbase(d) / MathF.Tan(MathF.Max(d.MaxSteer, 0.05f));
    }

    /// <summary>
    /// Counts the seconds a vehicle pushes <paramref name="way"/> (1 ahead, -1 back) without moving; past <see cref="StuckSeconds"/>
    /// (<see cref="TouchSeconds"/> while its body touches something) it backs off and the ground at that end of it is closed for its searches,
    /// which then lead round it; after <see cref="MaxRetries"/> tries near one spot the order is given up.
    /// </summary>
    static void WatchStuck(Vehicle v, VehicleRoute route, float throttle, float speed, float way, float dt)
    {
        route.Stuck = throttle > 0.5f && MathF.Abs(speed) < StuckSpeed ? route.Stuck + dt : MathF.Max(0, route.Stuck - dt);
        if (route.Stuck < (v.Touching ? TouchSeconds : StuckSeconds)) return;

        route.Stuck = 0;
        var at = Flat(v.Position);
        route.StuckAt = at;
        if (++route.Retries > MaxRetries)
        {
            route.Set(null);
            route.Failure = RouteFailure.Stuck;
            return;
        }

        var d = v.Definition;
        var ahead = Vector2.Normalize(Flat(v.Forward) + new Vector2(0, 1e-6f)) * way;
        float round = d.Size.X / 2 + BlockRound;
        if (route.Forced == 0) route.Blocked = (at + ahead * (d.Size.Z / 2 + BlockAhead + round / 2), round);
        (route.Reversing, route.Escape, route.Backing) = (ReverseSeconds, -way, false);
    }

    /// <summary>
    /// Gets away from what it got stuck on, the other way of its push (back when it pushed ahead, ahead when it backed), its wheels turned so the
    /// nose swings toward the aim on odd tries and away from it on even ones, no faster than <see cref="BackingSpeed"/> (braking past it: down a
    /// slope a fixed throttle ran away); at the end the path is asked again from where the vehicle got to.
    /// </summary>
    static DriveInput BackOff(Vehicle v, VehicleRoute route, float dt)
    {
        route.Reversing -= dt;
        var toward = route.Path.Count > 0 ? route.Path[route.Next] : route.Goal ?? v.Position;
        var (angle, _) = Pursuit(v, Flat(v.Position), Flat(toward));
        if (route.Reversing <= 0 && route.Forced == 0) (route.Path, route.Next, route.Request, route.Stale, route.SinceAsk) = ([], 0, 0, false, float.MaxValue);

        float swing = route.Retries % 2 == 1 ? MathF.Sign(angle) : -MathF.Sign(angle);
        float speed = v.Speed * route.Escape;
        float brake = Brake(v, speed, BackingSpeed, route.Escape);
        float throttle = brake > 0 ? 0 : 0.7f * Math.Clamp((BackingSpeed - speed) * SpeedGain * 4, 0, 1);
        return new DriveInput(throttle * route.Escape, brake, swing * route.Escape);
    }

    /// <summary>
    /// A point's X and Z.
    /// </summary>
    static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
