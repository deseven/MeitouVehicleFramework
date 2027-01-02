using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle that pushes without getting anywhere: noticed, backed off the way it came, the other way each time, the ground it pushed at
/// closed for its next searches, and given up when it goes on. With something in tow its driver gives up at once: backing up with a trailer is
/// left to the player, by hand (user). And one that gets no further for another vehicle in its way (<see cref="Round"/>).
/// </summary>
internal static class StuckWatch
{
    /// <summary>
    /// The speed under which a pushing vehicle counts as not getting anywhere (units per second), and the seconds of that before it backs off.
    /// </summary>
    internal const float StuckSpeed = 3, StuckSeconds = 2.5f;

    /// <summary>
    /// The seconds of that while the body touches something (it pushes against it and only takes damage).
    /// </summary>
    const float TouchSeconds = 1;

    /// <summary>
    /// How far past the body's end, and round it past its half width, the ground it got stuck at is closed for its searches (units), and how far
    /// from the spot it last got stuck its tries start over (beyond its backing leg, <see cref="Escaped"/>).
    /// </summary>
    internal const float BlockAhead = 6, BlockRound = 6, Unstuck = 300;

    /// <summary>
    /// How far a stuck vehicle gets away: a share of its body's length, at least the least (units); and the seconds it may take, those
    /// plus the way at half <see cref="VehicleDriver.BackingSpeed"/>. A fixed 2 s took a 30 m truck 2.5 m off the bush it was stuck on, too
    /// little to turn.
    /// </summary>
    const float EscapeShare = 0.5f, LeastEscape = 40, ReverseSeconds = 2;

    /// <summary>
    /// The stuck tries after which the driver gives the goal up; among enemies (in a fight the combat AI does not steer) fewer: they would
    /// wreck a vehicle that keeps trying, and its riders may get out once it gives up.
    /// </summary>
    const int MaxRetries = 4, FightRetries = 1;

    /// <summary>
    /// How often a way round another vehicle is asked for from about one spot before the driver stays there, and what one counts behind a vehicle that is
    /// on its way itself, and may go on.
    /// </summary>
    const float MaxDetours = 4, WaitingCounts = 0.25f;

    /// <summary>
    /// The throttle (share) over which a pushing vehicle counts as trying to move, and the one a stuck vehicle backs off with at most.
    /// </summary>
    const float StuckThrottle = 0.5f, BackOffThrottle = 0.7f;

    /// <summary>
    /// Counts the seconds a vehicle pushes <paramref name="way"/> (1 ahead, -1 back) without moving; past <see cref="StuckSeconds"/>
    /// (a hull touching nothing: and its <see cref="HullDynamics.Gathering"/>; <see cref="TouchSeconds"/> while its body touches something)
    /// it backs off and the ground at that end of it is closed for its searches, which then lead round it; after <see cref="MaxRetries"/>
    /// tries near one spot (<see cref="FightRetries"/> among enemies; a push against another vehicle is no try and counts in <see cref="Round"/>)
    /// the order is given up. Not while its body is held (its engine starting, its ground not there yet): it cannot move then, and backed off
    /// from nothing once let go.
    /// </summary>
    internal static void Watch(Vehicle v, VehicleRoute route, float throttle, float speed, float way, float dt)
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
        // ground for the searches already).
        bool against = v.TouchingVehicle != 0;
        if (v.Towing is not null || !against && ++route.Retries > (v.Combat is { Fighting: true, Engaged: false } ? FightRetries : MaxRetries))
        {
            Stay(v, route, "stuck too often", against);
            return;
        }

        if (against && !Round(v, route, parked: false)) return;

