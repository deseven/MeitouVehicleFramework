using System.Numerics;
using Meitou.Data.World;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How a pilot flies an air vehicle, each tick: sent somewhere, it runs its rotor up, rises straight up, flies
/// straight there at its cruise height over the ground and clear of what stands on it ahead (<see cref="FlightSight"/>), slowing where it
/// cannot climb in time, and at the end hovers or, in <see cref="FlightMode.Land"/>, finds the nearest spot that takes it
/// (<see cref="FlightSpots"/>), moves over it and comes straight down slowly until its wheels stand (a curved landing approach was tried and
/// looked erratic). A held button's orders are flown
/// straight at, by hand. Without a pilot or broken it falls. One lifted by gas (<see cref="GasLift"/>) is flown the same way, its
/// nose always toward where it goes; without a pilot it hangs adrift, broken it sinks, and only destroyed it falls. What it asks of
/// the body is in its <see cref="FlightState"/>.
/// <para>
/// Here: the tick (<see cref="Fly"/>), its orders' begin and end, and what every phase asks with (<see cref="Hold"/>, <see cref="Rise"/>). The
/// phases are in the other files: <c>.TakeOff</c>, <c>.Cruise</c> (<c>.Tactical</c> for the combat AI, <c>.Direct</c> for the player's hand),
/// <c>.Landing</c> (the hover with it) and <c>.Failing</c>.
/// </para>
/// </summary>
internal static partial class FlightPilot
{
    /// <summary>
    /// An airship holding over a point: how far off it (units) it turns its nose or its tail to it, and the speed asked (units per
    /// second) from which its nose follows the way asked on a leg.
    /// </summary>
    const float NoseFar = 15, NoseSpeed = 10;
    /// <summary>
    /// Holding over a point: the speed per unit off it (per second) and the most (units per second).
    /// </summary>
    const float HoldGain = 0.8f, HoldSpeed = 60;
    /// <summary>
    /// Held by something (a tree it flew into): the speed it asks for at least and the speed it makes at most (units per second) for
    /// <see cref="HeldSeconds"/> before its order ends, and how far over its rotor it then takes what holds it to reach (units).
    /// </summary>
    const float HeldAsk = 40, HeldSpeed = 8, HeldSeconds = 4, HeldOver = 60;
    /// <summary>
    /// Let go by the player's hand (<see cref="LetGo"/>), it counts as stopped below this (units per second).
    /// </summary>
    const float StoppedSpeed = 10;
    /// <summary>
    /// The height from which it wanders in full, and under which not at all (units over what lies under it).
    /// </summary>
    const float WanderFrom = 20, WanderFull = 100;
    /// <summary>
    /// The ticks between two lines of the route trace.
    /// </summary>
    internal const int TraceTicks = 10;
    /// <summary>
    /// The lift an unflown but turning rotor gives as a share of its speed, and how many spool times a rotor takes to run down, and a falling
    /// one's (the air keeps it turning).
    /// </summary>
    const float RotorIdleLift = 0.3f, SpoolDown = 2, FallSpool = 4;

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
                if (f.DirectLeft == 0) f.LetGoOfDirect();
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
            f.LetGoOfDirect();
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
        (f.Phase, f.Station, f.Yaw) = (FlightPhase.Hover, FlightBrakes.Stops(v), v.Yaw);
    }

    /// <summary>
    /// The player's hand lets go of it: it stops (<see cref="VehicleRoute.Stopping"/>), and only then hovers over its place or looks for a spot to
    /// land on. Sent straight to where it was reckoned to stop, it braked hard at first and then crept on there.
    /// </summary>
    static void LetGo(Vehicle v, FlightState f)
    {
        Arrive(v, f, FlightBrakes.Stops(v));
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
        FlightSight.See(f, v.Position + new Vector3(MathF.Sin(v.Yaw), 0, MathF.Cos(v.Yaw)) * (flight.Sweep / 2) + Vector3.UnitY * (flight.Hub.Y + HeldOver), world.Tick);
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
    /// Asks for the velocity that brings it over <paramref name="over"/> (moved by <paramref name="off"/>, its wandering) and stops it
    /// there.
    /// </summary>
    static void Hold(Vehicle v, FlightState f, Vector3 over, Vector3 off)
    {
        if (v.Definition.Flight!.Gas is not null) off = Vector3.Zero;
        var to = Flat(over + off - v.Position);
        float far = to.Length();
        float speed = MathF.Min(MathF.Min(far * HoldGain, HoldSpeed), MathF.Sqrt(2 * FlightBrakes.Braking(v) * far));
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

    /// <summary>
    /// A line of the route trace: where it is, how it moves and what its pilot asks.
    /// </summary>
    static void Trace(World world, Vehicle v, FlightState f)
    {
        var up = Vector3.Transform(Vector3.UnitY, v.Rotation);
        var c = System.Globalization.CultureInfo.InvariantCulture;
        float ground = MathF.Max(world.Walkability.TerrainHeight(v.Position.X, v.Position.Z), WorldWater.Height);
        string trees = FoliagePosts.Over(v.Definition, v.Position.X, v.Position.Z) is { } over ? string.Create(c, $" trees={over.Mean:0}/{over.Tallest:0}") : "";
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

    static Vector2 Heading(Vehicle v) => new(MathF.Sin(v.Yaw), MathF.Cos(v.Yaw));
}
