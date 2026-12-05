using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The forces on a water vehicle's hull, one physics step at a time. Nine points of the body box's bottom (its corners,
/// edge middles and middle) each push up in proportion to how deep they lie below the water level, so the hull floats at its draft and rights
/// itself, with a damper on their vertical motion. Afloat, the drive pushes along the hull (the power over the speed), the water drags along it
/// (quadratic) and many times harder across it (its keel), the brake slows it (the screw astern) and the steering turns it as it moves. Aground,
/// only the body's collision holds it.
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
    /// How far from its middle the hull's pivot point lies (a share of its length), the throttle from which the screw's wash turns it
    /// in full, and the share of that wash going astern (the screw then pulls the water off the rudder).
    /// </summary>
    const float PivotShare = 0.25f, WashThrottle = 0.04f, AsternWash = 0.35f;
    /// <summary>
    /// How many times the buoyancy's damping a filling hull meets.
    /// </summary>
    const float SinkDamping = 3;
    /// <summary>
    /// The speed (units per second) above which the hull's way is its motion's direction, not its throttle's.
    /// </summary>
    const float MovingSpeed = 1;
    /// <summary>
    /// How fast the keel kills the sideways speed on top of the drag (per second).
    /// </summary>
    const float SideHold = 0.5f;
    /// <summary>
    /// The least <see cref="WaterHull.TurnLengths"/> the turn rate is worked out with.
    /// </summary>
    const float MinTurnLengths = 0.1f;
    /// <summary>
    /// The points of the bottom, in half sizes of the body (x, z).
    /// </summary>
    static readonly Vector2[] Bottom =
    [
        new(-1, -1), new(0, -1), new(1, -1), new(-1, 0), new(0, 0), new(1, 0), new(-1, 1), new(0, 1), new(1, 1),
    ];

    /// <summary>
    /// One step of <paramref name="dt"/> seconds: buoyancy at each point (<paramref name="afloat"/> of it: a wreck's hull fills); then, with any point under the water, the drive, the drag and the turn.
    /// </summary>
    public static void Step(Vehicle v, VehiclePhysics physics, DriveInput input, float watts, float dt, float afloat = 1)
    {
        var d = v.Definition;
        var hull = d.Hull ?? new WaterHull();
        var body = physics.Simulation.Bodies[v.Body];
        var pose = body.Pose;
        var origin = pose.Position - Vector3.Transform(d.CentreOfMass, pose.Orientation);
        if (Float(body, d, v.Mass, hull, origin, dt, afloat) == 0) return;

        var forward = Vector3.Transform(Vector3.UnitZ, pose.Orientation);
        var across = Vector3.Transform(Vector3.UnitX, pose.Orientation);
        var velocity = body.Velocity.Linear;
        float along = Vector3.Dot(velocity, forward);

        // The keel holds the hull at its pivot point, a quarter of its length toward the end it moves to, not at its middle: turning,
        // the other end swings out, as a ship's stern does.
        float way = MathF.Abs(along) > MovingSpeed ? MathF.Sign(along) : MathF.Sign(input.Throttle);
        var pivot = forward * (PivotShare * d.Size.Z * Math.Clamp(MathF.Abs(along) / LowSpeed, MathF.Abs(input.Throttle), 1) * way);
        float side = Vector3.Dot(velocity + Vector3.Cross(body.Velocity.Angular, pivot), across);
        float push = Drive(d, input, along, watts) - hull.Drag * along * MathF.Abs(along);

        // The driver's brake is the screw astern: the definition's braking against the way it goes, never past a stop.
        if (input.Brake > 0)
            push -= MathF.Sign(along) * MathF.Min(input.Brake * d.Braking, MathF.Abs(along) / dt) * v.Mass;

        float hold = -hull.Drag * hull.SideDrag * side * MathF.Abs(side) - side * v.Mass * SideHold;
        body.ApplyImpulse((forward * push + across * hold) * dt, Vector3.Zero);
        Turn(body, d, hull, input, along, way, dt);
    }

    /// <summary>
    /// Each bottom point's buoyancy and damping; the number of points under the water. The buoyancy floats the design mass at the draft
    /// (<see cref="VehicleDefinition.DesignMass"/>): a heavier load sits the hull deeper, a lighter one higher; its damping is the vehicle's
    /// <paramref name="mass"/> now. A hull that fills (<paramref name="afloat"/> under 1) keeps that share of its buoyancy and
    /// meets <see cref="SinkDamping"/> times the damping, the water's hold on a sinking body: it goes down at about 1 m/s, not as a stone falls.
    /// </summary>
    static int Float(BepuPhysics.BodyReference body, VehicleDefinition d, float mass, WaterHull hull, Vector3 origin, float dt, float afloat)
    {
        var pose = body.Pose;
        float stiffness = d.DesignMass * VehiclePhysics.Gravity / (Bottom.Length * hull.Draft);
        float omega = MathF.Sqrt(stiffness * Bottom.Length / mass);
        float damping = 2 * Damping * omega * mass / Bottom.Length * (afloat < 1 ? SinkDamping : 1);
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
            float force = MathF.Max(0, stiffness * afloat * depth - damping * rising);
            body.ApplyImpulse(new Vector3(0, force * dt, 0), offset);
        }

        return wet;
    }

    /// <summary>
    /// The drive: the power over the speed, in the throttle's direction, none past the top speed.
    /// </summary>
    static float Drive(VehicleDefinition d, DriveInput input, float along, float watts)
    {
        if (input.Throttle == 0 || along * MathF.Sign(input.Throttle) > d.TopSpeed) return 0;

        return input.Throttle * watts * UnitsPerWatt / MathF.Max(MathF.Abs(along), LowSpeed);
    }

    /// <summary>
    /// The rudder turns the hull by the water that passes it: the hull's own way through the water (the turn
    /// rate that keeps its arc's radius at <see cref="WaterHull.TurnLengths"/> body lengths, no more than its turn rate), or the screw's
    /// wash on it while the engine pushes (<see cref="WaterHull.Wash"/> of its turn rate from <see cref="WashThrottle"/> on, a third of
    /// that astern), whichever is more: a ship turns short with a kick of the engine, slowly, and not at all lying still with it idle.
    /// Positive steering swings the nose toward the hull's +x going ahead and the other way going astern. The spin about the other
    /// axes is kept.
    /// </summary>
    static void Turn(BepuPhysics.BodyReference body, VehicleDefinition d, WaterHull hull, DriveInput input, float along, float way, float dt)
    {
        var up = Vector3.Transform(Vector3.UnitY, body.Pose.Orientation);
        var spin = body.Velocity.Angular;
        float now = Vector3.Dot(spin, up);
        float flow = MathF.Min(hull.TurnRate, MathF.Abs(along) / (MathF.Max(hull.TurnLengths, MinTurnLengths) * d.Size.Z));
        float wash = hull.TurnRate * hull.Wash * MathF.Min(1, MathF.Abs(input.Throttle) / WashThrottle) * (input.Throttle < 0 ? AsternWash : 1);
        float wanted = Math.Clamp(input.Steer, -1, 1) * way * MathF.Max(flow, wash);
        float next = now + (wanted - now) * MathF.Min(1, TurnResponse * dt);
        body.Velocity.Angular = spin + up * (next - now);
    }

    /// <summary>
    /// The speed the hull makes at full throttle (units per second): where the drive, the power over the speed, meets the water's drag,
    /// no more than its top speed.
    /// </summary>
    public static float Attainable(VehicleDefinition d, float watts)
    {
        var hull = d.Hull ?? new WaterHull();
        float power = watts * UnitsPerWatt;
        float speed = MathF.Cbrt(power / hull.Drag);
        if (speed < LowSpeed) speed = MathF.Sqrt(power / (LowSpeed * hull.Drag));

        return MathF.Min(speed, d.TopSpeed);
    }
}
