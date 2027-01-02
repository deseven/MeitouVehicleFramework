using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How hard an air vehicle brakes, and the speeds and places that follow from it: for its pilot's stops (<see cref="Braking"/>, a little less than all it
/// has) and for how far it must see (<see cref="FullBrake"/>).
/// </summary>
internal static class FlightBrakes
{
    /// <summary>
    /// The share of its full brake it plans its stops with (<see cref="FullBrake"/> is the whole): a rotor craft pitches back nearly to its
    /// tilt, an airship turns its propeller astern nearly to its push; the rest is for its controls' answer. At half its lean it bled its
    /// speed off long before its goal.
    /// </summary>
    const float BrakeLean = 0.85f;
    /// <summary>
    /// The speeds (from standing to its top speed) an airship's brake is looked at, for the least of it.
    /// </summary>
    const int GasBrakeSpeeds = 16;

    /// <summary>
    /// How hard it brakes at its full lean (units per second squared).
    /// </summary>
    public static float FullBrake(Vehicle v) => v.Definition.Flight is { Gas: { } gas } flight
        ? GasBrake(v, flight, gas)
        : VehiclePhysics.Gravity * MathF.Tan(v.Definition.Flight!.MaxTilt);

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
    public static float Braking(Vehicle v) => BrakeLean * FullBrake(v);

    /// <summary>
    /// The fastest it may fly with <paramref name="far"/> units left to stop in on its <see cref="Braking"/>, less what its controls lag
    /// behind a steady brake (<see cref="FlightDynamics.VelocityGain"/>): asked for the bare speed of the stop, it overshot by that lag's way.
    /// </summary>
    public static float StopSpeed(Vehicle v, float far)
    {
        float brake = Braking(v);
        return MathF.Max(0, MathF.Sqrt(2 * brake * far) - brake / FlightDynamics.VelocityGain);
    }

    /// <summary>
    /// Where it comes to a stop from its way now on its <see cref="Braking"/>.
    /// </summary>
    public static Vector3 Stops(Vehicle v)
    {
        float brake = Braking(v);
        if (!(brake > 0)) return v.Position;

        var flat = Flat(v.Velocity);
        var stop = flat * (flat.Length() / (2 * brake));
        return v.Position + new Vector3(stop.X, 0, stop.Y);
    }
}
