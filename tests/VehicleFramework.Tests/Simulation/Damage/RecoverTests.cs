using System.Numerics;
using Meitou.Data.World;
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
    [InlineData(TestVehicles.Car, 30)]
    [InlineData(TestVehicles.Heli, 20)]
    public void OneOnTheGroundIsRecoverablePastItsTiltUnlessItIsAWreck(string kind, float most)
    {
        using var sim = new SimWorld();
        var v = sim.Get(sim.Spawn(kind));
        bool At(float degrees)
        {
            v.Rotation = Rolled(degrees);
            return Recoverable(sim, v);
        }

        Assert.Equal((false, true, true), (At(most - 1), At(most + 1), At(180)));

        sim.Hit(v.Id, v.Definition.Health);
        Assert.True(v.Destroyed);
        Assert.False(At(90));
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
    public void AWaterVehicleIsRecoverableWhenItTouchesTheGroundOrHasLainTiltedPastThirtyDegrees()
    {
        using var sim = new SimWorld(lakeBed: LakeBed);
        var boat = sim.Get(sim.Spawn(TestVehicles.Boat, FlatGround.LakeCentre.X, FlatGround.LakeCentre.Y));
        sim.RunSeconds(2);
        Assert.False(Recoverable(sim, boat));

        // Rolling on the waves passes through such a tilt: only lying so for a while is capsized.
        int capsized = (int)MathF.Ceiling(HullSea.CapsizeSeconds / sim.World.TickSeconds);
        boat.Rotation = Rolled(31);
        boat.TiltedTicks = capsized - 1;
        Assert.False(Recoverable(sim, boat));
        boat.TiltedTicks = capsized;
        boat.Rotation = Rolled(29);
        Assert.False(Recoverable(sim, boat));
        boat.Rotation = Rolled(31);
        Assert.True(Recoverable(sim, boat));
        boat.Rotation = Rolled(180);
        Assert.True(Recoverable(sim, boat));

        boat.TiltedTicks = 0;
        boat.Rotation = Quaternion.Identity;
        boat.Position = new Vector3(0, SimWorld.Ground + boat.Definition.Size.Y / 2, 0);
        Assert.True(Recoverable(sim, boat));
    }
}
