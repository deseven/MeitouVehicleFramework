using System.Numerics;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

public class LegDrawingTests
{
    static readonly Vector3 Under = new(10, -33, 0), Splayed = new(34, -20, 0);

    public static TheoryData<KneeBend, Vector3, Vector3, Vector3> Bends => new()
    {
        { KneeBend.Forward, Under, default, Vector3.UnitZ }, { KneeBend.Backward, Under, default, -Vector3.UnitZ }, { KneeBend.Outward, Splayed, default, Vector3.UnitY },
        // Loose, as a fallen walker's: it goes the way it is given.
        { KneeBend.Forward, Under, Vector3.UnitX, Vector3.UnitX },
    };

    /// <summary>
    /// A walker's knee stands out between hip and foot on the side it bends to, and its bones keep their lengths.
    /// </summary>
    [Theory]
    [MemberData(nameof(Bends))]
    public void TheKneeStandsOutWhereItBendsTo(KneeBend knee, Vector3 foot, Vector3 loose, Vector3 way)
    {
        var leg = new LegDefinition(new Vector3(10, 0, 0)) { Thigh = 20, Shin = 20, Ankle = 3, SoleAhead = 0, Knee = knee };
        var pose = LegDrawing.Of(leg, new LegView(foot, 0, Vector3.UnitY, true, loose), Vector3.Zero, Quaternion.Identity);

        Assert.True(Vector3.Dot(pose.Knee - (pose.Hip + pose.Ankle) / 2, way) > 1, $"the knee at {pose.Knee}");
        Assert.Equal(20, Vector3.Distance(pose.Hip, pose.Knee), 0.01f);
        Assert.Equal(20, Vector3.Distance(pose.Knee, pose.Ankle), 0.01f);
    }
}
