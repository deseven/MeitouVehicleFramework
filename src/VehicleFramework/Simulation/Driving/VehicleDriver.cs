using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How a driver takes its vehicle along a path: it steers toward a point a look-ahead distance along the path (<see cref="PathPursuit"/>),
/// slows for tight turns (<see cref="Cornering"/>), for the ground and the bends its path has ahead (<see cref="SpeedAhead"/>,
/// <see cref="TipGuard"/>) and to stop at the goal (<see cref="Pedals"/>), and is there once any part of the body touches the goal or, for
/// a path that ends short of it, its last point (<see cref="Arrival"/>). A goal close behind is backed up to; one farther behind is reached
/// by a loop at full lock (<see cref="TurningRound"/>; a skid-steered vehicle stands and turns on the spot instead). A vehicle pushing
/// without getting anywhere backs off (<see cref="StuckWatch"/>). With something in tow it never backs up (user): it turns in loops its
/// drawbars follow (<see cref="TrainShape"/>), and stuck it gives up. A straight leg along a deck's lane (<see cref="VehicleRoute.Forced"/>) is
/// driven the way it is given at a crawl, and ends once the body's middle reaches its end. Under direct control <see cref="DirectControl"/>
/// drives instead, in a fight <see cref="TacticalDriver"/>, and a hull sent alone to a point close abeam or astern <see cref="HullHelm"/>.
/// </summary>
internal static class VehicleDriver
{
    /// <summary>
    /// The speed the driver keeps while it turns round toward a point behind it, and the fastest it backs up by itself (units per second; the
    /// player may back it as fast as it goes, <see cref="TopSpeeds.Astern"/>).
    /// </summary>
    internal const float TurningSpeed = 35;
    internal const float BackingSpeed = 30;

    /// <summary>
    /// The fastest the combat AI's steer backs <paramref name="d"/> (units per second): a walker as fast as it goes backwards, any other at
    /// <see cref="BackingSpeed"/>.
    /// </summary>
    internal static float Backing(VehicleDefinition d) => d.Walker is null ? BackingSpeed : TopSpeeds.Astern(d);

    /// <summary>
    /// The radius of the tightest turn a vehicle of <paramref name="d"/> drives (units; 0: it turns on the spot).
    /// </summary>
    internal static float TurningCircle(VehicleDefinition d) => d.Turning is not null ? 0 : Cornering.Wheelbase(d) / MathF.Tan(MathF.Max(d.MaxSteer, Cornering.MinLock));

    /// <summary>
    /// The crawl of a straight leg along a deck's lane (units per second, <see cref="VehicleRoute.Forced"/>).
    /// </summary>
    const float LegSpeed = 25;

    /// <summary>
    /// How far round the body the goal counts as touched (units).
    /// </summary>
    internal const float Touch = 4;

    /// <summary>
    /// The angle off the nose past which a near goal is backed up to, and the one under which backing stops (radians: about 110 and 60 degrees).
    /// </summary>
    internal const float BackAngle = 1.92f, ForwardAngle = 1.05f;

    /// <summary>
    /// How many body lengths away a goal behind is still backed up to (a farther one is looped round to).
    /// </summary>
    internal const float BackLengths = 4;

    /// <summary>
    /// How far over a column's cap (<see cref="Vehicle.SoftCap"/>) the driver still only lets the vehicle roll (units per second), and the cap
    /// under which it is not soft (one told to stop, or to close up slowly, brakes).
    /// </summary>
    internal const float SoftSlack = 12, SoftLeast = 30;

    /// <summary>
    /// How far ahead the driver looks along its path (seconds of its speed, at least its body's length).
    /// </summary>
    internal const float LookAheadSeconds = 0.8f;

    /// <summary>
    /// The seconds between the speed trace's lines.
    /// </summary>
    const float TraceSeconds = 2;

