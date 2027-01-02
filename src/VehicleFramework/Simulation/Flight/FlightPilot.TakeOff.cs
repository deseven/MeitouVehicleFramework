using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Taking off: the rotor run up on the ground, and straight up until it is high enough to set off.
/// </summary>
internal static partial class FlightPilot
{
    /// <summary>
    /// Taking off: the rise it starts with (units per second), what each unit of height adds, and the share of its cruise height from
    /// which it sets off.
    /// </summary>
    const float LiftOffRise = 12, LiftOffGain = 0.5f, SetOffShare = 0.6f;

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
            f.LetGoOfDirect();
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
        var (floor, _, _) = FlightSight.Level(world, system, physics, v, Heading(v), ClimbRate(v));
        floor = MathF.Max(floor, f.TallFloor);
        f.Rise = MathF.Min(Rise(v, floor), LiftOffRise + MathF.Max(0, f.Above) * LiftOffGain);
        if (f.Above < v.CruiseHeight * SetOffShare && v.Position.Y < floor - v.CruiseHeight * (1 - SetOffShare)) return;

        if (v.Route.Goal is null) f.Station = v.Position;
        f.Phase = v.Route.Goal is null ? FlightPhase.Hover : FlightPhase.Cruise;
    }
}
