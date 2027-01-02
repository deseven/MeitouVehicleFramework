using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// One of a hull's anchors (<see cref="Vehicle.Anchors"/>, by its <see cref="AnchorGear.Places"/>); saved and hashed.
/// </summary>
internal sealed class AnchorState
{
    public AnchorPhase Phase;
    /// <summary>
    /// The seconds left before it is let go (<see cref="AnchorPhase.Waiting"/>).
    /// </summary>
    public float Wait;
    /// <summary>
    /// How far it is out of its place (0 in it, 1 its shackle at the hawse): it runs out before it falls and back in after it is hauled up.
    /// </summary>
    public float Out;
    /// <summary>
    /// Where its shackle is in the world once it is out (units).
    /// </summary>
    public Vector3 Position;
    /// <summary>
    /// How fast it falls (units a second, down).
    /// </summary>
    public float Sink;
    /// <summary>
    /// Its heading about the up (radians): hanging, the hull's as it was let go; down, the way its shank points along the bed.
    /// </summary>
    public float Yaw;
    /// <summary>
    /// The chain out to it once it is down (units): from the hawse down to it and on to the leash's reach; hauled, the line still out, which
    /// it never lies further from the hawse than.
    /// </summary>
    public float Chain;

    /// <summary>
    /// All of it, in the order it is saved in.
    /// </summary>
    public void Pass(ref StateNumbers numbers)
    {
        Phase = (AnchorPhase)(int)numbers.Pass((float)Phase);
        numbers.Pass(ref Wait);
        numbers.Pass(ref Out);
        numbers.Pass(ref Position);
        numbers.Pass(ref Sink);
        numbers.Pass(ref Yaw);
        numbers.Pass(ref Chain);
    }
}
