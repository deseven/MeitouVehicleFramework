using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Hovering over its station, and landing from there: the look for a spot, the way over it, the way down and the touch.
/// </summary>
internal static partial class FlightPilot
{
    /// <summary>
    /// Landing: how near its spot (units) and how slow (units per second) it starts down, and the height from which it comes down at its
    /// touch rate.
    /// </summary>
    const float OverSpot = 20, OverSpeed = 30, TouchHeight = 15;
    /// <summary>
    /// Coming down: the seconds over which it comes to its pace, and the longest one waits before it starts (by its id).
    /// </summary>
    const float DescendEase = 3, DescendWait = 4;
    /// <summary>
    /// How hard it brakes its way down for the touch (units per second squared; the rotor answers with up to half of gravity).
    /// </summary>
    const float DescendBrake = 20;
    /// <summary>
    /// The share of the lift it has over its weight that it counts on to brake its way down, and the least it brakes with (units
    /// per second squared).
    /// </summary>
    const float BrakeShare = 0.45f, LeastBrake = 3;
    /// <summary>
    /// The ticks most of its wheels must stand for it to be down, and the ticks after the first touch it is down whatever stands.
    /// </summary>
    const int DownTicks = 8, SettleTicks = 45;
    /// <summary>
    /// Looking for a spot: how far round (units), the seconds between two looks, and how far from it (units) it turns its nose to it.
    /// </summary>
    const float SpotReach = 2500, SpotEvery = 6, MoveFar = 60;
    /// <summary>
    /// How far from the point a spot is near enough to take while another still comes down there (units), and the seconds it
    /// waits before it looks again.
    /// </summary>
    const float SpotNear = 400, SpotWait = 3;
    /// <summary>
    /// The looks after which it gives up and the player is told.
    /// </summary>
    const int SpotTold = 3;
    /// <summary>
    /// How each one's pace down differs: the least share of its descent rate and the spread above it, by its id.
    /// </summary>
    const float PaceLeast = 0.8f, PaceSpread = 0.35f;

    /// <summary>
    /// Staying in the air over its station; to land, it looks for the nearest spot that takes it (again every
    /// <see cref="SpotEvery"/> while it finds none, the player told once), moves over it and starts down. A fight does not bring it
    /// down: nobody gets out of one in the air (<see cref="VehicleExits.Moving"/>).
    /// </summary>
    static void Hover(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, FlightState f, float dt)
    {
        if (f.LandAsked && !f.Landing)
            (f.Landing, f.LandAsked, f.Spot, f.SpotClock, f.SpotTries, f.Station) = (true, false, null, 0, 0, v.Position);

        if (v.Route.Stopping)
        {
            f.Station = FlightBrakes.Stops(v);
            v.Route.Stopping = v.GroundSpeed > StoppedSpeed;
        }

        if (f.Landing && !v.Route.Stopping && f.Spot is null && (f.SpotClock -= dt) <= 0) Look(world, system, physics, v, f, f.Station);

        var over = f.Station;
        var (off, _) = Wander(world, v, f, dt);
        if (f.Spot is { } spot)
        {
            (over, off) = (spot, Vector3.Zero);
            if (Flat(spot - v.Position).Length() < OverSpot && v.GroundSpeed < OverSpeed)
            {
                // Alone it starts down at once; with others coming down by it, each after a wait of its own.
                bool alone = !FlightSpots.Landing(system, v, spot, 2 * SpotNear);
                (f.Phase, f.Station, f.Down, f.DescendFor) = (FlightPhase.Descend, spot, 0, alone ? Wait(v) : 0);
                return;
            }
        }

        // On its way over to a spot it turns its nose there and looks at the ground that way; in its place it needs no height for the ground its
        // nose happens to point at.
        var to = Flat(over - v.Position);
        bool moving = to.Length() > MoveFar && !v.Route.Stopping;
        if (moving) f.Yaw = MathF.Atan2(to.X, to.Y);

        if (v.Route.Stopping) f.Velocity = Vector2.Zero;
        else Hold(v, f, over, off);
        var (floor, _, _) = FlightSight.Level(world, system, physics, v, moving ? Vector2.Normalize(to) : Heading(v), ClimbRate(v), means: moving ? HoldSpeed : 0);
        floor = MathF.Max(floor, f.TallFloor);
        f.Rise = Rise(v, floor + off.Y);
    }

