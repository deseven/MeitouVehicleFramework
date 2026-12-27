using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

public class WaterPathTests
{
    const float Sea = 0, Shoal = WorldWater.Height - 3, Island = 150;
    const float CellSize = 16;
    static readonly WaterPaths.Hold Hull = new(Depth: 5, Clearance: CellSize, Top: 20);

    static Vector3 Point(float x, float z) => new(x, WorldWater.Height, z);

    static float Island_(float x, float z, float cx, float cz, float radius) => Vector2.Distance(new(x, z), new(cx, cz)) <= radius ? Island : Sea;

    [Fact]
    public void OnOpenWaterThePathIsNotMuchLongerThanTheStraightLine()
    {
        var from = Point(0, 1000);
        var to = Point(3000, 1400);

        var path = WaterPaths.Find(null, (_, _) => Sea, null, from, to, Hull);

        Assert.NotEmpty(path);
        Assert.True(SyntheticWorld.Length(path) <= SyntheticWorld.Flat(from, to) * 1.05f);
        Assert.True(SyntheticWorld.Flat(path[^1], to) <= CellSize * 2);
    }

    [Fact]
    public void ThePathGoesRoundAnIslandAndNeverOverIt()
    {
        const float x = 1500, z = 1000, radius = 500;
        float Bed(float px, float pz) => Island_(px, pz, x, z, radius);
        var from = Point(0, z);
        var to = Point(3000, z);

        var path = WaterPaths.Find(null, Bed, null, from, to, Hull);

        Assert.NotEmpty(path);
        foreach (var p in SyntheticWorld.Samples(path, 4))
            Assert.True(Vector2.Distance(new(p.X, p.Z), new(x, z)) >= radius, $"{p} is on the island");

        Assert.True(SyntheticWorld.Length(path) <= SyntheticWorld.Flat(from, to) * 1.4f);
    }

    [Fact]
    public void ThereIsNoPathToAGoalInALagoonWalledOffByLand()
    {
        const float x = 1500, z = 1000;
        float Bed(float px, float pz) => Vector2.Distance(new(px, pz), new(x, z)) is > 150 and < 400 ? Island : Sea;

        var path = WaterPaths.Find(null, Bed, null, Point(0, z), Point(x, z), Hull);

        Assert.Empty(path);
    }

    [Fact]
    public void ThereIsNoPathFromAStartWithNoOpenWaterNearIt()
    {
        var path = WaterPaths.Find(null, (_, _) => Island, null, Point(0, 0), Point(1000, 0), Hull);

        Assert.Empty(path);
    }

    [Fact]
    public void AHullThatNeedsDepthTakesTheDeepGapAndAShallowOneGoesStraight()
    {
        const float bandFrom = 900, bandTo = 1100, gapFrom = 100, gapTo = 300;
        float Bed(float x, float z) => x is > bandFrom and < bandTo && z is not (> gapFrom and < gapTo) ? Shoal : Sea;
        var from = Point(0, 1000);
        var to = Point(2000, 1000);
        var deep = Hull with { Depth = 10 };
        var shallow = Hull with { Depth = 2 };

        var way = WaterPaths.Find(null, Bed, null, from, to, deep);
        var straight = WaterPaths.Find(null, Bed, null, from, to, shallow);

        Assert.NotEmpty(way);
        foreach (var p in SyntheticWorld.Samples(way, 4))
            Assert.True(Bed(p.X, p.Z) <= WorldWater.Height - deep.Depth + 1, $"{p} is too shallow for the hull");

        Assert.True(SyntheticWorld.Length(straight) <= SyntheticWorld.Flat(from, to) * 1.05f);
        Assert.True(SyntheticWorld.Length(way) > SyntheticWorld.Length(straight) * 1.1f);
    }

    [Fact]
    public void ThereIsNoPathForAHullTooDeepForTheOnlyChannel()
    {
        float Bed(float x, float z) => x is > 900 and < 1100 ? Shoal : Sea;

        var path = WaterPaths.Find(null, Bed, null, Point(0, 1000), Point(2000, 1000), Hull with { Depth = 10 });

        Assert.Empty(path);
    }

    [Fact]
    public void TheSameQuestionGivesTheSamePath()
    {
        float Bed(float x, float z) => Island_(x, z, 1500, 1000, 400);
        var ask = () => WaterPaths.Find(null, Bed, null, Point(0, 1000), Point(3000, 1100), Hull);

        Assert.Equal(ask(), ask());
    }

    [Fact]
    public void ABlockedSpotIsGoneRoundNotThrough()
    {
        var blocks = new[] { new WaterPaths.Block(new Vector2(1500, 1000), 200) };

        var path = WaterPaths.Find(null, (_, _) => Sea, null, Point(0, 1000), Point(3000, 1000), Hull, blocks: blocks);

        Assert.NotEmpty(path);
        foreach (var p in SyntheticWorld.Samples(path, 4))
            Assert.True(Vector2.Distance(new(p.X, p.Z), blocks[0].At) >= blocks[0].Radius, $"{p} is on the blocked water");
    }

