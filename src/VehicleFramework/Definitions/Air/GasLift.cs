namespace VehicleFramework.Vehicles;

/// <summary>
/// Gas that lifts an air vehicle in place of a rotor: an airship. It carries <see cref="Lift"/> whatever its engine does, stays
/// level, is pushed along its nose by a propeller (forward and back) and turned by another, and makes no way sideways: its nose
/// leads wherever it goes. With nobody at its controls it hangs where it is; broken, its gas leaks and it sinks; only a destroyed
/// one falls.
/// </summary>
/// <param name="Lift">What the gas carries at most (kg): the vehicle with everything aboard.</param>
public sealed record GasLift(float Lift)
{
    /// <summary>
    /// The lift left over its mass (kg) with which it climbs at <see cref="FlightDefinition.MaxClimb"/>; with less, slower in proportion.
    /// </summary>
    public float Spare { get; init; } = 1000;
    /// <summary>
    /// Half the gas bag's length (units): the circle it sweeps as it turns (<see cref="FlightDefinition.Sweep"/>).
    /// </summary>
    public float Radius { get; init; } = 150;
    /// <summary>
    /// The radius of the propeller that pushes it (units): a larger one pushes harder from rest with the same power.
    /// </summary>
    public float PropellerRadius { get; init; } = 12;
    /// <summary>
    /// The share of its propeller's push it has backwards: backing, and braking from way ahead, for which the propeller is turned
    /// the other way at once (way backwards is braked with the whole push).
    /// </summary>
    public float Astern { get; init; } = 0.6f;
    /// <summary>
    /// How fast a broken one comes down as its gas leaks (units per second), all the way to the ground.
    /// </summary>
    public float LeakSink { get; init; } = 40;
    /// <summary>
    /// How fast the air takes its drift across its length (per second): its long side holds it as a keel does a hull, so it goes
    /// where its nose points and slips out only a little in a turn.
    /// </summary>
    public float Keel { get; init; } = 1;
}
