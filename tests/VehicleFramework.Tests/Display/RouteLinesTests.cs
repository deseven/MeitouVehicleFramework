using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using VehicleFramework.Display;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The route lines on the plan's map (<see cref="RouteLines.Dabs"/>) and on the game's (<see cref="MapRoutes"/>).
/// </summary>
public class RouteLinesTests
{
    static readonly Vector2[] Way = [new(0, 0), new(300, 40), new(500, 400), new(900, 420), new(1400, -200)];

    [Theory]
    [InlineData(1000, 1)]
    [InlineData(40, 1)]
    [InlineData(40, 6)]
    public void TheLineHasNoGapsAndKeepsToItsPieces(int most, float zoom)
    {
        var dabs = RouteLines.Dabs(Way, p => p * zoom, most).ToList();

        Assert.InRange(dabs.Count, 2, most);
        for (int i = 1; i < dabs.Count; i++)
            Assert.True(Vector2.Distance(Middle(dabs[i - 1].Box), Middle(dabs[i].Box)) <= dabs[i].Box.Width, $"a gap before piece {i}");
        Assert.True(Vector2.Distance(Middle(dabs[0].Box), Way[0] * zoom) <= dabs[0].Box.Width);
        Assert.True(Vector2.Distance(Middle(dabs[^1].Box), Way[^1] * zoom) <= 2 * dabs[^1].Box.Width);
    }

    /// <summary>
    /// The game's map gets a line between the goal and the vehicle, and as the vehicle drives on only the end at the vehicle changes: thinned out
    /// from there, the whole line would crawl.
    /// </summary>
    [Fact]
    public void TheLineOnTheGamesMapStaysPutWhileTheVehicleDrivesOn()
    {
        Vector3[] way = [.. Enumerable.Range(0, 300).Select(k => new Vector3(90 * k, 0, 2000 * MathF.Sin(k / 25f)))];
        var host = new UiHost();
        host.Register(new MapRoutes(new PlayerSettings()));

        Vector2[] before = Line(0), after = Line(100);

        Assert.Equal((Flat(way[^1]), Flat(way[100])), (after[0], after[^1]));
        int same = before.Zip(after).TakeWhile(p => p.First == p.Second).Count();
        Assert.InRange(after.Length - same, 1, 16);

        Vector2[] Line(int passed)
        {
            var scene = new DrivenScene();
            scene.Drive(DrivenScene.Car, v => v with { Position = way[passed], PathAhead = way[(passed + 1)..], Goal = way[^1] });
            return Assert.Single(host.MapLines(new UiMapContext(scene.Shown, 0))).Points;
        }
    }

    static Vector2 Flat(Vector3 at) => new(at.X, at.Z);

    static Vector2 Middle(UiRect box) => new(box.X + box.Width / 2, box.Y + box.Height / 2);
}
