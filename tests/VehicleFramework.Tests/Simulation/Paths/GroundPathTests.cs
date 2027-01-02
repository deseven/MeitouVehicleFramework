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
    public void ADearPatchIsDrivenRoundWhereThereIsRoomAndThroughWhereItIsTheOnlyWay()
    {
        var open = GroundPaths.Find(MapOf((_, _) => Land), Ask(At(0, 0), At(600, 0), [new GroundPaths.Block(new Vector2(300, 0), 80, 8)]));

        Assert.True(open.Reached);
        foreach (var p in SyntheticWorld.Samples(open.Points, 2))
            Assert.True(Vector2.Distance(new(p.X, p.Z), new Vector2(300, 0)) >= 80 - GroundMap.Cell, $"{p} is on the dear patch");

        var gap = new GroundPaths.Block(new Vector2(320, 230), 60, 8);
        var shut = GroundPaths.Find(MapOf(WithWall), Ask(At(0, 0), At(500, 0), [gap]));
        var closed = GroundPaths.Find(MapOf(WithWall), Ask(At(0, 0), At(500, 0), [gap with { Cost = 0 }]));

        Assert.True(shut.Reached);
        Assert.Contains(SyntheticWorld.Samples(shut.Points, 2), p => p.X is > 300 and < 340);
        Assert.False(closed.Reached);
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
    public void TheMapClosesALakeAndACliffAndLeavesFlatGroundOpen()
    {
        float Ground(float x, float z) => x is >= 400 and < 600 ? WorldWater.Height - 40 : x >= 1000 ? WallTop : Land;
        var map = MapOf(Ground);

        Assert.NotEqual(GroundMap.Closed, map.CellAt(5, 5).Cost);
        Assert.Equal(GroundMap.Closed, map.CellAt(50, 5).Cost);
        Assert.Equal(GroundMap.Closed, map.CellAt(99, 5).Cost);
    }

    [Fact]
    public void AGoalInsideALakeMovesToGroundWithRoomRoundItAndOneOnOpenGroundStays()
    {
        const float room = 40;
        float Lake(float x, float z) => Vector2.Distance(new(x, z), new(500, 500)) < 200 ? WorldWater.Height - 40 : Land;
        var map = MapOf(Lake);
        var goal = At(500, 500);

        var fit = GoalFit.Find(map, goal, room, SyntheticWorld.AnyClimb);

        Assert.NotEqual(goal, fit);
        Assert.Equal(At(900, 900), GoalFit.Find(map, At(900, 900), room, SyntheticWorld.AnyClimb));
        Assert.True(Lake(fit.X, fit.Z) == Land);
        for (float angle = 0; angle < MathF.Tau; angle += 0.5f)
        {
            float x = fit.X + MathF.Cos(angle) * room, z = fit.Z + MathF.Sin(angle) * room;
            Assert.NotEqual(GroundMap.Closed, map.CellAt(GroundMap.CellOf(x), GroundMap.CellOf(z)).Cost);
        }
    }

    /// <summary>
    /// A bank rising 0.4 to the north (well above the water everywhere), crossed from west to east: with a limit on the ground's tilt
    /// across its way (a vehicle that tips), every straight leg of the way leans across no more than that, slanting up and down the bank
    /// when the limit lets it get there that way at all; without one the way runs straight along the bank.
    /// </summary>
    [Theory]
    [InlineData(0.3f, true)]
    [InlineData(0.15f, false)]
    public void AWayOverABankLeansAcrossNoMoreThanTheVehicleTakes(float tilt, bool reached)
    {
        const float grade = 0.4f, rise = 1000;
        var map = MapOf((_, z) => Land + grade * (z + rise));
        Vector3 On(float x, float z) => new(x, Land + grade * (z + rise), z);
        var from = On(0, 0);
        var to = On(600, 0);

        var free = GroundPaths.Find(map, Ask(from, to));
        var held = GroundPaths.Find(map, Ask(from, to) with { Tilt = tilt });

        Assert.True(free.Reached);
        Assert.Contains(Legs(free.Points), leg => Across(leg) > tilt);
        Assert.Equal(reached, held.Reached);
        Assert.All(Legs(held.Points), leg => Assert.True(Across(leg) <= tilt + 0.02f, $"a leg {leg} leans {Across(leg):0.00} across"));

        static float Across(Vector2 leg) => grade * MathF.Abs(leg.X) / leg.Length();
    }

    /// <summary>
    /// A ridge whose faces are steeper than the map leaves open (40 degrees), the vehicle standing halfway up its west face: its way leaves
    /// the face down its fall line (never up), then goes on to a goal on the flat west of it; a goal past the ridge (no way round) is no way,
    /// and the way off the face is not taken for one.
    /// </summary>
    [Theory]
    [InlineData(-400f, true)]
    [InlineData(900f, false)]
    public void AStartOnGroundTooSteepForTheMapLeavesItDownTheFallLine(float goalX, bool reached)
    {
        const float grade = 0.84f, peak = 400, high = 300;
        static float Ridge(float x, float _) => Land + MathF.Max(0, high - MathF.Abs(x - peak) * grade);
        var map = MapOf(Ridge);
        var from = new Vector3(peak - 180, Ridge(peak - 180, 0), 0);
        Assert.Equal(GroundMap.Closed, map.CellAt(GroundMap.CellOf(from.X), GroundMap.CellOf(from.Z)).Cost);

        var found = GroundPaths.Find(map, Ask(from, new Vector3(goalX, Ridge(goalX, 0), 0)));

        Assert.Equal(reached, found.Reached);
        if (!reached)
        {
            Assert.Empty(found.Points);
            return;
        }

        Assert.Equal(from, found.Points[0]);
        Assert.True(found.Points[1].Y < from.Y, $"it set off up the face to {found.Points[1]}");
        foreach (var p in SyntheticWorld.Samples(found.Points, 2))
            Assert.True(Ridge(p.X, p.Z) <= from.Y + 1, $"{p} lies above where it started");

        // Off the face along the fall line (west), not across it.
        var first = found.Points.First(p => map.CellAt(GroundMap.CellOf(p.X), GroundMap.CellOf(p.Z)).Cost != GroundMap.Closed);
        Assert.True(MathF.Abs(first.Z - from.Z) < 0.5f * MathF.Abs(first.X - from.X), $"it left the face at {first}");
        Assert.True(found.Costs[1] > 1, "the way off the face is not driven at speed");
    }

    /// <summary>
    /// A start inside a closed patch (a spot closed round where the vehicle stands) gets out of it the shortest way and on to its goal.
    /// </summary>
    [Fact]
    public void AStartInsideAClosedPatchGetsOutOfIt()
    {
        var map = MapOf((_, _) => Land);
        var from = At(0, 0);
        var found = GroundPaths.Find(map, Ask(from, At(400, 0), [new GroundPaths.Block(new Vector2(-20, 0), 60)]));

        Assert.True(found.Reached);
        Assert.True(found.Points[1].X > from.X, $"it left the patch toward its middle, to {found.Points[1]}");
    }

    /// <summary>
    /// One that can't back out of a bend, heading +x: to wherever it is sent it sets off ahead and gets round every bend of its way in one go, clear of the walls,
    /// where another's way turns on the spot somewhere.
    /// </summary>
    [Fact]
    public void AWayInOneGoHasNoBendTighterThanItsCircle()
    {
        const float circle = 90;
        var map = MapOf(WithWall);
        bool tighter = false;
        foreach (var to in new[] { At(500, 0), At(400, 130), At(-200, 40), At(-100, -300), At(60, 150), At(450, -350) })
        {
            var ask = Ask(At(0, 0), to) with { Turn = circle };
            var found = GroundPaths.Find(map, ask with { InOneGo = true });
            Assert.True(found.Reached, $"no way to {to}");
            Assert.True(SyntheticWorld.Flat(found.Points[^1], to) <= 2 * GroundMap.Cell, $"it ends at {found.Points[^1]}, not {to}");
            Assert.True(found.Points[1].X > MathF.Abs(found.Points[1].Z), $"it sets off to {found.Points[1]}");
            Assert.Null(SyntheticWorld.TooTight(found.Points, 0.8f * circle));
            Assert.All(SyntheticWorld.Samples(found.Points, 2), p => Assert.False(InWall(p.X, p.Z) || InRing(p.X, p.Z), $"{p} is in a wall"));
            tighter |= SyntheticWorld.TooTight(GroundPaths.Find(map, ask).Points, 0.5f * circle) is not null;
        }

        Assert.True(tighter);
    }

    /// <summary>
    /// Its nose in the closed end of a lane too narrow to turn in: no way in one go, and the same as another's where any will do.
    /// </summary>
    [Fact]
    public void OutOfADeadEndThereIsNoWayInOneGo()
    {
        var map = MapOf((x, z) => x is > -400 and < 60 && MathF.Abs(z) is > 50 and < 80 || x is >= 30 and < 60 && MathF.Abs(z) < 80 ? WallTop : Land);
        var ask = Ask(At(-40, 0), At(-600, 0)) with { Turn = 90 };
        var any = GroundPaths.Find(map, ask);

        Assert.True(any.Reached);
        Assert.Empty(GroundPaths.Find(map, ask with { InOneGo = true }).Points);
        Assert.Equal(any.Points, GroundPaths.Find(map, ask with { InOneGo = true, OrAny = true }).Points);
    }

    static IEnumerable<Vector2> Legs(IReadOnlyList<Vector3> points)
    {
        for (int i = 1; i < points.Count; i++)
        {
            var leg = new Vector2(points[i].X - points[i - 1].X, points[i].Z - points[i - 1].Z);
            if (leg.Length() > GroundMap.Cell) yield return leg;
        }
    }
}
