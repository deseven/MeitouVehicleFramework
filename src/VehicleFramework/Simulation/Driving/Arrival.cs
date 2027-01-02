using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Whether a driver is there: at the goal, near enough to it when it gets no nearer, on the shore before it, or wandering about without
/// getting anywhere.
/// </summary>
internal static class Arrival
{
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
    internal const float ProgressSeconds = 90, DrivingSpeed = 3;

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
    /// The seconds without getting nearer, within <see cref="ShortSlack"/> of its way's end, after which one sent to the water stays where
    /// it is: enough to get off what it got stuck on and try again.
    /// </summary>
    const float ShoreSeconds = 10;

    /// <summary>
    /// How near a goal a hull is done at least, as <see cref="Near"/> has it (body lengths).
    /// </summary>
    const float HullSlack = 1.5f;

    /// <summary>
    /// How far <paramref name="point"/> lies from the body's footprint (units, in the vehicle's own X and Z; 0 over it).
    /// </summary>
    internal static float Outside(Vehicle v, Vector3 point)
    {
        // A walker's footprint lies level under it: its body, high on its legs, pitches with the ground, and by that a point at its feet lay
        // ahead of it down a slope and behind it up one, so it sped up or stood still by itself.
        var turned = v.Definition.Walker is null ? v.Rotation : Quaternion.CreateFromAxisAngle(Vector3.UnitY, v.Yaw);
        var local = Vector3.Transform(point - v.Position, Quaternion.Conjugate(turned));
        var half = v.Definition.Size / 2;
        return new Vector2(MathF.Max(0, MathF.Abs(local.X) - half.X), MathF.Max(0, MathF.Abs(local.Z) - half.Z)).Length();
    }

    /// <summary>
    /// Where the way of a vehicle that draws water ends, when that is at the water (<see cref="RoutePlanner.Ask.Water"/>; null: it isn't).
    /// The goal as given may lie on the way there, or far out on the lake.
    /// </summary>
    internal static Vector3? Shore(Vehicle v, VehicleRoute route) =>
        VehicleWater.Draws(v.Definition) && route is { Forced: 0, Final: null, Placed: false, Chase: null, Trailing: false, Stale: false, Partial: false, Path: [.., var end] }
            && end.Y < Meitou.Data.World.WorldWater.Height ? end : null;

    /// <summary>
    /// From how near the end of its way at the water a vehicle goes slowly and is done where it first can draw (body lengths), and how far
    /// apart the places for that are looked at, at first and at last (units).
    /// </summary>
    internal const float DrinkLengths = 3, DrinkStep = 8, DrinkLeast = 0.5f;

    /// <summary>
    /// How much farther on, going straight <paramref name="way"/> (1 ahead, -1 backing), <paramref name="v"/> first can draw water
    /// (<see cref="VehicleWater.Within"/>; units, 0: here), near the end of its way at the water (<see cref="Shore"/>). Null: nowhere up to
    /// there, or it is not near yet.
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
    /// How much farther on, <paramref name="way"/> (1 ahead, -1 backing), a vehicle whose way ends at the water stops (units; null: it
    /// doesn't end there): where it first can draw, else with that end under it.
    /// </summary>
    internal static float? ToShore(Vehicle v, VehicleRoute route, GroundMap? map, float way) =>
        Shore(v, route) is { } end ? Drinks(v, route, map, way) ?? MathF.Max(0, Outside(v, end) - VehicleDriver.Touch) : null;

