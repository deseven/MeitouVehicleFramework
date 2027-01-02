using System.Numerics;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

public class AnchorPoseTests
{
    static readonly AnchorPlace Place = new(new Vector3(10, 20, 150));

    static AnchorView View(AnchorPhase phase, Vector3 at) => new(phase, at, Quaternion.Identity, Place.Hawse, 100, 0, 1);

    [Fact]
    public void ItsEaseStandsStillWhileTheGameIsPausedAndGoesOnAfter()
    {
        var drawn = new AnchorDrawing.Drawn();
        Vector3 falling = new(10, -80, 150), down = new(10, -100, 140);
        AnchorDrawing.Pose(Place, View(AnchorPhase.Falling, falling), View(AnchorPhase.Falling, falling), 0.5f, Vector3.Zero, Quaternion.Identity, drawn, 1 / 60f);

        // It lands: its pose eases from where it was drawn.
        var (at, _) = AnchorDrawing.Pose(Place, View(AnchorPhase.Down, down), View(AnchorPhase.Falling, falling), 0.5f, Vector3.Zero, Quaternion.Identity, drawn, 0);
        Assert.Equal(falling, at);
        for (int f = 0; f < 600; f++)
        {
            var (paused, _) = AnchorDrawing.Pose(Place, View(AnchorPhase.Down, down), View(AnchorPhase.Down, down), 0.5f, Vector3.Zero, Quaternion.Identity, drawn, 0);
            Assert.Equal(falling, paused);
        }

        float last = 0;
        for (int f = 0; f < 60; f++)
        {
            (at, _) = AnchorDrawing.Pose(Place, View(AnchorPhase.Down, down), View(AnchorPhase.Down, down), 0.5f, Vector3.Zero, Quaternion.Identity, drawn, 1 / 60f);
            float gone = Vector3.Distance(falling, at);
            Assert.True(gone >= last, "the ease went back");
            last = gone;
        }

        Assert.Equal(down, at);
    }
}