    /// <summary>
    /// What the driver does this tick: brakes held without a goal or a path, else the throttle, brake and steering that follow the path, a stale
    /// one too while the goal's own is searched; under direct control (<see cref="DirectControl.Drive"/>) straight at the goal. A goal
    /// touched ends the route. A hull's <paramref name="bed"/> (the bed's height at a point) is where it looks for open water to come round
    /// in.
    /// </summary>
    public static DriveInput Drive(Vehicle v, float dt, GroundMap? map, Func<float, float, float>? bed = null)
    {
        var input = Asked(v, dt, map, bed);
        return input.Throttle > 0 && TipGuard.Rears(v.Definition) ? input with { Throttle = MathF.Min(input.Throttle, TipGuard.FrontDown(v)) } : input;
    }

    /// <summary>
    /// What its driver asks of the vehicle for its order, before its front wheels are minded (<see cref="TipGuard.FrontDown"/>).
    /// </summary>
    static DriveInput Asked(Vehicle v, float dt, GroundMap? map, Func<float, float, float>? bed)
    {
        var route = v.Route;
        route.SinceAsk += dt;
        if (route.Tactic is { } tactic && route.Goal is { } point) return TacticalDriver.Drive(v, route, point, tactic, map, dt);

        bool water = v.Definition.Medium == VehicleMedium.Water;
        // A column's follower is done when its column says so (it closes up behind the one ahead).
        bool following = route.Trailing || route.Chase is not null;
        // The button let go: it stops, wherever its point is, and so do those that follow it.
        if (route.Steering && route.SinceOrder > PlayerMoves.ClickSeconds) route.Arrive(v);
        if (route.Stopping && HullHelm.Stilled(v)) (route.Stopping, route.StoppingFor) = (false, 0);
        if (route.Stopping)
        {
            route.StoppingFor += dt;
            return HullHelm.Stop(v);
        }

        if (route.Goal is not { } goal) return Coasts(v) ? default : DriveInput.Hold;
        if (route.Steering && !following && route.Forced == 0) return DirectControl.Drive(v, route, goal, dt) with { ByHand = true };
        // A hull sent alone goes by its helm's zones: a point abeam it slides to on its thrusters, one close astern it backs to.
        if (water && HullHelm.Helmed(v, goal, bed) is Helm.Strafe or Helm.Astern) return HullHelm.Manoeuvre(v, route, goal, dt);

        if (route.Forced != 0 ? Arrival.Passed(v, route, goal) : !following && Arrival.There(v, route, goal, map, dt))
        {
            // A hull's order ends once it is all but stopped there; what way it still has is taken off after it (Arrive).
            if (water && MathF.Abs(v.Speed) > HullHelm.Arrived(v)) return HullHelm.Stop(v);
            return Arrive(v);
        }

        if (Arrival.Wanders(v, route, goal, dt))
        {
            RouteTrace.GiveUp(v, "no progress");
            if (route.Lenient) return Arrive(v);   // a column's spot: it stays where it got to

            route.Fail(RouteFailure.NoWay);
            return DriveInput.Hold;
        }

        if (route.Reversing > 0) return StuckWatch.BackOff(v, route, dt);
        if (route.Path.Count == 0) return DriveInput.Hold;

        var at = Flat(v.Position);
        PathPursuit.Advance(route.Path, ref route.Next, at, v.Definition.Radius);
        float left = PathPursuit.Left(route, at);
        // Past its backing leg and more: a long hull backs off further than the cars' figure, and its tries started over every time.
        if (route.StuckAt is { } spot && Vector2.Distance(at, spot) > StuckWatch.Unstuck + StuckWatch.Escaped(v.Definition)) (route.StuckAt, route.Retries) = (null, 0);

        // A path that ends short of the goal (a boat's goal on land: its last point is the nearest water; a car's in a rock: the nearest open
        // ground) ends at its last point; a stale one's end is not the goal's, nor is the end of one on the way to it. At the water it goes on
        // until it is There: short of that spot beside it, it has no water in reach.
        if (route.Forced == 0 && route.Chase is null && Arrival.Shore(v, route) is null && route.Next == route.Path.Count - 1 && left - route.Beyond < v.Definition.Size.Z / 2 + Touch)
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
        var aim = PathPursuit.Aim(route.Path, route.Next, at, shifted ? MathF.Max(reach, 2 * MathF.Abs(v.Avoid.Shift)) : reach);
        if (map is not null && route.Forced == 0) aim = PathPursuit.ClearAim(v, route, map, at, aim);
        if (shifted && Vector2.DistanceSquared(aim, at) > 1)
        {
            var way = Vector2.Normalize(aim - at);
            aim += new Vector2(way.Y, -way.X) * v.Avoid.Shift;
        }
        route.Aim = aim;
        var (angle, turn) = PathPursuit.Pursuit(v, at, aim);
        if (TurningRound.Swings(v, route, angle, left, map)) return TurningRound.Swing(v, route, angle, dt);

        bool backing = Backing(v, route, angle, left, dt);
        return backing ? Back(v, route, angle, aim, at, left, map, dt) : Ahead(v, route, angle, turn, left, map, dt, bed);
    }

