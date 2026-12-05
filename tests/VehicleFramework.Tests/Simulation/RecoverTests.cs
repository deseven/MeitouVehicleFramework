using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// When a vehicle's menu offers Recover: a ground vehicle tilted past 30 degrees, a water vehicle that touches the ground or is tilted as far, an air
/// vehicle on the ground tilted past 20 degrees.
/// </summary>
public class RecoverTests
{
    const float LakeBed = WorldWater.Height - 50;

    static Quaternion Rolled(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees * MathF.PI / 180);

    static bool Recoverable(SimWorld sim, Vehicle v) => VehicleSystem.Recoverable(sim.World, v);

    [Theory]
    [InlineData(0, false)]
    [InlineData(29, false)]
    [InlineData(31, true)]
    [InlineData(90, true)]
    [InlineData(180, true)]
    public void AGroundVehicleIsRecoverablePastThirtyDegreesOfTilt(float degrees, bool expected)
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));

        car.Rotation = Rolled(degrees);

        Assert.Equal(expected, Recoverable(sim, car));
    }

    [Theory]
    [InlineData(19, false)]
    [InlineData(21, true)]
    [InlineData(180, true)]
    public void AnAirVehicleOnTheGroundIsRecoverablePastTwentyDegreesOfTilt(float degrees, bool expected)
    {
        using var sim = new SimWorld();
        var heli = sim.Get(sim.Spawn(TestVehicles.Heli));

        heli.Rotation = Rolled(degrees);

        Assert.Equal(expected, Recoverable(sim, heli));
    }

    [Fact]
    public void AnAirVehicleInTheAirIsNotRecoverableHoweverItLeans()
    {
        using var sim = new SimWorld();
        var heli = sim.Get(sim.Spawn(TestVehicles.Heli));

        heli.Rotation = Rolled(45);
        heli.Flight!.Phase = FlightPhase.Hover;

        Assert.False(Recoverable(sim, heli));
    }

    [Fact]
    public void AWaterVehicleIsRecoverableWhenItTouchesTheGroundOrIsTiltedPastThirtyDegrees()
    {
        using var sim = new SimWorld(lakeBed: LakeBed);
        var boat = sim.Get(sim.Spawn(TestVehicles.Boat, FlatGround.LakeCentre.X, FlatGround.LakeCentre.Y));
        sim.RunSeconds(2);
        Assert.False(Recoverable(sim, boat));

        boat.Rotation = Rolled(29);
        Assert.False(Recoverable(sim, boat));
        boat.Rotation = Rolled(31);
        Assert.True(Recoverable(sim, boat));
        boat.Rotation = Rolled(180);
        Assert.True(Recoverable(sim, boat));

        boat.Rotation = Quaternion.Identity;
        boat.Position = new Vector3(0, SimWorld.Ground + boat.Definition.Size.Y / 2, 0);
        Assert.True(Recoverable(sim, boat));
    }

    [Fact]
    public void AWreckIsNeverRecoverable()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        var car = sim.Get(id);
        sim.Hit(id, car.Definition.Health);
        Assert.True(car.Destroyed);

        car.Rotation = Rolled(90);

        Assert.False(Recoverable(sim, car));
    }
}
