using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

/// <summary>
/// Where a vehicle that draws water, sent to the water, is led on to (<see cref="GoalFit.Shore"/>), on a bank that falls evenly toward +x into a lake,
/// its waterline at x = 0.
/// </summary>
public class ShorePathTests
{
    const float HalfWidth = 10, Room = 30;

    static Func<float, float, float> Bank(float grade) => (x, _) => WorldWater.Height - grade * x;

    static GroundMap MapOf(Func<float, float, float> height) => new(SyntheticWorld.Terrain(height), null);

    static Vector3? Led(Func<float, float, float> height, float from, float to, float climb = 0.5f) =>
        GoalFit.Shore(MapOf(height), new(to, height(to, 0), 0), new(from, height(from, 0), 0), Room, [.. SyntheticWorld.AnyClimb.Select(_ => climb)], [], HalfWidth);

    /// <summary>
    /// Clicked on the waterline, in the shallows or far out: its front stops with water to draw in its reach, and none too deep under its width.
    /// </summary>
    [Theory]
    [InlineData(0.01f)]
    [InlineData(0.05f)]
    [InlineData(0.15f)]
    [InlineData(0.2f)]
    public void ItIsLedToWhereItsFrontHasWaterToDraw(float grade)
    {
        foreach (float click in new[] { 0, 30, 600 })
        {
            float Deep(float x) => WorldWater.Height - Bank(grade)(x, 0);

            var spot = Led(Bank(grade), -200, click);

            Assert.True(spot is not null, $"no spot for a click {click} past the waterline");
            Assert.True(Deep(spot.Value.X + VehicleWater.Reach) >= 3, $"out of its reach at {spot}");
            Assert.True(Deep(spot.Value.X + HalfWidth) <= GroundMap.Wade + 0.01f, $"too deep at {spot}");
        }
    }

    /// <summary>
    /// A bank steeper than it climbs, or one so steep that the water within its reach is too deep under it, or a wall all along the water: it isn't led
    /// there; nor is one sent to dry ground.
    /// </summary>
    [Fact]
    public void ItIsLedNowhereItCantGetToNorFromDryGround()
    {
        float Walled(float x, float z) => x is >= -60 and <= -30 ? SyntheticWorld.WallTop : Bank(0.05f)(x, z);

        Assert.NotNull(Led(Bank(0.05f), -200, 30));
        Assert.Null(Led(Bank(0.2f), -200, 30, climb: 0.15f));
        Assert.Null(Led(Bank(0.45f), -200, 30));
        Assert.Null(Led(Walled, -200, 30));
        Assert.Null(Led(Bank(0.05f), -400, -200));
    }
}
