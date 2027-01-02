using System.Numerics;
using VehicleFramework.Tests.Paths;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Turning round toward a way that goes on behind: a loop at full lock when it reaches the way's next point, a turn in several points
/// when that point lies inside the loop (a long truck circled round it for good).
/// </summary>
public class TurningRoundTests
{
    const float Far = 100000;

    /// <summary>
    /// Puts the path's next point <paramref name="ahead"/> of the vehicle and <paramref name="right"/> of it (in turning radii); its angle
    /// off the nose.
    /// </summary>
    static float Place(Vehicle v, float ahead, float right)
    {
        float radius = VehicleDriver.TurningCircle(v.Definition);
        var forward = Vector3.Normalize(v.Forward with { Y = 0 });
        var side = new Vector3(forward.Z, 0, -forward.X);
        var point = v.Position + (forward * ahead + side * right) * radius;
        v.Route.Path = [v.Position, point, point + side * Far];
        v.Route.Next = 1;
        return MathF.Atan2(right, ahead);
    }

    static Vehicle Car(SimWorld sim)
    {
        var v = sim.Get(sim.Spawn(TestVehicles.Car));
        v.Route.Set(v.Position + new Vector3(0, 0, Far));
        return v;
    }

    static GroundMap Flat() => new(SyntheticWorld.Terrain((_, _) => SimWorld.Ground), null);

    [Fact]
    public void ItLoopsToAPointBehindOutsideItsLoop()
    {
        using var sim = new SimWorld();
        var v = Car(sim);
        Assert.False(TurningRound.Swings(v, v.Route, Place(v, -2, 3), Far, Flat()));
    }

    [Theory]
    [InlineData(-0.1f, 0.5f)]   // under the angle it backs up from otherwise
    [InlineData(-0.4f, 0.6f)]
    public void ItTurnsInPointsTowardAPointBehindInsideItsLoop(float ahead, float right)
    {
        using var sim = new SimWorld();
        var v = Car(sim);
        Assert.True(TurningRound.Swings(v, v.Route, Place(v, ahead, right), Far, Flat()));
        Assert.True(v.Route.Swing > 0);
    }

    /// <summary>
    /// With a trailer it never turns in points: it drives straight on until its loop leads to the point, and loops to any other at once.
    /// </summary>
    [Fact]
    public void WithATrailerItDrivesOnUntilItsLoopReachesThePoint()
    {
        using var sim = TestTrailers.World();
        var (v, _, _) = TestTrailers.Train(sim, TestTrailers.Lorry, TestTrailers.Wagon);
        v.Route.Set(v.Position + new Vector3(0, 0, Far));
        foreach (var (ahead, right, runs) in new[] { (-0.1f, 0.5f, true), (-0.4f, -0.6f, true), (-2, 3, false), (0.5f, 0.3f, false) })
        {
            float angle = Place(v, ahead, right);
            Assert.False(TurningRound.Swings(v, v.Route, angle, Far, Flat()));
            Assert.Equal(runs, TurningRound.RunsOn(v, v.Route, angle, Flat()));
        }
    }

    [Fact]
    public void ItsBackingLegGoesOnWhileThePointIsStillInsideTheLoop()
    {
        using var sim = new SimWorld();
        var v = Car(sim);
        Assert.True(TurningRound.Swings(v, v.Route, Place(v, -0.4f, 0.6f), Far, Flat()));

        // Within a right angle of the nose, yet inside the loop: it backs on; outside the loop the leg is over.
        TurningRound.Swing(v, v.Route, Place(v, 0.2f, 0.6f), sim.World.TickSeconds);
        Assert.True(v.Route.Swing > 0);
        TurningRound.Swing(v, v.Route, Place(v, 2, 3), sim.World.TickSeconds);
        Assert.Equal(0, v.Route.Swing);
    }
}
