using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

public class SeaChartTests
{
    const float Open = 60, Shallow = 6, Land = 0;
    static readonly WaterPaths.Hold Hull = new(Depth: 5, Clearance: 16, Top: 20);

    static SyntheticSea OpenSea() => new((_, _) => Open);

    /// <summary>
    /// A band of shallows across the whole chart with a deep gap in it.
    /// </summary>
    static SyntheticSea ShoalWithGap() => new((x, z) => x is >= 45 and <= 55 && z is not (>= 20 and <= 25) ? Shallow : Open);

    /// <summary>
    /// A lagoon whose ring of land has no way in.
    /// </summary>
    static SyntheticSea Lagoon() => new((x, z) => Math.Max(Math.Abs(x - 70), Math.Abs(z - 50)) is > 3 and <= 8 ? Land : Open);

    static List<int> Route(SyntheticSea sea, int fromX, int fromZ, int toX, int toZ, float depth, bool closest = false, HashSet<int>? closed = null) =>
        sea.Chart.Route(sea.At(fromX, fromZ), sea.At(toX, toZ), depth, closed ?? [], closest)!;

    static float Length(SyntheticSea sea, List<int> cells) => SyntheticWorld.Length([.. cells.Select(c => new Vector3(sea.Chart.Middle(c), 0)).Select(v => new Vector3(v.X, 0, v.Y))]);

    [Fact]
    public void ARouteOverOpenSeaIsAboutAsShortAsTheStraightLine()
    {
        var sea = OpenSea();

        var cells = Route(sea, 10, 50, 90, 50, 5);

        Assert.Equal(sea.Cell(10, 50), cells[0]);
        Assert.Equal(sea.Cell(90, 50), cells[^1]);
        Assert.True(cells.Count <= 85);
    }

    [Fact]
    public void ARouteKeepsToCellsDeepEnoughForTheHullAndGoesThroughTheGapOnlyWhenItMust()
    {
        var sea = ShoalWithGap();

        var deep = Route(sea, 10, 50, 90, 50, 10);
        var shallow = Route(sea, 10, 50, 90, 50, 2);

        Assert.All(deep, cell => Assert.True(sea.Chart.Passable(cell, 10)));
        Assert.Contains(deep, cell => cell / sea.Chart.Size - SeaChart.Pad is >= 20 and <= 25);
        Assert.True(Length(sea, deep) > Length(sea, shallow) * 1.1f);
    }

    [Fact]
    public void ThereIsNoRouteToAGoalWalledOffByLand()
    {
        var sea = Lagoon();

        Assert.Null(sea.Chart.Route(sea.At(10, 50), sea.At(70, 50), 5, [], false));
    }

    [Fact]
    public void AHullThatBeachesGetsTheRouteToTheWaterNearestAWalledOffGoal()
    {
        var sea = Lagoon();

        var cells = Route(sea, 10, 50, 70, 50, 5, closest: true);

        int last = cells[^1];
        int x = last % sea.Chart.Size - SeaChart.Pad, z = last / sea.Chart.Size - SeaChart.Pad;
        Assert.True(sea.Chart.Passable(last, 5));
        Assert.True(Math.Max(Math.Abs(x - 70), Math.Abs(z - 50)) > 8, "it should stop outside the ring");
    }

    [Fact]
    public void ClosedCellsAreNotRoutedThroughAndTheStartIsExempt()
    {
        var sea = OpenSea();
        var wall = new HashSet<int>(Enumerable.Range(0, SyntheticSea.Inner).Select(z => sea.Cell(50, z)));
        wall.Remove(sea.Cell(50, 10));
        wall.Add(sea.Cell(10, 50));

        var cells = Route(sea, 10, 50, 90, 50, 5, closed: wall);

        Assert.Equal(sea.Cell(10, 50), cells[0]);
        Assert.DoesNotContain(cells.Skip(1), wall.Contains);
        Assert.Contains(sea.Cell(50, 10), cells);
    }

    [Fact]
    public void TheSameQuestionGivesTheSameRoute()
    {
        var sea = ShoalWithGap();

        Assert.Equal(Route(sea, 10, 50, 90, 50, 10), Route(sea, 10, 50, 90, 50, 10));
    }

    [Fact]
    public void CellsNearTheShoreCostMoreThanOpenWater()
    {
        var sea = new SyntheticSea((x, _) => x < 20 ? Land : Open);

        Assert.True(sea.Chart.Coast(sea.Cell(21, 50)) > sea.Chart.Coast(sea.Cell(80, 50)));
        Assert.Equal(1, sea.Chart.Coast(sea.Cell(80, 50)));
    }