    /// <summary>
    /// Whether <paramref name="v"/> rolls on without a goal: the player's order it goes by next waits (<see cref="PlayerMoves"/>), and it took
    /// the wheel from the combat AI.
    /// </summary>
    static bool Coasts(Vehicle v) => v.PlayerMove is { Direct: false } && v.GroundSpeed > VehicleExits.ExitSpeed;

    /// <summary>
    /// The goal reached (<see cref="VehicleRoute.Arrive"/>), and what the driver does from this tick on: a hull's way taken off, else the
    /// brakes held.
    /// </summary>
    internal static DriveInput Arrive(Vehicle v)
    {
        v.Route.Arrive(v);
        return v.Route.Stopping ? HullHelm.Stop(v) : DriveInput.Hold;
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
        float steer = behind ? MathF.Sign(angle) : hull ? Math.Clamp(angle / HullHelm.HelmTurn, -1, 1) : Math.Clamp(turn / definition.MaxSteer, -1, 1);
        if (hull && behind) steer = route.TurnSide = route.TurnSide != 0 ? route.TurnSide : HullCourse.TurnSide(v, angle, bed);
        else if (MathF.Abs(angle) < HullCourse.TurnFrom) route.TurnSide = 0;
        float corner = hull ? HullCourse.TurnSpeed(v, angle) : Cornering.CornerSpeed(v, turn);
        if (definition.Turning is { } skid) (steer, corner) = (Cornering.SkidSteer(skid, angle), Cornering.SkidSpeed(definition, skid, angle));
        if (v.Towing is not null)
        {
            (steer, corner) = Cornering.Towing(v, steer, corner);
            if (TurningRound.RunsOn(v, route, angle, map)) steer = 0;
        }

        float? shore = Arrival.ToShore(v, route, map, 1);
        float ending = shore ?? (hull ? HullCourse.Ending(v, route, left) : left), stop = Pedals.StopSpeed(v, ending, 1);
        // Slowly down to the water: a steep bank leaves its brakes less than the ground before it, and it slid on into the deep.
        if (shore is not null) stop = MathF.Min(stop, MathF.Max(BackingSpeed, Pedals.StopSpeed(v, MathF.Max(0, left - Arrival.DrinkLengths * definition.Size.Z), 1)));
        float top = hull ? definition.TopSpeed : Pedals.Full(v);
        float wanted = MathF.Min(MathF.Min(top, corner), stop);
        wanted = MathF.Min(wanted, SpeedAhead.Anticipated(v, route, map, out float ground, out float bend));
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
        if (v.Speed < -StuckWatch.StuckSpeed && !hull) return new DriveInput(0, 1, steer);

        // A hull's drive is the power over the speed against the water's drag: on a car's gain it held a third of its throttle a
        // quarter under the speed it wanted and never made its own speed.
        float hold = wanted > StuckWatch.StuckSpeed ? Pedals.Holding(v, v.Speed, wanted, 1) : 0;
        float throttle = !hull && wanted >= top ? 1 : Math.Clamp(hold + (wanted - v.Speed) * Pedals.Gain(hull), 0, 1);
        float brake = Pedals.Brake(v, v.Speed, braked, 1);
        // A hull asked for its top speed gives full throttle: its figure is what it makes as designed, and lighter it makes more.
        if (hull && wanted >= definition.TopSpeed) (throttle, brake) = (1, 0);
        // A hull on its stop takes from the first what the stop needs of its screw astern: on the excess alone it fell behind its stop and
        // came to the end at speed, its way slow to lose.
        if (hull && v.Speed > stop - Pedals.SlopeBand && stop <= braked) brake = MathF.Max(brake, HullCourse.StopBrake(v, ending));
        if (map is not null && !hull && TipGuard.Tippy(v))
        {
            brake = MathF.Min(brake, TipGuard.TipBrake(v, Pedals.Downhill(v, 1) / MathF.Max(definition.Braking, 1)));
            // A turn past what its tip takes at the speed it has lifted a sidecar's wheel, and steered harder still it went over.
            float turns = TipGuard.TippyLock(v, v.Speed);
            steer = Math.Clamp(steer, -turns, turns);
            if (!behind && TipGuard.TurnIn(v) is { } into) steer = into;
        }

        throttle = Pedals.Starting(v, route, throttle, wanted, brake, dt);
        StuckWatch.Watch(v, route, throttle, v.Speed, 1, dt);
        return new DriveInput(brake > 0 ? 0 : throttle, brake, steer);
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
        float turn = MathF.Atan(2 * Cornering.Wheelbase(definition) * MathF.Sin(rear) / distance);
        float steer = definition.Medium == VehicleMedium.Water ? -Math.Clamp(rear / HullHelm.HelmTurn, -1, 1) : -Math.Clamp(turn / definition.MaxSteer, -1, 1);
        if (definition.Turning is { } skid) steer = Cornering.SkidSteer(skid, rear);
        float wanted = MathF.Min(MathF.Min(BackingSpeed, Pedals.StopSpeed(v, Arrival.ToShore(v, route, map, -1) ?? left, -1)), Cap(v));

        if (v.Speed > StuckWatch.StuckSpeed && definition.Medium != VehicleMedium.Water) return new DriveInput(0, 1, steer);

        float throttle = -Math.Clamp((wanted + v.Speed) * Pedals.SpeedGain, 0, 1);
        float brake = Pedals.Brake(v, -v.Speed, wanted, -1);
        StuckWatch.Watch(v, route, -throttle, -v.Speed, -1, dt);
        return new DriveInput(brake > 0 ? 0 : throttle, brake, steer);
    }

