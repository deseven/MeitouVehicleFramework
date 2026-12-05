using System.Numerics;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

public class PartMotionTests
{
    const float Tolerance = 1e-4f;
    static readonly Vector3 Pivot = new(1, 2, 3), Offset = new(4, 2, 7);

    static VehiclePart Part(Quaternion? rotation = null) => new("mesh") { Offset = Offset, Rotation = rotation ?? Quaternion.Identity };

    static PartMotion Turning(Vector3? axis = null, float turn = MathF.PI / 2) =>
        new(PartInput.Steer) { Pivot = Pivot, Axis = axis ?? Vector3.UnitY, Turn = turn };

    static void AssertSame(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < Tolerance, $"{actual} is not {expected}");

    static float AngleBetween(Quaternion a, Quaternion b) => 2 * MathF.Acos(Math.Min(1, MathF.Abs(Quaternion.Dot(a, b))));

    [Fact]
    public void AMotionAtInputZeroLeavesThePartWhereItsOffsetAndRotationSayItIs()
    {
        var part = Part(Quaternion.CreateFromYawPitchRoll(0.4f, 0.2f, 0.1f));
        var motion = Turning() with { Slide = new Vector3(0, 0, 5) };

        var (turn, origin) = VehicleDrawing.Moved(part, motion, 0);

        AssertSame(part.Offset, origin);
        Assert.True(AngleBetween(part.Rotation, turn) < Tolerance);
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(1f)]
    [InlineData(-2.3f)]
    public void ATurnSwingsTheOriginRoundThePivotAtTheSameDistanceAndInTheSamePlane(float value)
    {
        var (_, origin) = VehicleDrawing.Moved(Part(), Turning(), value);

        Assert.Equal(Vector3.Distance(Offset, Pivot), Vector3.Distance(origin, Pivot), Tolerance);
        Assert.Equal(Offset.Y, origin.Y, Tolerance);
    }

    [Fact]
    public void ATurnTurnsThePartByTheInputTimesTheTurn()
    {
        var part = Part(Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f));

        var (turn, _) = VehicleDrawing.Moved(part, Turning(Vector3.UnitY, 0.5f), 1.2f);

        var expected = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.6f) * part.Rotation;
        Assert.True(AngleBetween(expected, turn) < Tolerance);
    }

    [Fact]
    public void AnAxisNeedNotBeOfUnitLength()
    {
        var (turnLong, originLong) = VehicleDrawing.Moved(Part(), Turning(new Vector3(0, 5, 0)), 0.7f);
        var (turnUnit, originUnit) = VehicleDrawing.Moved(Part(), Turning(Vector3.UnitY), 0.7f);

        AssertSame(originUnit, originLong);
        Assert.True(AngleBetween(turnUnit, turnLong) < Tolerance);
    }

    [Fact]
    public void APartAtThePivotTurnsInPlace()
    {
        var part = new VehiclePart("mesh") { Offset = Pivot };

        var (_, origin) = VehicleDrawing.Moved(part, Turning(), 1.7f);

        AssertSame(Pivot, origin);
    }

    [Fact]
    public void ASlideMovesThePartAlongItByTheInputWithoutTurningIt()
    {
        var motion = new PartMotion(PartInput.Ramp) { Slide = new Vector3(0, 0, 2) };
        var part = Part(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.5f));

        var (turn, origin) = VehicleDrawing.Moved(part, motion, 1.5f);

        AssertSame(Offset + new Vector3(0, 0, 3), origin);
        Assert.True(AngleBetween(part.Rotation, turn) < Tolerance);
    }

    [Theory]
    [InlineData(0f, 3f)]
    [InlineData(1f, 0f)]
    public void AZeroTurnOrAZeroAxisIsHarmlessAndGivesNoNaN(float turnPerUnit, float axisLength)
    {
        var motion = Turning(Vector3.UnitY * axisLength, turnPerUnit) with { Slide = new Vector3(1, 0, 0) };

        var (turn, origin) = VehicleDrawing.Moved(Part(), motion, 2);

        AssertSame(Offset + new Vector3(2, 0, 0), origin);
        Assert.False(float.IsNaN(turn.X + turn.Y + turn.Z + turn.W));
        Assert.True(AngleBetween(Quaternion.Identity, turn) < Tolerance);
    }
}
