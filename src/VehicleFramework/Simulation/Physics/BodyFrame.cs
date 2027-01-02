using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's body at a physics step's start: its pose and motion, and the directions and the origin of its space (a pose of the physics' is its
/// centre of mass's).
/// </summary>
internal readonly struct BodyFrame(VehicleDefinition definition, RigidPose pose, BodyVelocity velocity)
{
    public readonly RigidPose Pose = pose;
    public readonly BodyVelocity Velocity = velocity;
    public readonly Vector3 Up = Vector3.Transform(Vector3.UnitY, pose.Orientation), Forward = Vector3.Transform(Vector3.UnitZ, pose.Orientation);
    public readonly Vector3 Origin = pose.Position - Vector3.Transform(definition.CentreOfMass, pose.Orientation);

    /// <summary>
    /// The point <paramref name="local"/> of its space in the world.
    /// </summary>
    public Vector3 World(Vector3 local) => Origin + Vector3.Transform(local, Pose.Orientation);

    /// <summary>
    /// The point <paramref name="world"/> in its space.
    /// </summary>
    public Vector3 Local(Vector3 world) => Vector3.Transform(world - Origin, Quaternion.Conjugate(Pose.Orientation));

    /// <summary>
    /// How fast it moves at <paramref name="point"/> (world).
    /// </summary>
    public Vector3 At(Vector3 point) => Velocity.Linear + Vector3.Cross(Velocity.Angular, point - Pose.Position);

    /// <summary>
    /// Its heading (as <see cref="Vehicle.Yaw"/>).
    /// </summary>
    public float Yaw => MathF.Atan2(Forward.X, Forward.Z);
}
