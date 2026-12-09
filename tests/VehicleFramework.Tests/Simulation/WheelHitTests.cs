using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A wheel's load goes where its sweep touched, and only where the wheel reaches: a point the physics reports far off would spin the body.
/// </summary>
public class WheelHitTests
{
    static readonly Vector3 Centre = new(100, 50, -20);
    const float Radius = 3.6f, Width = 2.4f;

    [Fact]
    public void APointOnTheWheelIsKept()
    {
        var under = Centre - Vector3.UnitY * Radius;
        Assert.Equal(under, VehicleDynamics.HitPoint(under, Centre, Vector3.UnitY, Radius, Width));
    }

    [Theory]
    [InlineData(-1.34e10f, -7.44e12f, -4.21e11f)]
    [InlineData(float.PositiveInfinity, 0, 0)]
    [InlineData(float.NaN, 0, 0)]
    public void AFarPointIsTakenAsTheWheelsTowardTheHit(float x, float y, float z)
    {
        var wall = Vector3.Normalize(new Vector3(0.9f, 0, -0.42f));
        var point = VehicleDynamics.HitPoint(new Vector3(x, y, z), Centre, wall, Radius, Width);

        Assert.Equal(Radius, Vector3.Distance(point, Centre), 3);
        Assert.True(Vector3.Dot(point - Centre, wall) < 0, "the point lies on the wheel's side toward the hit, against the normal");
    }
}
