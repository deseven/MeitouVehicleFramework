using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The steepest ground a vehicle on wheels is planned over (<see cref="ClimbLimits"/>), and what of it costs a way more.
/// </summary>
public class ClimbLimitsTests
{
    [Fact]
    public void AVehicleClimbsLessOnPoorerGroundAndWithMoreMass()
    {
        var car = Definitions.TestVehicles.Car();
        float[] light = ClimbLimits.Of(car, 1500), heavy = ClimbLimits.Of(car, 30000);

        Assert.True(light[(int)GroundType.Sand] < light[(int)GroundType.Concrete]);
        Assert.All(light.Zip(heavy), type => Assert.True(type.Second <= type.First));
        Assert.Contains(light.Zip(heavy), type => type.Second < type.First);
    }

    [Fact]
    public void ASteeperSlopeCostsMoreAndOnePastTheLimitIsNoWay()
    {
        const float limit = 0.4f;
        float[] costs = [.. Enumerable.Range(0, 11).Select(i => ClimbLimits.Cost(limit * i / 10, limit))];

        Assert.Equal(costs.OrderBy(c => c), costs);
        Assert.True(costs[^1] > costs[0]);
        Assert.True(float.IsPositiveInfinity(ClimbLimits.Cost(limit * 1.01f, limit)));
        Assert.Equal(costs[0], ClimbLimits.Cost(-0.2f, limit));
    }
}