        var d = v.Definition;
        var ahead = Nose(v) * way;
        float round = d.HalfWidth + BlockRound;
        if (route.Forced == 0 && !against) route.Blocked = (at + ahead * (d.Size.Z / 2 + BlockAhead + round / 2), round);
        Escape(v, route, way);
    }

    /// <summary>
    /// Counts that <paramref name="v"/>'s way round another vehicle is asked for, one that is <paramref name="parked"/> or on its way itself. False once that
    /// was asked too often from about one spot (<see cref="Unstuck"/>): no way leads round it, or the same one into it again and again, and the order ends
    /// there. Without that it stood there for good.
    /// </summary>
    internal static bool Round(Vehicle v, VehicleRoute route, bool parked)
    {
        var at = Flat(v.Position);
        if (route.Detours == 0 || Vector2.Distance(at, route.DetourAt) > Unstuck) (route.DetourAt, route.Detours) = (at, 0);
        route.Detours += parked ? 1 : WaitingCounts;
        if (route.Detours <= MaxDetours) return true;

        Stay(v, route, "another vehicle in the way", another: true);
        return false;
    }

    /// <summary>
    /// The order ends where the vehicle got to: as done where only trying was asked for, or where <paramref name="another"/> vehicle stands in the way and
    /// its goal is near enough (<see cref="Arrival.Close"/>; its place may be taken), else as stuck.
    /// </summary>
    static void Stay(Vehicle v, VehicleRoute route, string why, bool another)
    {
        RouteTrace.GiveUp(v, why);
        if (route.Lenient || another && route.Goal is { } goal && Arrival.Close(v, route, goal)) route.Arrive(v);
        else route.Fail(RouteFailure.Stuck);
    }

    /// <summary>
    /// Starts getting away the other way of <paramref name="way"/> (<see cref="BackOff"/>), as far as <see cref="Escaped"/>.
    /// </summary>
    internal static void Escape(Vehicle v, VehicleRoute route, float way)
    {
        route.EscapeLeft = Escaped(v.Definition);
        (route.Reversing, route.Escape, route.Backing) = (ReverseSeconds + route.EscapeLeft / (VehicleDriver.BackingSpeed / 2), -way, false);
    }

    /// <summary>
    /// How far a vehicle gets away from what it is stuck on (units).
    /// </summary>
    internal static float Escaped(VehicleDefinition d) => MathF.Max(LeastEscape, EscapeShare * d.Size.Z);

    /// <summary>
    /// Gets away from what it got stuck on (<see cref="VehicleRoute.EscapeLeft"/>, or until its time is up), the other way of its push (back
    /// when it pushed ahead, ahead when it backed), its wheels turned so the nose swings toward the aim on odd tries and away from it on even
    /// ones (straight on a forced leg), no faster than <see cref="VehicleDriver.BackingSpeed"/> (braking past it: down a slope a fixed
    /// throttle ran away); at the end the path is asked again from where the vehicle got to.
    /// </summary>
    internal static DriveInput BackOff(Vehicle v, VehicleRoute route, float dt)
    {
        route.Reversing -= dt;
        route.EscapeLeft -= MathF.Abs(v.Speed) * dt;
        if (route.EscapeLeft <= 0) route.Reversing = 0;

        var toward = route.Path.Count > 0 ? route.Path[route.Next] : route.Goal ?? v.Position;
        var (angle, _) = PathPursuit.Pursuit(v, Flat(v.Position), Flat(toward));
        // Backed off: a planned path is got back onto round the spot (VehiclePaths.Rejoin); any other is asked for again from here.
        if (route.Reversing <= 0 && route.Forced == 0 && route.PlanFor is not null && route.Chase is null) (route.Rejoin, route.SinceAsk) = (true, float.MaxValue);
        else if (route.Reversing <= 0 && route.Forced == 0) (route.Path, route.Next, route.Request, route.Stale, route.SinceAsk) = ([], 0, 0, false, float.MaxValue);

        // A leg on a deck's ramp backs off straight along its lane: swung, it went over the ramp's side into the water.
        float swing = route.Forced != 0 ? 0 : route.Retries % 2 == 1 ? MathF.Sign(angle) : -MathF.Sign(angle);
        float speed = v.Speed * route.Escape, most = MathF.Min(VehicleDriver.BackingSpeed, VehicleDriver.Cap(v));
        float brake = Pedals.Brake(v, speed, most, route.Escape);
        float throttle = brake > 0 ? 0 : BackOffThrottle * Math.Clamp((most - speed) * Pedals.SpeedGain * 4, 0, 1);
        // A skid-steered one's steering is the nose's turn whichever way it goes.
        return new DriveInput(throttle * route.Escape, brake, v.Definition.Turning is null ? swing * route.Escape : swing);
    }
}
