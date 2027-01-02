namespace VehicleFramework.Vehicles;

/// <summary>
/// How a vehicle takes its own crashes: the body's average acceleration over 0.1 s that gravity does
/// not explain, in g (the vertical part weighed down), past <see cref="MinG"/> costs it a share of its health, the square of the excess
/// velocity change over <see cref="BreakSpeed"/> (whatever its mass: a heavy vehicle is built to match), once per impact at its peak,
/// and past <see cref="RiderMinG"/> may hurt and knock down those it carries, more often and harder toward <see cref="RiderFullG"/>. A wall at
/// 25 km/h is about 7 g, at 80 km/h about 23 g.
/// </summary>
public sealed record CrashDefinition
{
    /// <summary>
    /// The jolt (g, averaged over 0.1 s) the body takes without harm: braking, cornering, bumps and a 2 m drop stay under it.
    /// </summary>
    public float MinG { get; init; } = 3;
    /// <summary>
    /// How much of the jolt along the body's up counts (the frame, the tyres and the suspension are built for vertical loads: drops and bumps
    /// hurt less than a wall at the same speed).
    /// </summary>
    public float VerticalShare { get; init; } = 0.5f;
    /// <summary>
    /// The excess velocity change (m/s, past <see cref="MinG"/>'s over the window) that breaks it outright: an impact costs
    /// (excess / this)² of the damage that breaks it (<see cref="VehicleDefinition.BrokenAt"/> of its health).
    /// </summary>
    public float BreakSpeed { get; init; } = 10;
    /// <summary>
    /// The jolt (g) from which its riders and deck passengers may be hurt and those standing knocked down.
    /// </summary>
    public float RiderMinG { get; init; } = 5;
    /// <summary>
    /// The jolt (g) at which every rider is hurt and every one standing knocked down.
    /// </summary>
    public float RiderFullG { get; init; } = 20;
    /// <summary>
    /// The blunt damage a rider takes at <see cref="RiderFullG"/>, spread over two body parts (scaled down toward <see cref="RiderMinG"/>, times
    /// a roll of 0.5 to 1.5).
    /// </summary>
    public float RiderBlunt { get; init; } = 80;
    /// <summary>
    /// How long a rider thrown out of an open seat (<see cref="SeatDefinition.Secured"/>) is down (s): its ragdoll tumbles on, then it gets up.
    /// </summary>
    public float ThrownSeconds { get; init; } = 5;
}
