using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

public class RampGeometryTests
{
    const float Length = 20, Tolerance = 0.01f;
    static readonly Vector3 Hinge = new(0, 5, -18);

    static void Near(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < Tolerance, $"{expected} vs {actual}");

    [Fact]
    public void ATiltingRampStandsUpOverItsHingeWhenStowedAndLiesBelowAndBehindItWhenLowered()
    {
        var ramp = new RampDefinition(Hinge, 10, Length) { Lowered = 0.5f };

        Near(Hinge + new Vector3(0, Length, 0), ramp.Edge(0, 1));
        var down = ramp.Edge(1, 1);
        Assert.True(down.Y < Hinge.Y);
        Assert.True(down.Z < Hinge.Z);
        Assert.Equal(Length, Vector3.Distance(Hinge, down), 0.01f);
    }

    [Fact]
    public void ARampAtTheFrontLowersTheOtherWay()
    {
        var ramp = new RampDefinition(new Vector3(0, 5, 18), 10, Length) { AtFront = true };

        var down = ramp.Edge(1, 1);

        Assert.True(down.Z > 18);
        Assert.True(down.Y < 5);
    }

    [Fact]
    public void ALongerFitLengthensTheLoweredPlateButNotTheStowedOne()
    {
        var ramp = new RampDefinition(Hinge, 10, Length);

        Assert.Equal(Length, ramp.Plate(0, 1.5f).Length, Tolerance);
        Assert.Equal(Length * 1.5f, ramp.Plate(1, 1.5f).Length, Tolerance);
    }

    [Fact]
    public void ASlidingRampLiesInsideTheBodyWithItsEdgeAtTheHingeAndEndsAtItsLengthFromIt()
    {
        var ramp = new RampDefinition(Hinge, 10, Length) { Slides = true, Lowered = 0.4f };
        const float fit = 0.3f;

        Near(Hinge, ramp.Edge(0, fit));
        var out_ = ramp.Edge(1, fit);
        Assert.Equal(Length, Vector3.Distance(Hinge, out_), 0.01f);
        Assert.Equal(Hinge.Y - Length * MathF.Sin(fit), out_.Y, 0.01f);
    }

    [Fact]
    public void AGateStandsOnTheHingeWhileStowedAndHasSunkBeforeThePlateMoves()
    {
        var ramp = new RampDefinition(Hinge, 10, Length) { Gate = new RampGate(8) { Sink = 9, Thickness = 2 } };

        var up = ramp.GateAt(0)!.Value;
        var sunk = ramp.GateAt(ramp.GateEnd)!.Value;

        Assert.Equal(Hinge.Y, up.Y, Tolerance);
        Assert.Equal(Hinge.Y - 9, sunk.Y, Tolerance);
        Assert.Equal(Hinge.Z, up.Z - ramp.Out * 1, Tolerance);
        Assert.Null(new RampDefinition(Hinge, 10, Length).GateAt(0.5f));
    }

    [Fact]
    public void TheBodyKneelsByItsFullAmountOnceThePlateStartsToTilt()
    {
        var ramp = new RampDefinition(Hinge, 10, Length) { Kneel = 6, Slides = true, Gate = new RampGate(8) { Sink = 9 } };

        Assert.Equal(0, ramp.Kneeled(0), Tolerance);
        Assert.Equal(6, ramp.Kneeled(ramp.TiltStart), Tolerance);
        Assert.Equal(6, ramp.Kneeled(1), Tolerance);
        Assert.InRange(ramp.Kneeled(ramp.TiltStart / 2), 0.1f, 5.9f);
    }
}