    /// <summary>
    /// Whether the driver backs up to the aim: it starts when the aim is more than <see cref="BackAngle"/> off the nose with the goal within
    /// <see cref="BackLengths"/> body lengths along the path, and goes on until the aim is within <see cref="ForwardAngle"/> of the nose, or it
    /// has backed <see cref="BackLengths"/> body lengths (<see cref="VehicleRoute.Backed"/>): then it turns round, and backs again only after
    /// it has faced its way. A path's end that moves on ahead of it (a hull's way back to its column's route) is near for ever: without the
    /// limit it went the whole way stern first. A hull that beaches never does: it lands bow first (its ramp there), turning round on the water.
    /// Nor does one that tows.
    /// </summary>
    internal static bool Backing(Vehicle v, VehicleRoute route, float angle, float left, float dt)
    {
        if (route.Forced != 0) return route.Backing = route.Forced < 0;
        // A hull sent alone backs only in its astern zone (HelmZones, HullHelm.Manoeuvre): a goal it navigates to it turns round to.
        if (v.Definition.Hull is { Beaches: true } || route.Helm == Helm.Navigate || v.Towing is not null) return route.Backing = false;

        float off = MathF.Abs(angle), near = BackLengths * v.Definition.Size.Z;
        if (off <= ForwardAngle) route.Backed = 0;
        route.Backing = route.Backed < near && (route.Backing ? off > ForwardAngle : off > BackAngle && left < near);
        if (route.Backing) route.Backed += MathF.Abs(v.Speed) * dt;
        else if (route.Backed > 0) route.Backed = near;   // spent until it has faced its way
        return route.Backing;
    }

    /// <summary>
    /// The cap on the driver's speed this tick: its convoy's and its speed limit's (<see cref="Vehicle.SpeedCap"/>), on a straight leg
    /// <see cref="LegSpeed"/>, on the combat AI's leg its pace (<see cref="VehicleRoute.Pace"/>).
    /// </summary>
    internal static float Cap(Vehicle v) => MathF.Min(v.Route.Forced != 0 ? MathF.Min(v.SpeedCap, LegSpeed) : v.SpeedCap, v.Route.Pace);
}
