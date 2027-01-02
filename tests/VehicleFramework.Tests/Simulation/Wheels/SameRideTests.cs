using System.Numerics;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What moves by rules of its own (a balanced bike, one steered by its sides' drive, a helicopter) goes the same way on every run.
/// </summary>
public class SameRideTests
{
    [Theory]
    [InlineData(TestVehicles.Bike)]
    [InlineData(TestVehicles.Crawler)]
    [InlineData(TestVehicles.Heli)]
    public void ARideIsTheSameEveryTime(string kind)
    {
        using var one = new SimWorld();
        using var other = new SimWorld();
        foreach (var sim in new[] { one, other })
        {
            var id = sim.Spawn(kind);
            Assert.True(sim.Seat(id, sim.AddCharacter(-20, 0)));
            sim.RunSeconds(2);
            sim.Vehicles.DriveTo(id, new Vector3(900, SimWorld.Ground, 600));
            sim.RunSeconds(12);
        }

        var at = one.Vehicles.All[0].Position;
        Assert.True(new Vector2(at.X, at.Z).Length() > 100, $"only got to {at}");
        Assert.Equal(one.Hash(), other.Hash());
    }
}
