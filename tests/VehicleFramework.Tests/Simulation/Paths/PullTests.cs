using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

/// <summary>
/// A plan's way pulled straight (<see cref="PathPull.Pull"/>): only over what the searches that found it may cross.
/// </summary>
public class PullTests
{
    const float Land = SyntheticWorld.Land + 5000, Grade = 0.3f;

    /// <summary>
    /// The points left of a way that goes round (100, 0) from (0, 0) to (200, 0), over ground rising by <paramref name="grade"/> along z.
    /// </summary>
    static int Left(float grade, float? tilt, params GroundPaths.Block[] blocks) => Left((_, z) => grade * z, SyntheticWorld.AnyClimb, tilt, blocks);

    /// <summary>
    /// The same over ground <paramref name="rise"/> high at each point.
    /// </summary>
    static int Left(Func<float, float, float> rise, float[] climb, float? tilt = null, params GroundPaths.Block[] blocks)
    {
        float Height(float x, float z) => Land + rise(x, z);
        Vector3 At(float x, float z) => new(x, Height(x, z), z);
        var ask = new RoutePlanner.Ask(At(0, 0), Vector2.UnitX, At(200, 0), 10, climb, null, blocks) { Tilt = tilt };
        List<Vector3> points = [At(0, 0), At(100, 100), At(200, 0)];
        List<float> costs = [1, 10, 10];

        PathPull.Pull(new GroundMap(SyntheticWorld.Terrain(Height), null), ask, points, costs);

        Assert.Equal(points.Count, costs.Count);
        return points.Count;
    }

    [Fact]
    public void OpenGroundIsCutStraightAcross() => Assert.Equal(2, Left(0, null));

    [Fact]
    public void ABankLeaningMoreThanTheVehicleTakesAcrossItsWayIsNotCutAlong()
    {
        Assert.Equal(2, Left(Grade, null));
        Assert.Equal(2, Left(Grade, Grade + 0.05f));
        Assert.Equal(3, Left(Grade, Grade - 0.05f));
    }

    [Fact]
    public void ASlopeSteeperThanTheVehicleDrivesUpIsNotCutAcross()
    {
        static float[] Climb(float limit) => [.. SyntheticWorld.AnyClimb.Select(_ => limit)];

        Assert.Equal(2, Left((x, _) => Grade * x, Climb(Grade + 0.05f)));
        Assert.Equal(3, Left((x, _) => Grade * x, Climb(Grade - 0.05f)));
    }

    [Fact]
    public void ClosedGroundTheWayGoesRoundIsNotCutThrough()
    {
        // A wall across the straight line that ends short of the way round it.
        static float Wall(float x, float z) => z < 50 && MathF.Abs(x - 100) < 30 ? 300 : 0;

        Assert.Equal(3, Left(Wall, SyntheticWorld.AnyClimb));
    }

    /// <summary>
    /// Ways that swing round to the left from +x. One that gets round every bend in one go sets off as it heads and skips a bend only where the one left has
    /// room for its circle, and never for a single sharp corner.
    /// </summary>
    [Fact]
    public void ABendIsNotCutTighterThanTheVehicleGetsRound()
    {
        Vector2[] gentle = [default, new(200, 0), new(400, 100), new(500, 300)], sharp = [default, new(200, 0), new(300, 100), new(300, 300)];

        Assert.Equal([gentle[0], gentle[3]], Pulled(gentle, 200, false));
        Assert.Equal([gentle[0], gentle[2], gentle[3]], Pulled(gentle, 200, true));
        Assert.Equal(gentle, Pulled(gentle, 350, true));
        Assert.Equal([sharp[0], sharp[3]], Pulled(sharp, 100, false));
        Assert.Equal(sharp, Pulled(sharp, 100, true));

        static IEnumerable<Vector2> Pulled(Vector2[] way, float circle, bool inOneGo)
        {
            List<Vector3> points = [.. way.Select(p => new Vector3(p.X, Land, p.Y))];
            var ask = new RoutePlanner.Ask(points[0], Vector2.UnitX, points[^1], 10, SyntheticWorld.AnyClimb, null, []) { Circle = circle, InOneGo = inOneGo };
            PathPull.Pull(new GroundMap(SyntheticWorld.Terrain((_, _) => Land), null), ask, points, [1, 1, 1, 1]);
            return points.Select(TopView.Flat);
        }
    }

    [Fact]
    public void AParkedVehicleTheWayGoesRoundIsNotCutThrough()
    {
        Assert.Equal(3, Left(0, null, new GroundPaths.Block(new Vector2(100, 0), 20)));
        Assert.Equal(3, Left(0, null, new GroundPaths.Block(new Vector2(100, 35), 20)));
        Assert.Equal(2, Left(0, null, new GroundPaths.Block(new Vector2(100, -60), 20)));
        // Ground only dearer, a way another is about to drive.
        Assert.Equal(3, Left(0, null, new GroundPaths.Block(new Vector2(100, 0), 20, 3)));
        Assert.Equal(2, Left(0, null, new GroundPaths.Block(new Vector2(100, 35), 20, 3)));
    }
}
