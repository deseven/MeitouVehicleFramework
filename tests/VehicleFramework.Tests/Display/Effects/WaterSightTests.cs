using System.Numerics;
using VehicleFramework.Display;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// A wave between the camera and a point on the water hides it (<see cref="WaterSight"/>).
/// </summary>
public class WaterSightTests
{
    [Theory]
    [InlineData(60, 30, 60, 4, true)]
    [InlineData(60, 8, 60, 4, false)] // a low crest
    [InlineData(-60, 30, 60, 4, false)] // behind the point
    [InlineData(0, 30, 60, 4, false)] // the wave the point is on
    [InlineData(60, 30, 60, 32, false)] // water thrown over the crest
    [InlineData(60, 30, 1000, 4, false)] // a camera over it
    public void OnlyACrestInTheWayHidesAPoint(float at, float crest, float eye, float height, bool hidden) =>
        Assert.Equal(hidden, WaterSight.Hidden(p => MathF.Abs(p.X - at) < (at == 0 ? 20 : 40) ? crest : 0, new Vector3(300, eye, 0), Vector3.Zero, height));
}