    /// <summary>
    /// Whether the vehicle is where its order sent it, or as near as it gets (<see cref="Near"/>). One that goes to the water to draw it
    /// (<see cref="Shore"/>) is there where it first can, or with its way's end under it, and only once it has all but stopped: done at
    /// speed, it would brake straight down a steep bank instead of along its way. Until its plan is in it isn't there, however near the
    /// water.
    /// </summary>
    internal static bool There(Vehicle v, VehicleRoute route, Vector3 goal, GroundMap? map, float dt)
    {
        if (Shore(v, route) is { } end)
        {
            float left = Vector2.Distance(Flat(v.Position), Flat(end));
            if (left > ShortSlack || left < route.Nearest - SlackGain) (route.Nearest, route.NoCloser) = (left, 0);
            else if (v.Avoid.Cap == float.MaxValue) route.NoCloser += dt;

            return MathF.Abs(v.Speed) <= 2 * Pedals.StopLead && (Drinks(v, route, map) == 0 || Outside(v, end) == 0) || route.NoCloser > ShoreSeconds;
        }

        bool waits = VehicleWater.Draws(v.Definition) && route is { Placed: false, Final: null } && route.PlanFor != goal && map?.Height(goal.X, goal.Z) < Meitou.Data.World.WorldWater.Height;
        return !waits && (Touches(v, goal) || Near(v, route, goal, dt));
    }

    /// <summary>
    /// Whether the goal lies within the body's footprint grown by <see cref="VehicleDriver.Touch"/> (in the vehicle's own X and Z).
    /// </summary>
    internal static bool Touches(Vehicle v, Vector3 goal)
    {
        var local = Vector3.Transform(goal - v.Position, Quaternion.Conjugate(v.Rotation));
        var half = v.Definition.Size / 2;
        return MathF.Abs(local.X) <= half.X + VehicleDriver.Touch && MathF.Abs(local.Z) <= half.Z + VehicleDriver.Touch;
    }

    /// <summary>
    /// Whether the vehicle gets nowhere: <see cref="ProgressSeconds"/> passed without its way left
    /// (<see cref="PathPursuit.Remaining(Vehicle, Vector3)"/>, along its path) getting <see cref="ProgressStep"/> shorter than it ever was
    /// on this order. The time counts while it drives, and on a planned path while it stands too, unless a column holds it back. Not a
    /// column's follower (its leader answers for it), nor on a deck's lane. A hull gets the time it takes to come round as well, a whole
    /// turn (twice its <see cref="HullDynamics.HalfTurn"/>): sent astern, it goes away from its goal round half its circle and comes back
    /// round the other half before it is any nearer, and a 90 m barge allowed a half turn gave its order up in the game as it came back
    /// past its start. One a speed limit slows (its own or its convoy's, <see cref="Vehicle.Slowed"/>) gets <see cref="SlowTimes"/> what
    /// the step takes at that speed.
    /// </summary>
    internal static bool Wanders(Vehicle v, VehicleRoute route, Vector3 goal, float dt)
    {
        if (route.Forced != 0 || route.Final is not null || route.Trailing || route.Chase is not null) return false;

        bool driving = v.GroundSpeed > DrivingSpeed || route.PlanFor is not null && VehicleDriver.Cap(v) > VehicleDriver.SoftLeast * v.LimitShare && !v.Held;
        float left = PathPursuit.Remaining(v, goal);
        if (left < route.Best - ProgressStep || route.Best == float.MaxValue) (route.Best, route.SinceBest) = (left, 0);
        else if (driving) route.SinceBest += dt;

        float seconds = v.Definition.Medium == VehicleMedium.Water ? ProgressSeconds + 2 * HullDynamics.HalfTurn(v.Definition, v.Mass, v.Attainable > 0 ? v.Attainable : v.Definition.TopSpeed) : ProgressSeconds;
        return route.SinceBest > MathF.Max(seconds, SlowTimes * ProgressStep / v.Slowed);
    }

