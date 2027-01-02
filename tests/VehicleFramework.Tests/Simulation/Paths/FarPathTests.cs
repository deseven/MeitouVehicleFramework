using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

public class FarPathTests
{
    const float Land = SyntheticWorld.Land, WallTop = SyntheticWorld.WallTop;

    /// <summary>
    /// A wall across the way, 800 thick, with a gap in it: the far searches' cells are 50 and 200 units.
    /// </summary>
    static bool InWall(float x, float z) => x is >= 3000 and <= 3800 && z is not (>= 1200 and <= 2200);

    static float WithWall(float x, float z) => InWall(x, z) ? WallTop : Land;

    static Vector3 At(float x, float z) => new(x, Land, z);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFarSearchFindsTheGapAndStaysOutOfTheWall(bool trip)
    {
        var terrain = SyntheticWorld.Terrain(WithWall);
        bool reached;
        IReadOnlyList<Vector3> points;
        if (trip) (points, reached, _) = TripPaths.Find(new TripPaths.Map(terrain, null, null), At(0, 0), At(7000, 0), SyntheticWorld.AnyClimb, [], () => false);
        else (points, reached) = CoarsePaths.Find(new CoarsePaths.Map(terrain), null, At(0, 0), At(7000, 0));

        Assert.True(reached);
        Assert.Contains(SyntheticWorld.Samples(points, 20), p => p.X is > 3000 and < 3800);
        Assert.All(SyntheticWorld.Samples(points, 20), p => Assert.False(InWall(p.X, p.Z), $"{p} is in the wall"));
    }

    [Fact]
    public void WhatAFarSearchKeepsOfTheGroundHasNoneOfItsOwnCostsSoALaterOneCostsItTheSame()
    {
        // A bank within every map's easy slope (it costs as flat ground) but steeper than this vehicle drives up: each search makes it dearer.
        const float Grade = 0.25f, ClimbLimit = 0.15f;
        var terrain = SyntheticWorld.Terrain((_, z) => Land + 5000 + Grade * z);
        var coarse = new CoarsePaths.Map(terrain);
        var fine = new GroundMap(terrain, null);
        var check = new FarCheck.Ask(10, [], [.. SyntheticWorld.AnyClimb.Select(_ => ClimbLimit)]) { Forward = Vector2.UnitX };
        Vector3 from = new(0, Land + 5000, 0), to = new(3000, Land + 5000, 0);

        var first = CoarsePaths.Find(coarse, fine, from, to, check: check);
        var kept = fine.Far.ToDictionary();
        var second = CoarsePaths.Find(coarse, fine, from, to, check: check);

        Assert.NotEmpty(kept);
        Assert.All(kept.Values, cost => Assert.Equal(1, cost, 0.01f));
        Assert.Equal(first.Points, second.Points);
    }

    /// <summary>
    /// Round the ends of three walls, in the second case out of the closed end of a lane too narrow to turn in first: but for the bend in there none is
    /// tighter than the one that has to get round each in one go can, nor is one where the plan was put together from two near searches.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APlanInOneGoHasATighterBendOnlyWhereThereIsNoOtherWay(bool lane)
    {
        const float circle = 90;
        bool InLane(float x, float z) => lane && (x is > -400 and < 60 && MathF.Abs(z) is > 50 and < 80 || x is >= 30 and < 60 && MathF.Abs(z) < 80);
        string tight = "";
        for (float first = 900; first < 1150; first += 30)
        {
            bool InWall(float x, float z, float at, bool left) => x > at && x < at + 50 && (left ? z > -100 : z < 100);
            var terrain = SyntheticWorld.Terrain((x, z) => InLane(x, z) || InWall(x, z, first, true) || InWall(x, z, first + 250, false) || InWall(x, z, first + 500, true) ? WallTop : Land);
            var ask = new RoutePlanner.Ask(At(-40, 0), Vector2.UnitX, At(2600, 200), 10, SyntheticWorld.AnyClimb, null, []) { Circle = circle, InOneGo = true };
            var plan = RoutePlanner.Find(new TripPaths.Map(terrain, null, null), new CoarsePaths.Map(terrain), new GroundMap(terrain, null), ask, () => false, wait: false);

            Assert.True(plan.Reached, plan.Why);
            Assert.True(SyntheticWorld.Flat(plan.Points[^1], ask.Goal) < 1);
            if (SyntheticWorld.TooTight([.. plan.Points.SkipWhile(p => lane && p.X > -400)], 0.8f * circle) is { } at) tight += $" {first}: {at}";
        }

        Assert.Equal("", tight);
    }

    [Fact]
    public void TheTripSearchDoesNotCrossAClosedPatchOnTheOnlyWay()
    {
        var map = new TripPaths.Map(SyntheticWorld.Terrain((_, _) => Land), null, null);
        var patch = (At: new Vector2(3000, 0), Radius: 600f);

        var found = TripPaths.Find(map, At(0, 0), At(6000, 0), SyntheticWorld.AnyClimb, [patch], () => false);

        Assert.True(found.Reached);
        foreach (var p in found.Points.Skip(1).SkipLast(1))
            Assert.True(Vector2.Distance(new(p.X, p.Z), patch.At) > patch.Radius);
    }
}