    /// <summary>
    /// A search nobody waits for any more stops: here one that looks at all the water there is, its goal being walled off.
    /// </summary>
    [Fact]
    public void ACancelledSearchStopsWithoutAWay()
    {
        int all = Read(int.MaxValue);

        Assert.InRange(Read(all / 10), all / 10, all / 5);

        int Read(int most)
        {
            int read = 0;
            float Bed(float x, float z)
            {
                read++;
                return Vector2.Distance(new(x, z), new(1500, 1000)) is > 150 and < 400 ? Island : Sea;
            }

            Assert.Empty(WaterPaths.Find(null, Bed, null, Point(0, 1000), Point(1500, 1000), Hull, cancelled: () => read >= most));
            return read;
        }
    }

    static readonly Vector2 Obstacle0 = new(40, -100), Obstacle1 = new(60, 40);

    static bool Clear(Vector3 a, Vector3 b) =>
        SyntheticWorld.Samples([a, b], 1).All(p => !SyntheticWorld.Inside(p.X, p.Z, Obstacle0.X, Obstacle0.Y, Obstacle1.X, Obstacle1.Y));

    /// <summary>
    /// A staircase of points over the top of the obstacle, every few units.
    /// </summary>
    static List<Vector3> Staircase()
    {
        Vector3[] corners = [new(0, 0, 0), new(30, 0, 0), new(30, 0, 60), new(70, 0, 60), new(70, 0, 0), new(100, 0, 0)];
        var points = new List<Vector3> { corners[0] };
        for (int i = 1; i < corners.Length; i++)
        {
            int n = (int)(Vector3.Distance(corners[i - 1], corners[i]) / 5);
            for (int k = 1; k <= n; k++) points.Add(Vector3.Lerp(corners[i - 1], corners[i], k / (float)n));
        }

        return points;
    }

    [Fact]
    public void PullingAPathDropsPointsKeepsItsEndsAndNeverCrossesWhatIsClosed()
    {
        var path = Staircase();

        var pulled = WaterPaths.Pull(path, (a, b, _) => Clear(a, b));

        Assert.True(pulled.Count < path.Count);
        Assert.Equal(path[0], pulled[0]);
        Assert.Equal(path[^1], pulled[^1]);
        for (int i = 0; i + 1 < pulled.Count; i++) Assert.True(Clear(pulled[i], pulled[i + 1]));

        Assert.True(SyntheticWorld.Length(pulled) <= SyntheticWorld.Length(path) + 1e-3f);
    }

    [Fact]
    public void RoundingCornersKeepsTheEndsStaysClearAndIsNoLonger()
    {
        var pulled = WaterPaths.Pull(Staircase(), (a, b, _) => Clear(a, b));

        var rounded = WaterPaths.Round(pulled, Clear, 0);

        Assert.Equal(pulled[0], rounded[0]);
        Assert.Equal(pulled[^1], rounded[^1]);
        for (int i = 0; i + 1 < rounded.Count; i++) Assert.True(Clear(rounded[i], rounded[i + 1]));

        Assert.True(SyntheticWorld.Length(rounded) <= SyntheticWorld.Length(pulled) + 1e-3f);
    }

    [Fact]
    public void RoundingLeavesACornerAloneWhenTheShortcutIsClosed()
    {
        var corner = new List<Vector3> { new(0, 0, 0), new(300, 0, 0), new(300, 0, 300) };

        var rounded = WaterPaths.Round(corner, (_, _) => false, 0);

        Assert.Equal(corner, rounded);
    }

    [Fact]
    public void ATriangleThroughTheBoxIsAHitAndOneFarFromItAMiss()
    {
        var box = new Vector3(1, 1, 1);

        Assert.True(WaterPaths.Grid.TriangleOverlapsBox(new(-2, 0, -2), new(2, 0, -2), new(0, 0, 2), box));
        Assert.True(WaterPaths.Grid.TriangleOverlapsBox(new(0, -3, 0), new(0.2f, 3, 0), new(0, 3, 0.2f), box));
        Assert.False(WaterPaths.Grid.TriangleOverlapsBox(new(5, 0, 5), new(8, 0, 5), new(5, 0, 8), box));
        Assert.False(WaterPaths.Grid.TriangleOverlapsBox(new(-2, 3, -2), new(2, 3, -2), new(0, 3, 2), box));
    }

    [Fact]
    public void ATriangleJustTouchingTheBoxCountsAsAHit()
    {
        var box = new Vector3(1, 1, 1);

        Assert.True(WaterPaths.Grid.TriangleOverlapsBox(new(1, 0, 0), new(4, 0, 1), new(4, 0, -1), box));
        Assert.True(WaterPaths.Grid.TriangleOverlapsBox(new(-3, 1, -3), new(3, 1, -3), new(0, 1, 3), box));
    }

    [Fact]
    public void ADiagonalTriangleWhoseBoundingBoxOverlapsTheBoxButWhichPassesByIsAMiss()
    {
        var box = new Vector3(1, 1, 1);

        Assert.False(WaterPaths.Grid.TriangleOverlapsBox(new(-10, 0, 14), new(14, 0, -10), new(14, 0, 14), box));
    }
}
