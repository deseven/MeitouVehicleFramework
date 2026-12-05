using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

public class GroundPathTests
{
    const float Land = SyntheticWorld.Land, WallTop = SyntheticWorld.WallTop, HalfWidth = 10;

    static bool InWall(float x, float z) => x is >= 300 and <= 340 && z is not (>= 200 and <= 260);

    static bool InRing(float x, float z) =>
        SyntheticWorld.Inside(x, z, 540, -60, 660, 60) && !SyntheticWorld.Inside(x, z, 585, -15, 615, 15);

    static GroundMap MapOf(Func<float, float, float> height) => new(SyntheticWorld.Terrain(height), null);

    static float WithWall(float x, float z) => InWall(x, z) || InRing(x, z) ? WallTop : Land;

    static GroundPaths.Ask Ask(Vector3 from, Vector3 to, IReadOnlyList<GroundPaths.Block>? blocks = null) =>
        new(from, Vector2.UnitX, to, true, null, HalfWidth, 0, blocks ?? []);

    static Vector3 At(float x, float z) => new(x, Land, z);

    [Fact]
    public void OnOpenFlatGroundThePathIsNotMuchLongerThanTheStraightLine()
    {
        var map = MapOf((_, _) => Land);
        var from = At(0, 0);
        var to = At(600, 200);

        var found = GroundPaths.Find(map, Ask(from, to));

        Assert.True(found.Reached);
        Assert.Equal(from, found.Points[0]);
        Assert.True(SyntheticWorld.Flat(found.Points[^1], to) <= GroundMap.Cell);
        Assert.True(SyntheticWorld.Length(found.Points) <= SyntheticWorld.Flat(from, to) * 1.05f);
    }

    [Fact]
    public void ThePathGoesThroughTheGapInAWallAndNeverIntoTheWall()
    {
        var map = MapOf(WithWall);
        var from = At(0, 0);
        var to = At(500, 0);

        var found = GroundPaths.Find(map, Ask(from, to));

        Assert.True(found.Reached);
        Assert.Contains(SyntheticWorld.Samples(found.Points, 2), p => p.X is > 300 and < 340);
        foreach (var p in SyntheticWorld.Samples(found.Points, 2))
            Assert.False(InWall(p.X, p.Z), $"{p} is in the wall");

        Assert.True(SyntheticWorld.Length(found.Points) <= SyntheticWorld.Flat(from, to) * 1.6f);
    }

    [Fact]
    public void AGoalInsideAClosedRingGetsAPathThatStopsOutsideIt()
    {
        var map = MapOf(WithWall);
        var to = At(600, 0);

        var found = GroundPaths.Find(map, Ask(At(500, 0), to));

        Assert.NotEmpty(found.Points);
        foreach (var p in SyntheticWorld.Samples(found.Points, 2))
            Assert.False(SyntheticWorld.Inside(p.X, p.Z, 540, -60, 660, 60), $"{p} got into the ring");
    }

    [Fact]
    public void AGoalInARoomyPocketBehindAWallGetsNoLastLegThroughTheWall()
    {
        // The pocket is wide enough for the vehicle to stand in, so the goal itself has room: only the way in is shut, and the search
        // ends just outside the wall, near enough to the goal to count as there.
        static bool Shut(float x, float z) =>
            SyntheticWorld.Inside(x, z, 520, -130, 680, 130) && !SyntheticWorld.Inside(x, z, 550, -100, 650, 100);
        var map = MapOf((x, z) => Shut(x, z) ? WallTop : Land);

        var found = GroundPaths.Find(map, Ask(At(420, 0), At(590, 0)));

        Assert.NotEmpty(found.Points);
        foreach (var p in SyntheticWorld.Samples(found.Points, 2))
            Assert.False(SyntheticWorld.Inside(p.X, p.Z, 520, -130, 680, 130), $"{p} got into the ring");
    }

    [Fact]
    public void AClosedPatchIsDrivenRoundNotThrough()
    {
        var map = MapOf((_, _) => Land);
        var patch = new GroundPaths.Block(new Vector2(300, 0), 80);

        var found = GroundPaths.Find(map, Ask(At(0, 0), At(600, 0), [patch]));

        Assert.True(found.Reached);
        foreach (var p in SyntheticWorld.Samples(found.Points, 2))
            Assert.True(Vector2.Distance(new(p.X, p.Z), patch.At) >= patch.Radius, $"{p} is on the closed patch");
    }

    [Fact]
    public void TheSameQuestionGivesTheSamePath()
    {
        var map = MapOf(WithWall);

        var first = GroundPaths.Find(map, Ask(At(0, 0), At(500, 0)));
        var second = GroundPaths.Find(MapOf(WithWall), Ask(At(0, 0), At(500, 0)));

        Assert.Equal(first.Points, second.Points);
        Assert.Equal(first.Costs, second.Costs);
    }

    [Fact]
    public void GroundTooSteepOrWaterTooDeepIsClosedAndASlopeCostsMoreTheSteeperItIs()
    {
        float previous = 0;
        for (float slope = 0; slope <= 0.57f; slope += 0.05f)
        {
            float cost = GroundMap.Cost(slope, 0);
            Assert.True(cost >= previous);
            previous = cost;
        }

        Assert.Equal(GroundMap.Closed, GroundMap.Cost(0.6f, 0));
        Assert.Equal(GroundMap.Closed, GroundMap.Cost(0, 30));
        Assert.True(GroundMap.Cost(0, 3) > GroundMap.Cost(0, 0));
    }

    [Fact]
    public void TheMapClosesALakeAndACliffAndLeavesFlatGroundOpen()
    {
        float Ground(float x, float z) => x is >= 400 and < 600 ? WorldWater.Height - 40 : x >= 1000 ? WallTop : Land;
        var map = MapOf(Ground);

        Assert.NotEqual(GroundMap.Closed, map.CellAt(5, 5).Cost);
        Assert.Equal(GroundMap.Closed, map.CellAt(50, 5).Cost);
        Assert.Equal(GroundMap.Closed, map.CellAt(99, 5).Cost);
    }

    [Fact]
    public void AGoalOnOpenGroundIsLeftWhereItIs()
    {
        var map = MapOf((_, _) => Land);
        var goal = At(500, 500);

        Assert.Equal(goal, GoalFit.Find(map, goal, 30, SyntheticWorld.AnyClimb));
    }

    [Fact]
    public void AGoalInsideALakeMovesToGroundWithRoomRoundIt()
    {
        const float room = 40;
        float Lake(float x, float z) => Vector2.Distance(new(x, z), new(500, 500)) < 200 ? WorldWater.Height - 40 : Land;
        var map = MapOf(Lake);
        var goal = At(500, 500);

        var fit = GoalFit.Find(map, goal, room, SyntheticWorld.AnyClimb);

        Assert.NotEqual(goal, fit);
        Assert.True(Lake(fit.X, fit.Z) == Land);
        for (float angle = 0; angle < MathF.Tau; angle += 0.5f)
        {
            float x = fit.X + MathF.Cos(angle) * room, z = fit.Z + MathF.Sin(angle) * room;
            Assert.NotEqual(GroundMap.Closed, map.CellAt(GroundMap.CellOf(x), GroundMap.CellOf(z)).Cost);
        }
    }
}
