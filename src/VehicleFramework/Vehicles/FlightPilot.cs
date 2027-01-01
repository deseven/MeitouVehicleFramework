using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How a pilot flies an air vehicle, each tick: sent somewhere, it runs its rotor up, rises straight up, flies
/// straight there at its cruise height over the ground and clear of what stands on it ahead (<see cref="Level"/>), slowing where it
/// cannot climb in time, and at the end hovers or, in <see cref="FlightMode.Land"/>, finds the nearest spot that takes it
/// (<see cref="FlightSpots"/>), moves over it and comes straight down slowly until its wheels stand (a curved landing approach was tried and
/// looked erratic). A held button's orders are flown
/// straight at, by hand. Without a pilot or broken it falls. One lifted by gas (<see cref="GasLift"/>) is flown the same way, its
/// nose always toward where it goes; without a pilot it hangs adrift, broken it sinks, and only destroyed it falls. What it asks of
/// the body is in its <see cref="FlightState"/>.
/// </summary>
internal static partial class FlightPilot
{
    /// <summary>
    /// How far ahead it looks at the ground (seconds of its speed, past two rotor radii) and how far apart (units).
    /// </summary>
    const float LookSeconds = 3, LookStep = 50;
    /// <summary>
    /// How near its goal (units) and how slow (units per second) it has arrived.
    /// </summary>
    const float ArriveRadius = 30, ArriveSpeed = 40;
    /// <summary>
    /// How far its goal must be for its nose to turn to it (units): nearer, a helicopter drifts there as it stands.
    /// </summary>
    const float NoseReach = 2 * ArriveRadius;
    /// <summary>
    /// Holding over a point: the speed per unit off it (per second) and the most (units per second).
    /// </summary>
    const float HoldGain = 0.8f, HoldSpeed = 60;
    /// <summary>
    /// Flown by hand: how far the point asks for its full speed (units) and how near it asks for none.
    /// </summary>
    const float ManualFull = 600, ManualNear = 25;
    /// <summary>
    /// A wedge's follower: the speed toward its place per unit off it (per second), and the speed (units per second) under which it
    /// keeps its nose where it is.
    /// </summary>
    const float SlotGain = 0.3f, SlotShare = 0.3f, SlotTurn = 25;
    /// <summary>
    /// How fast the speed the ground and the things ahead hold it to lets up (units per second squared).
    /// </summary>
    const float LimitEase = 25;
    /// <summary>
    /// Held by something (a tree it flew into): the speed it asks for at least and the speed it makes at most (units per second) for
    /// <see cref="HeldSeconds"/> before its order ends, and how far over its rotor it then takes what holds it to reach (units).
    /// </summary>
    const float HeldAsk = 40, HeldSpeed = 8, HeldSeconds = 4, HeldOver = 60;
    /// <summary>
    /// The looks down along its way: how many lines across its rotor's sweep (they move across it from tick to tick), how far over
    /// the ground something must stand to be kept in mind (units), how far to each side of its sweep and how far behind it one kept
    /// in mind still counts (units), for how many ticks, and how many at most.
    /// </summary>
    const int LookLines = 6, SeenTicks = 600, SeenMost = 96;
    /// <summary>
    /// The most steps along its way a tick's looks down take (a long look at speed takes wider steps).
    /// </summary>
    const float LookMost = 28;
    const float SeenOver = 40, SeenSide = 20, SeenBehind = 100, SeenSame = 12;
    /// <summary>
    /// The ceiling: how far under its own height a thing's top may be and still raise it (units), how
    /// far over such a thing's top it then flies (units), and how much the ceiling and the tallest thing in mind come down per unit
    /// flown (100 m over 2 km).
    /// </summary>
    const float TallNear = 150, TallOver = 300, HoldFall = 0.05f;
    /// <summary>
    /// Over trees (the foliage's posts, <see cref="FoliagePosts"/>; a trunk is too thin for a look down to find in time): how far
    /// over their tops' mean height it flies (units; over the tallest by its clearance at least), how far apart along its way it
    /// asks about them, and how far ahead on its leg (units) it asks, to be up there before it reaches them.
    /// </summary>
    const float TreesOver = 300, TreesStep = 256, TreesLook = 9000;
    /// <summary>
    /// How far ahead on its leg it asks the survey what stands there (units): two zones.
    /// </summary>
    const float SurveyLook = 9000;
    /// <summary>
    /// Going round: how far past its sweep's edge a thing it cannot climb over in time still turns it aside (units), the share of
    /// its speed and the speed more (units per second) it goes aside with at most; and the speed (units per second) it keeps to
    /// where the scene a second ahead of it is not built yet.
    /// </summary>
    const float AroundSide = 70, AroundShare = 0.6f, AroundSpeed = 40;
    /// <summary>
    /// Sight: it flies no faster than it stops within the scene built ahead of it. How far apart along
    /// its way the scene is asked about (units), the room it keeps before the scene's end (units), and the slowest that holds it to
    /// (units per second).
    /// </summary>
    const float SightStep = 150, SightRoom = 150, SightLeast = 60, SightEase = 30;
    /// <summary>
    /// The least the tallest thing met lately stands over the ground (units) for flying well over it to lift the sight rule. At
    /// 300 (only over real forest) a leg into the jungle took 184 s against about 160: the scene is not built fast enough for it.
    /// </summary>
    const float SightTall = SeenOver;
    /// <summary>
    /// An airship holding over a point: how far off it (units) it turns its nose or its tail to it, and the speed asked (units per
    /// second) from which its nose follows the way asked on a leg.
    /// </summary>
    const float NoseFar = 15, NoseSpeed = 10;
    /// <summary>
    /// An airship turning onto its goal: how far off its nose the goal lies (radians) before that holds its speed, the share of
    /// the speed its turn rate allows on that arc it keeps to, and the least (units per second).
    /// </summary>
    const float ArcFrom = 0.1f, ArcShare = 0.6f, ArcLeast = 4;
    /// <summary>
    /// Taking off: the rise it starts with (units per second), what each unit of height adds, and the share of its cruise height from
    /// which it sets off.
    /// </summary>
    const float LiftOffRise = 12, LiftOffGain = 0.5f, SetOffShare = 0.6f;
    /// <summary>
    /// Landing: how near its spot (units) and how slow (units per second) it starts down, the height from which it comes down at its
    /// touch rate, the ticks most of its wheels must stand and the ticks after the first touch it is down whatever stands.
    /// </summary>
    const float OverSpot = 20, OverSpeed = 30, TouchHeight = 15;
    /// <summary>
    /// Let go by the player's hand (<see cref="LetGo"/>), it counts as stopped below this (units per second).
    /// </summary>
    const float StoppedSpeed = 10;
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
    const int DownTicks = 8, SettleTicks = 45;
    /// <summary>
    /// Looking for a spot: how far round (units), the seconds between two looks, how far from it (units) it turns its nose to it, and
    /// the looks after which the player is told.
    /// </summary>
    const float SpotReach = 2500, SpotEvery = 6, MoveFar = 60;
    /// <summary>
    /// How far before the end of a leg it starts to look for its spot (units), to fly straight to it.
    /// </summary>
    const float SpotAhead = 2500;
    /// <summary>
    /// How far from the point a spot is near enough to take while another still comes down there (units), and the seconds it
    /// waits before it looks again.
    /// </summary>
    const float SpotNear = 400, SpotWait = 3;
    const int SpotTold = 3;
    /// <summary>
    /// The slowest the ground ahead holds it to (units per second), the speed (units per second) under which a falling one lies still
    /// and the ticks of that, and how many spool times a falling one's rotor takes to run down.
    /// </summary>
    const float LeastSpeed = 20, RestSpeed = 5, FallSpool = 4;
    const int RestTicks = 15;
    /// <summary>
    /// The height from which it wanders in full, and under which not at all (units over what lies under it).
    /// </summary>
    const float WanderFrom = 20, WanderFull = 100;
    /// <summary>
    /// The ticks between two lines of the route trace.
    /// </summary>
    const int TraceTicks = 10;
    /// <summary>
    /// The lift an unflown but turning rotor gives as a share of its speed, and how many spool times a rotor takes to run down.
    /// </summary>
    const float RotorIdleLift = 0.3f, SpoolDown = 2;
    /// <summary>
    /// The share of its full brake it plans its stops with (<see cref="FullBrake"/> is the whole): a rotor craft pitches back nearly to its
    /// tilt, an airship turns its propeller astern nearly to its push; the rest is for its controls' answer. At half its lean it bled its
    /// speed off long before its goal.
    /// </summary>
    const float BrakeLean = 0.85f;
    /// <summary>
    /// How it turns its nose toward the way before it sets off: the cosine of the turn from which it starts to move, the span of cosines
    /// over which its speed comes up to full, and the share of its speed it keeps at the least.
    /// </summary>
    const float FaceFrom = 0.2f, FaceSpan = 0.6f, FaceLeast = 0.1f;
    /// <summary>
    /// How each one's pace down differs: the least share of its descent rate and the spread above it, by its id.
    /// </summary>
    const float PaceLeast = 0.8f, PaceSpread = 0.35f;
    /// <summary>
    /// How far over its lowest point its skid-height look straight ahead is taken (units).
    /// </summary>
    const float SkidHeight = 2;

