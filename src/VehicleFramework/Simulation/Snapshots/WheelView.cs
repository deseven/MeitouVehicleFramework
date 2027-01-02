using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A wheel's tyre at its last step, for the <c>vehicle wheels</c> diagnostics (world units: forces in kg units/s², speeds in units/s): the load
/// on it, the most its grip holds, the drive its engine share asked, the push it gave along and across the wheel, and the ground's speed under it
/// along and across.
/// </summary>
public readonly record struct WheelForces(float Load, float Limit, float Drive, float Along, float Across, float Forward, float Sideways);

/// <summary>
/// A wheel as drawn: its steering turn (radians, positive toward the vehicle's +x), its roll about its axle (radians) and how far its centre sits
/// below its mount (units).
/// </summary>
public readonly record struct WheelView(float Steer, float Spin, float Drop)
{
    public bool Grounded { get; init; }
    /// <summary>
    /// Whether its drive asks for more than its grip holds (it spins: the host kicks dust under it).
    /// </summary>
    public bool Spinning { get; init; }
    /// <summary>
    /// The ground type it stands on (a vehicle's deck is Metal; meaningless while it is not <see cref="Grounded"/>).
    /// </summary>
    public GroundType Ground { get; init; }
    /// <summary>
    /// Its tyre's forces at its last step (diagnostics; default while it hangs free).
    /// </summary>
    public WheelForces Forces { get; init; }
}

/// <summary>
/// A walker's foot as drawn: its sole's middle (world), its heading, its sole's up and whether it stands on the ground.
/// </summary>
public readonly record struct LegView(Vector3 Foot, float Yaw, Vector3 Normal, bool Planted, Vector3 Bend = default, GroundType Ground = default)
{
    /// <summary>
    /// The way its toes point while the walker is down (world; zero: along its heading).
    /// </summary>
    public Vector3 Toes { get; init; }
}
