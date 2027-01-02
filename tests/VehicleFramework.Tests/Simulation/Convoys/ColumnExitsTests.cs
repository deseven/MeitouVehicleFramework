using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

/// <summary>
/// A parked vehicle's way out of a cluster (<see cref="ColumnExits"/>): found where there is room, never through another body, backing first
/// when only its rear is free, none when it is boxed in.
/// </summary>
public class ColumnExitsTests
{
    const float Length = 40, Width = 18, Turning = 50;
    /// <summary>
    /// The way out: toward -z (the vehicles face +z, away from it).
    /// </summary>
    static readonly Vector2 Way = -Vector2.UnitY;

    static ColumnExits.Body At(float x, float z) => new(new Vector2(x, z), Vector2.UnitY, Length, Width);

    static List<ColumnExits.Disc> Blocks(params ColumnExits.Body[] bodies)
    {
        var discs = new List<ColumnExits.Disc>();
        foreach (var b in bodies) ColumnExits.Discs(b, discs);
        return discs;
    }

    /// <summary>
    /// Whether the body driven along <paramref name="points"/> (heading along them) stays clear of <paramref name="blocks"/>.
    /// </summary>
    static bool Clear(IReadOnlyList<Vector2> points, IReadOnlyList<ColumnExits.Disc> blocks)
    {
        var swept = new List<ColumnExits.Disc>();
        ColumnExits.Sweep(points, 1, Length, Width, swept);
        return swept.All(s => blocks.All(b => Vector2.Distance(s.At, b.At) > s.Radius + b.Radius));
    }

    [Fact]
    public void ALoneVehicleTurnsRoundAndEndsPastTheFrontFacingTheWay()
    {
        var way = ColumnExits.Find(At(0, 0), Turning, Way, 0, [], null);

        Assert.NotNull(way);
        Assert.Equal(0, way.Back);
        var end = way.Points[^1] - way.Points[^2];
        Assert.True(Vector2.Dot(Vector2.Normalize(end), Way) > 0.95f);
        Assert.True(Vector2.Dot(way.Points[^1], Way) >= 0);
    }

    [Fact]
    public void ItsSweptBodyKeepsClearOfTheOthers()
    {
        // Neighbours on both sides, open ahead and behind.
        const float apart = Width + 8;
        var blocks = Blocks(At(-apart, 0), At(apart, 0), At(-apart, -Length - 6), At(apart, -Length - 6));
        var way = ColumnExits.Find(At(0, 0), Turning, Way, 0, blocks, null);

        Assert.NotNull(way);
        Assert.True(Clear(way.Points, blocks));
    }

    [Fact]
    public void BlockedAheadItBacksOutFirst()
    {
        // A row of bodies just ahead of its nose; the way out is to its right.
        var blocks = Blocks(At(-Width - 3, Length + 3), At(0, Length + 3), At(Width + 3, Length + 3), At(2 * (Width + 3), Length + 3));
        var way = ColumnExits.Find(At(0, 0), Turning, Vector2.UnitX, 0, blocks, null);

        Assert.NotNull(way);
        Assert.True(way.Back > 0);
        var start = way.Points[0];
        Assert.Equal(-way.Back, start.Y, 0.01f);
        Assert.True(Clear(way.Points, blocks));
    }

    [Fact]
    public void BoxedInItHasNone()
    {
        var blocks = Blocks(At(0, Length + 3), At(0, -Length - 3), At(-Width - 3, 0), At(Width + 3, 0),
            At(-Width - 3, Length + 3), At(Width + 3, Length + 3), At(-Width - 3, -Length - 3), At(Width + 3, -Length - 3));

        Assert.Null(ColumnExits.Find(At(0, 0), Turning, Way, 0, blocks, null));
    }

    [Fact]
    public void BadGroundIsNoWayOut()
    {
        // Only a strip round the body is open.
        Assert.Null(ColumnExits.Find(At(0, 0), Turning, Way, 0, [], p => p.Length() < Length));
    }

    /// <summary>
    /// Parked 0.3 m from a neighbour on each side, one a little ahead of it and the other a little behind: it slides out straight ahead
    /// between them (measured from where its discs stood, they came abreast of the neighbours' as it went and it had no way out).
    /// </summary>
    [Theory]
    [InlineData(8f)]
    [InlineData(20f)]
    public void SqueezedBetweenTwoParkedOffsetAlongItSlidesOutAhead(float offset)
    {
        var blocks = Blocks(At(-Width - 3, offset), At(Width + 3, -offset));
        var way = ColumnExits.Find(At(0, 0), Turning, Vector2.UnitY, 30, blocks, null);

        Assert.NotNull(way);
        Assert.Equal(0, way.Back);
        Assert.All(way.Points, p => Assert.True(MathF.Abs(p.X) < 1, $"it left the lane at {p}"));
    }
}
