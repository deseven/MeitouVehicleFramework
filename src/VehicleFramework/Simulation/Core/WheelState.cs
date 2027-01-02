using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// One wheel's state between steps.
/// </summary>
internal struct WheelState
{
    /// <summary>
    /// How far the spring is pressed in (units, 0..travel; 0 while the wheel hangs free).
    /// </summary>
    public float Compression;
    /// <summary>
    /// The steering turn (radians, positive to the right).
    /// </summary>
    public float Steer;
    /// <summary>
    /// The roll about its axle (radians, kept within a turn).
    /// </summary>
    public float Spin;
    /// <summary>
    /// How fast it rolls (radians per second): with the ground under it, or spun up by the drive and slowed by the brakes while it hangs free.
    /// </summary>
    public float SpinRate;
    /// <summary>
    /// Whether the wheel stood on something at the last step.
    /// </summary>
    public bool Grounded;
    /// <summary>
    /// Whether its drive asked for more than its grip held at the last step.
    /// </summary>
    public bool Spinning;
    /// <summary>
    /// The ground type it stood on at the last step (a vehicle's deck is Metal; drawn only: the dust it kicks).
    /// </summary>
    public GroundType Ground;
    /// <summary>
    /// Its tyre's forces at the last step (diagnostics; default while it hangs free).
    /// </summary>
    public WheelForces Forces;
}

/// <summary>
/// What the driver wants of the vehicle this tick: the throttle (-1 full reverse .. 1 full ahead), the brake (0..1) and the steering (-1 left .. 1
/// right). A hull's steering is the turn rate it asks (0: hold the heading, <see cref="HullDynamics"/>), and its <paramref name="Side"/> (-1 .. 1)
/// the share of its thrusters' side force toward its +x (none without thrusters); every other vehicle ignores the side. A hull's
/// <paramref name="Slide"/> leaves its heading to its driver (<see cref="VehicleRoute.Heading"/>): its thrusters go to the side first, and
/// its helmsman turns only for a turn asked, the steering then the yaw rate itself whichever way it goes (<see cref="HullPlane"/>).
/// </summary>
internal record struct DriveInput(float Throttle, float Brake, float Steer, float Side = 0, bool Slide = false)
{
    /// <summary>
    /// Whether the player drives it by hand (<see cref="DirectControl.Drive"/>): a walker's legs then hold nothing back
    /// (<see cref="WalkerDynamics.Drive"/>).
    /// </summary>
    public bool ByHand { get; init; }

    /// <summary>
    /// Brakes held, wheels straight.
    /// </summary>
    public static DriveInput Hold => new(0, 1, 0);
}
