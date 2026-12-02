using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A test that drives a vehicle down an imagined slope (README.md "Deck passengers", the agent's <c>order launch</c>; <see cref="TiltVehicle"/>):
/// held, it is moved forward at the command's speed while it pitches nose down evenly to the command's angle over its seconds (nose up for a
/// negative angle: a ramp's take-off), lifted so its lower end stays where it was over the ground; then it is let go, moving on at that speed
/// along its nose. Serial phases.
/// </summary>
internal sealed class VehicleTilt(TiltVehicle command, Vector3 from, Quaternion turn)
{
    /// <summary>
    /// Seconds since the tilt began.
    /// </summary>
    float _time;

    /// <summary>
    /// Whether the tilt is over (the vehicle is let go).
    /// </summary>
    public bool Done => _time >= command.Seconds;

    /// <summary>
    /// After the step, before the vehicle is read back: its body put where the tilt has it now, moving as the tilt moves it.
    /// </summary>
    public void Step(VehiclePhysics physics, Vehicle v, float dt)
    {
        _time = MathF.Min(command.Seconds, _time + dt);
        float share = command.Seconds > 0 ? _time / command.Seconds : 1;
        float pitch = command.Degrees * MathF.PI / 180 * share;
        float rate = command.Seconds > 0 ? command.Degrees * MathF.PI / 180 / command.Seconds : 0;

        var rotation = Quaternion.Normalize(turn * Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch));
        var ahead = Vector3.Transform(Vector3.UnitZ, turn) * command.Speed * 10;
        var origin = from + ahead * _time + new Vector3(0, v.Definition.Size.Z / 2 * MathF.Abs(MathF.Sin(pitch)), 0);

        var body = physics.Simulation.Bodies[v.Body];
        body.Pose = new RigidPose(origin + Vector3.Transform(v.Definition.CentreOfMass, rotation), rotation);
        var spin = Done ? Vector3.Zero : Vector3.Transform(Vector3.UnitX, turn) * rate;
        body.Velocity = new BodyVelocity(Vector3.Transform(Vector3.UnitZ, rotation) * command.Speed * 10, spin);
    }
}
