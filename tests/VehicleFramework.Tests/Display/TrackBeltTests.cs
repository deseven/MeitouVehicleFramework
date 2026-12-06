using System.Numerics;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// A track's belt: the line round its wheels and where its links and wheels are drawn as it runs.
/// </summary>
public class TrackBeltTests
{
    const float Tolerance = 1e-3f, Lift = 0.2f;

    /// <summary>
    /// A triangle unit: the sprocket on the hub, an idler low ahead and one low behind.
    /// </summary>
    static TrackWheel[] Triangle() =>
    [
        new(new Vector2(0, 0), 2) { Mesh = "sprocket" },
        new(new Vector2(4.5f, -3.5f), 1.1f) { Mesh = "idler" },
        new(new Vector2(-4.5f, -3.5f), 1.1f),
    ];

    static TrackDefinition Track(params TrackWheel[] wheels) => new("link") { Wheels = wheels, Links = 20, Lift = Lift };

    [Fact]
    public void ABeltRoundTwoEqualWheelsIsTwoRunsAndOneTurn()
    {
        var belt = new TrackBelt(Track(new TrackWheel(new Vector2(-5, 0), 1), new TrackWheel(new Vector2(5, 0), 1)));

        Assert.Equal(2 * 10 + MathF.Tau * (1 + Lift), belt.Length, Tolerance);
    }

    [Fact]
    public void TheLineIsTheSameWhicheverWayRoundTheWheelsAreGiven()
    {
        var wheels = Triangle();

        Assert.Equal(new TrackBelt(Track(wheels)).Length, new TrackBelt(Track([.. wheels.Reverse()])).Length, Tolerance);
    }

    [Fact]
    public void EveryPointOfTheLineLiesOnOrOutsideEveryWheelsRimAndTheLineClosesWithoutAJump()
    {
        var wheels = Triangle();
        var belt = new TrackBelt(Track(wheels));
        const int steps = 400;
        var last = belt.Point(0).At;

        for (int i = 1; i <= steps; i++)
        {
            var (at, outside) = belt.Point(belt.Length * i / steps);
            Assert.Equal(1, outside.Length(), Tolerance);
            Assert.All(wheels, w => Assert.True(Vector2.Distance(at, w.Centre) > w.Radius + Lift - Tolerance, $"{at} is inside the wheel at {w.Centre}"));
            Assert.True(Vector2.Distance(at, last) < 2 * belt.Length / steps, $"a jump from {last} to {at}");
            last = at;
        }
    }

    [Fact]
    public void TheSoleUnderTheIdlersIsFlatAndFacesDown()
    {
        var belt = new TrackBelt(Track(Triangle()));
        float sole = -3.5f - 1.1f - Lift;

        var under = Enumerable.Range(0, 400).Select(i => belt.Point(belt.Length * i / 400)).Where(p => MathF.Abs(p.At.X) < 4).Where(p => p.At.Y < -3.5f).ToList();

        Assert.NotEmpty(under);
        Assert.All(under, p => Assert.Equal(sole, p.At.Y, Tolerance));
        Assert.All(under, p => Assert.Equal(-1, p.Out.Y, Tolerance));
    }

    static List<(string Mesh, Quaternion Turn, Vector3 At)> Pieces(TrackDefinition track, double travel, bool mirrored = false)
    {
        var pieces = new List<(string Mesh, Quaternion Turn, Vector3 At)>();
        TrackBelt.Pieces(track, travel, mirrored, pieces);
        return pieces;
    }

    [Fact]
    public void AUnitHasEveryLinkAndEveryDrawnWheel()
    {
        var pieces = Pieces(Track(Triangle()), 0);

        Assert.Equal(20, pieces.Count(p => p.Mesh == "link"));
        Assert.Equal(2, pieces.Count(p => p.Mesh != "link"));
        Assert.All(pieces, p => Assert.Equal(0, p.At.X, Tolerance));
    }

    /// <summary>
    /// The top of a belt rolling forward goes forward, its sole back, and a link's outer face (its y) points away from the unit.
    /// </summary>
    [Fact]
    public void RollingForwardTheLinkOnTopMovesAheadAndFacesUp()
    {
        var track = Track(Triangle());
        const float step = 0.3f;

        var before = Pieces(track, 0).Where(p => p.Mesh == "link").MaxBy(p => p.At.Y);
        var after = Pieces(track, step).Where(p => p.Mesh == "link").MinBy(p => Vector3.Distance(p.At, before.At));

        Assert.True(after.At.Z > before.At.Z, $"the top link went from z {before.At.Z} to {after.At.Z}");
        Assert.True(Vector3.Transform(Vector3.UnitY, before.Turn).Y > 0.9f);
    }

    [Fact]
    public void ABeltRunOnByOneLinkLooksAsItDid()
    {
        var track = Track(Triangle());
        double pitch = new TrackBelt(track).Length / track.Links;

        var before = Pieces(track, 0).Where(p => p.Mesh == "link").ToList();
        var after = Pieces(track, pitch).Where(p => p.Mesh == "link").ToList();

        Assert.All(before, b => Assert.Contains(after, a => Vector3.Distance(a.At, b.At) < 0.01f));
    }

    /// <summary>
    /// A mirrored unit is drawn turned half round, so in its own space its belt and wheels run the other way.
    /// </summary>
    [Fact]
    public void AMirroredUnitRunsTheOtherWayInItsOwnSpace()
    {
        var track = Track(Triangle());

        var plain = Pieces(track, 0.7).First(p => p.Mesh == "sprocket");
        var mirrored = Pieces(track, 0.7, mirrored: true).First(p => p.Mesh == "sprocket");

        Assert.True(Quaternion.Dot(plain.Turn, Quaternion.Conjugate(mirrored.Turn)) > 0.9999f);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ATrackNeedsLinksAndAtLeastTwoWheels(int wheels)
    {
        var track = Track([.. Triangle().Take(wheels)]);

        Assert.NotNull(track.Problem());
        Assert.Null(Track(Triangle()).Problem());
    }

    [Fact]
    public void AWheelRisenIntoALongBeltBendsItsLineInsteadOfBeingGoneRoundTheOtherWay()
    {
        // Two end wheels, one between them on the lower run (level with them, then risen by 1) and a roller over them.
        var track = Track(new TrackWheel(new Vector2(-10, 0), 1), new TrackWheel(new Vector2(0, 0), 1), new TrackWheel(new Vector2(10, 0), 1),
            new TrackWheel(new Vector2(0, 4), 1));
        float level = new TrackBelt(track, [new(-10, 0), new(0, 0), new(10, 0), new(0, 4)]).Length;
        var risen = new TrackBelt(track, [new(-10, 0), new(0, 1), new(10, 0), new(0, 4)]);

        Assert.InRange(risen.Length, level, level + 1);
        Assert.Contains(Enumerable.Range(0, 400).Select(i => risen.Point(risen.Length * i / 400).At), p => MathF.Abs(p.X) < 0.5f && p.Y is > -0.5f and < 0);
    }
}
