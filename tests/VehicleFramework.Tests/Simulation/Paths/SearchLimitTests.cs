using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

/// <summary>
/// The time the search for a vehicle's way may take (<see cref="RoutePlanner.Ask.Limit"/>).
/// </summary>
public class SearchLimitTests
{
    const float Land = SyntheticWorld.Land + 1000;

    static RoutePlanner.Plan Find(float limit, bool wait)
    {
        var terrain = SyntheticWorld.Terrain((_, _) => Land);
        var ask = new RoutePlanner.Ask(new(0, Land, 0), Vector2.UnitX, new(3000, Land, 0), 10, SyntheticWorld.AnyClimb, null, []) { Limit = limit };
        return RoutePlanner.Find(new TripPaths.Map(terrain, null, null), new CoarsePaths.Map(terrain), new GroundMap(terrain, null), ask, () => false, wait);
    }

    [Fact]
    public void ASearchWhoseTimeIsUpIsGivenUpAndSaysSo()
    {
        RoutePlanner.Plan late = Find(0, wait: true), intime = Find(60, wait: true);

        Assert.True(late is { Reached: false, OutOfTime: true });
        Assert.True(intime is { Reached: true, OutOfTime: false }, intime.Why);
    }

    [Fact]
    public void ASynchronousWorldsSearchDoesNotHangOnTheClock() => Assert.True(Find(0, wait: false).Reached);
}
