using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Between the world and a vehicle's own space (x across, y up, z forward, the origin at the middle of its body box), and both seen from above
/// (<c>using static</c>).
/// </summary>
internal static class BodySpace
{
    /// <summary>
    /// The world's point <paramref name="at"/> in <paramref name="v"/>'s space.
    /// </summary>
    public static Vector3 Local(Vehicle v, Vector3 at) => Vector3.Transform(at - v.Position, Quaternion.Conjugate(v.Rotation));

    /// <summary>
    /// The point <paramref name="local"/> of <paramref name="v"/>'s space in the world.
    /// </summary>
    public static Vector3 InWorld(Vehicle v, Vector3 local) => v.Position + Vector3.Transform(local, v.Rotation);

    /// <summary>
    /// The world's way <paramref name="way"/> in <paramref name="v"/>'s space from above (not of unit length).
    /// </summary>
    public static Vector2 Toward(Vehicle v, Vector3 way) => Flat(Local(v, v.Position + way) - Local(v, v.Position));

    /// <summary>
    /// The way <paramref name="other"/>'s body faces in <paramref name="v"/>'s space from above (a unit vector; ahead for one that stands on end).
    /// </summary>
    public static Vector2 Facing(Vehicle v, Vehicle other) => Vector2.Normalize(Toward(v, other.Forward) + new Vector2(0, 1e-6f));

    /// <summary>
    /// The turn of a vehicle headed <paramref name="yaw"/>, its nose raised by <paramref name="pitch"/> and its left side by <paramref name="roll"/>
    /// (radians).
    /// </summary>
    public static Quaternion Turned(float yaw, float pitch, float roll) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)
        * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -pitch) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, roll);
}