    /// <summary>
    /// One look for a landing spot round <paramref name="station"/> (on its way in: the end of its leg), once the ground there is
    /// in the physics scene. Only one that hovers there gives up.
    /// </summary>
    static void Look(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, FlightState f, Vector3 station)
    {
        // A new search (another point): from its middle again. The ones that came together look round the point they were sent
        // to, so they come down by each other.
        var round = f.Together ?? station;
        if (f.SpotRound != round) (f.SpotRound, f.SpotJudged) = (round, 0);

        f.Spot = FlightSpots.Find(world, system, physics, v, round, SpotReach, ref f.SpotJudged, out bool waits);
        if (RouteTrace.On && !waits)
        {
            RouteTrace.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"flight-spot {v.Definition.Id}#{v.Id.Value} tick {world.Tick} round=({round.X:0},{round.Z:0}) "
                + $"{(f.Spot is { } found ? $"found=({found.X:0},{found.Z:0}) {Vector2.Distance(Flat(found), Flat(round)) / 10:0} m off" : "none")} {FlightSpots.Why}"));
        }

        if (f.Spot is { } spot)
        {
            f.SpotJudged = 0;

            // A spot far off while another is still coming down by the point: beside that one there is room once it stands
            // (rotor by rotor, not the room two keep in the air), so it waits and looks again rather than land apart.
            if (Vector2.Distance(Flat(spot), Flat(round)) > SpotNear && FlightSpots.Landing(system, v, round, SpotNear))
                (f.Spot, f.SpotClock) = (null, SpotWait);

            return;
        }

        // The scene round a likely spot is being built: it looks again at once, at that spot.
        if (waits) return;

        // The whole round searched and nothing took it: once more after a while (the others have landed, the scene has settled),
        // and after SpotTold rounds it stops looking and stays up for good (its mode says so), until the player sends it on or
        // sets it to land again.
        (f.SpotJudged, f.SpotClock) = (0, SpotEvery);
        if (f.Phase == FlightPhase.Cruise || ++f.SpotTries < SpotTold) return;

        (f.Mode, f.Landing, f.SpotTries) = (FlightMode.Hover, false, 0);
        Tell(world, v, Texts.Tr("{1} finds no place to land within {2} m: it stays in the air, set to fly and hover.", VehicleSystem.Who(world, v),
            (int)(SpotReach / 10)));
    }

    /// <summary>
    /// Coming down over its spot: at its sink rate from high up, slower the lower, at its touch rate over the last stretch. Once a wheel
    /// touches, the pilot lets the lift go (the body then lies as the ground does: held level by the rotor on a slope, only two wheels
    /// ever stood), and when most wheels have stood for <see cref="DownTicks"/>, or any for <see cref="SettleTicks"/>, the rotor stops
    /// lifting and the order has ended.
    /// </summary>
    static void Descend(World world, Vehicle v, FlightState f)
    {
        var flight = v.Definition.Flight!;
        Hold(v, f, f.Station, Vector3.Zero);

        // A curve: it starts down gently (each one after a wait of its own and at a pace of its own, so the ones that came
        // together do not touch down as one), comes to its descent rate while it has far to go, and slows for the touch.
        f.DescendFor += world.TickSeconds;
        float own = v.Id.Value * 0.618034f % 1, pace = PaceLeast + PaceSpread * own;
        float begun = Math.Clamp((f.DescendFor - Wait(v)) / DescendEase, 0, 1);
        float most = MathF.Max(flight.SinkRate, flight.DescentRate) * pace * (begun * begun * (3 - 2 * begun));

        // Down at its pace for as long as it can still brake to its touch rate by the last stretch (a steady pull, DescendBrake):
        // slowing evenly all the way from 50 m up, the last 10 m took as long as the 100 before them.
        // No harder than its rotor can: a loaded one has little lift over its weight, braked late and came down hard.
        float spare = flight.Lifts(v.Definition.Power.Watts) / v.Mass - VehiclePhysics.Gravity;
        float brake = Math.Clamp(BrakeShare * spare, LeastBrake, DescendBrake);
        float brakes = flight.TouchRate + MathF.Sqrt(2 * brake * MathF.Max(0, f.Above - TouchHeight));
        f.Rise = -MathF.Max(MathF.Min(most, brakes), f.Above <= TouchHeight ? flight.TouchRate : 0);

        int standing = Stands(v, f);
        if (f.Down < DownTicks || standing < v.Wheels.Length - 1 && f.Down < SettleTicks) return;

        f.EndOrder();
        f.Phase = FlightPhase.Parked;
        if (v.Route.Goal is not null) v.Route.Arrive(v);
    }

    /// <summary>
    /// Coming down with no way back up: once a wheel stands the lift is let go, and after <paramref name="ticks"/> of that it is parked.
    /// </summary>
    static void Touch(Vehicle v, FlightState f, int ticks)
    {
        Stands(v, f);
        if (f.Down >= ticks) f.Phase = FlightPhase.Parked;
    }

    /// <summary>
    /// Counts the ticks it has had a wheel on the ground (<see cref="FlightState.Down"/>) and lets its lift go from the first on; how many stand.
    /// </summary>
    static int Stands(Vehicle v, FlightState f)
    {
        int standing = v.Wheels.Count(w => w.Grounded);
        f.Down = standing > 0 ? f.Down + 1 : 0;
        if (standing > 0) (f.Velocity, f.Rise) = (Vector2.Zero, -v.Definition.Flight!.SinkRate);
        return standing;
    }

    /// <summary>
    /// How long it waits before it starts down when others come down by it (seconds, by its id).
    /// </summary>
    static float Wait(Vehicle v) => DescendWait * (v.Id.Value * 0.3819f % 1);
}