    /// <summary>
    /// Whether the driver is done short of the goal (engine choice): within <see cref="ArriveSlack"/> of it, with the goal
    /// more than <see cref="SlackAngle"/> off the nose or no nearer for <see cref="SlackSeconds"/>; an order that started within it, within
    /// <see cref="ShortSlack"/> and <see cref="ShortSeconds"/>; a place among several within <see cref="GroupSlack"/>, a placed goal
    /// (<see cref="VehicleRoute.Placed"/>) within the short slack. A walker and one that tows go their way however that winds, and only what is left of it
    /// counts as nearer (they stopped up to 50 m short where it bent off): a walker never went past, since it turns on the spot, and one that tows only on
    /// its way's last stretch, since it comes round to the goal in one go. Not on the way to a deck's lane (its lead-in point must be met), nor for a hull
    /// that beaches (it lands on the shore), nor while steering.
    /// </summary>
    static bool Near(Vehicle v, VehicleRoute route, Vector3 goal, float dt)
    {
        if (route.Final is not null || route.Steering || v.Definition.Hull is { Beaches: true }) return false;

        float distance = Vector2.Distance(Flat(v.Position), Flat(goal)), slack = Slack(v, route), seconds = route.CameIn ? SlackSeconds : ShortSeconds;
        if (distance > ArriveSlack) route.CameIn = true;
        if (distance > slack)
        {
            (route.Nearest, route.NoCloser) = (float.MaxValue, 0);
            return false;
        }

        bool walks = v.Walk is not null, tows = v.Towing is not null;
        float left = walks || tows ? PathPursuit.Remaining(v, goal) : distance;
        if (left < route.Nearest - SlackGain) (route.Nearest, route.NoCloser) = (left, 0);
        // Held back by another vehicle (GroundAvoidance) or by its column, which closes up, it is not done: it waits.
        else if (v.Avoid.Cap == float.MaxValue && !(v.SoftCap && v.SpeedCap * seconds < SlackGain) && !(walks && Pivots(v, route))) route.NoCloser += dt;

        if (walks || tows && route.Next < route.Path.Count - 1) return route.NoCloser > seconds;

        var (angle, _) = PathPursuit.Pursuit(v, Flat(v.Position), Flat(goal));
        return MathF.Abs(angle) > SlackAngle && PathPursuit.Remaining(v, goal) <= distance * RoundShare || route.NoCloser > seconds;
    }

    /// <summary>
    /// How near its goal <paramref name="v"/> is done where it gets no nearer (units).
    /// </summary>
    static float Slack(Vehicle v, VehicleRoute route)
    {
        float slack = route.CameIn ? ArriveSlack : ShortSlack;
        // A place among several is not done as far off as one vehicle's goal (the common slack ended them 50 m off, the group's spots
        // all round), and a spot handed out exactly (a column's park spot) is driven to as a short move's.
        if (route.Group) slack = MathF.Min(slack, GroupSlack);
        if (route.Placed) slack = ShortSlack;

        // A hull's arc is wider than a short move's slack: it circled a spot beside it that it could not turn onto.
        return v.Definition.Medium == VehicleMedium.Water ? MathF.Max(slack, HullSlack * v.Definition.Size.Z) : slack;
    }

    /// <summary>
    /// Whether <paramref name="v"/>, kept from its goal by another vehicle, is near enough to it to be done: as where it gets no nearer, a place among
    /// several however near it started. Not on its way to a deck.
    /// </summary>
    internal static bool Close(Vehicle v, VehicleRoute route, Vector3 goal) =>
        route.Final is null && Vector2.Distance(Flat(v.Position), Flat(goal)) <= (route is { Group: true, Placed: false } ? GroupSlack : Slack(v, route));

    /// <summary>
    /// Whether a walker turns on the spot to the next point of its path (<see cref="Cornering.SkidPivot"/>).
    /// </summary>
    static bool Pivots(Vehicle v, VehicleRoute route) =>
        route.Next < route.Path.Count && MathF.Abs(PathPursuit.Pursuit(v, Flat(v.Position), Flat(route.Path[route.Next])).Angle) > Cornering.SkidPivot;

    /// <summary>
    /// Whether a straight leg's end is reached: on its last stretch, the body's middle within <see cref="VehicleDriver.Touch"/> of the line
    /// across that stretch at its end, or past it.
    /// </summary>
    internal static bool Passed(Vehicle v, VehicleRoute route, Vector3 goal)
    {
        var path = route.Path;
        if (route.Next < path.Count - 1) return false;
        var end = Flat(goal);
        var along = path.Count > 1 ? end - Flat(path[^2]) : end - Flat(v.Position);
        if (along.LengthSquared() < NoDirection) return true;

        return Vector2.Dot(Flat(v.Position) - end, Vector2.Normalize(along)) >= -VehicleDriver.Touch;
    }
}