    [Fact]
    public void ThePathByTheChartOverOpenSeaStaysShortAndRunsFromStartToGoal()
    {
        var sea = OpenSea();
        var from = sea.At(10, 20);
        var to = sea.At(90, 70);

        var path = WaterPaths.Find(sea.Chart, sea.Bed, null, from, to, Hull);

        Assert.NotEmpty(path);
        Assert.Equal(from.X, path[0].X, 1);
        Assert.Equal(to.Z, path[^1].Z, 1);
        Assert.True(SyntheticWorld.Length(path) <= SyntheticWorld.Flat(from, to) * 1.05f);
    }

    [Fact]
    public void ThePathByTheChartGoesRoundAnIslandAndNeverOverIt()
    {
        var sea = new SyntheticSea((x, z) => Math.Max(Math.Abs(x - 50), Math.Abs(z - 50)) <= 10 ? Land : Open);
        var from = sea.At(10, 50);
        var to = sea.At(90, 50);

        var path = WaterPaths.Find(sea.Chart, sea.Bed, null, from, to, Hull);

        Assert.NotEmpty(path);
        foreach (var p in SyntheticWorld.Samples(path, 20))
            Assert.True(sea.DepthAt(p) >= Hull.Depth, $"{p} is on the island");

        Assert.True(SyntheticWorld.Length(path) <= SyntheticWorld.Flat(from, to) * 1.4f);
    }

    [Fact]
    public void ThePathByTheChartIsEmptyForAGoalInAWalledLagoon()
    {
        var sea = Lagoon();

        Assert.Empty(WaterPaths.Find(sea.Chart, sea.Bed, null, sea.At(10, 50), sea.At(70, 50), Hull));
    }

    /// <summary>
    /// The chart alone answers for deep water, for a hull wider than its cells too: one searched for cell by cell over the bed the whole way
    /// got no way across a sea.
    /// </summary>
    [Theory]
    [InlineData(0.1f)]
    [InlineData(1.5f)]
    [InlineData(2.5f)]
    public void FarOverOpenSeaTheBedIsReadNoMoreThanForAShortWayHoweverWideTheHull(float cells)
    {
        var sea = OpenSea();

        Assert.Equal(Read(20), Read(90));

        int Read(int x)
        {
            int read = 0;
            float Bed(float px, float pz)
            {
                read++;
                return sea.Bed(px, pz);
            }

            Assert.NotEmpty(WaterPaths.Find(sea.Chart, Bed, null, sea.At(10, 20), sea.At(x, 70), Hull with { Clearance = cells * SeaChart.Cell }));
            return read;
        }
    }

    /// <summary>
    /// Of two straits through a spit a narrow hull takes the near one. One that has no room there, all of its clearance counted, goes round by
    /// the far one: where the near one is too narrow, and where an islet in it would lie under the hull, between its middle and its side.
    /// </summary>
    [Theory]
    [InlineData(50, 51, false)]
    [InlineData(48, 51, true)]
    public void AWideHullGoesRoundByTheStraitThatHoldsIt(int first, int last, bool islet)
    {
        const float fine = 20;
        var sea = new SyntheticSea((x, z) => x is >= 45 and <= 55 && !(z >= first && z <= last) && z is not (>= 15 and <= 24) || islet && (x, z) == (50, 49) ? Land : Open);

        Assert.InRange(Strait(Way(0.1f)), first, last + 1);
        var wide = Way(1.5f);
        Assert.InRange(Strait(wide), 15, 25);
        foreach (var p in SyntheticWorld.Samples(wide, fine))
            for (float radius = 0; radius <= 1.5f * SeaChart.Cell - fine; radius += fine)
                for (float way = 0; way < MathF.Tau; way += MathF.Tau / 24)
                    Assert.True(sea.DepthAt(p + new Vector3(MathF.Cos(way), 0, MathF.Sin(way)) * radius) >= Hull.Depth, $"land {radius} from {p}");

        IReadOnlyList<Vector3> Way(float cells) =>
            WaterPaths.Find(sea.Chart, sea.Bed, null, sea.At(25, 50), sea.At(75, 50), Hull with { Clearance = cells * SeaChart.Cell });
        float Strait(IReadOnlyList<Vector3> path) =>
            (SyntheticWorld.Samples(path, fine).First(p => p.X >= sea.At(50, 0).X).Z - sea.At(0, 0).Z) / SeaChart.Cell + 0.5f;
    }

    [Fact]
    public void TheShoreDistanceIsZeroOnLandAndGrowsWithTheDistance()
    {
        const int size = 30;
        var depth = new byte[size * size];
        Array.Fill(depth, (byte)255);
        for (int z = 0; z < size; z++) depth[z * size] = 0;

        var far = SeaChart.Offings(depth, size);

        Assert.Equal(0, far[5 * size]);
        Assert.True(far[5 * size + 1] < far[5 * size + 5]);
        Assert.True(far[5 * size + 5] < far[5 * size + 20]);
    }
}
