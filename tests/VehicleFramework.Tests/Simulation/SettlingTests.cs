using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A ground vehicle put on flat ground comes to rest on its wheels and is then held still.
/// </summary>
public class SettlingTests
{
    /// <summary>
    /// How near its ride height a resting body must be (units: 2.5 cm).
    /// </summary>
    const float HeightTolerance = 0.25f;

    /// <summary>
    /// The origin's height of a car at rest on <see cref="SimWorld.Ground"/>: each wheel on the ground, its spring pressed to its rest.
    /// </summary>
    static float RideHeight()
    {
        var wheel = TestVehicles.CarDefinition.Wheels[0];
        return SimWorld.Ground + wheel.Radius - wheel.Mount.Y + wheel.Travel * (1 - wheel.Rest);
    }

    static bool Finite(Vehicle v) =>
        float.IsFinite(v.Position.LengthSquared()) && float.IsFinite(v.Rotation.LengthSquared()) && float.IsFinite(v.Velocity.LengthSquared());

    static float Up(Vehicle v) => Vector3.Transform(Vector3.UnitY, v.Rotation).Y;

    [Fact]
    public void ASpawnedCarComesToRestUprightOnItsWheelsAtItsRideHeight()
    {
        const float yaw = 1;
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car, yaw: yaw);
        var start = sim.Get(id).Position;

        sim.RunSeconds(3);

        var v = sim.Get(id);
        Assert.True(Finite(v));
        Assert.InRange(v.Position.Y, RideHeight() - HeightTolerance, RideHeight() + HeightTolerance);
        Assert.True(Up(v) > 0.999f, $"tilted: up {Up(v)}");
        Assert.Equal(yaw, v.Yaw, 0.01f);
        Assert.True(Vector2.Distance(new(start.X, start.Z), new(v.Position.X, v.Position.Z)) < 1, $"drifted to {v.Position}");
        Assert.All(v.Wheels, w => Assert.True(w.Grounded));
        Assert.True(v.GroundSpeed < 1, $"still moving at {v.GroundSpeed}");
    }

    [Fact]
    public void ACarAtRestIsHeldAndThenDoesNotMoveAtAll()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);

        sim.RunSeconds(4);
        var v = sim.Get(id);
        Assert.True(v.Held);
        var (position, rotation) = (v.Position, v.Rotation);

        sim.RunSeconds(2);

        Assert.True(v.Held);
        Assert.Equal(position, v.Position);
        Assert.Equal(rotation, v.Rotation);
        Assert.Equal(0, v.Speed);
    }

    [Fact]
    public void ACarDroppedFromFourMetresLandsOnTheGroundWithoutGoingThroughIt()
    {
        const float drop = 40;
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        var v = sim.Get(id);
        sim.Send(tick => new PlaceVehicle(id, v.Position + new Vector3(0, drop, 0), Quaternion.Identity) { Tick = tick });

        float lowest = float.MaxValue, highest = float.MinValue;
        for (int tick = 0; tick < 120; tick++)
        {
            sim.Run(1);
            lowest = MathF.Min(lowest, v.Position.Y - v.Definition.Size.Y / 2);
            highest = MathF.Max(highest, v.Position.Y);
        }

        Assert.True(highest > RideHeight() + drop / 2, "it was not put up there");
        Assert.True(Finite(v));
        Assert.True(lowest > SimWorld.Ground - HeightTolerance, $"its body went down to {lowest}");
        Assert.True(Up(v) > 0.99f, $"tilted: up {Up(v)}");
        Assert.InRange(v.Position.Y, RideHeight() - HeightTolerance, RideHeight() + HeightTolerance);
    }

    /// <summary>
    /// Wheels twice as big, picked on a car at rest, lift it by their radius' gain and leave it standing: it is not thrown by wheels that
    /// start inside the ground.
    /// </summary>
    [Fact]
    public void ACarGivenBiggerWheelsStandsThatMuchHigherWithoutBeingThrown()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        sim.RunSeconds(4);
        float rise = TestVehicles.WheelRadius, highest = 0;

        sim.Fit(id, TestVehicles.WheelSlot, TestVehicles.BigWheels);
        for (int i = 0; i < 100; i++)
        {
            sim.Run(1);
            highest = MathF.Max(highest, sim.Get(id).Position.Y);
        }

        var v = sim.Get(id);
        Assert.Equal(TestVehicles.BigWheelX, MathF.Abs(v.Definition.Wheels[0].Mount.X));
        Assert.InRange(v.Position.Y, RideHeight() + rise - HeightTolerance, RideHeight() + rise + HeightTolerance);
        Assert.True(highest < RideHeight() + rise + 2 * HeightTolerance, $"thrown up to {highest - RideHeight() - rise} over its new ride height");
        Assert.True(Up(v) > 0.999f, $"tilted: up {Up(v)}");
        Assert.All(v.Wheels, w => Assert.True(w.Grounded));
    }

    [Fact]
    public void ABodyTheSolverFlingsAwayIsPutBackStill()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        sim.RunSeconds(3);
        var rest = sim.Get(id).Position;

        var body = sim.Vehicles.Scene!.Simulation.Bodies[sim.Get(id).Body];
        body.Awake = true;
        body.Velocity.Linear = new Vector3(3e6f, 1e6f, 0);
        sim.Run(1);

        var v = sim.Get(id);
        Assert.True(Vector3.Distance(rest, v.Position) < 1, $"the car is at {v.Position}, it rested at {rest}");
        Assert.True(v.Velocity.Length() < 1, $"the car moves at {v.Velocity}");
        sim.RunSeconds(1);
        Assert.True(Vector3.Distance(rest, sim.Get(id).Position) < 1);
    }
}
