using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

public class ShoveTests
{
    /// <summary>
    /// An upward blow (units per second) and how long the body flies before it is measured (seconds).
    /// </summary>
    const float Up = 80, Flight = 0.3f;

    [Fact]
    public void AShoveThroughTheCentreLiftsTheCarLevel()
    {
        var (before, after, rose) = Shoved(side: null);
        Assert.True(rose > 5, $"the car rose only {rose:0.0} units");
        Assert.True(Tilt(before, after) < 3, $"tilted {Tilt(before, after):0.0} degrees");
    }

    [Fact]
    public void AShoveUnderOneSideTipsTheCarOver()
    {
        var (before, after, rose) = Shoved(side: 1);
        Assert.True(rose > 5, $"the car rose only {rose:0.0} units");
        Assert.True(Tilt(before, after) > 8, $"tilted only {Tilt(before, after):0.0} degrees");
    }

    /// <summary>
    /// Another mod's blow that is no number is no blow.
    /// </summary>
    [Fact]
    public void AShoveThatIsNoNumberIsLeftOut()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        sim.RunSeconds(1);
        var (car, at) = (sim.Get(id), sim.Get(id).Position);
        sim.Send(tick => new ShoveVehicle(id, new Vector3(float.NaN, 0, 0)) { Tick = tick });
        sim.Send(tick => new ShoveVehicle(id, new Vector3(0, Up, 0)) { Tick = tick, At = new Vector3(0, float.NaN, 0) });
        sim.RunSeconds(Flight);
        Assert.True(Vector3.Distance(at, car.Position) < 0.5f, $"the car went from {at} to {car.Position}");
    }

    /// <summary>
    /// A settled car shoved up, through its centre or under the given side; its rotation before and after, and how far it rose.
    /// </summary>
    static (Quaternion Before, Quaternion After, float Rose) Shoved(int? side)
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        sim.RunSeconds(1);
        var car = sim.Get(id);
        var (before, y) = (car.Rotation, car.Position.Y);
        var at = side is { } s ? car.Position + Vector3.Transform(new Vector3(s * car.Definition.Size.X / 2, -car.Definition.Size.Y / 2, 0), car.Rotation) : (Vector3?)null;
        sim.Send(tick => new ShoveVehicle(id, new Vector3(0, Up, 0)) { Tick = tick, At = at });
        sim.RunSeconds(Flight);
        return (before, car.Rotation, car.Position.Y - y);
    }

    static float Tilt(Quaternion a, Quaternion b)
    {
        var up = Vector3.Transform(Vector3.UnitY, a);
        var now = Vector3.Transform(Vector3.UnitY, b);
        return MathF.Acos(Math.Clamp(Vector3.Dot(up, now), -1, 1)) * 180 / MathF.PI;
    }
}
