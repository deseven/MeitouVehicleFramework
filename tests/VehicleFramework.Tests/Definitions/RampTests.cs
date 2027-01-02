using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// Where a ramp's plate, free edge and gate are on its way down, whichever side it is on, and how a vehicle's ramps are named: riders walk on what
/// is drawn.
/// </summary>
public class RampTests
{
    const float Tolerance = 1e-3f, Width = 40, Length = 60, Fit = 0.2f;
    static readonly Vector3 Hinge = new(30, 5, 4);

    static void Near(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < Tolerance, $"{expected} vs {actual}");

    static RampDefinition Sliding(RampSide side) =>
        new(Hinge, Width, Length) { Side = side, Slides = true, Lowered = 0.35f, Kneel = 6, Gate = new RampGate(8) { Sink = 9, Thickness = 2 } };

    static RampDefinition Tilting(RampSide side) => new(Hinge, Width, Length) { Side = side, Lowered = 0.5f };

    [Theory]
    [InlineData(RampSide.Back, 0, -1)]
    [InlineData(RampSide.Front, 0, 1)]
    [InlineData(RampSide.Port, 1, 0)]
    [InlineData(RampSide.Starboard, -1, 0)]
    public void ItLiesOutwardsOfItsSideAndBelowItsHinge(RampSide side, float x, float z)
    {
        var outward = new Vector3(x, 0, z);
        foreach (var ramp in (RampDefinition[])[Sliding(side), Tilting(side)])
        {
            var down = ramp.Edge(1, Fit) - Hinge;
            Near(outward, ramp.Outward);
            Near(outward, Vector3.Normalize(down with { Y = 0 }));
            Assert.True(down.Y < 0);
            Near(Vector3.UnitY, Vector3.Cross(ramp.Across, ramp.Outward));
        }
    }

    [Theory]
    [InlineData(RampSide.Front)]
    [InlineData(RampSide.Port)]
    [InlineData(RampSide.Starboard)]
    public void AtEverySideItMovesAsABackRampTurnedAboutTheHinge(RampSide side)
    {
        foreach (var make in (Func<RampSide, RampDefinition>[])[Sliding, Tilting])
        {
            var (back, ramp) = (make(RampSide.Back), make(side));
            Vector3 Turned(Vector3 point) => Hinge + Vector3.Transform(point - Hinge, Quaternion.CreateFromAxisAngle(Vector3.UnitY, ramp.Yaw));
            for (float lowered = 0; lowered <= 1; lowered += 0.1f)
            {
                Near(Turned(back.Edge(lowered, Fit)), ramp.Edge(lowered, Fit));
                Near(Turned(back.Plate(lowered, Fit).Origin), ramp.Plate(lowered, Fit).Origin);
                if (back.GateAt(lowered) is { } gate) Near(Turned(gate), ramp.GateAt(lowered)!.Value);
            }
        }
    }

    /// <summary>
    /// The plate would go through a gate that still stands, and through the sill of a body that hasn't knelt.
    /// </summary>
    [Fact]
    public void TheGateHasSunkBeforeThePlateMovesAndTheBodyHasKneltBeforeItTilts()
    {
        var ramp = Sliding(RampSide.Back);

        Near(Hinge, ramp.Edge(0, Fit));
        Near(Hinge, ramp.Edge(ramp.GateEnd, Fit));
        Assert.Equal(Hinge.Y, ramp.GateAt(0)!.Value.Y, Tolerance);
        Assert.Equal(Hinge.Y - ramp.Gate!.Sink, ramp.GateAt(ramp.GateEnd)!.Value.Y, Tolerance);
        Assert.Equal((0, ramp.Kneel, ramp.Kneel), (ramp.Kneeled(0), ramp.Kneeled(ramp.TiltStart), ramp.Kneeled(1)));
    }

    /// <summary>
    /// A telescoping plate's two sections: the outer one's tip is where the ramp ends, and riders never see a gap between them.
    /// </summary>
    [Fact]
    public void ATelescopingPlatesSectionsCoverWhatIsOutOfIt()
    {
        const float length = 160;
        var telescope = new RampExtension("inner.mesh", 88);
        for (float out_ = 0; out_ <= length; out_ += 0.5f)
        {
            var (outer, inner) = telescope.Sections(out_, length);

            Assert.Equal(out_, outer.To, 3);
            Assert.True(inner.To <= outer.To + Tolerance && inner.To >= outer.From - Tolerance, $"a gap between them at {out_}");
            Assert.True(MathF.Min(inner.From, outer.From) <= Tolerance, $"a gap at the hinge at {out_}");
        }
    }

    /// <summary>
    /// A ramp's id is what an order and a save name it by; <see cref="VehicleDefinition.Ramp"/> and <see cref="RampDefinition.AtFront"/> are how a
    /// mod with one ramp says it.
    /// </summary>
    [Fact]
    public void ARampGoesByItsSideUnlessNamedAndASingleOneIsTheFirst()
    {
        Assert.Equal(("back", "starboard", "left"), (new RampDefinition(Hinge, 1, 1).Id, Tilting(RampSide.Starboard).Id, (Tilting(RampSide.Port) with { Id = "left" }).Id));
        Assert.Equal("front", new RampDefinition(Hinge, 1, 1) { AtFront = true }.Id);

        var one = Tilting(RampSide.Back);
        var car = TestVehicles.Car() with { Ramp = one };
        Assert.Equal([one], car.Ramps);
        Assert.Same(one, (car with { Ramps = [one, Tilting(RampSide.Port)] }).Ramp);
        Assert.Empty((car with { Ramp = null }).Ramps);
    }
}
