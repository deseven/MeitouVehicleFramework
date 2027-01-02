using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A group sent a short way from where it stands parked close together (<see cref="VehicleColumns"/>' set-off, no column): its members
/// leave one at a time, the others stand still until their turn, and all of them get to their places without their bodies meeting.
/// </summary>
public class SetOffTests
{
    [Fact]
    public void ACloseParkedGroupSetsOffOneAtATimeAndAllGetThere()
    {
        using var sim = new SimWorld();
        var cars = Cluster(sim, column: false);
        var target = new Vector3(20, SimWorld.Ground, 800);
        VehicleConvoys.Send(sim.World, sim.Vehicles, cars, target, 1);
        Assert.All(cars, v => Assert.NotNull(sim.Vehicles.Columns.Role(v)));

        float least = float.MaxValue;
        bool seenWaiting = false;
        for (int tick = 0; tick < 60 / sim.World.TickSeconds && cars.Any(v => v.Route.Goal is not null); tick++)
        {
            sim.Run(1);
            var roles = cars.Select(sim.Vehicles.Columns.Role).ToList();
            Assert.True(roles.Count(r => r == "exit") <= 1, $"two on their way out at tick {sim.Tick}");
            for (int i = 0; i < cars.Count; i++)
                if (roles[i] == "wait")
                {
                    seenWaiting = true;
                    Assert.True(cars[i].GroundSpeed < 5, $"{cars[i].Id.Value} moved before its turn");
                }

            for (int i = 0; i < cars.Count; i++)
                for (int j = i + 1; j < cars.Count; j++)
                    least = MathF.Min(least, Vector2.Distance(Flat(cars[i].Position), Flat(cars[j].Position)));
        }

        Assert.True(seenWaiting, "nobody waited its turn");
        Assert.All(cars, v => Assert.Null(v.Route.Goal));
        Assert.All(cars, v => Assert.True(Vector2.Distance(Flat(v.Position), Flat(target)) < 300, $"{v.Id.Value} ended at {v.Position}"));
        Assert.True(least > TestVehicles.CarDefinition.Size.X, $"bodies met: {least}");
    }

    /// <summary>
    /// The player sees the plans, or that there is no way, before anything moves: nobody leaves its place, however long the plans take, and a
    /// column's leader (the others follow it) drives the way planned from its way out without stopping to plan again.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NobodyMovesBeforeTheWaysArePlanned(bool column)
    {
        using var sim = new SimWorld();
        var cars = Cluster(sim, column);
        var from = cars.Select(v => v.Position).ToList();
        VehicleConvoys.Send(sim.World, sim.Vehicles, cars, new Vector3(20, SimWorld.Ground, 4000), 1);
        Assert.Equal(!column, sim.Vehicles.Columns.Of(cars[0])!.Scatter);

        var planned = column ? [sim.Vehicles.Columns.Of(cars[0])!.Members[0]] : cars;
        Assert.All(planned, v => Assert.NotNull(v.Route.Ahead));
        int ticks = 0;
        for (; planned.Any(v => v.Route.Planned is null) && ticks < 100; ticks++)
        {
            Assert.All(cars.Zip(from), c => Assert.True(Vector2.Distance(Flat(c.First.Position), Flat(c.Second)) < 1, $"{c.First.Id.Value} moved before the plans were in"));
            sim.Run(1);
        }

        Assert.InRange(ticks, 1, 99);

        // Its way on is the one planned at the order.
        var first = planned.Single(v => sim.Vehicles.Columns.Role(v) == "exit");
        var way = first.Route.Planned!.Value.Path;
        for (int tick = 0; tick < 60 / sim.World.TickSeconds && !ReferenceEquals(first.Route.Path, way); tick++) sim.Run(1);
        Assert.Same(way, first.Route.Path);
        Assert.True(first.GroundSpeed > 5, $"it stood at the end of its way out ({first.GroundSpeed})");
    }

    /// <summary>
    /// A plan held back (a slow one, on a worker in the game) holds them all where they are.
    /// </summary>
    [Fact]
    public void AGroupStandsForAsLongAsAPlanTakes()
    {
        using var sim = new SimWorld();
        var cars = Cluster(sim, column: false);
        VehicleConvoys.Send(sim.World, sim.Vehicles, cars, new Vector3(20, SimWorld.Ground, 1500), 1);
        sim.Run(3);
        var from = cars.Select(v => v.Position).ToList();
        for (int tick = 0; tick < 3 / sim.World.TickSeconds; tick++)
        {
            // Its answer never in: the plan taken back and asked for, the request in flight.
            (cars[2].Route.Planned, cars[2].Route.PlanRequest) = (null, long.MaxValue);
            sim.Run(1);
        }

        Assert.All(cars.Zip(from), c => Assert.True(Vector2.Distance(Flat(c.First.Position), Flat(c.Second)) < 5, $"{c.First.Id.Value} left without the plan"));
        cars[2].Route.PlanRequest = 0;
        for (int tick = 0; tick < 120 / sim.World.TickSeconds && cars.Any(v => v.Route.Goal is not null); tick++) sim.Run(1);

        Assert.All(cars, v => Assert.True(v.Position.Z > 1200, $"{v.Id.Value} ended at {v.Position}"));
    }

    static List<Vehicle> Cluster(SimWorld sim, bool column)
    {
        var cars = new List<Vehicle>();
        for (int i = 0; i < 3; i++)
        {
            var v = sim.Get(sim.Spawn(TestVehicles.Car, i * 20, 0, 0));
            var driver = sim.AddCharacter(i * 20 - 30, -30, player: column);
            Assert.True(sim.Seat(v.Id, driver));
            cars.Add(v);
        }

        sim.RunSeconds(1);
        return cars;
    }

    static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
