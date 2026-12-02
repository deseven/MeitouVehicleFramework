using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The forces on a water vehicle's hull (README.md "Water"), one physics step at a time. Nine points of the body box's bottom (its corners,
/// edge middles and middle) each push up in proportion to how deep they lie below the water level, so the hull floats at its draft and rights
/// itself, with a damper on their vertical motion. Afloat, the drive pushes along the hull (the power over the speed), the water drags along it
/// (quadratic) and many times harder across it (its keel), and the steering sets the turn rate. Aground, only the body's collision holds it.
/// </summary>
internal static class HullDynamics
{
    /// <summary>
    /// The speed below which the drive force no longer grows as power over speed (units per second; 0.5 m/s).
    /// </summary>
    const float LowSpeed = 5;
    /// <summary>
    /// Watts in the world's units (as <see cref="VehicleDynamics"/>).
    /// </summary>
    const float UnitsPerWatt = 100;
    /// <summary>
    /// The buoyancy's damping ratio, and how fast the turn rate follows the steering (per second).
    /// </summary>
    const float Damping = 0.6f, TurnResponse = 3;
    /// <summary>
    /// The points of the bottom, in half sizes of the body (x, z).
    /// </summary>
    static readonly Vector2[] Bottom =
    [
        new(-1, -1), new(0, -1), new(1, -1), new(-1, 0), new(0, 0), new(1, 0), new(-1, 1), new(0, 1), new(1, 1),
    ];

    /// <summary>
    /// One step of <paramref name="dt"/> seconds: buoyancy at each point; then, with any point under the water, the drive, the drag and the turn.
    /// </summary>
    public static void Step(Vehicle v, VehiclePhysics physics, DriveInput input, float strength, float dt)
    {
        var d = v.Definition;
        var hull = d.Hull ?? new WaterHull();
        var body = physics.Simulation.Bodies[v.Body];
        var pose = body.Pose;
        var origin = pose.Position - Vector3.Transform(d.CentreOfMass, pose.Orientation);
        if (Float(body, d, v.Mass, hull, origin, dt) == 0) return;

        var forward = Vector3.Transform(Vector3.UnitZ, pose.Orientation);
        var across = Vector3.Transform(Vector3.UnitX, pose.Orientation);
        var velocity = body.Velocity.Linear;
        float along = Vector3.Dot(velocity, forward), side = Vector3.Dot(velocity, across);
        float push = Drive(d, input, along, strength) - hull.Drag * along * MathF.Abs(along);
        float hold = -hull.Drag * hull.SideDrag * side * MathF.Abs(side) - side * v.Mass * 0.5f;
        body.ApplyImpulse((forward * push + across * hold) * dt, Vector3.Zero);
        Turn(body, hull, input.Steer, along, dt);
    }

    /// <summary>
    /// Each bottom point's buoyancy and damping; the number of points under the water. The buoyancy floats the design mass at the draft
    /// (<see cref="VehicleDefinition.DesignMass"/>): a heavier load sits the hull deeper, a lighter one higher; its damping is the vehicle's
    /// <paramref name="mass"/> now.
    /// </summary>
    static int Float(BepuPhysics.BodyReference body, VehicleDefinition d, float mass, WaterHull hull, Vector3 origin, float dt)
    {
        var pose = body.Pose;
        float stiffness = d.DesignMass * VehiclePhysics.Gravity / (Bottom.Length * hull.Draft);
        float omega = MathF.Sqrt(stiffness * Bottom.Length / mass);
        float damping = 2 * Damping * omega * mass / Bottom.Length;
        int wet = 0;
        foreach (var b in Bottom)
        {
            var local = new Vector3(b.X * d.Size.X / 2, -d.Size.Y / 2, b.Y * d.Size.Z / 2);
            var point = origin + Vector3.Transform(local, pose.Orientation);
            float depth = MathF.Min(WorldWater.Height - point.Y, d.Size.Y);
            if (depth <= 0) continue;

            wet++;
            var offset = point - pose.Position;
            float rising = body.Velocity.Linear.Y + Vector3.Cross(body.Velocity.Angular, offset).Y;
            float force = MathF.Max(0, stiffness * depth - damping * rising);
            body.ApplyImpulse(new Vector3(0, force * dt, 0), offset);
        }

        return wet;
    }

    /// <summary>
    /// The drive: the power over the speed, in the throttle's direction, none past the top speed.
    /// </summary>
    static float Drive(VehicleDefinition d, DriveInput input, float along, float strength)
    {
        if (input.Throttle == 0 || along * MathF.Sign(input.Throttle) > d.TopSpeed) return 0;

        return input.Throttle * d.Power.WattsFor(strength) * UnitsPerWatt / MathF.Max(MathF.Abs(along), LowSpeed);
    }

    /// <summary>
    /// The turn rate about up follows the steering's share of the hull's turn rate (positive steering swings the nose toward the hull's +x, as
    /// the wheels do; backwards the other way round, as a rudder turns it), keeping the spin about the other axes.
    /// </summary>
    static void Turn(BepuPhysics.BodyReference body, WaterHull hull, float steer, float along, float dt)
    {
        var up = Vector3.Transform(Vector3.UnitY, body.Pose.Orientation);
        var spin = body.Velocity.Angular;
        float now = Vector3.Dot(spin, up);
        float wanted = Math.Clamp(steer, -1, 1) * hull.TurnRate * (along < -1 ? -1 : 1);
        float next = now + (wanted - now) * MathF.Min(1, TurnResponse * dt);
        body.Velocity.Angular = spin + up * (next - now);
    }
}
