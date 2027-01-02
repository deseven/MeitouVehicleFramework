using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// One ramp's state (<see cref="Vehicle.Ramps"/>, <see cref="VehicleRamps"/>): saved by whether it is down, hashed whole.
/// </summary>
internal sealed class RampState
{
    /// <summary>
    /// How far it is lowered (0 raised, 1 lowered).
    /// </summary>
    public float Lowered;
    /// <summary>
    /// Whether it is going down (or is down) rather than up.
    /// </summary>
    public bool Down;
    /// <summary>
    /// Its fit to the ground (<see cref="VehicleRamps"/> makes it reach the ground as it goes down): a plate that only tilts, how many times its
    /// definition's length it is when lowered; a sliding one, its lowered angle (radians).
    /// </summary>
    public float Fit = 1;
    /// <summary>
    /// Whether <see cref="Fit"/> was fitted to the ground where the vehicle stands now (cleared when it is ordered down).
    /// </summary>
    public bool Fitted;
    /// <summary>
    /// Whether it is fully down and staying down: the deck is open from its side.
    /// </summary>
    public bool Open => Down && Lowered >= 1;
    /// <summary>
    /// Its plate and its gate in the physics scene and the sizes they were made for (null: not made yet).
    /// </summary>
    internal (BodyHandle Body, Vector3 Size)? Plate, Gate;
}