    /// <summary>
    /// What the pilot does this tick; the input returned is only what is published (the rotor's lift as its throttle).
    /// </summary>
    public static DriveInput Fly(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, float dt)
    {
        var f = v.Flight!;
        var flight = v.Definition.Flight!;
        var route = v.Route;
        if (route.Tactic is null) f.Tactic = null;
        if (f.Phase != FlightPhase.Hover || f.DirectLeft > 0) route.Stopping = false;
        (f.Velocity, f.Rise) = (Vector2.Zero, 0);
        f.Above = v.Position.Y + FlightSpots.Bottom(v.Definition) - FlightSpots.Surface(world, physics, v, v.Position.X, v.Position.Z);

        // Broken or out of fuel in the air its engine fails by the second; its pilot keeps the controls while enough of it is left.
        // Gas does not fail with the engine: a broken airship stays its pilot's until it is destroyed, one out of fuel drifts.
        var gas = flight.Gas;
        bool dry = v.Dry, failed = v.Broken || dry && gas is null;
        if (!failed || gas is not null) f.Power = 1;
        else if (f.Airborne) f.Power = MathF.Max(0, f.Power - PowerLoss * dt);
        bool failing = failed && (gas is null ? f.Power >= PowerLeast : !v.Destroyed)
            && f.Phase is not (FlightPhase.Parked or FlightPhase.Spool or FlightPhase.Falling);
        bool crewed = !v.Driver.IsNone && v.Definition.Operable && !(dry && gas is not null) && (!failed || failing);
        bool turning = crewed && f.Phase is not (FlightPhase.Parked or FlightPhase.Falling);
        // Falling, the air keeps it turning longer.
        float down = f.Phase == FlightPhase.Falling ? FallSpool : SpoolDown;
        f.Rotor = turning ? MathF.Min(1, f.Rotor + dt / flight.SpoolSeconds) : MathF.Max(0, f.Rotor - dt / (down * flight.SpoolSeconds));

        if (gas is not null && !crewed && !v.Destroyed && f.Phase != FlightPhase.Falling)
        {
            Drift(world, v, f, gas);
            if (RouteTrace.On && f.Airborne && world.Tick % TraceTicks == 0) Trace(world, v, f);
            return DriveInput.Hold;
        }

        if (!crewed || f.Phase == FlightPhase.Falling)
        {
            Fall(world, v, f);
            if (RouteTrace.On && f.Airborne && world.Tick % TraceTicks == 0) Trace(world, v, f);
            return DriveInput.Hold;
        }

        if (failing)
        {
            Emergency(world, v, f);
            if (RouteTrace.On && world.Tick % TraceTicks == 0) Trace(world, v, f);
            return new DriveInput(f.Lift, 0, 0);
        }

        // Somebody took its controls again.
        if (f.Phase == FlightPhase.Adrift) (f.Phase, f.Station, f.Yaw) = (FlightPhase.Hover, v.Position, v.Yaw);
        Legs(v, f, route);
        if (f.DirectLeft > 0 && f.Phase is FlightPhase.Hover or FlightPhase.Cruise or FlightPhase.Descend)
        {
            Direct(world, v, f, dt);
        }
        else
        {
            if (f.DirectLeft > 0)
            {
                f.DirectLeft = MathF.Max(0, f.DirectLeft - dt);
                if (f.DirectLeft == 0) (f.DirectSteer, f.DirectYaw) = (Vector3.Zero, null);
            }

            switch (f.Phase)
            {
                case FlightPhase.Parked: Parked(world, physics, v, f); break;
                case FlightPhase.Spool: Spool(f, route); break;
                case FlightPhase.Climb: Climb(world, system, physics, v, f); break;
                case FlightPhase.Cruise when route.Tactic is { } steer && f.Tactic is { } tactic: Tactical(world, system, physics, v, f, steer, tactic, dt); break;
                case FlightPhase.Cruise: Cruise(world, system, physics, v, f, dt); break;
                case FlightPhase.Hover: Hover(world, system, physics, v, f, dt); break;
                case FlightPhase.Descend: Descend(world, v, f); break;
            }
        }

        Held(world, system, v, f, dt);

        // Clear of another one near it, but for the last of its way down; not up into one over it, nor down onto one under it.
        if (f.Flown && !(f.Phase == FlightPhase.Descend && f.Above < TouchHeight))
        {
            f.Velocity += f.Avoid;
            f.Rise = MathF.Min(f.Rise, f.Ceiling - v.Position.Y);
            if (f.Phase != FlightPhase.Descend) f.Rise = MathF.Max(f.Rise, MathF.Min(f.Under - v.Position.Y, ClimbRate(v)));
        }

        if (RouteTrace.On && f.Airborne && world.Tick % TraceTicks == 0) Trace(world, v, f);
        return new DriveInput(gas is not null ? MathF.Max(MathF.Abs(f.Thrust), MathF.Abs(f.Turn)) : f.Flown ? f.Lift : RotorIdleLift * f.Rotor, 0, 0);
    }

    /// <summary>
    /// An airship with nobody at its controls: on the ground it is parked; in the air it hangs at the height it had (its order
    /// dropped, its propellers standing) and, broken, sinks as its gas leaks until it stands.
    /// </summary>
    static void Drift(World world, Vehicle v, FlightState f, GasLift gas)
    {
        if (f.Phase is FlightPhase.Parked or FlightPhase.Spool)
        {
            f.Phase = FlightPhase.Parked;
            return;
        }

        if (f.Phase != FlightPhase.Adrift)
        {
            (f.Phase, f.Landing, f.Spot, f.LandAsked, f.Target, f.Down, f.Station) = (FlightPhase.Adrift, false, null, false, null, 0, v.Position);
            (f.DirectSteer, f.DirectYaw, f.DirectLeft) = (Vector3.Zero, null, 0);
            if (v.Route.Goal is not null) v.Route.Set(null);
        }

        f.Rise = v.Broken ? -gas.LeakSink : Rise(v, f.Station.Y);
        Touch(v, f, DownTicks);
    }

    /// <summary>
    /// Coming down with no way back up: once a wheel stands the lift is let go, and after <paramref name="ticks"/> of that it is parked.
    /// </summary>
    static void Touch(Vehicle v, FlightState f, int ticks)
    {
        int standing = v.Wheels.Count(w => w.Grounded);
        f.Down = standing > 0 ? f.Down + 1 : 0;
        if (standing > 0) (f.Velocity, f.Rise) = (Vector2.Zero, -v.Definition.Flight!.SinkRate);
        if (f.Down >= ticks) f.Phase = FlightPhase.Parked;
    }

