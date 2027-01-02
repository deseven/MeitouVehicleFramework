using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// In the air with something missing: nobody at the controls of an airship (<see cref="Drift"/>), an engine that fails (<see cref="Emergency"/>), no
/// lift at all (<see cref="Fall"/>).
/// </summary>
internal static partial class FlightPilot
{
    /// <summary>
    /// The speed (units per second) under which a falling one lies still.
    /// </summary>
    const float RestSpeed = 5;
    /// <summary>
    /// The ticks of that after which it has come to rest.
    /// </summary>
    const int RestTicks = 15;
    /// <summary>
    /// The share of its engine's power a broken one loses a second in the air, the share under which its pilot loses it (it falls),
    /// how far ahead its pilot counts on the power (seconds), and the fastest it comes down on purpose (times its descent rate).
    /// </summary>
    internal const float PowerLoss = 0.1f, PowerLeast = 0.3f;
    const float PowerAhead = 2, EmergencySink = 3;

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
            f.EndOrder();
            (f.Phase, f.Down, f.Station) = (FlightPhase.Adrift, 0, v.Position);
            f.LetGoOfDirect();
            if (v.Route.Goal is not null) v.Route.Set(null);
        }

        f.Rise = v.Broken ? -gas.LeakSink : Rise(v, f.Station.Y);
        Touch(v, f, DownTicks);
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
            f.EndOrder();
            (f.Phase, f.Still) = (FlightPhase.Falling, 0);
            f.LetGoOfDirect();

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
    /// An emergency landing: broken or out of fuel in the air, the pilot heads for where its way
    /// over the ground can be stopped, whatever lies there, and comes down at once: fast while the lift it will still have near the
    /// ground can brake that, else with all the lift there is. On its wheels the flight has ended.
    /// </summary>
    static void Emergency(World world, Vehicle v, FlightState f)
    {
        var flight = v.Definition.Flight!;
        if (f.Phase != FlightPhase.Emergency)
        {
            f.EndOrder();
            (f.Phase, f.Down) = (FlightPhase.Emergency, 0);
            f.LetGoOfDirect();
            f.Station = FlightBrakes.Stops(v);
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
}
