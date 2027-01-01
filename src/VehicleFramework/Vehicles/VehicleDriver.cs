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
    /// The share of its tip (<see cref="Vehicle.Tip"/>) a turn may ask sideways of a vehicle that goes over before its tyres slide: its
    /// springs lean it and a bend's start throws it past the steady pull (a sidecar rig, tipping at 0.6 g, went over at the common 0.5 g).
    /// </summary>
    const float TipShare = 0.5f;
    /// <summary>
    /// The ground's tilt across the way ahead, as shares of the tip (<see cref="Vehicle.Tip"/>), from which the driver slows and at which
    /// it crawls (<see cref="TiltCrawl"/>, units per second); measured over the body's width at least <see cref="TiltSpan"/> (units).
    /// </summary>
    const float TiltFrom = 0.35f, TiltFull = Stability.CloseShare, TiltCrawl = 20, TiltSpan = 10;
    /// <summary>
    /// The share of gravity a crest's curve may ask over the wheelbase before the wheels leave the ground (and steer and hold nothing),
    /// no more than the vehicle's tip (<see cref="Vehicle.Tip"/>): a sidecar rig at 13 m/s over a washboard of 0.3 m ridges flew from crest
    /// to crest, landed askew and went over, and at 10 m/s, its wheels light over a crest, rolled 30 degrees on the far side.
    /// </summary>
    const float CrestShare = 1;
    /// <summary>
    /// The same for a balanced vehicle (<see cref="VehicleDefinition.Balance"/>): off the ground it turns a little under its rider, lands
    /// across its way and is thrown over. At 0.7 a motorcycle on rough ground fell three times as often as at this.
    /// </summary>
    const float BalancedCrestShare = 0.5f;
    /// <summary>
    /// The share of the pull that lifts its front wheels off the ground (<see cref="FrontPull"/>) a vehicle that rears may drive with, and
    /// the one with them already up: held at full throttle, a strong motorcycle's front rose on every bump and it went over backward.
    /// </summary>
    const float RearShare = 0.8f, RearedShare = 0.4f;
    /// <summary>
    /// For a vehicle that goes over on ground the maps leave open (<see cref="Tippy"/>), against its edges (<see cref="Stability.Use"/>,
    /// the ground's fall ahead and its lean across as one pull): the share its brakes may use, and the one past which, on a bank, it turns
    /// down the fall line; and the least share of its brakes it counts on where its tip leaves it less. A sidecar rig braking from 56 to
    /// 20 units per second down a 23-degree slope went over its front corner.
    /// </summary>
    const float BrakeUse = 0.6f, TurnInUse = 0.9f, TipBrakeFloor = 0.05f;
    /// <summary>
    /// The speed the driver keeps while it turns round toward a point behind it, and the fastest it backs up by itself (units per second; the
    /// player may back it as fast as it goes, <see cref="TopSpeeds.Astern"/>).
    /// </summary>
    const float TurningSpeed = 35;
    internal const float BackingSpeed = 30;

    /// <summary>
    /// The fastest the combat AI's steer backs <paramref name="d"/> (units per second): a walker as fast as it goes backwards, any other at
    /// <see cref="BackingSpeed"/>.
    /// </summary>
    internal static float Backing(VehicleDefinition d) => d.Walker is null ? BackingSpeed : TopSpeeds.Astern(d);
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
    /// from the spot it last got stuck its tries start over (beyond its backing leg, <see cref="Escaped"/>).
    /// </summary>
    const float BlockAhead = 6, BlockRound = 6, Unstuck = 300;
    /// <summary>
    /// How far a stuck vehicle gets away: a share of its body's length, at least the least (units); and the seconds it may take, those
    /// plus the way at half <see cref="BackingSpeed"/>. A fixed 2 s took a 30 m truck 2.5 m off the bush it was stuck on, too little to turn.
    /// </summary>
    const float EscapeShare = 0.5f, LeastEscape = 40, ReverseSeconds = 2;
    /// <summary>
    /// The stuck tries after which the driver gives the goal up; among enemies (in a fight the combat AI does not steer) fewer: they would
    /// wreck a vehicle that keeps trying, and its riders may get out once it gives up.
    /// </summary>
    const int MaxRetries = 4, FightRetries = 1;
    /// <summary>
    /// How hard the throttle and the brake answer a speed difference (per unit per second).
    /// </summary>
    const float SpeedGain = 1 / 20f;
    /// <summary>
    /// How far past what a ground vehicle makes on the level (<see cref="Vehicle.Makes"/>, its figure at least) its driver lets it run
    /// before braking, when it wants all it gives (<see cref="Full"/>): downhill or light it may go faster than its figure, never away.
    /// </summary>
    const float RunawayShare = 1.25f;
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
    /// How many times the straight distance its path's way left may be for a goal off the nose to count as gone past: farther, the path
    /// leads round to it (a car going round another to its parking spot stopped 35 m short of it).
    /// </summary>
    const float RoundShare = 1.5f;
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
    /// How many times the seconds <see cref="ProgressStep"/> takes at the speed a speed limit leaves it a vehicle gets at least for that step: a
    /// cart at a quarter of its pace needs longer for it than <see cref="ProgressSeconds"/>.
    /// </summary>
    const float SlowTimes = 2;
    /// <summary>
    /// The slack (units) and seconds of an order that starts within <see cref="ArriveSlack"/> (a short move, behind the vehicle too).
    /// </summary>
    const float ShortSlack = 80, ShortSeconds = 4;
    /// <summary>
    /// The slack (units) of a vehicle's place among several sent together (<see cref="VehicleRoute.Group"/>).
    /// </summary>
    const float GroupSlack = 200;
    /// <summary>
    /// The seconds without getting nearer, within <see cref="ShortSlack"/> of its way's end, after which one sent to the water stays where it is: enough
    /// to get off what it got stuck on and try again.
    /// </summary>
    const float ShoreSeconds = 10;
    /// <summary>
    /// Direct control (<see cref="Power"/>): how far from the body the point stops the vehicle (units, 1 m), and the least and the most of what it
    /// must be for full power (10 and 20 m, else the body's width; decided with the user).
    /// </summary>
    const float DirectStop = 10, LeastFull = 100, MostFull = 200;
    /// <summary>
    /// Backing under direct control starts with the point past a right angle off the nose and ends once it is within this of it (radians, about 80
    /// degrees).
    /// </summary>
    const float DirectAhead = 1.4f;
    /// <summary>
    /// The share of its top speed a hull's order backs it at, and how far off its way (radians) a point asks for all its rudder.
    /// </summary>
    const float HelmAstern = 0.5f, HelmTurn = 0.6f;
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
    /// How far off its nose (radians) a point a walker is asked only to turn to must be before it turns (<see cref="Tactical"/>).
    /// </summary>
    const float StandBand = 0.1f;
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
    /// A hull's <paramref name="bed"/> (the bed's height at a point) is where it looks for open water to come round in.
    /// </summary>
    public static DriveInput Drive(Vehicle v, float dt, GroundMap? map, Func<float, float, float>? bed = null)
    {
        var input = Asked(v, dt, map, bed);
        return input.Throttle > 0 && Rears(v.Definition) ? input with { Throttle = MathF.Min(input.Throttle, FrontDown(v)) } : input;
    }

    /// <summary>
    /// What its driver asks of the vehicle for its order, before its front wheels are minded (<see cref="FrontDown"/>).
    /// </summary>
    static DriveInput Asked(Vehicle v, float dt, GroundMap? map, Func<float, float, float>? bed)
    {
        var route = v.Route;
        route.SinceAsk += dt;
        if (route.Tactic is { } tactic && route.Goal is { } point) return Tactical(v, route, point, tactic, map, dt);

        bool water = v.Definition.Medium == VehicleMedium.Water;
        // A column's follower is done when its column says so (it closes up behind the one ahead).
        bool following = route.Trailing || route.Chase is not null;
        // The button let go: it stops, wherever its point is, and so do those that follow it.
        if (route.Steering && route.SinceOrder > PlayerMoves.ClickSeconds) route.Arrive(v);
        if (route.Stopping && Stilled(v)) (route.Stopping, route.StoppingFor) = (false, 0);
        if (route.Stopping)
        {
            route.StoppingFor += dt;
            return Stop(v);
        }

        if (route.Goal is not { } goal) return Coasts(v) ? default : DriveInput.Hold;
        if (route.Steering && !following && route.Forced == 0) return Direct(v, route, goal, dt) with { ByHand = true };
        // A hull sent alone goes by its helm's zones: a point abeam it slides to on its thrusters, one close astern it backs to.
        if (water && Helmed(v, goal, bed) is Helm.Strafe or Helm.Astern) return Manoeuvre(v, route, goal, dt);

        if (route.Forced != 0 ? Passed(v, route, goal) : !following && There(v, route, goal, map, dt))
        {
            // A hull's order ends once it is all but stopped there; what way it still has is taken off after it (Arrive).
            if (water && MathF.Abs(v.Speed) > Arrived(v)) return Stop(v);
            return Arrive(v);
        }

        if (Wanders(v, route, goal, dt))
        {
            RouteTrace.GiveUp(v, "no progress");
            if (route.Lenient) return Arrive(v);   // a column's spot: it stays where it got to

            route.Set(null);
            route.Failure = RouteFailure.NoWay;
            return DriveInput.Hold;
        }

        if (route.Reversing > 0) return BackOff(v, route, dt);
        if (route.Path.Count == 0) return DriveInput.Hold;

        var at = Flat(v.Position);
        Advance(route.Path, ref route.Next, at, v.Definition.Radius);
        float left = Left(route, at);
        // Past its backing leg and more: a long hull backs off further than the cars' figure, and its tries started over every time.
        if (route.StuckAt is { } spot && Vector2.Distance(at, spot) > Unstuck + Escaped(v.Definition)) (route.StuckAt, route.Retries) = (null, 0);

        // A path that ends short of the goal (a boat's goal on land: its last point is the nearest water; a car's in a rock: the nearest open
        // ground) ends at its last point; a stale one's end is not the goal's, nor is the end of one on the way to it. At the water it goes on
        // until it is There: short of that spot beside it, it has no water in reach.
        if (route.Forced == 0 && route.Chase is null && Shore(v, route) is null && route.Next == route.Path.Count - 1 && left - route.Beyond < v.Definition.Size.Z / 2 + Touch)
        {
            if (route.Stale || route.Partial) return DriveInput.Hold;

            return Arrive(v);
        }
        // Kept clear of another vehicle (GroundAvoidance): the aim shifted across the way to it, to the side it passes on, and put at least
        // twice as far ahead (a shift beside the nose of a short body swung it round sharply, and a sidecar rig went over).
        bool shifted = v.Avoid.Shift != 0 && !route.Backing;
        // A leg on a deck keeps close to its way round what stands there: half the look-ahead.
        float reach = route.Forced != 0 ? MathF.Max(v.Definition.Size.Z / 2, MathF.Abs(v.Speed) * LookAheadSeconds / 2)
            : MathF.Max(v.Definition.Size.Z, MathF.Abs(v.Speed) * LookAheadSeconds);
        var aim = Aim(route.Path, route.Next, at, shifted ? MathF.Max(reach, 2 * MathF.Abs(v.Avoid.Shift)) : reach);
        if (map is not null && route.Forced == 0) aim = ClearAim(v, route, map, at, aim);
        if (shifted && Vector2.DistanceSquared(aim, at) > 1)
        {
            var way = Vector2.Normalize(aim - at);
            aim += new Vector2(way.Y, -way.X) * v.Avoid.Shift;
        }
        route.Aim = aim;
        var (angle, turn) = Pursuit(v, at, aim);
        if (Swings(v, route, angle, left, map)) return Swing(v, route, angle, dt);

        bool backing = Backing(v, route, angle, left, dt);
        return backing ? Back(v, route, angle, aim, at, left, map, dt) : Ahead(v, route, angle, turn, left, map, dt, bed);
    }

    /// <summary>
    /// Whether <paramref name="v"/> rolls on without a goal: the player's order it goes by next waits (<see cref="PlayerMoves"/>), and it took
    /// the wheel from the combat AI.
    /// </summary>
    static bool Coasts(Vehicle v) => v.PlayerMove is { Direct: false } && v.GroundSpeed > VehicleExits.ExitSpeed;

    /// <summary>
    /// Direct control: straight at <paramref name="goal"/>, whatever lies between, its nose turned toward it, or its rear when it backs
    /// (<see cref="Takes"/>); a hull by its helm's zones (<see cref="Steered"/>). How far the point is from the body sets how hard it drives
    /// (<see cref="Power"/>) and nothing else does (user): it slows for no turn, slope, edge nor for the point itself, and full power is full
    /// throttle whatever speed that gives. No path, no arrival, no stuck handling: the player drives.
    /// </summary>
    static DriveInput Direct(Vehicle v, VehicleRoute route, Vector3 goal, float dt)
    {
        var d = v.Definition;
        (route.Reversing, route.Swing, route.Stuck) = (0, 0, 0);

        float far = Outside(v, goal), power = Power(d, far);
        (route.Helm, route.Backing) = Takes(v, goal, far);
        if (d.Medium == VehicleMedium.Water) return Steered(v, route, goal, power, dt);

        if (power <= 0)
        {
            route.Stall = 0;
            return DriveInput.Hold;
        }

        // The turn is that of a point no farther than the driver looks along a path: toward a far point the pursuit's arc hardly turned.
        var at = Flat(v.Position);
        var to = Flat(goal) - at;
        float reach = MathF.Max(d.Size.Z, MathF.Abs(v.Speed) * LookAheadSeconds), length = to.Length();
        var aim = length > reach ? at + to * (reach / length) : at + to;
        route.Aim = aim;
        var (angle, turn) = Pursuit(v, at, aim);
        if (route.Backing) angle -= MathF.PI * MathF.Sign(angle);
        // A walker's is what its legs make: along the nose of its body, tilted and coming down over an edge, it seemed faster, and it was braked.
        float way = route.Backing ? -1 : 1, speed = (v.Walk?.Speed ?? v.Speed) * way, steer;
        if (d.Turning is { } skid) steer = SkidSteer(skid, angle);
        else if (route.Backing)
        {
            float back = MathF.Atan(2 * Wheelbase(d) * MathF.Sin(angle) / MathF.Max(Vector2.Distance(aim, at), 1)), most = TippyLock(v, speed);
            steer = -Math.Clamp(back / d.MaxSteer, -most, most);
        }
        else steer = Turned(v, angle, turn, speed).Steer;

        // Rolling the other way than it wants: the brakes stop it first.
        if (speed < -StuckSpeed) return new DriveInput(0, 1, steer);

        var input = Driven(v, route, d.Turning is not null && TurnsFirst(angle, speed) ? 0 : power, way, speed, steer, dt);
        return !route.Backing && Tippy(v) ? input with { Brake = MathF.Min(input.Brake, TipBrake(v, Downhill(v, way) / MathF.Max(d.Braking, 1))) } : input;
    }

    /// <summary>
    /// How hard direct control drives with the point <paramref name="far"/> from the body (units), as a share of what the vehicle makes the way
    /// it goes: none within <see cref="DirectStop"/>, growing evenly to all of it at the body's width, no less than <see cref="LeastFull"/> and no
    /// more than <see cref="MostFull"/>. The display shows it (<see cref="SteeredCourse.Power"/>).
    /// </summary>
    static float Power(VehicleDefinition d, float far) =>
        Math.Clamp((far - DirectStop) / (Math.Clamp(d.Size.X, LeastFull, MostFull) - DirectStop), 0, 1);

    /// <summary>
    /// Whether a vehicle that turns on the spot stands and turns there under direct control: it sets off once the point is within
    /// <see cref="SkidPivot"/> of the way it goes (<paramref name="angle"/> off it). One under way (<paramref name="speed"/>) turns as it goes:
    /// nothing slows it.
    /// </summary>
    static bool TurnsFirst(float angle, float speed) => MathF.Abs(angle) > SkidPivot && speed < SetOff;

    /// <summary>
    /// The speed (units per second, a slow walk) up to which such a vehicle counts as standing.
    /// </summary>
    const float SetOff = 10;

    /// <summary>
    /// The input of direct control for <paramref name="power"/> of what the vehicle makes going <paramref name="way"/> (1 ahead, -1 backing), its
    /// <paramref name="speed"/> counted that way: it holds that share of the speed, braking when faster; all of it is full throttle and no brake.
    /// Only those it goes with hold it back (<see cref="Cap"/>).
    /// </summary>
    static DriveInput Driven(Vehicle v, VehicleRoute route, float power, float way, float speed, float steer, float dt)
    {
        float most = way > 0 ? v.Makes : TopSpeeds.Astern(v.Definition), cap = Cap(v);
        if (power >= 1 && cap >= most)
        {
            route.Stall = 0;
            return new DriveInput(way, 0, steer);
        }

        // Nothing pulls a walker down a slope but its own legs: it goes as fast as it is asked to. A hull loses its way by itself.
        bool hull = v.Definition.Medium == VehicleMedium.Water;
        float wanted = MathF.Min(power * most, cap), hold = wanted > StuckSpeed ? Holding(v, speed, wanted, way) : 0;
        float throttle = Math.Clamp(hold + (wanted - speed) * Gain(hull), 0, 1);
        float brake = hull ? Math.Clamp((speed - wanted - SlopeBand) * BrakeGain, 0, 1) : Brake(v, speed, wanted, way, holds: v.Definition.Walker is null);
        route.Stall = MathF.Abs(v.Speed) < StuckSpeed && wanted > StuckSpeed && brake <= 0 ? route.Stall + dt : 0;
        throttle = MathF.Max(throttle, MathF.Min(1, route.Stall * StallGain));
        return new DriveInput(brake > 0 ? 0 : way * throttle, brake, steer);
    }

    /// <summary>
    /// A hull under direct control, by the zone its point lies in now (<see cref="HelmZones"/>): it slides toward it at all its thrusters give
    /// (<see cref="Slide"/>), or goes ahead or astern with <paramref name="power"/> of what it makes (<see cref="Power"/>), its bow or its stern
    /// turned to the point. With the point at its hull it stops. It neither slows to stop at the point nor backs off one it can only circle: that
    /// is the player's to steer (user).
    /// </summary>
    static DriveInput Steered(Vehicle v, VehicleRoute route, Vector3 goal, float power, float dt)
    {
        route.Aim = Flat(goal);
        if (route.Helm != Helm.Strafe) (route.Heading, route.Correcting) = (null, false);
        if (power <= 0)
        {
            route.Stall = 0;
            return Stilled(v) ? default : Stop(v);
        }

        if (route.Helm == Helm.Strafe) return Slide(v, Vector2.Normalize(SlideLeft(v, goal)) * HullDynamics.StrafeSpeed(v.Definition, v.Mass));

        float angle = Pursuit(v, Flat(v.Position), route.Aim).Angle, way = route.Backing ? -1 : 1, speed = v.Speed * way;
        if (route.Backing) angle -= MathF.PI * MathF.Sign(angle);
        // Its rudder works the other way round as long as it still goes the other way.
        float steer = Math.Clamp(angle / HelmTurn, -1, 1) * way * (speed < -1 ? -1 : 1);
        if (HullDynamics.TurnsOnSpot(v.Definition) && TurnsFirst(angle, MathF.Abs(speed)))
        {
            route.Stall = 0;
            return Stilled(v) ? new DriveInput(0, 0, steer) : Stop(v) with { Steer = steer, Slide = false };
        }

        return Driven(v, route, power, way, speed, steer, dt);
    }

    /// <summary>
    /// How direct control takes <paramref name="goal"/>, <paramref name="far"/> from the body: a hull by its helm's zones, taken again every tick
    /// (<see cref="HelmZones"/>); anything else backs to a point behind as near as a hull does (<see cref="HelmZones.Depth"/>), and goes on backing a
    /// little past that and past a right angle.
    /// </summary>
    static (Helm? Helm, bool Backs) Takes(Vehicle v, Vector3 goal, float far)
    {
        var d = v.Definition;
        var route = v.Route;
        if (d.Medium == VehicleMedium.Water)
        {
            var helm = HelmZones.Of(goal, v.Position, v.Rotation, d.Size, HullDynamics.Strafes(d), route.Helm ?? Helm.Navigate);
            return (helm, helm == Helm.Astern);
        }

        float off = MathF.Abs(Pursuit(v, Flat(v.Position), Flat(goal)).Angle);
        return (route.Helm, far <= HelmZones.Depth(d.Size, held: route.Backing) && off > (route.Backing ? DirectAhead : MathF.PI / 2));
    }

    /// <summary>
    /// The course <see cref="Direct"/> (in flight <see cref="FlightPilot"/>) steers <paramref name="v"/> on now, for the display
    /// (<see cref="VehicleSnapshot.Course"/>).
    /// </summary>
    internal static SteeredCourse? Course(Vehicle v)
    {
        var route = v.Route;
        if (!route.Steering || route.Goal is not { } goal) return null;
        if (v.Flight is { } flight) return FlightPilot.Course(v, flight, goal);
        if (route.Trailing || route.Chase is not null || route.Forced != 0) return null;

        float far = Outside(v, goal), power = Power(v.Definition, far);
        if (power <= 0) return null;

        var (helm, backs) = Takes(v, goal, far);
        if (helm == Helm.Strafe)
        {
            var left = SlideLeft(v, goal);
            var way = Vector2.Normalize(Flat(Vector3.Transform(new Vector3(left.X, 0, left.Y), v.Rotation)));
            return new SteeredCourse(way, way);
        }

        var nose = Vector2.Normalize(Flat(v.Forward) + new Vector2(0, 1e-6f));
        return new SteeredCourse(backs ? -nose : nose, Vector2.Normalize(Flat(goal - v.Position))) { Power = power };
    }

    /// <summary>
    /// How a hull's order takes its goal (<see cref="VehicleRoute.Helm"/>), decided on the first look by its helm's zones from where it lies
    /// then (<see cref="HelmZones"/>), and only for a hull sent alone: a group's, a column's and the combat AI's hulls navigate (null). A
    /// hull that beaches lands bow first, so a goal on dry ground (<paramref name="bed"/>) is navigated to.
    /// </summary>
    internal static Helm? Helmed(Vehicle v, Vector3 goal, Func<float, float, float>? bed)
    {
        var route = v.Route;
        if (route.Helm is { } helm) return helm;
        if (route.Group || route.Trailing || route.Lenient || route.Chase is not null || route.Final is not null || route.Forced != 0
            || route.Tactic is not null) return null;

        var d = v.Definition;
        var zone = HelmZones.Of(goal, v.Position, v.Rotation, d.Size, HullDynamics.Strafes(d));
        if (d.Hull is { Beaches: true } && bed is not null && bed(goal.X, goal.Z) > Meitou.Data.World.WorldWater.Height) zone = Helm.Navigate;
        return route.Helm = zone;
    }

    /// <summary>
    /// A hull's order to a point in a strafe or its astern zone (<see cref="VehicleRoute.Helm"/>): no path, straight there, sliding
    /// (<see cref="Strafe"/>) or backing (<see cref="Astern"/>), never nearer another vehicle than its room (<see cref="Vehicle.HelmRoom"/>).
    /// Done once any part of the hull touches the point; pressed against something (a shore, a pier, a hull alongside: touching it, or held
    /// short of it by its room) and getting no nearer for <see cref="PressSeconds"/>, it is as near as it gets and done too, neither stuck
    /// nor aground: that is how a side is laid against a shore. Getting no nearer with nothing in the way for <see cref="ProgressSeconds"/>
    /// (and the time it takes to gather way), it gives the order up.
    /// </summary>
    static DriveInput Manoeuvre(Vehicle v, VehicleRoute route, Vector3 goal, float dt)
    {
        var d = v.Definition;
        if (Touches(v, goal)) return Arrive(v);

        float far = Outside(v, goal), gathering = HullDynamics.Gathering(d, v.Mass, v.Watts, StuckSpeed);
        if (far < route.Best - HelmStep * d.Size.X || route.Best == float.MaxValue) (route.Best, route.SinceBest) = (far, 0);
        else route.SinceBest += dt;
        bool pressed = v.Touching || v.HelmRoom <= RoomMargin(d);
        if (pressed && route.SinceBest > PressSeconds(v, gathering))
        {
            if (RouteTrace.On) RouteTrace.Write($"helm {d.Id}#{v.Id.Value} pressed {route.Helm} {far:0}");
            return Arrive(v);
        }

        if (route.SinceBest > ProgressSeconds + gathering)
        {
            RouteTrace.GiveUp(v, "no progress");
            route.Set(null);
            route.Failure = RouteFailure.NoWay;
            return DriveInput.Hold;
        }

        route.Backing = route.Helm == Helm.Astern;
        route.Aim = Flat(goal);
        return route.Helm == Helm.Strafe ? Strafe(v, goal) : Astern(v, route, goal, far, dt);
    }

    /// <summary>
    /// The goal reached (<see cref="VehicleRoute.Arrive"/>), and what the driver does from this tick on: a hull's way taken off, else the brakes held.
    /// </summary>
    static DriveInput Arrive(Vehicle v)
    {
        v.Route.Arrive(v);
        return v.Route.Stopping ? Stop(v) : DriveInput.Hold;
    }

    /// <summary>
    /// A hull brought to a stop by its screws, turned against its way only as far as they come back to idle by the time it stops (they follow
    /// at their response's rate: from <c>s</c> of full, the way they still take off is half <c>s</c> times what they push it at that share
    /// over their response; held hard astern to the last, a ship's screw pushed it off again as it wound down, and a gentler loop let it
    /// coast through its place), its slide stopped by its thrusters where it has them: they are the slide's (<see cref="DriveInput.Slide"/>), or
    /// they went to holding the heading and a barge slid on.
    /// </summary>
    internal static DriveInput Stop(Vehicle v)
    {
        var d = v.Definition;
        float push = StopShare * HullDynamics.Stopping(d, v.Mass, v.Watts, MathF.Sign(v.Speed)) * HullDynamics.ResponseOf(d);
        float against = push > 0 ? MathF.Min(1, MathF.Sqrt(2 * MathF.Abs(v.Speed) / push)) : 1;
        float throttle = -MathF.Sign(v.Speed) * against, strafe = HullDynamics.StrafeSpeed(d, v.Mass);
        if (strafe <= 0) return new DriveInput(throttle, 0, 0);

        float slide = Vector3.Transform(v.Velocity, Quaternion.Conjugate(v.Rotation)).X;
        return new DriveInput(throttle, 0, 0, Math.Clamp(-slide / strafe * StopGain, -1, 1), Slide: true);
    }

    /// <summary>
    /// How slow a hull at its goal must be for its order to end (units a second): on still water what it is parked at, riding waves what they
    /// move it at anyway.
    /// </summary>
    const float ArrivedStill = 1, ArrivedSea = 5;

    static float Arrived(Vehicle v) => v.SeaShare > 0 ? ArrivedSea : ArrivedStill;

    /// <summary>
    /// Whether a hull has no way left that <see cref="Stop"/> could take off, for what it makes along and across (<see cref="StilledShare"/>,
    /// <see cref="StilledSlide"/>; no slide without thrusters), nor will have once its screws have wound down (a ship was off astern again on what
    /// they still pushed): at the speed an order ends at, a barge let go of slid on at half its best. What it still makes once it could have been
    /// stopped from its top speed is the waves' doing: a gale drove a barge sideways faster than its thrusters go, and they worked on for good.
    /// </summary>
    static bool Stilled(Vehicle v)
    {
        var d = v.Definition;
        if (v.Route.StoppingFor > HullDynamics.StopSeconds(d, v.Mass, v.Watts, d.TopSpeed)) return true;

        float most = Arrived(v), strafe = HullDynamics.StrafeSpeed(d, v.Mass), still = Math.Clamp(d.TopSpeed * StilledShare, StilledLeast, most);
        float screw = HullDynamics.Screw(v), pushes = screw * MathF.Abs(screw) / 2 * HullDynamics.Stopping(d, v.Mass, v.Watts, -MathF.Sign(screw)) * HullDynamics.ResponseOf(d);
        return MathF.Abs(v.Speed) <= still && MathF.Abs(v.Speed + pushes) <= still
            && (strafe <= 0 || MathF.Abs(Vector3.Transform(v.Velocity, Quaternion.Conjugate(v.Rotation)).X) <= Math.Clamp(strafe * StilledSlide, StilledLeast, most));
    }

    /// <summary>
    /// The shares of its top speed and of its strafe speed at which a hull counts as stopped, and the least of either (units a second).
    /// </summary>
    const float StilledShare = 0.01f, StilledSlide = 0.05f, StilledLeast = 0.2f;

    /// <summary>
    /// The share of its screws' push <see cref="Stop"/> counts on (the rest is its margin), and how hard its thrusters answer the slide (per its
    /// strafe speed: all they have down to a tenth of it).
    /// </summary>
    const float StopShare = 0.8f, StopGain = 10;

    /// <summary>
    /// How much nearer a hull's manoeuvre must get to count as getting nearer (beams).
    /// </summary>
    const float HelmStep = 0.05f;

    /// <summary>
    /// How long a hull pressed against something may get no nearer before it is done: the cars' stuck seconds, the time it takes to gather
    /// way, and to slide its progress step from rest at its strafe speed.
    /// </summary>
    static float PressSeconds(Vehicle v, float gathering)
    {
        float strafe = HullDynamics.StrafeSpeed(v.Definition, v.Mass);
        return StuckSeconds + gathering + (strafe > 0 ? HelmStep * v.Definition.Size.X / strafe : 0);
    }

    /// <summary>
    /// How near another vehicle a hull's manoeuvre stops (units): a tenth of its beam, no less than <see cref="Touch"/>.
    /// </summary>
    internal static float RoomMargin(VehicleDefinition d) => MathF.Max(Touch, RoomBeams * d.Size.X);

    const float RoomBeams = 0.1f;

    /// <summary>
    /// A hull's order sliding to <paramref name="goal"/> (<see cref="Slide"/>): toward the side it lies on until its side reaches it, ahead or astern
    /// on its screw until it lies within <see cref="AbeamShare"/> of the hull's half length off its middle. Sideways at its strafe speed, slower over
    /// the last <see cref="EaseBeams"/> to the point or to the room it has; along at no more than an order backs it at.
    /// </summary>
    static DriveInput Strafe(Vehicle v, Vector3 goal)
    {
        var d = v.Definition;
        var left = SlideLeft(v, goal);
        float across = MathF.Abs(left.X), along = MathF.Abs(left.Y), strafe = MathF.Max(HullDynamics.StrafeSpeed(d, v.Mass), 1);
        float room = MathF.Max(0, v.HelmRoom - RoomMargin(d));
        float sideways = across <= 0 ? 0 : MathF.Sign(left.X) * MathF.Min(strafe, MathF.Min(Eased(d, strafe, across, EaseFloor), Eased(d, strafe, room, 0)));
        float ahead = along <= 0 ? 0 : MathF.Sign(left.Y) * MathF.Min(d.TopSpeed * HelmAstern, StopSpeed(v, along, MathF.Sign(left.Y)));
        return Slide(v, new Vector2(sideways, ahead));
    }

    /// <summary>
    /// A hull taken <paramref name="asked"/> (units per second in its own frame: X across on its thrusters, <see cref="DriveInput.Side"/>, Y along on
    /// its screw) with its heading kept (<see cref="SlideSteer"/>). One with way on is slowed first: the thrusters fade with its way
    /// (<see cref="HullDynamics"/>).
    /// </summary>
    static DriveInput Slide(Vehicle v, Vector2 asked)
    {
        float strafe = MathF.Max(HullDynamics.StrafeSpeed(v.Definition, v.Mass), 1), moving = Vector3.Transform(v.Velocity, Quaternion.Conjugate(v.Rotation)).X;
        float side = Math.Clamp(asked.X / strafe + (asked.X - moving) / strafe * SideGain, -1, 1);
        float throttle = Math.Clamp((asked.Y - v.Speed) * Gain(true), -1, 1);
        float steer = SlideSteer(v, v.Route, throttle, out float kept);
        return new DriveInput(throttle, 0, steer, kept * side, Slide: true);
    }

    /// <summary>
    /// How far a hull has still to slide to <paramref name="goal"/>, in its own frame: across (X) until its side reaches it, and along (Y) until it
    /// lies within <see cref="AbeamShare"/> of the hull's half length off its middle.
    /// </summary>
    static Vector2 SlideLeft(Vehicle v, Vector3 goal)
    {
        var size = v.Definition.Size;
        var local = Vector3.Transform(goal - v.Position, Quaternion.Conjugate(v.Rotation));
        float reach = AbeamShare * size.Z / 2;
        return new Vector2(MathF.Sign(local.X) * MathF.Max(0, MathF.Abs(local.X) - size.X / 2),
            MathF.Abs(local.Z) > reach ? local.Z - MathF.Sign(local.Z) * reach : 0);
    }

    /// <summary>
    /// The turn a sliding hull asks to keep its heading (<see cref="VehicleRoute.Heading"/>, the one it had as the slide started): none while it
    /// lies within <see cref="SlideDrift"/> of it, so the thrusters go to the slide and the sea swings it as it will (the helmsman that held
    /// the rate against every swing of the waves had nothing left to slide with); past that it is brought back toward
    /// <see cref="SlideSettle"/> of it, at a rate falling to none there (its turn hardly damped lying still, a hull let go at a rate swings on
    /// through its band), until it is within <see cref="SlideBack"/>. The slide keeps all its side to the band's edge and less the further
    /// past it (<paramref name="kept"/>), none past <see cref="SlideLost"/>, so the turn gets more of the thrusters: else a sea yawing a hull
    /// harder than the turn's share of them, or a slide's own moment, would turn it round for good.
    /// </summary>
    static float SlideSteer(Vehicle v, VehicleRoute route, float throttle, out float kept)
    {
        var d = v.Definition;
        float off = MathF.IEEERemainder((route.Heading ??= v.Yaw) - v.Yaw, MathF.Tau), drift = MathF.Abs(off);
        route.Correcting = drift > (route.Correcting ? SlideBack : SlideDrift);
        kept = Math.Clamp((SlideLost - drift) / (SlideLost - SlideDrift), 0, 1);
        if (!route.Correcting) return 0;

        float rate = MathF.Sign(off) * (drift - SlideSettle) / SlideSeconds;
        float described = HullDynamics.Described(d, d.Hull!, v.Speed, throttle);
        return described > 0 ? Math.Clamp(rate / described, -1, 1) : 0;
    }

    /// <summary>
    /// A slide's heading (<see cref="SlideSteer"/>, radians): how far it may drift (a few degrees: several times what the waves swing a hull
    /// by, and a 90 m hull's ends still within 2.5 m of their line), how near it is brought back and where its turn back comes to none, the
    /// seconds a degree past that takes to come back, and how far off the slide has given all its thrusters to the turn.
    /// </summary>
    const float SlideDrift = 3 * MathF.PI / 180, SlideBack = 1.5f * MathF.PI / 180, SlideSettle = MathF.PI / 180, SlideSeconds = 5;
    const float SlideLost = 10 * MathF.PI / 180;

    /// <summary>
    /// How far along its half length off its middle (a share) a point counts as abeam of a sliding hull, over how many of its beams before
    /// the point or what is in its way it slows its slide, the least share of its strafe speed it keeps toward the point, and how hard the
    /// thrusters answer the sideways speed it lacks (per its strafe speed).
    /// </summary>
    const float AbeamShare = 0.8f, EaseBeams = 0.5f, EaseFloor = 0.2f, SideGain = 2;

    /// <summary>
    /// The sideways speed that eases a slide of <paramref name="strafe"/> down over the last <see cref="EaseBeams"/> of <paramref name="left"/>,
    /// to <paramref name="floor"/> of it at least.
    /// </summary>
    static float Eased(VehicleDefinition d, float strafe, float left, float floor) =>
        strafe * Math.Clamp(left / (EaseBeams * d.Size.X), floor, 1);

    /// <summary>
    /// A hull's order backing to <paramref name="goal"/> in its astern zone: its stern steered toward it, at no more than <see cref="HelmAstern"/> of
    /// its top speed, slowing to stop as its stern comes to the point or to the room it has.
    /// </summary>
    static DriveInput Astern(Vehicle v, VehicleRoute route, Vector3 goal, float far, float dt)
    {
        var d = v.Definition;
        var at = Flat(v.Position);
        float angle = Pursuit(v, at, Flat(goal)).Angle, rear = angle - MathF.PI * MathF.Sign(angle);
        // Its rudder works the other way round as long as it still goes ahead.
        float steer = Math.Clamp(rear / HelmTurn, -1, 1) * (v.Speed > 1 ? 1 : -1);
        float room = MathF.Max(0, v.HelmRoom - RoomMargin(d));
        float wanted = MathF.Min(MathF.Min(d.TopSpeed * HelmAstern, StopSpeed(v, far, -1)), room < float.MaxValue / 2 ? StopSpeed(v, room, -1) - StopLead : float.MaxValue);
        wanted = MathF.Max(0, MathF.Min(wanted, Cap(v)));
        float speed = -v.Speed;
        float throttle = Math.Clamp((wanted - speed) * Gain(true), 0, 1);
        float brake = Math.Clamp((speed - wanted - SlopeBand) * BrakeGain, 0, 1);
        route.Stall = MathF.Abs(v.Speed) < StuckSpeed && wanted > StuckSpeed && brake <= 0 ? route.Stall + dt : 0;
        throttle = MathF.Max(throttle, MathF.Min(1, route.Stall * StallGain));
        return new DriveInput(brake > 0 ? 0 : -throttle, brake, steer);
    }

    /// <summary>
    /// The combat AI's steer (<see cref="VehicleRoute.Tactic"/>): as <see cref="Direct"/>, straight at <paramref name="goal"/>, but at the speed
    /// the AI asks for whatever the distance, ahead or backing as it says (a skid-steered one turns on the spot for a point far off its nose, a
    /// car turns round at <see cref="TurningSpeed"/>). No path, no arrival: the AI owns the point and its own stuck handling.
    /// </summary>
    internal static DriveInput Tactical(Vehicle v, VehicleRoute route, Vector3 goal, TacticalSteer tactic, GroundMap? map, float dt)
    {
        var d = v.Definition;
        (route.Reversing, route.Swing, route.Stuck, route.Backing) = (0, 0, 0, tactic.Reverse);
        var at = Flat(v.Position);
        var to = Flat(goal) - at;
        float way = tactic.Reverse ? -1 : 1, speed = v.Speed * way;
        if (tactic.Speed <= 0 || to.LengthSquared() < 1)
        {
            route.Stall = 0;
            return DriveInput.Hold;
        }

        float reach = MathF.Max(d.Size.Z, MathF.Abs(v.Speed) * LookAheadSeconds), length = to.Length();
        // Kept clear of another vehicle (GroundAvoidance): the aim shifted across the way, put at least twice as far ahead, as on a path.
        bool shifted = v.Avoid.Shift != 0 && !tactic.Reverse;
        if (shifted) reach = MathF.Max(reach, 2 * MathF.Abs(v.Avoid.Shift));
        var aim = length > reach ? at + to * (reach / length) : at + to;
        if (shifted) aim += new Vector2(to.Y, -to.X) / length * v.Avoid.Shift;
        route.Aim = aim;
        var (angle, turn) = Pursuit(v, at, aim);
        float rear = angle - MathF.PI * MathF.Sign(angle);
        float full, steer;
        if (d.Turning is { } skid)
        {
            full = tactic.Reverse ? MathF.Min(Backing(d), SkidSpeed(d, skid, rear)) : SkidSpeed(d, skid, angle);
            steer = SkidSteer(skid, tactic.Reverse ? rear : angle);
        }
        else if (tactic.Reverse)
        {
            float back = MathF.Atan(2 * Wheelbase(d) * MathF.Sin(rear) / MathF.Max(Vector2.Distance(aim, at), 1));
            full = BackingSpeed;
            steer = -Math.Clamp(back / d.MaxSteer, -1, 1);
        }
        else
        {
            (steer, full) = Turned(v, angle, turn, speed);
        }

        if (!tactic.Reverse && map is not null && MindsGround(v)) full = MathF.Min(full, GroundAhead(v, map, at, to / length));
        // The AI asks for shares of the figure; asked for the figure itself, it wants all the vehicle gives.
        float top = Full(v), asked = tactic.Speed >= d.TopSpeed ? top : tactic.Speed;
        float wanted = MathF.Min(MathF.Min(asked, full), Cap(v));
        // A walker asked for less than that only turns, and only to a point over StandBand off its nose: asked for a crawl to turn while it
        // stood, it crept on by small steps, and its feet kept stepping to follow the slightest turn.
        if (v.Walk is not null && tactic.Speed < StuckSpeed)
        {
            if (MathF.Abs(angle) < StandBand)
            {
                route.Stall = 0;
                return DriveInput.Hold;
            }

            wanted = 0;
        }

        if (speed < -StuckSpeed && d.Medium != VehicleMedium.Water) return new DriveInput(0, 1, steer);

        float hold = wanted > StuckSpeed ? Holding(v, speed, wanted, way) : 0;
        float throttle = wanted >= top ? 1 : Math.Clamp(hold + (wanted - speed) * Gain(false), 0, 1);
        float brake = Brake(v, speed, wanted, way);
        route.Stall = MathF.Abs(v.Speed) < StuckSpeed && wanted > StuckSpeed && brake <= 0 ? route.Stall + dt : 0;
        throttle = MathF.Max(throttle, MathF.Min(1, route.Stall * StallGain));
        return new DriveInput(brake > 0 ? 0 : way * throttle, brake, steer);
    }

    /// <summary>
    /// The steering (-1 .. 1) of a vehicle steered by its wheels toward an aim <paramref name="angle"/> off its nose
    /// (<paramref name="turn"/> the wheels' for it, <see cref="Pursuit"/>), and the fastest it goes there: all it may turn toward one behind
    /// it, and one that goes over before its tyres slide no more than it takes at the <paramref name="speed"/> it has
    /// (<see cref="TippyLock"/>). For who drives straight at a point: the combat AI and direct control.
    /// </summary>
    static (float Steer, float Full) Turned(Vehicle v, float angle, float turn, float speed)
    {
        var d = v.Definition;
        bool behind = MathF.Abs(angle) > MathF.PI / 2;
        float full = MathF.Min(MathF.Min(Full(v), CornerSpeed(v, turn)), behind ? TurningSpeed : float.MaxValue), most = TippyLock(v, speed);
        if (behind && TippyPull(v) is { } pull) full = MathF.Min(full, TippyTurnShare * MathF.Sqrt(pull * VehiclePhysics.Gravity * TurningCircle(d)));
        return (Math.Clamp(behind ? MathF.Sign(angle) : turn / d.MaxSteer, -most, most), full);
    }

    /// <summary>
    /// The share of its lock (1: all of it) its driver may turn the wheels of <paramref name="v"/> at <paramref name="speed"/>, for one
    /// that goes over before its tyres slide (<see cref="Grip"/> under <see cref="CornerGrip"/>): the turn whose pull at the speed it has now,
    /// not the one asked, is its grip, less the ground's tilt under it. The combat AI's point jumps behind it as a manoeuvre ends; turned to at once
    /// while it braked, a sidecar rig at 8-14 m/s went over toward its sidecar in 20 of 39 losses; under a held button it did the same.
    /// </summary>
    static float TippyLock(Vehicle v, float speed)
    {
        var d = v.Definition;
        if (TippyPull(v) is not { } pull || MathF.Abs(speed) < 1) return 1;

        float radius = speed * speed / (pull * VehiclePhysics.Gravity);
        return Math.Clamp(MathF.Atan(Wheelbase(d) / radius) / MathF.Max(d.MaxSteer, MinLock), 0, 1);
    }

    /// <summary>
    /// The sideways pull (g) a turn may ask of a vehicle that goes over before its tyres slide, less the ground's tilt under it
    /// (null: one that slides first, or skid-steered).
    /// </summary>
    static float? TippyPull(Vehicle v)
    {
        if (v.Definition.Turning is not null || Grip(v) >= CornerGrip) return null;

        float roll = MathF.Abs(Vector3.Transform(Vector3.UnitX, v.Rotation).Y);
        return TipShare * MathF.Max(v.Tip - roll / MathF.Sqrt(MathF.Max(1 - roll * roll, 1e-3f)), TipShare * v.Tip);
    }

    /// <summary>
    /// The share of the speed its pull allows at full lock (<see cref="TippyPull"/>) at which a tippy vehicle turns round toward a point behind
    /// it: at the common <see cref="TurningSpeed"/>, and at 2.5 m/s on a slope, a sidecar rig went over turning round.
    /// </summary>
    const float TippyTurnShare = 0.7f;

    /// <summary>
    /// The throttle that holds a ground vehicle at <paramref name="wanted"/> on the grade it faces the way it goes: what resists it there (the
    /// grade's pull on its mass, its rolling on dirt and its resistance at that speed, <see cref="TopSpeeds.Along"/>) over the drive's push at
    /// the speed it has (<see cref="TopSpeeds.PullSpeed"/> at least); 0 for any other medium. On the speed it lacks alone, a 39 t truck with a
    /// 3 m/s pull speed crawled up 5° at 0.5 m/s and stalled at 9°, and with its resistance met it settled far under any speed asked.
    /// </summary>
    static float Holding(Vehicle v, float speed, float wanted, float way)
    {
        var d = v.Definition;
        if (d.Medium != VehicleMedium.Ground || !(v.Watts > 0)) return 0;

        float grade = v.Forward.Y * way, weight = v.Mass * VehiclePhysics.Gravity;
        float resisted = weight * (grade + TopSpeeds.Rolling(d)) + TopSpeeds.Along(d) * wanted * wanted;
        float push = v.Watts * VehicleDynamics.UnitsPerWatt / MathF.Max(MathF.Abs(speed), TopSpeeds.PullSpeed(d));
        return Math.Clamp(resisted / push, 0, 1);
    }

    /// <summary>
    /// The speed a ground vehicle's driver asks for when it wants all the vehicle gives (units per second): it holds full throttle up to it,
    /// and brakes only past it, <see cref="RunawayShare"/> over what it makes on the level now (<see cref="Vehicle.Makes"/>, its figure at least).
    /// Its power and what resists it set how fast it goes under that, not its figure.
    /// </summary>
    internal static float Full(Vehicle v) => RunawayShare * MathF.Max(v.Makes, v.Definition.TopSpeed);

    /// <summary>
    /// How hard the throttle answers the speed it lacks going ahead.
    /// </summary>
    static float Gain(bool hull) => hull ? SpeedGain * HullGain : SpeedGain;

    /// <summary>
    /// How far <paramref name="point"/> lies from the body's footprint (units, in the vehicle's own X and Z; 0 over it).
    /// </summary>
    static float Outside(Vehicle v, Vector3 point)
    {
        // A walker's footprint lies level under it: its body, high on its legs, pitches with the ground, and by that a point at its feet lay
        // ahead of it down a slope and behind it up one, so it sped up or stood still by itself.
        var turned = v.Definition.Walker is null ? v.Rotation : Quaternion.CreateFromAxisAngle(Vector3.UnitY, v.Yaw);
        var local = Vector3.Transform(point - v.Position, Quaternion.Conjugate(turned));
        var half = v.Definition.Size / 2;
        return new Vector2(MathF.Max(0, MathF.Abs(local.X) - half.X), MathF.Max(0, MathF.Abs(local.Z) - half.Z)).Length();
    }

    /// <summary>
    /// Where the way of a vehicle that draws water ends, when that is at the water (<see cref="RoutePlanner.Ask.Water"/>; null: it isn't). The goal as
    /// given may lie on the way there, or far out on the lake.
    /// </summary>
    static Vector3? Shore(Vehicle v, VehicleRoute route) =>
        VehicleWater.Draws(v.Definition) && route is { Forced: 0, Final: null, Placed: false, Chase: null, Trailing: false, Stale: false, Partial: false, Path: [.., var end] }
            && end.Y < Meitou.Data.World.WorldWater.Height ? end : null;

    /// <summary>
    /// From how near the end of its way at the water a vehicle goes slowly and is done where it first can draw (body lengths), and how far apart the
    /// places for that are looked at, at first and at last (units).
    /// </summary>
    const float DrinkLengths = 3, DrinkStep = 8, DrinkLeast = 0.5f;

    /// <summary>
    /// How much farther on, going straight <paramref name="way"/> (1 ahead, -1 backing), <paramref name="v"/> first can draw water
    /// (<see cref="VehicleWater.Within"/>; units, 0: here), near the end of its way at the water (<see cref="Shore"/>). Null: nowhere up to there, or it is
    /// not near yet.
    /// </summary>
    static float? Drinks(Vehicle v, VehicleRoute route, GroundMap? map, float way = 1)
    {
        if (map is null || Shore(v, route) is not { } end || Outside(v, end) is var left && left > DrinkLengths * v.Definition.Size.Z) return null;

        for (float ahead = 0; ahead < left + DrinkStep; ahead += DrinkStep)
        {
            if (!VehicleWater.Within(v, map.Height, ahead * way)) continue;

            for (float step = ahead > 0 ? DrinkStep / 2 : 0; step >= DrinkLeast; step /= 2)
                if (VehicleWater.Within(v, map.Height, (ahead - step) * way)) ahead -= step;

            return ahead;
        }

        return null;
    }

    /// <summary>
    /// How much farther on, <paramref name="way"/> (1 ahead, -1 backing), a vehicle whose way ends at the water stops (units; null: it doesn't end there):
    /// where it first can draw, else with that end under it.
    /// </summary>
    static float? ToShore(Vehicle v, VehicleRoute route, GroundMap? map, float way) =>
        Shore(v, route) is { } end ? Drinks(v, route, map, way) ?? MathF.Max(0, Outside(v, end) - Touch) : null;

    /// <summary>
    /// Whether the vehicle is where its order sent it, or as near as it gets (<see cref="Near"/>). One that goes to the water to draw it
    /// (<see cref="Shore"/>) is there where it first can, or with its way's end under it, and only once it has all but stopped: done at speed, it would
    /// brake straight down a steep bank instead of along its way. Until its plan is in it isn't there, however near the water.
    /// </summary>
    static bool There(Vehicle v, VehicleRoute route, Vector3 goal, GroundMap? map, float dt)
    {
        if (Shore(v, route) is { } end)
        {
            float left = Vector2.Distance(Flat(v.Position), Flat(end));
            if (left > ShortSlack || left < route.Nearest - SlackGain) (route.Nearest, route.NoCloser) = (left, 0);
            else if (v.Avoid.Cap == float.MaxValue) route.NoCloser += dt;

            return MathF.Abs(v.Speed) <= 2 * StopLead && (Drinks(v, route, map) == 0 || Outside(v, end) == 0) || route.NoCloser > ShoreSeconds;
        }

        bool waits = VehicleWater.Draws(v.Definition) && route is { Placed: false, Final: null } && route.PlanFor != goal && map?.Height(goal.X, goal.Z) < Meitou.Data.World.WorldWater.Height;
        return !waits && (Touches(v, goal) || Near(v, route, goal, dt));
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
    /// answers for it), nor on a deck's lane. A hull gets the time it takes to come round as well, a whole turn (twice its
    /// <see cref="HullDynamics.HalfTurn"/>): sent astern, it goes away from its goal round half its circle and comes back round the other half
    /// before it is any nearer, and a 90 m barge allowed a half turn gave its order up in the game as it came back past its start. One a speed
    /// limit slows (its own or its convoy's, <see cref="Vehicle.Slowed"/>) gets <see cref="SlowTimes"/> what the step takes at that speed.
    /// </summary>
    static bool Wanders(Vehicle v, VehicleRoute route, Vector3 goal, float dt)
    {
        if (route.Forced != 0 || route.Final is not null || route.Trailing || route.Chase is not null) return false;

        bool driving = v.GroundSpeed > DrivingSpeed || route.PlanFor is not null && Cap(v) > SoftLeast * v.LimitShare && !v.Held;
        float left = PlanLeft(v, goal);
        if (left < route.Best - ProgressStep || route.Best == float.MaxValue) (route.Best, route.SinceBest) = (left, 0);
        else if (driving) route.SinceBest += dt;

        float seconds = v.Definition.Medium == VehicleMedium.Water ? ProgressSeconds + 2 * HullDynamics.HalfTurn(v.Definition, v.Mass, v.Attainable > 0 ? v.Attainable : v.Definition.TopSpeed) : ProgressSeconds;
        return route.SinceBest > MathF.Max(seconds, SlowTimes * ProgressStep / v.Slowed);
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
    /// <see cref="ShortSlack"/> and <see cref="ShortSeconds"/>; a place among several within <see cref="GroupSlack"/>, a placed goal
    /// (<see cref="VehicleRoute.Placed"/>) within the short slack. A walker never went past: it turns on the spot and goes its way however that
    /// winds, and only what is left of it counts as nearer (it stopped 50 m short where its way bent off). Not on the way to a deck's lane (its
    /// lead-in point must be met), nor for a hull that beaches (it lands on the shore), nor while steering.
    /// </summary>
    static bool Near(Vehicle v, VehicleRoute route, Vector3 goal, float dt)
    {
        if (route.Final is not null || route.Steering || v.Definition.Hull is { Beaches: true }) return false;

        float distance = Vector2.Distance(Flat(v.Position), Flat(goal));
        float slack = route.CameIn ? ArriveSlack : ShortSlack, seconds = route.CameIn ? SlackSeconds : ShortSeconds;
        // A place among several is not done as far off as one vehicle's goal (the common slack ended them 50 m off, the group's spots
        // all round), and a spot handed out exactly (a column's park spot) is driven to as a short move's.
        if (route.Group) slack = MathF.Min(slack, GroupSlack);
        if (route.Placed) slack = ShortSlack;

        // A hull's arc is wider than a short move's slack: it circled a spot beside it that it could not turn onto.
        if (v.Definition.Medium == VehicleMedium.Water) slack = MathF.Max(slack, HullSlack * v.Definition.Size.Z);

        if (distance > ArriveSlack) route.CameIn = true;
        if (distance > slack)
        {
            (route.Nearest, route.NoCloser) = (float.MaxValue, 0);
            return false;
        }

        bool walks = v.Walk is not null;
        float left = walks ? PlanLeft(v, goal) : distance;
        if (left < route.Nearest - SlackGain) (route.Nearest, route.NoCloser) = (left, 0);
        // Held back by another vehicle (GroundAvoidance) it is not done: it waits.
        else if (v.Avoid.Cap == float.MaxValue && !(walks && Pivots(v, route))) route.NoCloser += dt;

        if (walks) return route.NoCloser > seconds;

        var (angle, _) = Pursuit(v, Flat(v.Position), Flat(goal));
        return MathF.Abs(angle) > SlackAngle && PlanLeft(v, goal) <= distance * RoundShare || route.NoCloser > seconds;
    }

    /// <summary>
    /// Whether a walker turns on the spot to the next point of its path (<see cref="SkidPivot"/>).
    /// </summary>
    static bool Pivots(Vehicle v, VehicleRoute route) =>
        route.Next < route.Path.Count && MathF.Abs(Pursuit(v, Flat(v.Position), Flat(route.Path[route.Next])).Angle) > SkidPivot;

    /// <summary>
    /// Whether a straight leg's end is reached: on its last stretch, the body's middle within <see cref="Touch"/> of the line across that stretch
    /// at its end, or past it.
    /// </summary>
    static bool Passed(Vehicle v, VehicleRoute route, Vector3 goal)
    {
        var path = route.Path;
        if (route.Next < path.Count - 1) return false;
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
    /// (cells not worked out yet count as open, and sheer ones beside the line, <see cref="GroundMap.CellAt"/>).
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
                if (map.TryAt(q.X, q.Y, out byte cost) && cost == GroundMap.Closed && (s == 0 || !map.Sheer(q.X, q.Y))) return false;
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
        // A hull sent alone backs only in its astern zone (HelmZones, Manoeuvre): a goal it navigates to it turns round to.
        if (v.Definition.Hull is { Beaches: true } || route.Helm == Helm.Navigate) return route.Backing = false;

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
        // Its backing leg keeps to its caps (GroundAvoidance stops it short of a body behind).
        float most = MathF.Min(SwingSpeed, Cap(v));
        if (v.Speed > StuckSpeed || -v.Speed > most + StuckSpeed) return new DriveInput(0, 1, steer);

        float throttle = -Math.Clamp((most + v.Speed) * SpeedGain * 2, 0, 1);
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
    static DriveInput Ahead(Vehicle v, VehicleRoute route, float angle, float turn, float left, GroundMap? map, float dt,
        Func<float, float, float>? bed = null)
    {
        var definition = v.Definition;
        bool hull = definition.Medium == VehicleMedium.Water;

        // A hull heads off its way to keep clear of another (HullEvasion), and steers by the angle to its aim: it has no wheels to lock.
        if (hull) angle = Math.Clamp(angle + v.EvadeTurn, -MathF.PI, MathF.PI);

        bool behind = MathF.Abs(angle) > MathF.PI / 2;
        float steer = behind ? MathF.Sign(angle) : hull ? Math.Clamp(angle / HelmTurn, -1, 1) : Math.Clamp(turn / definition.MaxSteer, -1, 1);
        if (hull && behind) steer = route.TurnSide = route.TurnSide != 0 ? route.TurnSide : TurnSide(v, angle, bed);
        else if (MathF.Abs(angle) < HullTurnFrom) route.TurnSide = 0;
        float corner = hull ? HullTurnSpeed(v, angle) : CornerSpeed(v, turn);
        if (definition.Turning is { } skid) (steer, corner) = (SkidSteer(skid, angle), SkidSpeed(definition, skid, angle));
        float? shore = ToShore(v, route, map, 1);
        float ending = shore ?? (hull ? Ending(v, route, left) : left), stop = StopSpeed(v, ending, 1);
        // Slowly down to the water: a steep bank leaves its brakes less than the ground before it, and it slid on into the deep.
        if (shore is not null) stop = MathF.Min(stop, MathF.Max(BackingSpeed, StopSpeed(v, MathF.Max(0, left - DrinkLengths * definition.Size.Z), 1)));
        float top = hull ? definition.TopSpeed : Full(v);
        float wanted = MathF.Min(MathF.Min(top, corner), stop);
        wanted = MathF.Min(wanted, Anticipated(v, route, map, out float ground, out float bend));
        if (behind && !hull) wanted = MathF.Min(wanted, TurningSpeed);
        // A hull's ground is the sea it rides (SeaFeel): it eases the throttle off, and a wave that throws it on past it puts no screw astern.
        float sea = hull ? SeaFeel.Safe(v) : float.MaxValue, unbraked = wanted;
        wanted = MathF.Min(wanted, sea);
        if (RouteTrace.On && (route.TraceClock += dt) >= TraceSeconds)
        {
            route.TraceClock = 0;
            RouteTrace.Speed(v, wanted, corner, stop, MathF.Min(ground, sea), bend, behind);
        }

        // A column's cap: the throttle eases off over it, the brakes only come on well past it.
        float cap = Cap(v);
        float braked = v.SoftCap && cap > SoftLeast ? MathF.Min(unbraked, cap + SoftSlack) : MathF.Min(unbraked, cap);
        wanted = MathF.Min(wanted, cap);

        // Rolling back while it wants ahead (down a slope it lost): the brakes stop it first; the engine's pull, power over speed, is weak at speed.
        // A hull's screw pushes ahead at once instead: in the water it has nothing better to stop with.
        if (v.Speed < -StuckSpeed && !hull) return new DriveInput(0, 1, steer);

        // A hull's drive is the power over the speed against the water's drag: on a car's gain it held a third of its throttle a
        // quarter under the speed it wanted and never made its own speed.
        float hold = wanted > StuckSpeed ? Holding(v, v.Speed, wanted, 1) : 0;
        float throttle = !hull && wanted >= top ? 1 : Math.Clamp(hold + (wanted - v.Speed) * Gain(hull), 0, 1);
        float brake = Brake(v, v.Speed, braked, 1);
        // A hull asked for its top speed gives full throttle: its figure is what it makes as designed, and lighter it makes more.
        if (hull && wanted >= definition.TopSpeed) (throttle, brake) = (1, 0);
        // A hull on its stop takes from the first what the stop needs of its screw astern: on the excess alone it fell behind its stop and
        // came to the end at speed, its way slow to lose.
        if (hull && v.Speed > stop - SlopeBand && stop <= braked) brake = MathF.Max(brake, StopBrake(v, ending));
        if (map is not null && !hull && Tippy(v))
        {
            brake = MathF.Min(brake, TipBrake(v, Downhill(v, 1) / MathF.Max(definition.Braking, 1)));
            // A turn past what its tip takes at the speed it has lifted a sidecar's wheel, and steered harder still it went over.
            float turns = TippyLock(v, v.Speed);
            steer = Math.Clamp(steer, -turns, turns);
            if (!behind && TurnIn(v) is { } into) steer = into;
        }

        // Standing while it wants to go: more throttle the longer it stands. The throttle is a share of the speed it lacks, and for a
        // slow turn at full lock that share did not move it through water: it stood for minutes, not even counted as stuck.
        route.Stall = MathF.Abs(v.Speed) < StuckSpeed && wanted > StuckSpeed && brake <= 0 ? route.Stall + dt : 0;
        throttle = MathF.Max(throttle, MathF.Min(1, route.Stall * StallGain));
        WatchStuck(v, route, throttle, v.Speed, 1, dt);
        return new DriveInput(brake > 0 ? 0 : throttle, brake, steer);
    }

    /// <summary>
    /// The share of its screws astern a hull going ahead stops with in <paramref name="left"/> units, after they have come round
    /// (<see cref="HullDynamics.StopLag"/>).
    /// </summary>
    static float StopBrake(Vehicle v, float left)
    {
        var d = v.Definition;
        return Math.Clamp((v.Speed * v.Speed - StopLead * StopLead)
            / (2 * MathF.Max(left - v.Speed * HullDynamics.StopLag(d), 1)) / HullDynamics.Stopping(d, v.Mass, v.Watts, 1), 0, 1);
    }

    /// <summary>
    /// Backs up toward the aim: the pursuit turn of the vehicle's rear, steered the other way (going backwards a turn of the wheels swings the rear
    /// the opposite way); it brakes first while still rolling forward.
    /// </summary>
    static DriveInput Back(Vehicle v, VehicleRoute route, float angle, Vector2 aim, Vector2 at, float left, GroundMap? map, float dt)
    {
        var definition = v.Definition;
        float rear = angle - MathF.PI * MathF.Sign(angle);
        float distance = MathF.Max(Vector2.Distance(aim, at), 1);
        float turn = MathF.Atan(2 * Wheelbase(definition) * MathF.Sin(rear) / distance);
        float steer = definition.Medium == VehicleMedium.Water ? -Math.Clamp(rear / HelmTurn, -1, 1) : -Math.Clamp(turn / definition.MaxSteer, -1, 1);
        if (definition.Turning is { } skid) steer = SkidSteer(skid, rear);
        float wanted = MathF.Min(MathF.Min(BackingSpeed, StopSpeed(v, ToShore(v, route, map, -1) ?? left, -1)), Cap(v));

        if (v.Speed > StuckSpeed && definition.Medium != VehicleMedium.Water) return new DriveInput(0, 1, steer);

        float throttle = -Math.Clamp((wanted + v.Speed) * SpeedGain, 0, 1);
        float brake = Brake(v, -v.Speed, wanted, -1);
        WatchStuck(v, route, -throttle, -v.Speed, -1, dt);
        return new DriveInput(brake > 0 ? 0 : throttle, brake, steer);
    }

    /// <summary>
    /// The fastest the vehicle may go now for what its path has ahead: each stretch's ground (the top speed over the
    /// root of its cost, on the combat AI's leg as its fight takes it, <see cref="VehicleRoute.Roughness"/>: steep or wet ground is taken slower, by a walker as its feet ask, <see cref="FootSpeed"/>, ground tilted across the way as its tip asks, <see cref="TiltSpeed"/>, and
    /// crests without leaving the ground, <see cref="CrestSpeed"/>) and
    /// each bend (the speed of its grip sideways on its radius, <see cref="Grip"/>, <see cref="BendRadius"/>), reached by braking from here on half its brakes less what the slope pulls it on downhill (at least a fifth
    /// of its brakes: on a long descent the brakes it counted on were not there and it ran wide at the bend below). No cap without a path of
    /// known costs.
    /// </summary>
    static float Anticipated(Vehicle v, VehicleRoute route, GroundMap? map, out float byGround, out float byBend)
    {
        (byGround, byBend) = (float.MaxValue, float.MaxValue);
        var path = route.Path;
        if (route.Costs.Count != path.Count || route.Next >= path.Count) return float.MaxValue;

        var d = v.Definition;
        float braking = MathF.Max(d.Braking * BrakeShare - Downhill(v, 1), d.Braking * MinBrakeShare), grip = Grip(v) * VehiclePhysics.Gravity;
        bool tippy = map is not null && Tippy(v);
        if (tippy) braking = TipBraking(v, BodyPull(v), braking);
        float far = 0;
        var from = Flat(v.Position);
        for (int k = route.Next; k < path.Count && far <= v.Speed * v.Speed / (2 * braking) + d.Size.Z; k++)
        {
            var to = Flat(path[k]);
            // A slope ahead that leaves it less braking: what lies past it is braked for before it.
            if (tippy) byGround = MathF.Min(byGround, SlopeSpeed(v, map!, from, to, far, ref braking));
            if (d.Walker is null && route.Costs[k] > route.Roughness)
                byGround = MathF.Min(byGround, Reached(MathF.Max(MathF.Min(route.RoughFloor, d.TopSpeed), d.TopSpeed / MathF.Sqrt(route.Costs[k] / route.Roughness)), braking, far));
            // A convoy with wheels in it has their map, whose ways are gentle enough for any walker.
            if (d.Walker is not null && map?.Feet is { } feet) byGround = MathF.Min(byGround, FootSpeed(v, map, feet, from, to, far, braking));
            if (map is not null && MindsGround(v)) byGround = MathF.Min(byGround, MathF.Min(TiltSpeed(v, map, from, to, far, braking), CrestSpeed(v, map, from, to, far, braking)));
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
    /// The fastest a vehicle that tips (<see cref="Vehicle.Tip"/>) drives straight on along <paramref name="ahead"/> from <paramref name="at"/>,
    /// as far as it takes to stop: the ground tilted across its way and the crests there (<see cref="TiltSpeed"/>, <see cref="CrestSpeed"/>).
    /// For the combat AI's driving, which has no path to look along.
    /// </summary>
    static float GroundAhead(Vehicle v, GroundMap map, Vector2 at, Vector2 ahead)
    {
        var d = v.Definition;
        float braking = MathF.Max(d.Braking * BrakeShare - Downhill(v, 1), d.Braking * MinBrakeShare);
        var to = at + ahead * (v.Speed * v.Speed / (2 * braking) + d.Size.Z);
        return MathF.Min(TiltSpeed(v, map, at, to, 0, braking), CrestSpeed(v, map, at, to, 0, braking));
    }

    /// <summary>
    /// Whether its driver slows <paramref name="v"/> for the tilt and the crests ahead (<see cref="TiltSpeed"/>, <see cref="CrestSpeed"/>):
    /// one that goes over by its tip, or that its rider balances.
    /// </summary>
    static bool MindsGround(Vehicle v) => v.Tip < Stability.None || v.Definition.Balance is not null;

    /// <summary>
    /// Whether a vehicle of <paramref name="d"/> is short and high enough to go over backward by its own drive: a balanced one, or one
    /// that tips on open ground (<see cref="Stability.Across"/>).
    /// </summary>
    static bool Rears(VehicleDefinition d) => d.Balance is not null || Stability.Across(Stability.Tip(d)) is not null;

    /// <summary>
    /// The drive (g, along the ground) that takes the weight off the front wheels of <paramref name="d"/> on level ground, times
    /// <paramref name="share"/>, with the pull <paramref name="side"/> across it (<see cref="BodyPull"/>).
    /// </summary>
    static float FrontPull(VehicleDefinition d, float side, float share)
    {
        if (d.Balance is null) return Stability.Push(d, side, -1, share);

        return share * MathF.Max(0, d.CentreOfMass.Z - d.Wheels.Min(w => w.Mount.Z)) / VehicleBalance.Arm(d);
    }

    /// <summary>
    /// The most throttle that keeps the front wheels of a vehicle that rears (<see cref="Rears"/>) on the ground: <see cref="RearShare"/> of
    /// the drive that lifts them, with them up <see cref="RearedShare"/> of it, and less the further the nose stands over the way it goes.
    /// </summary>
    static float FrontDown(Vehicle v)
    {
        var d = v.Definition;
        if (!(v.Watts > 0) || d.Wheels.Count == 0) return 1;

        bool up = FrontUp(v);
        float edge = FrontPull(d, BodyPull(v).X, up ? RearedShare : RearShare);
        if (edge == float.MaxValue) return 1;

        // The ground's grade: the body's own, with the front up the way it moves.
        float sin = v.Forward.Y, grade = up && v.Speed > SteadyWay ? v.Velocity.Y / v.Velocity.Length() : sin;
        float nose = MathF.Tan(Math.Clamp(MathF.Asin(Math.Clamp(sin, -1, 1)) - MathF.Asin(Math.Clamp(grade, -1, 1)), 0, SteepestNose));
        float most = MathF.Max(0, (edge - nose) / (1 + edge * nose)) * MathF.Sqrt(MathF.Max(0, 1 - grade * grade));
        float push = v.Watts * VehicleDynamics.UnitsPerWatt / MathF.Max(MathF.Abs(v.Speed), TopSpeeds.PullSpeed(d));
        return most * v.Mass * VehiclePhysics.Gravity / push;
    }

    /// <summary>
    /// The steepest the nose is counted over the ground (radians), short of straight up; and the speed (units per second) from which the way
    /// the body moves tells the ground's grade.
    /// </summary>
    const float SteepestNose = 1.2f, SteadyWay = 20;

    /// <summary>
    /// Whether one of the front wheels of <paramref name="v"/> hangs free while it stands on one behind them.
    /// </summary>
    static bool FrontUp(Vehicle v)
    {
        var wheels = v.Definition.Wheels;
        float front = wheels.Max(w => w.Mount.Z) - 1;
        bool hangs = false, stands = false;
        for (int i = 0; i < v.Wheels.Length; i++)
            if (wheels[i].Mount.Z > front) hangs |= !v.Wheels[i].Grounded;
            else stands |= v.Wheels[i].Grounded;

        return hangs && stands;
    }

    /// <summary>
    /// Whether <paramref name="v"/> goes over on ground its maps leave open (<see cref="Stability.Across"/>): its driver minds its edges
    /// against the ground's fall and lean and its own braking (<see cref="SlopeSpeed"/>, <see cref="TipBrake"/>, <see cref="TurnIn"/>). Any
    /// other drives as it did.
    /// </summary>
    static bool Tippy(Vehicle v) => Stability.Across(v.Tip) is not null;

    /// <summary>
    /// What its edges are scaled by: its column's least tip over its own.
    /// </summary>
    static float TipScale(Vehicle v) => MathF.Min(1, v.Tip / Stability.Tip(v.Definition));

    /// <summary>
    /// The pull of the ground under the body on its centre of mass (g; x right: its lean toward its low side, y ahead: its fall ahead).
    /// </summary>
    static Vector2 BodyPull(Vehicle v) => new(-Vector3.Transform(Vector3.UnitX, v.Rotation).Y, -v.Forward.Y);

    /// <summary>
    /// The same for ground at <paramref name="at"/> driven along <paramref name="ahead"/> (a unit vector): over the body's width and
    /// length, <see cref="TiltSpan"/> each way at least.
    /// </summary>
    static Vector2 GroundPull(Vehicle v, GroundMap map, Vector2 at, Vector2 ahead)
    {
        var d = v.Definition;
        float half = MathF.Max(TiltSpan, d.HalfWidth), reach = MathF.Max(TiltSpan, d.Size.Z / 2);
        Vector2 side = new Vector2(ahead.Y, -ahead.X) * half, along = ahead * reach;
        return new((map.Height(at.X - side.X, at.Y - side.Y) - map.Height(at.X + side.X, at.Y + side.Y)) / (2 * half),
            (map.Height(at.X - along.X, at.Y - along.Y) - map.Height(at.X + along.X, at.Y + along.Y)) / (2 * reach));
    }

    /// <summary>
    /// The braking (units per second squared, less the slope's pull) a tippy vehicle counts on over ground pulling it by
    /// <paramref name="pull"/>: no more than <paramref name="braking"/>, nor than keeps its edges' use to <see cref="BrakeUse"/>, nor less
    /// than <see cref="TipBrakeFloor"/> of its brakes.
    /// </summary>
    static float TipBraking(Vehicle v, Vector2 pull, float braking)
    {
        float push = Stability.Push(v.Definition, pull.X, 1, BrakeUse, TipScale(v));
        if (push == float.MaxValue) return braking;

        return MathF.Min(braking, MathF.Max((push - pull.Y) * VehiclePhysics.Gravity, v.Definition.Braking * TipBrakeFloor));
    }

    /// <summary>
    /// The fastest a tippy vehicle drives from <paramref name="from"/> to <paramref name="to"/> for the ground's fall and lean together against
    /// its edges (every <see cref="TiltSpan"/>): its top speed under <see cref="TiltFrom"/> of what it takes, down to <see cref="TiltCrawl"/>
    /// at <see cref="TiltFull"/>, as for the tilt across alone (<see cref="TiltSpeed"/>); <paramref name="braking"/> brought down to what that
    /// ground leaves it (<see cref="TipBraking"/>) on the way, so what lies past a slope it can hardly brake on is slowed for before it.
    /// </summary>
    static float SlopeSpeed(Vehicle v, GroundMap map, Vector2 from, Vector2 to, float far, ref float braking)
    {
        var along = to - from;
        float length = along.Length(), slowest = float.MaxValue, scale = TipScale(v);
        if (length < 1) return slowest;

        var d = v.Definition;
        for (float s = 0; s <= length; s += TiltSpan)
        {
            var pull = GroundPull(v, map, from + along * (s / length), along / length);
            braking = TipBraking(v, pull, braking);
            float share = Math.Clamp((Stability.Use(d, pull, scale) - TiltFrom) / (TiltFull - TiltFrom), 0, 1);
            if (share > 0) slowest = MathF.Min(slowest, Reached(d.TopSpeed + (TiltCrawl - d.TopSpeed) * share, braking, far + s));
        }

        return slowest;
    }

    /// <summary>
    /// The most brake a tippy vehicle going ahead puts on: what keeps its edges' use with the lean under it to <see cref="BrakeUse"/>, and no
    /// less than holds the slope's pull (<paramref name="hold"/>). Braked hard on a slope, it went over its front corner.
    /// </summary>
    static float TipBrake(Vehicle v, float hold)
    {
        var pull = BodyPull(v);
        float push = Stability.Push(v.Definition, pull.X, 1, BrakeUse, TipScale(v));
        return push == float.MaxValue ? 1 : MathF.Max(hold, push * VehiclePhysics.Gravity / MathF.Max(v.Definition.Braking, 1));
    }

    /// <summary>
    /// The steering of a tippy vehicle leaning across its way past <see cref="TurnInUse"/> of what it takes: full lock toward its low
    /// side, down the fall line (null: it steers as it would). Crawling on along such a bank, a sidecar rig rolled.
    /// </summary>
    static float? TurnIn(Vehicle v)
    {
        float side = BodyPull(v).X;
        return Stability.Use(v.Definition, new Vector2(side, 0), TipScale(v)) >= TurnInUse ? MathF.Sign(side) : null;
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
    /// The cap on the driver's speed this tick: its convoy's and its speed limit's (<see cref="Vehicle.SpeedCap"/>), on a straight leg <see cref="LegSpeed"/>, on the
    /// combat AI's leg its pace (<see cref="VehicleRoute.Pace"/>).
    /// </summary>
    static float Cap(Vehicle v) => MathF.Min(v.Route.Forced != 0 ? MathF.Min(v.SpeedCap, LegSpeed) : v.SpeedCap, v.Route.Pace);

    /// <summary>
    /// The sideways pull (g) the driver lets a turn ask of <paramref name="v"/>: <see cref="CornerGrip"/>, less for one that goes over
    /// first (<see cref="TipShare"/> of its tip).
    /// </summary>
    static float Grip(Vehicle v) => MathF.Min(CornerGrip, TipShare * v.Tip);

    /// <summary>
    /// The fastest <paramref name="v"/> drives from <paramref name="from"/> to <paramref name="to"/> for the ground's tilt across that way
    /// (its terrain every <see cref="TiltSpan"/> along it, over the body's width): its top speed under <see cref="TiltFrom"/> of its tip,
    /// down to <see cref="TiltCrawl"/> at <see cref="TiltFull"/> of it and past; reached by braking on <paramref name="braking"/> from
    /// <paramref name="far"/> short of <paramref name="from"/>.
    /// </summary>
    static float TiltSpeed(Vehicle v, GroundMap map, Vector2 from, Vector2 to, float far, float braking)
    {
        var along = to - from;
        float length = along.Length();
        if (length < 1) return float.MaxValue;

        float half = MathF.Max(TiltSpan, v.Definition.HalfWidth), slowest = float.MaxValue;
        var side = new Vector2(along.Y, -along.X) / length * half;
        for (float d = 0; d <= length; d += TiltSpan)
        {
            var p = from + along * (d / length);
            float tilt = MathF.Abs(map.Height(p.X + side.X, p.Y + side.Y) - map.Height(p.X - side.X, p.Y - side.Y)) / (2 * half);
            float share = Math.Clamp((tilt / v.Tip - TiltFrom) / (TiltFull - TiltFrom), 0, 1);
            if (share > 0) slowest = MathF.Min(slowest, Reached(v.Definition.TopSpeed + (TiltCrawl - v.Definition.TopSpeed) * share, braking, far + d));
        }

        return slowest;
    }

    /// <summary>
    /// The fastest a walker goes from <paramref name="from"/> to <paramref name="to"/> for the ground under its feet: each cell on its way at the
    /// pace it takes such ground at (<see cref="WalkerFooting.Pace"/>); reached by braking as <see cref="TiltSpeed"/>. By the cost of the whole
    /// leg, its worst cell's, one steep spot held it to a walk for hundreds of metres.
    /// </summary>
    static float FootSpeed(Vehicle v, GroundMap map, WalkerFooting feet, Vector2 from, Vector2 to, float far, float braking)
    {
        var along = to - from;
        float length = along.Length(), slowest = float.MaxValue, stops = v.Speed * v.Speed / (2 * braking) + v.Definition.Size.Z - far;
        for (float d = 0; d <= MathF.Min(length, stops); d += GroundMap.Cell)
        {
            var p = from + along * (d / MathF.Max(length, 1));
            if (!map.TryAt(p.X, p.Y, out byte cost) || cost <= GroundMap.Unit) continue;

            float share = cost == GroundMap.Closed ? float.PositiveInfinity : feet.Share(map.Roughness(p.X, p.Y, cost / GroundMap.Unit));
            slowest = MathF.Min(slowest, Reached(feet.Pace(v.Definition.TopSpeed, share), braking, far + d));
        }

        return slowest;
    }

    /// <summary>
    /// The share of gravity a crest's curve may ask of <paramref name="v"/>: <see cref="CrestShare"/> or its tip, a balanced vehicle's
    /// <see cref="BalancedCrestShare"/>.
    /// </summary>
    static float CrestPull(Vehicle v) => MathF.Min(v.Definition.Balance is null ? CrestShare : BalancedCrestShare, v.Tip);

    /// <summary>
    /// The fastest <paramref name="v"/> drives over the crests between <paramref name="from"/> and <paramref name="to"/> (its terrain every
    /// wheelbase along that way): the speed whose pull over each crest's curve, measured over the wheelbase, is <see cref="CrestPull"/>;
    /// reached by braking as <see cref="TiltSpeed"/>.
    /// </summary>
    static float CrestSpeed(Vehicle v, GroundMap map, Vector2 from, Vector2 to, float far, float braking)
    {
        var along = to - from;
        float length = along.Length();
        if (length < 1) return float.MaxValue;

        float span = MathF.Max(Wheelbase(v.Definition), TiltSpan), slowest = float.MaxValue, pull = CrestPull(v) * VehiclePhysics.Gravity;
        var step = along / length * span;
        for (float d = 0; d <= length; d += span / 2)
        {
            var p = from + along * (d / length);
            float bend = (2 * map.Height(p.X, p.Y) - map.Height(p.X - step.X, p.Y - step.Y) - map.Height(p.X + step.X, p.Y + step.Y)) / (span * span);
            if (bend > 0) slowest = MathF.Min(slowest, Reached(MathF.Sqrt(pull / bend), braking, far + d));
        }

        return slowest;
    }

    /// <summary>
    /// The fastest the vehicle takes a turn of <paramref name="turn"/> radians of steering: the speed whose sideways pull on its arc is its
    /// grip (<see cref="Grip"/>).
    /// </summary>
    static float CornerSpeed(Vehicle v, float turn)
    {
        var definition = v.Definition;
        if (MathF.Abs(turn) < StraightTurn) return float.MaxValue;

        // The wheels turn no further than their lock: the turn asked for an aim close beside the vehicle is far past it, and its
        // speed, counted for that turn, was a crawl too slow to move the vehicle at all (it stood beside a path point, going back
        // and forth by a hand's width).
        float radius = Wheelbase(definition) / MathF.Tan(MathF.Min(MathF.Abs(turn), MathF.Max(definition.MaxSteer, MinLock)));
        return MathF.Sqrt(Grip(v) * VehiclePhysics.Gravity * radius);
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
        return MathF.Min(share < 1 ? d.TopSpeed * share : float.MaxValue, rate > 0 ? CornerGrip * VehiclePhysics.Gravity / rate : float.MaxValue);
    }

    /// <summary>
    /// The side a hull comes round on toward an aim <paramref name="angle"/> behind it: the aim's own, unless its circle on the other side (its
    /// steady turn at the speed it turns at, swept out to its bow) has fewer points too shallow for it (<paramref name="bed"/>). A big hull's
    /// circle is hundreds of metres across: turned toward the aim's side, a barge sent astern off a coast came round onto the shore.
    /// </summary>
    static float TurnSide(Vehicle v, float angle, Func<float, float, float>? bed)
    {
        float side = angle < 0 ? -1 : 1;
        if (bed is null) return side;
        var d = v.Definition;
        float speed = MathF.Max(MathF.Abs(v.Speed), (v.Attainable > 0 ? v.Attainable : d.TopSpeed) * HullTurnShare);
        float radius = speed / MathF.Max(HullDynamics.SteadyTurn(d, v.Mass, speed), 0.01f), sweep = radius + d.Size.Z / 2;
        float floor = Meitou.Data.World.WorldWater.Height - VehiclePaths.Draught(v);
        var at = Flat(v.Position);
        var forward = Vector2.Normalize(Flat(v.Forward) + new Vector2(0, 1e-6f));
        var across = new Vector2(forward.Y, -forward.X);
        int Shoal(float s)
        {
            var centre = at + across * s * radius;
            int shoal = 0;
            for (int i = 0; i < SideSamples; i++)
            {
                float a = MathF.Tau * i / SideSamples;
                var p = centre + new Vector2(MathF.Cos(a), MathF.Sin(a)) * sweep;
                if (bed(p.X, p.Y) > floor) shoal++;
            }

            return shoal;
        }

        return Shoal(-side) < Shoal(side) ? -side : side;
    }

    /// <summary>
    /// How many points round a hull's turning circle <see cref="TurnSide"/> looks at.
    /// </summary>
    const int SideSamples = 24;

    /// <summary>
    /// The fastest a hull takes a turn toward an aim <paramref name="angle"/> off its bow: its top speed up to
    /// <see cref="HullTurnFrom"/>, down to its turning speed (<see cref="TurningAt"/>) from <see cref="HullTurnFull"/> on.
    /// </summary>
    static float HullTurnSpeed(Vehicle v, float angle)
    {
        float sharp = Math.Clamp((MathF.Abs(angle) - HullTurnFrom) / (HullTurnFull - HullTurnFrom), 0, 1);
        if (sharp <= 0) return v.Definition.TopSpeed;
        return v.Definition.TopSpeed - (v.Definition.TopSpeed - TurningAt(v)) * sharp;
    }

    /// <summary>
    /// The speed a hull turns round at: the fastest of its top speed's shares (<see cref="TurnShares"/>) at which its circle
    /// (<see cref="HullDynamics.SteadyTurn"/>) is still within <see cref="TurnWider"/> of the one at <see cref="HullTurnShare"/> of it. A fast
    /// boat's turn is held to its described rate, so slower it turns shorter; a displacement hull's rudder turns it on the same circle at any
    /// speed, and slowed to the share for it, a barge took two and a half times as long to come round.
    /// </summary>
    static float TurningAt(Vehicle v)
    {
        var d = v.Definition;
        float slow = d.TopSpeed * HullTurnShare, least = slow / MathF.Max(HullDynamics.SteadyTurn(d, v.Mass, slow), 1e-4f);
        foreach (float share in TurnShares)
        {
            float speed = d.TopSpeed * share;
            if (speed / MathF.Max(HullDynamics.SteadyTurn(d, v.Mass, speed), 1e-4f) <= least * TurnWider) return speed;
        }

        return slow;
    }

    /// <summary>
    /// The shares of its top speed a hull may turn round at, fastest first, and how much wider than its tightest its circle may be then.
    /// </summary>
    static readonly float[] TurnShares = [1, 0.8f, 0.6f];
    const float TurnWider = 1.1f;

    /// <summary>
    /// How far a hull has to go, with <paramref name="left"/> units along its path, until its route ends: there its bow touches the
    /// path's end (<see cref="Drive"/>) and it holds, the screw astern. Stopped with its middle at the end instead, a hull that keeps its way
    /// came to the end at speed and drifted on past it.
    /// </summary>
    static float Ending(Vehicle v, VehicleRoute route, float left) =>
        route.Forced != 0 || route.Chase is not null ? left : MathF.Max(0, left - route.Beyond - v.Definition.Size.Z / 2 - Touch);

    /// <summary>
    /// The fastest the vehicle may go <paramref name="way"/> (1 ahead, -1 backing) with <paramref name="left"/> units to the goal and stop there on
    /// half its brakes, less what the slope pulls it on downhill (at least a fifth of its brakes); a hull on half what its screw against its
    /// way stop it with (<see cref="HullDynamics.Stopping"/>), after going on at its speed while its screw comes round
    /// (<see cref="HullDynamics.StopLag"/>).
    /// </summary>
    static float StopSpeed(Vehicle v, float left, float way)
    {
        var d = v.Definition;
        if (d.Medium == VehicleMedium.Water)
        {
            float a = HullDynamics.Stopping(d, v.Mass, v.Watts, way) * BrakeShare, lag = a * HullDynamics.StopLag(d);
            return MathF.Sqrt(lag * lag + 2 * a * left) - lag + StopLead;
        }

        float braking = MathF.Max(d.Braking * BrakeShare - Downhill(v, way), d.Braking * MinBrakeShare);
        return MathF.Sqrt(2 * braking * left) + StopLead;
    }

    /// <summary>
    /// The brake for going <paramref name="speed"/> the way <paramref name="way"/> (1 ahead, -1 backing) when it wants <paramref name="wanted"/>:
    /// <see cref="BrakeGain"/> of the excess, and from close under the wanted speed on, what holds the slope's pull downhill
    /// (<paramref name="holds"/>).
    /// </summary>
    static float Brake(Vehicle v, float speed, float wanted, float way, bool holds = true)
    {
        float excess = speed - wanted;
        if (excess < -SlopeBand) return 0;

        float hold = holds ? Downhill(v, way) / MathF.Max(v.Definition.Braking, 1) : 0;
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
    /// (a hull touching nothing: and its <see cref="HullDynamics.Gathering"/>; <see cref="TouchSeconds"/> while its body touches something) it backs off and the ground at that end of it is closed for its searches,
    /// which then lead round it; after <see cref="MaxRetries"/> tries near one spot (<see cref="FightRetries"/> among enemies; a push against
    /// another vehicle is no try) the order is given up. Not while its body is held (its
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
        // A hull free of everything gets the time it takes to gather way from rest: a heavy one's screw comes up slowly and it gathers way
        // more slowly still, and on the cars' seconds it was stuck before it moved, backed off, and was stuck again for good.
        float seconds = v.Touching ? TouchSeconds : v.Definition.Medium == VehicleMedium.Water
            ? StuckSeconds + HullDynamics.Gathering(v.Definition, v.Mass, v.Watts, StuckSpeed) : StuckSeconds;
        if (route.Stuck < seconds) return;

        route.Stuck = 0;
        var at = Flat(v.Position);
        route.StuckAt = at;
        RouteTrace.Stuck(v, route.Retries + 1);
        // Pushing against another vehicle is no getting stuck: it backs off and its way round is asked again (every body near it is closed
        // ground for the searches already), however often.
        bool against = v.TouchingVehicle != 0;
        if (!against && ++route.Retries > (v.Combat is { Fighting: true, Engaged: false } ? FightRetries : MaxRetries))
        {
            RouteTrace.GiveUp(v, "stuck too often");
            if (route.Lenient) route.Arrive(v);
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
        if (route.Forced == 0 && !against) route.Blocked = (at + ahead * (d.Size.Z / 2 + BlockAhead + round / 2), round);
        Escape(v, route, way);
    }

    /// <summary>
    /// Starts getting away the other way of <paramref name="way"/> (<see cref="BackOff"/>), as far as <see cref="Escaped"/>.
    /// </summary>
    internal static void Escape(Vehicle v, VehicleRoute route, float way)
    {
        route.EscapeLeft = Escaped(v.Definition);
        (route.Reversing, route.Escape, route.Backing) = (ReverseSeconds + route.EscapeLeft / (BackingSpeed / 2), -way, false);
    }

    /// <summary>
    /// How far a vehicle gets away from what it is stuck on (units).
    /// </summary>
    internal static float Escaped(VehicleDefinition d) => MathF.Max(LeastEscape, EscapeShare * d.Size.Z);

    /// <summary>
    /// Gets away from what it got stuck on (<see cref="VehicleRoute.EscapeLeft"/>, or until its time is up), the other way of its push (back
    /// when it pushed ahead, ahead when it backed), its wheels turned so the nose swings toward the aim on odd tries and away from it on even
    /// ones (straight on a forced leg), no faster than <see cref="BackingSpeed"/> (braking past it: down a slope a fixed throttle ran away); at the end the path is asked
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

        // A leg on a deck's ramp backs off straight along its lane: swung, it went over the ramp's side into the water.
        float swing = route.Forced != 0 ? 0 : route.Retries % 2 == 1 ? MathF.Sign(angle) : -MathF.Sign(angle);
        float speed = v.Speed * route.Escape, most = MathF.Min(BackingSpeed, Cap(v));
        float brake = Brake(v, speed, most, route.Escape);
        float throttle = brake > 0 ? 0 : BackOffThrottle * Math.Clamp((most - speed) * SpeedGain * 4, 0, 1);
        // A skid-steered one's steering is the nose's turn whichever way it goes.
        return new DriveInput(throttle * route.Escape, brake, v.Definition.Turning is null ? swing * route.Escape : swing);
    }

    static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
