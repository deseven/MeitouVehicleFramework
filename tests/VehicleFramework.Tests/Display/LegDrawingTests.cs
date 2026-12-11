using System.Numerics;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// A walker's legs as drawn: the knee between hip and foot on the side the leg bends to.
/// </summary>
public class LegDrawingTests
{
    static LegDefinition Leg(bool back) => new(new Vector3(10, 0, 0)) { Thigh = 20, Shin = 20, Ankle = 3, SoleAhead = 0, Knee = back ? KneeBend.Backward : KneeBend.Forward };

    static LegDrawing.Pose Standing(bool back, Vector3 bend = default) =>
        LegDrawing.Of(Leg(back), new LegView(new Vector3(10, -33, 0), 0, Vector3.UnitY, true, bend), Vector3.Zero, Quaternion.Identity);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheKneeBendsForwardOrBackwardAndItsBonesKeepTheirLengths(bool back)
    {
        var pose = Standing(back);
        Assert.True(back ? pose.Knee.Z < -1 : pose.Knee.Z > 1, $"the knee at {pose.Knee}");
        Assert.Equal(20, Vector3.Distance(pose.Hip, pose.Knee), 0.01f);
        Assert.Equal(20, Vector3.Distance(pose.Knee, pose.Ankle), 0.01f);
        // The bones' fronts stay toward the body's front either way.
        Assert.True(Vector3.Transform(Vector3.UnitZ, pose.Thigh).Z > 0 && Vector3.Transform(Vector3.UnitZ, pose.Shin).Z > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALooseLegsKneeGoesTheWayItIsGiven(bool back)
    {
        var pose = Standing(back, Vector3.UnitX);
        Assert.True(pose.Knee.X > 11 && MathF.Abs(pose.Knee.Z) < 0.01f, $"the knee at {pose.Knee}");
    }

    [Fact]
    public void AKneeThatBendsOutwardStandsUpAndOutOverASplayedFoot()
    {
        var leg = Leg(false) with { Knee = KneeBend.Outward };
        var pose = LegDrawing.Of(leg, new LegView(new Vector3(34, -20, 0), MathF.PI / 2, Vector3.UnitY, true), Vector3.Zero, Quaternion.Identity);
        Assert.True(pose.Knee.Y > 2 && pose.Knee.X is > 12 and < 30 && MathF.Abs(pose.Knee.Z) < 0.01f, $"the knee at {pose.Knee}");
        Assert.Equal(20, Vector3.Distance(pose.Hip, pose.Knee), 0.01f);
        Assert.Equal(20, Vector3.Distance(pose.Knee, pose.Ankle), 0.01f);
    }
}