    /// <summary>
    /// A line of the route trace: where it is, how it moves and what its pilot asks.
    /// </summary>
    static void Trace(World world, Vehicle v, FlightState f)
    {
        var up = Vector3.Transform(Vector3.UnitY, v.Rotation);
        var c = System.Globalization.CultureInfo.InvariantCulture;
        float ground = MathF.Max(world.Walkability.TerrainHeight(v.Position.X, v.Position.Z), WorldWater.Height);
        string trees = FoliagePosts.Over(v.Position.X, v.Position.Z) is { } over ? string.Create(c, $" trees={over.Mean:0}/{over.Tallest:0}") : "";
        string wedge = string.Create(c, $" ground={ground:0} floor={f.Asked:0} rotor={v.Definition.Flight!.Sweep:0} tall={f.Tall:0} jitter={f.AskedChange:0}") + (f.Dodge != 0 ? string.Create(c, $" dodge={f.Dodge:0.00}") : "")
            + (v.Definition.Flight.Gas is not null ? string.Create(c, $" thrust={f.Thrust:0.00} turn={f.Turn:0.00}") : "") + (f.Raises ? " raises" : "") + trees
            + (f.Slot is { } slot ? string.Create(c, $" slot=({slot.X:0},{slot.Z:0})") : "")
            + (f.WedgeCap < 1e6f ? string.Create(c, $" lead={f.WedgeCap:0}") : "")
            + (f.Avoid != Vector2.Zero ? string.Create(c, $" avoid=({f.Avoid.X:0},{f.Avoid.Y:0})") : "");
        f.AskedChange = 0;
        RouteTrace.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"flight {v.Definition.Id}#{v.Id.Value} tick {world.Tick} {f.Phase} at=({v.Position.X:0},{v.Position.Y:0},{v.Position.Z:0}) above={f.Above:0} "
            + $"vel=({v.Velocity.X:0},{v.Velocity.Y:0},{v.Velocity.Z:0}) asks=({f.Velocity.X:0},{f.Velocity.Y:0}) rise={f.Rise:0} lift={f.Lift:0.00} "
            + $"up=({up.X:0.00},{up.Z:0.00}) far={(f.Far == float.MinValue ? 0 : f.Far):0} yaw={v.Yaw:0.00}/{f.Yaw:0.00} station=({f.Station.X:0},{f.Station.Z:0}) "
            + $"spot={(f.Spot is { } s ? $"({s.X:0},{s.Y:0},{s.Z:0})" : "none")} landing={f.Landing} tries={f.SpotTries} health={1 - v.Damage / v.Definition.Health:0.00}{wedge}"));
    }

    /// <summary>
    /// Without lift: on the ground it is parked; in the air it falls (its order dropped, lurching off as its controls are let go) until
    /// it lies still.
    /// </summary>
    static void Fall(World world, Vehicle v, FlightState f)
    {
        if (f.Phase is FlightPhase.Parked or FlightPhase.Spool)
        {
            f.Phase = FlightPhase.Parked;
            return;
        }

        // Let go on its wheels after an emergency landing (its riders thrown out by it): it stands, no lurch.
        if (f.Phase == FlightPhase.Emergency && v.Wheels.Any(w => w.Grounded))
        {
            f.Phase = FlightPhase.Parked;
            return;
        }

        if (f.Phase != FlightPhase.Falling)
        {
            (f.Phase, f.Landing, f.Spot, f.LandAsked, f.Target, f.Still) = (FlightPhase.Falling, false, null, false, null, 0);
            (f.DirectSteer, f.DirectYaw, f.DirectLeft) = (Vector3.Zero, null, 0);

            // Nobody holds it any more: it lurches off some way (by the tick and the vehicle: the same in every run of the same game).
            ulong mixed = (world.Seed ^ (ulong)world.Tick * 0x9E3779B97F4A7C15UL ^ (ulong)v.Id.Value * 0xBF58476D1CE4E5B9UL) * 0x94D049BB133111EBUL;
            f.Lurch = (mixed >> 40) / (float)(1 << 24) * MathF.Tau;
            if (v.Route.Goal is not null) v.Route.Set(null);
        }

        bool down = v.Touching || v.Wheels.Any(w => w.Grounded);
        // Not while its body is held for a scene not built: stopped in the air, it would count as lying still.
        f.Still = down && !v.Held && v.Velocity.Length() < RestSpeed ? f.Still + 1 : 0;
        if (f.Still >= RestTicks) f.Phase = FlightPhase.Parked;
    }

    /// <summary>
    /// A new goal starts a new leg (one in the air sets off for it at once); a goal dropped (a stop) leaves it hovering where it is.
    /// </summary>
    static void Legs(Vehicle v, FlightState f, VehicleRoute route)
    {
        if (route.Goal == f.Target) return;

        f.Target = route.Goal;
        f.Far = float.MinValue;
        if (route.Goal is not null) (f.Stuck, f.StuckFor, f.Dodge, f.Dodges) = (false, 0, 0, 0);
        (f.Landing, f.Spot, f.SpotTries, f.SpotClock) = (false, null, 0, 0);
        if (route.Goal is not null)
        {
            (f.DirectSteer, f.DirectYaw, f.DirectLeft) = (Vector3.Zero, null, 0);
            f.LandAsked = false;
            if (f.Phase is FlightPhase.Hover or FlightPhase.Descend) f.Phase = FlightPhase.Cruise;
        }
        else if (f.Phase is FlightPhase.Cruise or FlightPhase.Descend) Stay(v, f);
    }

    /// <summary>
    /// Hovers where it comes to a stop from here.
    /// </summary>
    static void Stay(Vehicle v, FlightState f)
    {
        (f.Phase, f.Station, f.Yaw) = (FlightPhase.Hover, Stops(v), v.Yaw);
    }

    /// <summary>
    /// Releases direct steering (<see cref="FlightSteerOrder"/>) and hands the aircraft back to the stock pilot (<see cref="LetGo"/>:
    /// hover at cruise height in <see cref="FlightMode.Hover"/>, look for a landing spot in <see cref="FlightMode.Land"/>).
    /// </summary>
    internal static void ReleaseDirect(Vehicle v, FlightState f)
    {
        (f.DirectSteer, f.DirectYaw, f.DirectLeft) = (Vector3.Zero, null, 0);
        if (f.Phase is FlightPhase.Hover or FlightPhase.Cruise or FlightPhase.Descend) LetGo(v, f);
    }

    /// <summary>
    /// Direct 3D steering (<see cref="FlightSteerOrder"/>): no terrain-clearance floor while orders arrive (the player may fly into the
    /// ground; wheels standing for <see cref="DownTicks"/> park it as <see cref="Touch"/> does), keeping <see cref="Wander"/> gusts and
    /// traffic separation, and handing back via <see cref="LetGo"/> once the hold expires.
    /// </summary>
    static void Direct(World world, Vehicle v, FlightState f, float dt)
    {
        var d = v.Definition;
        var flight = d.Flight!;
        f.Phase = FlightPhase.Hover;
        f.Landing = false;
        f.LandAsked = false;
        f.Spot = null;

        var horiz = new Vector2(f.DirectSteer.X, f.DirectSteer.Z);
        float top = MathF.Min(v.Makes, v.SpeedCap);
        var (_, rate) = Wander(world, v, f, dt);
        f.Velocity = horiz * top + (flight.Gas is null ? Flat(rate) : Vector2.Zero);

        // An airship makes no way sideways: while moving horizontally its nose follows its path (Yaw only turns it in place).
        if (flight.Gas is not null)
        {
            if (f.Velocity.Length() > NoseSpeed) f.Yaw = MathF.Atan2(f.Velocity.X, f.Velocity.Y);
            else if (f.DirectYaw is { } yaw) f.Yaw = yaw;
        }
        else if (f.DirectYaw is { } yaw) f.Yaw = yaw;
        else if (horiz.LengthSquared() > 1e-4f) f.Yaw = MathF.Atan2(horiz.X, horiz.Y);

        float climb = ClimbRate(v);
        float descent = MathF.Max(flight.SinkRate, flight.DescentRate);
        float wantRise = f.DirectSteer.Y >= 0 ? f.DirectSteer.Y * climb : f.DirectSteer.Y * descent;
        f.Rise = wantRise + rate.Y;

        if (f.DirectSteer.Y > 0) f.Down = 0;
        else
        {
            Touch(v, f, DownTicks);
            if (f.Phase == FlightPhase.Parked)
            {
                (f.DirectSteer, f.DirectYaw, f.DirectLeft) = (Vector3.Zero, null, 0);
                return;
            }
        }

        f.DirectLeft = MathF.Max(0, f.DirectLeft - dt);
        if (f.DirectLeft == 0) ReleaseDirect(v, f);
    }

    /// <summary>
    /// Down with a goal (or an upward direct steer): it starts its rotor, unless it is too heavy to fly (the player is told and the order ends).
    /// </summary>
    static void Parked(World world, VehiclePhysics physics, Vehicle v, FlightState f)
    {
        if (v.Route.Goal is null && !(f.DirectLeft > 0 && f.DirectSteer.Y > 0)) return;

        // Not with its ramp down: it waits for it, as a ground vehicle does. Nor before its engine has started, or those of its order have steam, nor
        // plugged in.
        if (!VehicleRamps.Up(v) || !v.EngineRuns || v.Awaits || v.Tied) return;

        var flight = v.Definition.Flight!;
        float watts = v.Definition.Power.Watts;
        if (!flight.TakesOff(watts, v.Mass))
        {
            Tell(world, v, Texts.Tr("{1} is too heavy to take off.", v.Definition.Text(v.Definition.Name)));
            v.Route.Set(null);
            f.Target = null;
            (f.DirectSteer, f.DirectYaw, f.DirectLeft) = (Vector3.Zero, null, 0);
            if (world.SystemOf<VehicleSystem>() is { } system && system.Wedges.Of(v) is null && system.Halt(world, v, "too heavy"))
                world.Post(VehicleSystem.HaltText(world, v));
            return;
        }

        VehicleLoads.LetGo(physics, v);
        (f.Phase, f.Station, f.Yaw, f.Down, f.Hold, f.Tall) = (FlightPhase.Spool, v.Position, v.Yaw, 0, float.MinValue, 0);
    }

    /// <summary>
    /// The rotor comes up to speed; a stop meanwhile leaves it down.
    /// </summary>
    static void Spool(FlightState f, VehicleRoute route)
    {
        if (route.Goal is null && !(f.DirectLeft > 0 && f.DirectSteer.Y > 0)) f.Phase = FlightPhase.Parked;
        else if (f.Rotor >= 1) f.Phase = FlightPhase.Climb;
    }

    /// <summary>
    /// Straight up over where it stood, slowly at first, until high enough to set off.
    /// </summary>
    static void Climb(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, FlightState f)
    {
        Hold(v, f, f.Station, Vector3.Zero);
        var (floor, _, _) = Level(world, system, physics, v, Heading(v), ClimbRate(v));
        floor = MathF.Max(floor, f.TallFloor);
        f.Rise = MathF.Min(Rise(v, floor), LiftOffRise + MathF.Max(0, f.Above) * LiftOffGain);
        if (f.Above < v.CruiseHeight * SetOffShare && v.Position.Y < floor - v.CruiseHeight * (1 - SetOffShare)) return;

        if (v.Route.Goal is null) f.Station = v.Position;
        f.Phase = v.Route.Goal is null ? FlightPhase.Hover : FlightPhase.Cruise;
    }

    /// <summary>
    /// On its way: straight at the goal, slowing to stop there and for ground it cannot climb over in time; there, it hovers, and in
    /// <see cref="FlightMode.Land"/> looks for its spot. Flown by hand (<see cref="VehicleRoute.Steering"/>) it never arrives and slows for
    /// nothing: the farther the point the faster (<see cref="Power"/>), and when the orders end it stops where it is (<see cref="LetGo"/>).
    /// </summary>
    static void Cruise(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, FlightState f, float dt)
    {
        var d = v.Definition;
        var flight = d.Flight!;
        var route = v.Route;
        if (route.Goal is not { } goal)
        {
            Stay(v, f);
            return;
        }

        if (route.Steering && route.SinceOrder > PlayerMoves.ClickSeconds)
        {
            LetGo(v, f);
            return;
        }

        // To land at the end of its leg it picks its spot on the way in and flies straight to that: looking only once it hovered
        // over the point, it stopped there, waited for the look and crept over to the spot.
        if (f.Mode == FlightMode.Land && !route.Steering)
        {
            if (f.Spot is null && Flat(goal - v.Position).Length() < SpotAhead && (f.SpotClock -= dt) <= 0)
                Look(world, system, physics, v, f, goal);
            if (f.Spot is { } spot) goal = spot with { Y = goal.Y };
        }

        var to = Flat(goal - v.Position);
        float far = to.Length();
        var way = far > 1 ? to / far : Heading(v);
        float speed;
        if (route.Steering) speed = v.Makes * Power(far);
        else
        {
            if (far < ArriveRadius && v.GroundSpeed < ArriveSpeed)
            {
                Arrive(v, f, goal);
                return;
            }

            speed = MathF.Min(v.Makes, StopSpeed(v, MathF.Max(0, far - ArriveRadius / 2)));
        }

        // In a wedge behind its leader: at that one's velocity, and toward its place off it by a part of its own speed at most; its
        // nose the way the leader goes, so it does not swing as it closes up or falls back.
        if (f.Slot is { } slot)
        {
            var fix = Flat(slot - v.Position) * SlotGain;
            float most = SlotShare * d.TopSpeed;
            if (fix.Length() > most) fix *= most / fix.Length();

            var ask = f.SlotVelocity + fix;
            speed = MathF.Min(ask.Length(), v.Makes);
            way = speed > 1 ? Vector2.Normalize(ask) : Heading(v);
            var nose = f.SlotVelocity.Length() > SlotTurn ? f.SlotVelocity : speed > SlotTurn ? ask : Heading(v);
            f.Yaw = MathF.Atan2(nose.X, nose.Y);
        }
        else
        {
            // Its nose leads: it sets off once it has turned most of the way.
            if (far > NoseReach) f.Yaw = MathF.Atan2(way.X, way.Y);
            float facing = MathF.Cos(f.Yaw - v.Yaw);
            speed *= Math.Clamp((facing - FaceFrom) / FaceSpan, FaceLeast, 1);

            // An airship comes round only as fast as its nose turns: no faster than takes it onto its goal on the arc from here
            // (faster, the goal lay inside its turning circle and it flew round it for good).
            if (flight.Gas is not null && !route.Steering)
            {
                float turn = MathF.Abs(MathF.Asin(Math.Clamp(way.X * MathF.Cos(v.Yaw) - way.Y * MathF.Sin(v.Yaw), -1, 1)));
                if (facing < 0) turn = MathF.PI - turn;
                if (turn > ArcFrom) speed = MathF.Min(speed, MathF.Max(ArcLeast, ArcShare * flight.TurnRate * far / (2 * MathF.Sin(MathF.Min(turn, MathF.PI / 2)))));
            }
        }

        float climb = ClimbRate(v);
        var (floor, limit, around) = Level(world, system, physics, v, way, climb);
        f.Pressed = limit < BendNeeds * speed;
        f.Limit = limit;
        if (f.Slot is not null)
        {
            // A follower goes up for tall things when its leader does, and as high as any of them needs: the wedge is one.
            f.Raises = f.LeaderRaises;
            f.TallFloor = MathF.Max(f.TallFloor, f.FlockTall);
        }
        else
        {
            // Something as high as it flies that it (or one it leads) cannot climb over in time: rather than slow down for the
            // climb it bends round it where a way to one side is free, and does not go up for it. Where none is free, or it has
            // bent round several lately (a forest), it goes up, and the ceiling then keeps it there.
            float tall = f.TallFloor;
            bool pressed = f.Pressed;
            foreach (var other in f.Flock ?? [])
                (tall, pressed, limit) = (MathF.Max(tall, other.Flight!.TallFloor), pressed || other.Flight.Pressed, MathF.Min(limit, other.Flight.Limit));

            float flown = v.GroundSpeed * dt;
            f.Dodges = MathF.Max(0, f.Dodges - flown / DodgeForget);
            var bent = route.Steering ? null : Bend(world, v, f, way, climb, speed, pressed);
            f.Raises = f.Dodges > DodgeMost || pressed && bent is null;
            f.TallFloor = tall;
            if (bent is { } aside)
            {
                var (beside, held, _) = Level(world, system, physics, v, aside, climb);
                (way, floor, limit, around, f.TallFloor) = (aside, MathF.Max(floor, beside), held, Vector2.Zero, tall);
                f.Yaw = MathF.Atan2(way.X, way.Y);
            }
        }

        if (f.Raises) floor = MathF.Max(floor, f.TallFloor);

        // What holds it back lets go only gently: a limit that came and went as the things ahead were learned (a cell of the
        // survey, a look's hit) had it brake hard and then throw its nose down to speed up again, over and over while it climbed.
        // Flown by hand it climbs for what lies ahead but slows for nothing: that is the player's to do (user).
        f.LimitCap = route.Steering ? float.MaxValue
            : limit < f.LimitCap ? limit : MathF.Min(limit, MathF.Max(f.LimitCap, v.GroundSpeed) + LimitEase * dt);
        speed = MathF.Min(MathF.Min(speed, f.LimitCap), MathF.Min(v.SpeedCap, f.WedgeCap));

        // Sent somewhere it flies no faster than it sees, until it is well over the tallest thing it has met lately: what stands that
        // high it has passed over without looking, and what stands higher is the risk it takes.
        float terrain = MathF.Max(world.Walkability.TerrainHeight(v.Position.X, v.Position.Z), WorldWater.Height);
        bool over = f.Tall >= SightTall && v.Position.Y + FlightSpots.Bottom(d) - terrain >= f.Tall + TallOver - TallNear;
        // A wedge's follower trusts its leader's sight (the leader sees for them all, as wide as they fly): alone on its flank,
        // where the scene is built later, it fell to a crawl by itself, dropped far behind and raced back, again and again.
        if (!over && f.Slot is null && !route.Steering)
        {
            // Down at once, up only gently: the scene's edge comes and goes tile by tile, and its speed went with it.
            float sight = Sight(world, system, physics, v, way);
            f.SightCap = sight < f.SightCap ? sight : MathF.Min(sight, MathF.Max(f.SightCap, v.GroundSpeed) + SightEase * dt);
            speed = MathF.Min(speed, f.SightCap);
        }
        else f.SightCap = float.MaxValue;

        // The long look: flown by hand along its nose's way, else as far as its goal.
        floor = MathF.Max(floor, Ahead(world, system, v, f, far > 1 ? to / far : way, route.Steering ? FarLook : far, climb));

        // The ceiling: up at once to what the ground and the things ahead ask, down only slowly as it flies on, so a forest or a
        // range of hills is flown over at one height, and a valley behind a mountain is come down into gently.
        float moved = v.GroundSpeed * dt;
        f.Hold = floor >= f.Hold ? floor : MathF.Max(floor, f.Hold - HoldFall * moved);
        f.Tall = MathF.Max(0, f.Tall - HoldFall * moved);

        (f.AskedChange, f.AskedSpeed) = (f.AskedChange + MathF.Abs(speed - f.AskedSpeed), speed);
        var (off, rate) = Wander(world, v, f, dt);
        // An airship only bobs: asked to wander over the ground too, its propeller ran up and down with every wave.
        f.Velocity = way * speed + (flight.Gas is null ? Flat(rate) : Vector2.Zero) + around;
        f.Rise = Rise(v, f.Hold + off.Y);

        // An airship makes no way sideways: its nose goes wherever it is to go (round a thing, to its place in a wedge).
        if (flight.Gas is not null && f.Velocity.Length() > NoseSpeed) f.Yaw = MathF.Atan2(f.Velocity.X, f.Velocity.Y);
    }

    /// <summary>
    /// The course <see cref="Cruise"/> flies it on by hand to <paramref name="goal"/> (<see cref="VehicleSnapshot.Course"/>): its nose turned to the
    /// point, or drifting to a near one, which an airship can't.
    /// </summary>
    internal static SteeredCourse? Course(Vehicle v, FlightState f, Vector3 goal)
    {
        var to = Flat(goal - v.Position);
        float far = to.Length(), power = Power(far);
        if (f.Slot is not null || power <= 0) return null;

        var way = to / far;
        return new SteeredCourse(far > NoseReach || v.Definition.Flight!.Gas is not null ? Heading(v) : way, way) { Power = power };
    }

    /// <summary>
    /// How hard it is flown by hand with the point <paramref name="far"/> off its middle, as a share of what it makes:
    /// <see cref="VehicleDriver"/>'s rule, on a scale of its own (<see cref="ManualFull"/>).
    /// </summary>
    static float Power(float far) => far < ManualNear ? 0 : MathF.Min(1, far / ManualFull);

    /// <summary>
    /// The player's hand lets go of it: it stops (<see cref="VehicleRoute.Stopping"/>), and only then hovers over its place or looks for a spot to
    /// land on. Sent straight to where it was reckoned to stop, it braked hard at first and then crept on there.
    /// </summary>
    static void LetGo(Vehicle v, FlightState f)
    {
        Arrive(v, f, Stops(v));
        v.Route.Stopping = true;
    }

    /// <summary>
    /// The leg ends at <paramref name="at"/>: it hovers there, and in <see cref="FlightMode.Land"/> looks for a spot to land on.
    /// </summary>
    static void Arrive(Vehicle v, FlightState f, Vector3 at)
    {
        v.Route.Arrive(v);
        // The spot it picked on its way in stays its spot.
        (f.Target, f.Station, f.Phase, f.Yaw) = (null, at, FlightPhase.Hover, v.Yaw);
        f.Landing = f.Mode == FlightMode.Land;
        if (!f.Landing) f.Spot = null;
        if (f.Spot is null) (f.SpotClock, f.SpotTries) = (0, 0);
    }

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
            f.Station = Stops(v);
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
        var (floor, _, _) = Level(world, system, physics, v, moving ? Vector2.Normalize(to) : Heading(v), ClimbRate(v), means: moving ? HoldSpeed : 0);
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

        int standing = v.Wheels.Count(w => w.Grounded);
        f.Down = standing > 0 ? f.Down + 1 : 0;
        if (standing > 0) (f.Velocity, f.Rise) = (Vector2.Zero, -flight.SinkRate);
        if (f.Down < DownTicks || standing < v.Wheels.Length - 1 && f.Down < SettleTicks) return;

        (f.Phase, f.Landing, f.Spot, f.LandAsked, f.Target) = (FlightPhase.Parked, false, null, false, null);
        if (v.Route.Goal is not null) v.Route.Arrive(v);
    }

    /// <summary>
    /// The share of its engine's power a broken one loses a second in the air, the share under which its pilot loses it (it falls),
    /// how far ahead its pilot counts on the power (seconds), and the fastest it comes down on purpose (times its descent rate).
    /// </summary>
    internal const float PowerLoss = 0.1f, PowerLeast = 0.3f;
    const float PowerAhead = 2, EmergencySink = 3;

    /// <summary>
    /// An emergency landing: broken or out of fuel in the air, the pilot heads for where its way
    /// over the ground can be stopped, whatever lies there, and comes down at once: fast while the lift it will still have near the
    /// ground can brake that, else with all the lift there is. On its wheels the flight has ended.
    /// </summary>
    static void Emergency(World world, Vehicle v, FlightState f)
    {
        var flight = v.Definition.Flight!;
        if (f.Phase != FlightPhase.Emergency)
        {
            (f.Phase, f.Landing, f.Spot, f.LandAsked, f.Target, f.Down) = (FlightPhase.Emergency, false, null, false, null, 0);
            (f.DirectSteer, f.DirectYaw, f.DirectLeft) = (Vector3.Zero, null, 0);
            f.Station = Stops(v);
        }

        Hold(v, f, f.Station, Vector3.Zero);
        if (flight.Gas is { } gas)
        {
            // Its gas leaks: down at that pace all the way, a hard landing it stands.
            f.Rise = -gas.LeakSink;
            Touch(v, f, DownTicks);
            return;
        }

        float spare = flight.Thrust(v.Definition.Power.Watts * MathF.Max(0, f.Power - PowerLoss * PowerAhead)) / v.Mass - VehiclePhysics.Gravity;
        float sink;
        if (spare > 0) sink = flight.TouchRate + MathF.Sqrt(2 * BrakeShare * spare * MathF.Max(0, f.Above - TouchHeight));
        else
        {
            // Too little lift to hold it by then: it will sink at the rate at which the air through its rotor makes up the rest
            // (FlightDynamics), faster by the second. So down at that rate now: the sooner it is down, the slower it lands.
            // (Diving faster than that while high was tried: it hit before the air had slowed it.)
            float settles = FlightDynamics.FallSink * MathF.Sqrt(-spare / VehiclePhysics.Gravity);
            sink = MathF.Max(flight.TouchRate, settles);
        }

        f.Rise = -MathF.Min(sink, EmergencySink * MathF.Max(flight.SinkRate, flight.DescentRate));
        Touch(v, f, DownTicks);
    }

    /// <summary>
    /// How long it waits before it starts down when others come down by it (seconds, by its id).
    /// </summary>
    static float Wait(Vehicle v) => DescendWait * (v.Id.Value * 0.3819f % 1);

    /// <summary>
    /// Asks for the velocity that brings it over <paramref name="over"/> (moved by <paramref name="off"/>, its wandering) and stops it
    /// there.
    /// </summary>
    static void Hold(Vehicle v, FlightState f, Vector3 over, Vector3 off)
    {
        if (v.Definition.Flight!.Gas is not null) off = Vector3.Zero;
        var to = Flat(over + off - v.Position);
        float far = to.Length();
        float speed = MathF.Min(MathF.Min(far * HoldGain, HoldSpeed), MathF.Sqrt(2 * Braking(v) * far));
        f.Velocity = far > 1e-3f ? to / far * speed : Vector2.Zero;

        // An airship gets there along its nose only: off the point, it turns its nose to it, or its tail when that is the nearer turn.
        if (v.Definition.Flight!.Gas is null || far < NoseFar) return;

        float toward = MathF.Atan2(to.X, to.Y);
        f.Yaw = MathF.Cos(toward - v.Yaw) >= 0 ? toward : toward + MathF.PI;
    }

    /// <summary>
    /// The rise that brings its origin to <paramref name="height"/>: no faster up than it climbs, nor down than its sink rate.
    /// </summary>
    static float Rise(Vehicle v, float height)
    {
        v.Flight!.Asked = height;
        return Math.Clamp(height - v.Position.Y, -v.Definition.Flight!.SinkRate, ClimbRate(v));
    }

    /// <summary>
    /// How fast it climbs as loaded (units per second; a little at least, so one at its limit still gets over the ground).
    /// </summary>
    static float ClimbRate(Vehicle v) => MathF.Max(v.Definition.Flight!.LeastClimbRate, v.Definition.Flight!.Climb(v.Definition.Power.Watts, v.Mass));

    /// <summary>
    /// The height its origin needs over the ground it is over and has ahead along <paramref name="way"/> (<see cref="LookSeconds"/> of
    /// its speed, under the middle and both edges of its rotor's sweep): its cruise height over the ground or the water, its clearance
    /// over what stands there; and the fastest it may go to be clear of each point (its clearance over the ground, half of it over what
    /// stands there) by the time its rotor is over it, climbing at <paramref name="climb"/>. <paramref name="tacticHeight"/> stands for its cruise
    /// height when given (the combat AI's, <see cref="FlightTactic"/>), <paramref name="means"/> for the speed it means to go at (null: all it
    /// may).
    /// </summary>
    internal static (float Floor, float Limit, Vector2 Around) Level(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, Vector2 way,
        float climb, float? tacticHeight = null, float? means = null)
    {
        var flight = v.Definition.Flight!;
        var f = v.Flight!;
        float cruise = tacticHeight ?? v.CruiseHeight, clearance = flight.Clearance;
        float bottom = FlightSpots.Bottom(v.Definition), radius = flight.Sweep;
        // As far as it flies in a few seconds, and as far as it takes it to stop.
        // For the speed it means to fly, not the one it has: looking only as far as its speed took it, a thing ahead held it
        // back, fell out of its look as it slowed, let it speed up, came into its look again, and so on (its nose up and down,
        // up and down) until it had climbed enough.
        float speed = MathF.Max(v.GroundSpeed, means ?? MathF.Min(v.Makes, MathF.Min(v.SpeedCap, f.WedgeCap)));
        float far = MathF.Max(2 * radius + speed * LookSeconds, SightFor(v, speed) + radius);
        float lookStep = MathF.Max(LookStep, far / LookMost);
        var at = Flat(v.Position);
        var across = new Vector2(way.Y, -way.X);
        float floor = float.MinValue, limit = float.MaxValue;
        f.TallFloor = float.MinValue;

        // Over a thing's top by its clearance; one that stands as high as it flies asks for more, kept apart (TallFloor): it is
        // gone round, or gone up for well over its top, as the pilot decides.
        float OverTop(float top, float ground)
        {
            f.Tall = MathF.Max(f.Tall, top - ground);
            if (top < v.Position.Y + bottom - TallNear) return top + clearance;

            f.TallFloor = MathF.Max(f.TallFloor, top + TallOver - bottom);
            return float.MinValue;
        }

        // Whether it gets over a point s ahead in time at the speed it has (false: it must slow down, or go round).
        bool Count(float s, float need, float least)
        {
            floor = MathF.Max(floor, need - bottom);
            float lacking = least - bottom - v.Position.Y;
            if (s <= radius || lacking <= 0) return true;

            float fastest = MathF.Max(LeastSpeed, (s - radius) * climb / lacking);
            limit = MathF.Min(limit, fastest);
            return fastest >= v.GroundSpeed;
        }

        // Over the trees along its way (the long look has brought it up there already on a leg).
        for (float s = 0; s <= far + TreesStep; s += TreesStep)
        {
            var p = at + way * s;
            if (FoliagePosts.Scout(p.X, p.Y, world.Tick) && FoliagePosts.Over(p.X, p.Y) is { } trees)
            {
                f.Tall = MathF.Max(f.Tall, trees.Tallest - MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height));
                Count(s - TreesStep, OverTrees(trees, clearance), trees.Tallest + clearance / 2);
            }
        }

        // What the survey has standing on its way, as wide as the ones it leads fly: known long before the scene is built there.
        if (system.Survey is { } survey)
        {
            float wide = radius + f.FlockHalf;
            for (float s = 0; s <= far + FlightSurvey.Cell; s += FlightSurvey.Cell)
            {
                for (int k = -1; k <= 1; k++)
                {
                    var p = at + way * s + across * (wide * k);
                    if (survey.Top(p.X, p.Y, world.Tick) is not { } top) continue;

                    float ground = MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height);
                    if (top > ground + SeenOver) Count(s - FlightSurvey.Cell, OverTop(top, ground), top + clearance / 2);
                }
            }
        }

        // The lines move across the sweep from tick to tick: something thin is met sooner or later, and then kept in mind.
        float shift = (world.Tick * 0.618f + v.Id.Value * 0.37f) % 1;
        for (float s = -radius; s <= far; s += lookStep)
        {
            for (int k = 0; k < LookLines; k++)
            {
                var p = at + way * s + across * (radius * (2 * (k + shift) / LookLines - 1));
                float ground = MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height);
                float need = ground + cruise, least = ground + MathF.Min(cruise, clearance);

                // Another one in the air is no ground to climb over: they keep apart (FlightWedges).
                if (physics.Top(p.X, p.Y, v.Position.Y, v.Id.Value) is { } top
                    && !(top.Vehicle != 0 && system.Find(new VehicleId(top.Vehicle)) is { Flight.Flown: true }))
                {
                    bool tall = top.Vehicle == 0 && top.Y > ground + SeenOver;
                    (need, least) = (MathF.Max(need, tall ? OverTop(top.Y, ground) : top.Y + clearance), MathF.Max(least, top.Y + clearance / 2));
                    if (tall) See(f, new Vector3(p.X, top.Y, p.Y), world.Tick);
                }

                Count(s, need, least);
            }
        }

        // Straight ahead at its rotor's and its skids' heights: what stands tall and thin (a spire, a mast, a trunk) is met by a
        // look along its way long before one straight down happens on it.
        for (int k = 0; k < LookLines; k++)
        {
            float beside = radius * (2 * (k + shift) / LookLines - 1), height = (k & 1) == 0 ? flight.Hub.Y : bottom + SkidHeight;
            var from = v.Position + new Vector3(across.X, 0, across.Y) * beside + Vector3.UnitY * height;
            if (physics.Raycast(from, new Vector3(way.X, 0, way.Y), far, v.Id.Value) is not { } met) continue;
            if (system.Find(met.Vehicle) is { Flight.Flown: true }) continue;

            var p = Flat(from) + way * (met.Distance + 2);
            float ground = MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height);
            float top = MathF.Max(from.Y, physics.Top(p.X, p.Y, v.Position.Y, v.Id.Value)?.Y ?? from.Y);
            if (top - ground <= SeenOver) continue;   // the ground itself rising: the looks down have it

            if (met.Vehicle.IsNone) f.Tall = MathF.Max(f.Tall, top - ground);
            See(f, new Vector3(p.X, top, p.Y), world.Tick);
        }

        f.Seen.RemoveAll(seen => world.Tick - seen.Tick > SeenTicks || Vector2.Dot(Flat(seen.Top) - at, Flat(v.Velocity)) < 0
            && Vector2.Distance(Flat(seen.Top), at) > radius + SeenBehind);
        // What it has in mind: over each, and round one it does not get over in time (to the side it is nearer to pass on).
        float aside = 0;
        foreach (var (seen, _) in f.Seen)
        {
            var off = Flat(seen) - at;
            float s = Vector2.Dot(off, way), beside = Vector2.Dot(off, across);
            if (s < -radius || s > far) continue;

            if (MathF.Abs(beside) <= radius + SeenSide)
            {
                bool high = seen.Y >= v.Position.Y + bottom - TallNear;
                if (high) f.TallFloor = MathF.Max(f.TallFloor, seen.Y + TallOver - bottom);
                if (Count(s, high ? float.MinValue : seen.Y + clearance, seen.Y + clearance / 2)) continue;
            }
            else if (MathF.Abs(beside) > radius + AroundSide || seen.Y + clearance / 2 - bottom <= v.Position.Y) continue;

            float side = MathF.Abs(beside) > 1 ? -MathF.Sign(beside) : (v.Id.Value & 1) == 0 ? 1 : -1;
            aside += side * (1 - MathF.Max(0, s) / far);
        }

        var around = across * (Math.Clamp(aside, -1, 1) * (AroundShare * v.GroundSpeed + AroundSpeed));
        return (floor, limit, around);
    }

    /// <summary>
    /// Keeps in mind that something's top stands at <paramref name="top"/> (one met again there only gets the new tick).
    /// </summary>
    static void See(FlightState f, Vector3 top, long tick)
    {
        for (int i = 0; i < f.Seen.Count; i++)
        {
            if (Vector2.Distance(Flat(f.Seen[i].Top), Flat(top)) > SeenSame) continue;

            f.Seen[i] = (top with { Y = MathF.Max(top.Y, f.Seen[i].Top.Y) }, tick);
            return;
        }

        if (f.Seen.Count >= SeenMost) f.Seen.RemoveAt(0);
        f.Seen.Add((top, tick));
        if (RouteTrace.On)
            RouteTrace.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"flight-seen tick {tick} at=({top.X:0},{top.Y:0},{top.Z:0})"));
    }

    /// <summary>
    /// Held by something in the air: asking for speed and making none for <see cref="HeldSeconds"/>, its
    /// order ends (a wedge's stops for it, <see cref="FlightWedges"/>; alone, the player is told), it stays there and rises over what
    /// holds it.
    /// </summary>
    static void Held(World world, VehicleSystem system, Vehicle v, FlightState f, float dt)
    {
        // Not while another one holds it off (they sort that out between them).
        bool held = f.Phase is FlightPhase.Cruise or FlightPhase.Hover && !v.Held && f.Avoid == Vector2.Zero
            && f.Velocity.Length() > HeldAsk && v.GroundSpeed < HeldSpeed;
        f.StuckFor = held ? f.StuckFor + dt : 0;
        if (f.StuckFor < HeldSeconds) return;

        var flight = v.Definition.Flight!;
        f.StuckFor = 0;
        See(f, v.Position + new Vector3(MathF.Sin(v.Yaw), 0, MathF.Cos(v.Yaw)) * (flight.Sweep / 2) + Vector3.UnitY * (flight.Hub.Y + HeldOver), world.Tick);
        if (v.Route.Goal is null && !f.Landing) return;

        bool alone = system.Wedges.Of(v) is null;
        f.Stuck = true;
        v.Route.Set(null);
        (f.Target, f.Landing, f.Spot, f.Phase, f.Station, f.Yaw) = (null, false, null, FlightPhase.Hover, v.Position, v.Yaw);
        if (alone)
        {
            Tell(world, v, system.Halt(world, v, "stuck") ? Texts.Tr("The convoy stopped: {1} got stuck.", VehicleSystem.Who(world, v))
                : Texts.Tr("{1} got stuck and stopped.", VehicleSystem.Who(world, v)));
        }
    }

    /// <summary>
    /// Bends: the bends it tries, nearest its way first (radians), the share of the speed it wants that
    /// its way must allow to need none and that a bend must allow to be taken, and how far apart along a bend the ground and what
    /// it has in mind are counted (units).
    /// </summary>
    static readonly float[] Bends = [0.25f, 0.5f, 0.75f];
    /// <summary>
    /// What held the last bend tried down, for the trace: the ground (g), trees (t), something in mind ahead (s) or beside and
    /// behind (b), nothing (-). The simulation's thread only.
    /// </summary>
    static char s_blocked;
    const float BendNeeds = 0.8f, BendGives = 0.9f, BendStep = 100;
    /// <summary>
    /// How many things bent round lately make a forest (it goes up instead), and the units flown that forget one.
    /// </summary>
    const float DodgeMost = 2, DodgeForget = 15000;

    /// <summary>
    /// The way it bends to this tick, or null to keep <paramref name="way"/>: none while its own way allows most of
    /// <paramref name="wanted"/> (<paramref name="limit"/>, from the look along it); else the smallest bend, on the side it bends
    /// already or else either, along which the ground, the trees and what it has in mind let it fly (<see cref="Free"/>). None
    /// lets it by: it slows down and climbs as before.
    /// </summary>
    static Vector2? Bend(World world, Vehicle v, FlightState f, Vector2 way, float climb, float wanted, bool pressed)
    {
        if (!pressed || f.Dodges > DodgeMost)
        {
            f.Dodge = 0;
            return null;
        }

        string tried = "";
        foreach (float bend in Bends)
        {
            foreach (float side in (ReadOnlySpan<float>)[1, -1])
            {
                if (f.Dodge != 0 && MathF.Sign(f.Dodge) != side) continue;

                (float sin, float cos) = MathF.SinCos(bend * side);
                var bent = new Vector2(way.X * cos - way.Y * sin, way.X * sin + way.Y * cos);
                float free = Free(world, v, f, bent, climb);
                if (RouteTrace.On) tried += string.Create(System.Globalization.CultureInfo.InvariantCulture, $" {bend * side:0.00}:{MathF.Min(free, 999):0}{s_blocked}");
                if (free < BendGives * wanted) continue;

                if (f.Dodge == 0) f.Dodges++;
                f.Dodge = bend * side;
                return bent;
            }
        }

        if (RouteTrace.On && world.Tick % TraceTicks == 0)
        {
            RouteTrace.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"flight-bend {v.Definition.Id}#{v.Id.Value} tick {world.Tick} wants={wanted:0} none free:{tried}"));
        }

        f.Dodge = 0;
        return null;
    }

    /// <summary>
    /// The fastest it may fly along <paramref name="way"/> by what it knows without looking: the ground, the trees and what it
    /// has in mind, each as <see cref="Level"/> counts it (a look along that way follows once it is taken).
    /// </summary>
    static float Free(World world, Vehicle v, FlightState f, Vector2 way, float climb)
    {
        s_blocked = '-';
        var flight = v.Definition.Flight!;
        float clearance = flight.Clearance, bottom = FlightSpots.Bottom(v.Definition), radius = flight.Sweep;
        float far = MathF.Max(2 * radius + v.GroundSpeed * LookSeconds, SightFor(v, v.GroundSpeed) + radius), fastest = float.MaxValue;
        var at = Flat(v.Position);
        var across = new Vector2(way.Y, -way.X);

        // A wedge's leader bends for all it leads: as wide as they fly. Not from as far back as they fly: what stands beside the
        // ones behind it (the wall they took off by) barred every bend.
        float half = radius + f.FlockHalf;

        void Count(float s, float least, char what)
        {
            float lacking = least - bottom - v.Position.Y;
            if (lacking <= 0) return;

            float allowed = MathF.Max(LeastSpeed, MathF.Max(s - radius, 1) * climb / lacking);
            if (allowed < fastest) (fastest, s_blocked) = (allowed, what);
        }

        for (float s = radius; s <= far; s += BendStep)
        {
            for (int k = -2; k <= 2; k++)
            {
                var p = at + way * s + across * (half * k / 2);
                Count(s, MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height) + MathF.Min(v.CruiseHeight, clearance), 'g');
            }

            var middle = at + way * s;
            if (FoliagePosts.Over(middle.X, middle.Y) is { } trees) Count(s, trees.Tallest + clearance / 2, 't');
        }

        foreach (var one in f.Flock is { } flock ? flock.Append(v) : [v])
        {
            foreach (var (seen, _) in one.Flight!.Seen)
            {
                var off = Flat(seen) - at;
                float s = Vector2.Dot(off, way);
                if (s >= -radius && s <= far && MathF.Abs(Vector2.Dot(off, across)) <= half + SeenSide) Count(s, seen.Y + clearance / 2, s < radius ? 'b' : 's');
            }
        }

        return fastest;
    }

    /// <summary>
    /// How hard it brakes at its full lean (units per second squared), and how far ahead the scene must be built for it to fly at
    /// <paramref name="speed"/>: the way it takes to stop, its rotor and <see cref="SightRoom"/>.
    /// </summary>
    static float FullBrake(Vehicle v) => v.Definition.Flight is { Gas: { } gas } flight
        ? GasBrake(v, flight, gas)
        : VehiclePhysics.Gravity * MathF.Tan(v.Definition.Flight!.MaxTilt);

    /// <summary>
    /// The speeds (from standing to its top speed) an airship's brake is looked at, for the least of it.
    /// </summary>
    const int GasBrakeSpeeds = 16;

    /// <summary>
    /// An airship's full brake from way ahead: its propeller astern (<see cref="GasLift.Astern"/> of its push, which falls with the speed
    /// as its power runs out) and the air's drag, at the speed where the two give the least.
    /// </summary>
    static float GasBrake(Vehicle v, FlightDefinition flight, GasLift gas)
    {
        var d = v.Definition;
        float least = float.MaxValue;
        for (int k = 0; k <= GasBrakeSpeeds; k++)
        {
            float speed = d.TopSpeed * k / GasBrakeSpeeds;
            least = MathF.Min(least, gas.Astern * flight.Push(d.Power.Watts, speed) + d.Drag * speed * speed);
        }

        return least / v.Mass;
    }

    /// <summary>
    /// The deceleration its pilot plans its stops with (units per second squared): <see cref="BrakeLean"/> of its full brake.
    /// </summary>
    static float Braking(Vehicle v) => BrakeLean * FullBrake(v);

    /// <summary>
    /// The fastest it may fly with <paramref name="far"/> units left to stop in on its <see cref="Braking"/>, less what its controls lag
    /// behind a steady brake (<see cref="FlightDynamics.VelocityGain"/>): asked for the bare speed of the stop, it overshot by that lag's way.
    /// </summary>
    static float StopSpeed(Vehicle v, float far)
    {
        float brake = Braking(v);
        return MathF.Max(0, MathF.Sqrt(2 * brake * far) - brake / FlightDynamics.VelocityGain);
    }

    /// <summary>
    /// Where it comes to a stop from its way now on its <see cref="Braking"/>.
    /// </summary>
    static Vector3 Stops(Vehicle v)
    {
        float brake = Braking(v);
        if (!(brake > 0)) return v.Position;

        var flat = Flat(v.Velocity);
        var stop = flat * (flat.Length() / (2 * brake));
        return v.Position + new Vector3(stop.X, 0, stop.Y);
    }

    internal static float SightFor(Vehicle v, float speed) =>
        speed * speed / (2 * FullBrake(v)) + v.Definition.Flight!.Sweep + SightRoom;

    /// <summary>
    /// The fastest it may fly along <paramref name="way"/> for what it sees: what stands tall on its way (a wall, a tower, trees
    /// with bodies of their own) is in the scene only where the scene is built, so it keeps to the speed it stops from within the
    /// built scene (<see cref="SightLeast"/> at least: it creeps on, and the scene is built round it).
    /// </summary>
    static float Sight(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, Vector2 way)
    {
        var flight = v.Definition.Flight!;
        float most = SightFor(v, MathF.Max(v.Definition.TopSpeed, v.Makes)), sure = 0;
        var step = new Vector3(way.X, 0, way.Y);
        float wide = flight.Sweep + v.Flight!.FlockHalf;
        var across = new Vector3(way.Y, 0, -way.X) * wide;

        // Seen: the scene built there, or the survey knowing what stands there (its middle and both edges).
        bool Seen(Vector3 p) => physics.Tiles.Covered(p, wide) || system.Survey is { } survey && survey.Top(p.X, p.Z, world.Tick) is not null
            && survey.Top(p.X + across.X, p.Z + across.Z, world.Tick) is not null && survey.Top(p.X - across.X, p.Z - across.Z, world.Tick) is not null;

        while (sure < most && Seen(v.Position + step * (sure + SightStep))) sure += SightStep;
        if (sure >= most) return float.MaxValue;

        return MathF.Max(SightLeast, MathF.Sqrt(2 * FullBrake(v) * MathF.Max(0, sure - flight.Sweep - SightRoom)));
    }

    /// <summary>
    /// The long look: how far along its leg (units), how far apart the points and how far to each side
    /// (units), every how many ticks, the share of its climb it counts on, and the least speed it counts with as a share of its top
    /// speed.
    /// </summary>
    const float FarLook = 40000, FarStep = 150, FarSide = 120, FarClimb = 0.6f, FarSpeed = 0.7f;
    const int FarEvery = 10;

    /// <summary>
    /// The height its origin needs now for the ground on its leg as far as <paramref name="reach"/> along <paramref name="way"/>
    /// (<see cref="FarLook"/> at most): for each point ahead, its cruise height over the terrain or the water there, less what it
    /// climbs on the way at <see cref="FarClimb"/> of <paramref name="climb"/>; the most of them. So it starts up early for a
    /// mountain, at an easy climb that costs it little speed, and does not sink into a valley with higher ground behind it. From
    /// the terrain alone (what stands on it is the near look's), taken every <see cref="FarEvery"/> ticks.
    /// </summary>
    static float Ahead(World world, VehicleSystem system, Vehicle v, FlightState f, Vector2 way, float reach, float climb)
    {
        if (f.Far != float.MinValue && (world.Tick + v.Id.Value) % FarEvery != 0) return f.Far;

        var flight = v.Definition.Flight!;
        float speed = MathF.Max(v.GroundSpeed, FarSpeed * MathF.Min(v.Makes, v.SpeedCap));
        float slope = FarClimb * climb / MathF.Max(speed, 1), bottom = FlightSpots.Bottom(v.Definition);
        var at = Flat(v.Position);
        var side = new Vector2(way.Y, -way.X) * FarSide;
        float need = float.MinValue;
        for (float s = FarStep; s <= MathF.Min(reach, FarLook); s += FarStep)
        {
            for (int k = -1; k <= 1; k++)
            {
                var p = at + way * s + side * k;
                float ground = MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height);
                need = MathF.Max(need, ground + v.CruiseHeight - bottom - s * slope);
            }
        }

        // What the survey has standing on its leg, as wide as the ones it leads fly: a thing as high as it flies (or higher) it is
        // well over before it is there, at an easy climb, as for a mountain.
        if (system.Survey is { } survey)
        {
            float wide = flight.Sweep + f.FlockHalf;
            for (float s = 0; s <= MathF.Min(reach, SurveyLook); s += FlightSurvey.Cell)
            {
                for (int k = -1; k <= 1; k++)
                {
                    var p = at + way * s + new Vector2(way.Y, -way.X) * (wide * k);
                    if (survey.Top(p.X, p.Y, world.Tick) is not { } top) continue;

                    float ground = MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height);
                    if (top <= ground + SeenOver) continue;

                    f.Tall = MathF.Max(f.Tall, top - ground);
                    float over = top >= v.Position.Y + bottom - TallNear ? TallOver : flight.Clearance;
                    need = MathF.Max(need, top + over - bottom - s * slope);
                }
            }
        }

        // The trees on its leg: up over them before it is there.
        for (float s = 0; s <= MathF.Min(reach, TreesLook); s += TreesStep)
        {
            var p = at + way * s;
            if (FoliagePosts.Scout(p.X, p.Y, world.Tick) && FoliagePosts.Over(p.X, p.Y) is { } trees)
            {
                f.Tall = MathF.Max(f.Tall, trees.Tallest - MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height));
                need = MathF.Max(need, OverTrees(trees, flight.Clearance) - bottom - s * slope);
            }
        }

        return f.Far = need;
    }

    /// <summary>
    /// The height it keeps over <paramref name="trees"/>: <see cref="TreesOver"/> over their mean, its clearance over the tallest.
    /// </summary>
    static float OverTrees((float Mean, float Tallest) trees, float clearance) => MathF.Max(trees.Mean + TreesOver, trees.Tallest + clearance);

    /// <summary>
    /// How far off its line it wanders now and how fast that moves: two slow waves each way of its own phases,
    /// <see cref="FlightDefinition.Wander"/> at most, less near the ground.
    /// </summary>
    static (Vector3 Off, Vector3 Rate) Wander(World world, Vehicle v, FlightState f, float dt)
    {
        float size = v.Definition.Flight!.Wander * (1 - Math.Clamp(v.Definition.Flight.Steadiness, 0, 1))
            * Math.Clamp((f.Above - WanderFrom) / (WanderFull - WanderFrom), 0, 1);
        if (size <= 0) return (Vector3.Zero, Vector3.Zero);

        float t = world.Tick * world.TickSeconds, phase = v.Id.Value * 1.618f;
        var now = Sway(t, phase) * size;
        return (now, (Sway(t + dt, phase) * size - now) / dt);
    }

    /// <summary>
    /// The waves at <paramref name="t"/> seconds, each axis within 1 (the height's within 0.7).
    /// </summary>
    static Vector3 Sway(float t, float phase) => new(
        0.6f * MathF.Sin(MathF.Tau * t / 5.3f + phase) + 0.4f * MathF.Sin(MathF.Tau * t / 8.9f + 2.1f * phase),
        0.7f * (0.6f * MathF.Sin(MathF.Tau * t / 4.1f + 2.9f * phase) + 0.4f * MathF.Sin(MathF.Tau * t / 7.3f + 1.7f * phase)),
        0.6f * MathF.Sin(MathF.Tau * t / 6.1f + 1.3f * phase) + 0.4f * MathF.Sin(MathF.Tau * t / 9.7f + 0.7f * phase));

    /// <summary>
    /// Tells the player, when its pilot is the player's.
    /// </summary>
    static void Tell(World world, Vehicle v, string text)
    {
        if (world.Characters.TryResolveNext(v.Driver, out int slot) && world.Characters.Cold(slot) is { IsPlayer: true }) world.Post(text);
    }

    static Vector2 Heading(Vehicle v) => new(MathF.Sin(v.Yaw), MathF.Cos(v.Yaw));

    static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
