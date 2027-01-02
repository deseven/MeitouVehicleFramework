using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The course of a vehicle under direct control, as its driver takes the point it is steered at (flat unit vectors in the world, X and Z): the way
/// it <paramref name="SetsOff"/> (its nose's, its stern's when it backs, sideways when it slides) and the way it <paramref name="EndsUp"/> going,
/// toward the point. The same where it does not turn.
/// </summary>
public readonly record struct SteeredCourse(Vector2 SetsOff, Vector2 EndsUp)
{
    /// <summary>
    /// How hard it is driven, as a share (0 to 1) of what it makes the way it goes.
    /// </summary>
    public float Power { get; init; } = 1;
}

/// <summary>
/// An air vehicle's flight as published: its mode, its phase, its rotor's speed (0 to 1), the share of its most lift it gives and
/// its height over what lies under it (units).
/// </summary>
public sealed record FlightView(FlightMode Mode, FlightPhase Phase, float Rotor, float Lift, float Above)
{
    /// <summary>
    /// The height over the ground it is set to fly at (units; <see cref="SetFlightHeight"/>).
    /// </summary>
    public float CruiseHeight { get; init; }
    /// <summary>
    /// An airship's propellers, each -1 to 1 of its most: the push along its nose (negative: back) and the turn of its nose.
    /// </summary>
    public float Thrust { get; init; }
    public float Turn { get; init; }
}
