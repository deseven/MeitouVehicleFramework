using System.Numerics;
using Meitou.Game.Ui;
using Meitou.Simulation;
using VehicleFramework.Display;
using VehicleFramework.Tests.Paths;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A hull's new move order while it is under way or its last one's way is still being searched: it gets a way of its own at once, and the map
/// shows that way or none. Run with no other tests beside them: those keep the pool's threads busy, and a search on one waited for a quarter of
/// a minute.
/// </summary>
[CollectionDefinition(DisableParallelization = true)]
[Collection<HullOrderTests>]
public class HullOrderTests
{
    static readonly Vector3 North = new(0, SimWorld.Ground, 5000), South = new(500, SimWorld.Ground, -2000), East = new(6000, SimWorld.Ground, 2000);

    static (Vehicle[] Hulls, CharacterId[] Captains) Crewed(SimWorld sim, int count)
    {
        var hulls = Enumerable.Range(0, count).Select(k => sim.Get(sim.Spawn(TestVehicles.Boat, 200 * k))).ToArray();
        var captains = hulls.Select(v => sim.AddCharacter(v.Position.X, v.Position.Z, player: true)).ToArray();
        for (int k = 0; k < count; k++) Assert.True(sim.Seat(hulls[k].Id, captains[k]));

        return (hulls, captains);
    }

    static void Order(SimWorld sim, CharacterId[] captains, Vector3 goal)
    {
        sim.Send(tick => new MoveOrder(captains, goal) { Tick = tick });
        sim.RunClick();
    }

    /// <summary>
    /// The search of the first order's way does not end here until the test does.
    /// </summary>
    [Fact]
    public void AnOrderDoesNotWaitForTheSearchOfTheOneBeforeIt()
    {
        using var held = new ManualResetEventSlim();
        int own = Environment.CurrentManagedThreadId;
        float Bed(float x, float z)
        {
            if (z > North.Z - 500 && Environment.CurrentManagedThreadId != own) held.Wait();
            return HullRide.Deep(x, z);
        }

        using var sim = new SimWorld(shape: Bed, workers: true);
        try
        {
            var (hulls, captains) = Crewed(sim, 1);
            var route = hulls[0].Route;
            Order(sim, captains, North);
            sim.RunSeconds(1);
            Assert.Equal(North, route.Goal);
            Assert.Empty(route.Path);

            Order(sim, captains, South);
            // Long: in a run of all tests the search waits for a thread behind hundreds of them.
            for (int k = 0; k < 6000 && route.Path.Count == 0; k++)
            {
                Thread.Sleep(10);
                sim.Run(1);
            }

            Assert.Equal(South, route.Goal);
            Assert.False(route.Stale);
            Assert.True(route.Path.Count > 0 && SyntheticWorld.Flat(route.Path[^1], South) < 50, "no way to the second goal");
        }
        finally
        {
            held.Set();
        }
    }

    /// <summary>
    /// Sent elsewhere under way, a hull or a convoy goes on along its old way until it has the new one: that joined to the new goal is no route
    /// of anybody's.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void SentElsewhereUnderWayTheMapShowsTheNewWayOrNone(int count)
    {
        using var sim = new SimWorld(shape: HullRide.Deep);
        var host = new UiHost();
        host.Register(new MapRoutes(new PlayerSettings()));
        var (hulls, captains) = Crewed(sim, count);
        Order(sim, captains, North);
        sim.RunSeconds(20);
        Assert.Single(Lines());

        sim.Send(tick => new MoveOrder(captains, East) { Tick = tick });
        bool turned = false;
        for (int k = 0; k < 90; k++)
        {
            sim.Run(1);
            foreach (var line in Lines())
            {
                float length = line.Points.Zip(line.Points.Skip(1), Vector2.Distance).Sum();
                Assert.True(length < 1.2f * Vector2.Distance(line.Points[0], line.Points[^1]), $"tick {k}: a line {length:0} long over {Vector2.Distance(line.Points[0], line.Points[^1]):0}");
                turned |= line.Points[0].X > East.X - 1000;
            }
        }

        Assert.True(turned, "no line to the new goal");

        IReadOnlyList<UiMapLine> Lines() =>
            host.MapLines(new UiMapContext(new WorldSnapshot(0, []) { Extras = [new VehicleViews([.. hulls.Select(v => sim.Vehicles.View(sim.World, v.Id)!)])] }, 0));
    }
}
