using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestTrailers;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Trains sent together with one order, each of them one long vehicle to the column: in leaving, on the way and where they park.
/// </summary>
public class TrainConvoyTests
{
    sealed record Sent(List<Vehicle> Heads, List<Vehicle> All, CharacterId[] Drivers);

    /// <summary>
    /// Trains at their places, all facing +z, and sent to <paramref name="goal"/> by one order.
    /// </summary>
    static Sent Send(SimWorld sim, Vector3 goal, params (Vector2 At, string Head, string[] Behind)[] trains)
    {
        var (heads, all, drivers) = (new List<Vehicle>(), new List<Vehicle>(), new List<CharacterId>());
        foreach (var (at, kind, behind) in trains)
        {
            var (head, towed, driver) = TrainAt(sim, at, 0, kind, behind);
            heads.Add(head);
            all.AddRange([head, .. towed]);
            drivers.Add(driver);
        }

        TestDrives.Order(sim, goal, [.. drivers]);
        sim.RunClick();
        return new Sent(heads, all, [.. drivers]);
    }

    /// <summary>
    /// The least gap between any two bodies of different trains (units).
    /// </summary>
    static float Closest(Sent sent)
    {
        float least = float.MaxValue;
        foreach (var a in sent.All)
            foreach (var b in sent.All)
                if (a.Id.Value < b.Id.Value && a.Head != b.Head) least = MathF.Min(least, Apart(a, b));

        return least;
    }

    /// <summary>
    /// Out of a tight row, along the way one behind the last trailer of another, and each to a place with room for all it tows.
    /// </summary>
    [Fact]
    public void TheyLeaveDriveAndParkWithoutTouchingEachOther()
    {
        using var sim = World();
        var goal = new Vector3(2500, SimWorld.Ground, 0);
        var sent = Send(sim, goal, (new(0, 0), Lorry, [Wagon]), (new(40, 0), Lorry, [Wagon, Wagon]), (new(80, 0), Strong, [Trailer]));
        Assert.True(sim.Vehicles.Columns.Of(sent.Heads[0]) is { Scatter: false });
        float least = float.MaxValue;
        for (int t = 0; t < 100 * 30 && sent.Heads.Any(h => h.Route.Goal is not null); t++)
        {
            sim.Run(1);
            least = MathF.Min(least, Closest(sent));
        }

        sim.RunSeconds(2);
        Assert.Equal([], sim.World.TakeMessages());
        Assert.True(least > 0, $"{-least} into another");
        Assert.All(sent.All, v => Assert.Equal(0, v.Damage));
        Assert.All(sent.Heads, h => Assert.True(h.Route.Goal is null && Vector3.Distance(h.Position with { Y = goal.Y }, goal) < 350, $"{h.Definition.Id} is at {h.Position}"));
        Assert.True(Closest(sent) > 12, $"parked {Closest(sent)} apart");
    }

    /// <summary>
    /// The places round the point of a short move, and the spots round a column's leader once that is there: rows of them, each with all that its vehicle
    /// tows in a line behind it.
    /// </summary>
    [Theory]
    [InlineData(600)]
    [InlineData(4000)]
    public void NobodysPlaceIsWhereAnothersTrailersWillStand(float far)
    {
        using var sim = World();
        var sent = Send(sim, new Vector3(0, SimWorld.Ground, far), [.. Enumerable.Range(0, 7)
            .Select(i => (new Vector2(i * 120, 0), i % 2 == 0 ? Lorry : Strong, i % 2 == 0 ? new[] { Wagon, Wagon } : [Trailer]))]);
        var column = sim.Vehicles.Columns.Of(sent.Heads[0]);
        var ahead = Vector2.UnitY;
        if (far > 1500)
        {
            var leader = column!.Members[0];
            sim.InTick(world => ColumnParking.Park(world, column, leader, map: null));
            column.Places[leader] = leader.Position;
            ahead = FootprintSweep.Heading(leader);
        }
        else
        {
            var middle = sent.Heads.Aggregate(Vector3.Zero, (sum, v) => sum + v.Position) / sent.Heads.Count;
            ahead = Vector2.Normalize(new Vector2(-middle.X, far - middle.Z));
        }

        var boxes = sent.Heads.Select(h =>
        {
            var at = column?.Places.GetValueOrDefault(h) ?? h.Route.Goal!.Value;
            float nose = Vector2.Dot(new(at.X, at.Z), ahead) + h.Definition.Size.Z / 2;
            return (Across: at.X * ahead.Y - at.Z * ahead.X, Nose: nose, Tail: nose - TrainShape.Length(h));
        }).ToList();
        for (int i = 0; i < boxes.Count; i++)
            for (int j = i + 1; j < boxes.Count; j++)
            {
                var (a, b) = (boxes[i], boxes[j]);
                Assert.True(MathF.Abs(a.Across - b.Across) > 24 + 10 || a.Tail > b.Nose + 10 || b.Tail > a.Nose + 10, $"{a} and {b} are on each other");
            }
    }

    /// <summary>
    /// Near another train's last wagon, a vehicle is among the parked ones that set off one after the other.
    /// </summary>
    [Fact]
    public void OneBesideTheLastWagonSetsOffInTurnWithItsTrain()
    {
        using var sim = World();
        var sent = Send(sim, new Vector3(0, SimWorld.Ground, 600), (new(0, 0), Lorry, [Wagon, Wagon]), (new(45, -160), Strong, []));
        Assert.True(Apart(sent.Heads[0], sent.Heads[1]) > 80 && Apart(sent.All[2], sent.Heads[1]) < 40);
        Assert.Equal(["exit", "wait"], sent.Heads.Select(h => sim.Vehicles.Columns.Role(h)).Order());
    }

    /// <summary>
    /// A column's follower keeps behind the last trailer before it, not behind what pulls that.
    /// </summary>
    [Fact]
    public void TheNextKeepsItsDistanceFromTheLastTrailer()
    {
        using var sim = World();
        var sent = Send(sim, new Vector3(0, SimWorld.Ground, 6000), (new(0, 0), Lorry, [Wagon, Wagon, Wagon]), (new(0, -450), Strong, []));
        sim.RunSeconds(20);
        var (train, car) = (sent.Heads[0], sent.Heads[1]);
        var last = sent.All[3];
        Assert.True(train.Position.Z > car.Position.Z && car.GroundSpeed > 50, "it doesn't follow");
        float gap = Apart(car, last);
        Assert.True(gap is > 30 and < 400, $"{gap} behind the last wagon");
    }

    /// <summary>
    /// The one ahead goes on while the last of them waits behind its trailers: it doesn't slow down for that one.
    /// </summary>
    [Fact]
    public void TheFirstDoesNotWaitForTheOneBehindItsTrailers()
    {
        using var sim = World();
        var sent = Send(sim, new Vector3(0, SimWorld.Ground, 1100), (new(0, 0), Lorry, [Wagon, Wagon]), (new(0, -270), Lorry, [Wagon]));
        Assert.True(sim.Vehicles.Columns.Of(sent.Heads[0]) is null or { Scatter: true });
        sim.RunSeconds(14);
        Assert.True(sent.Heads[0].Position.Z > 500, $"it is at {sent.Heads[0].Position}");
        Assert.All(sent.All, v => Assert.Equal(0, v.Damage));
    }

    /// <summary>
    /// Two of one convoy beside each other, nose past nose, each with the other's trailers on its way: one of them goes first.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void BesideEachOtherTheyDontBothWait(int wagons)
    {
        using var sim = World();
        string[] behind = [.. Enumerable.Repeat(Wagon, wagons)];
        var (up, _, _) = TrainAt(sim, new(0, 0), 0, Lorry, behind);
        var (down, _, _) = TrainAt(sim, new(45, -30), MathF.PI, Lorry, behind);
        sim.InTick(world =>
        {
            VehicleConvoys.Send(world, sim.Vehicles, [up], new Vector3(0, SimWorld.Ground, 900), 7);
            VehicleConvoys.Send(world, sim.Vehicles, [down], new Vector3(45, SimWorld.Ground, -900), 7);
            down.Convoy = up.Convoy;
        });
        sim.RunSeconds(25);
        Assert.True(up.Position.Z > 700 && down.Position.Z < -700, $"they are at {up.Position} and {down.Position}");
        Assert.True(up.Damage == 0 && down.Damage == 0);
    }

    /// <summary>
    /// Side by side and sent to one side they come round across each other: one that finds no way just then waits until the others are past.
    /// </summary>
    [Fact]
    public void OneWithNoWayWhileTheOthersPassWaitsForThem()
    {
        using var sim = World();
        var goal = new Vector3(600, SimWorld.Ground, 0);
        var sent = Send(sim, goal, [.. Enumerable.Range(0, 3).Select(i => (new Vector2(i * 140, 0), Lorry, new[] { Wagon }))]);
        for (int t = 0; t < 60 * 30 && sent.Heads.Any(h => h.Route.Goal is not null); t++) sim.Run(1);
        Assert.Empty(sim.World.TakeMessages());
        Assert.All(sent.Heads, h => Assert.True(h.Route.Goal is null && Vector3.Distance(h.Position with { Y = goal.Y }, goal) < 350, $"{h.Id.Value} is at {h.Position}"));
    }

    /// <summary>
    /// The first of a column that waits near its goal for the others to close up is not there yet.
    /// </summary>
    [Fact]
    public void HeldByItsColumnNearTheGoalItIsNotDoneThere()
    {
        using var sim = World();
        var (lorry, _, driver) = Train(sim, Lorry, Wagon);
        var goal = new Vector3(0, SimWorld.Ground, 1500);
        TestDrives.Order(sim, goal, driver);
        sim.RunClick();
        for (int t = 0; t < 40 * 30 && lorry.Position.Z < 1150; t++) sim.Run(1);
        Assert.True(lorry.Route.Goal is not null && lorry.Position.Z > 1150);

        bool Done(float cap, bool column) => Enumerable.Range(0, 150).Any(_ =>
        {
            (lorry.SpeedCap, lorry.SoftCap) = (cap, column);
            return Arrival.There(lorry, lorry.Route, goal, map: null, sim.World.TickSeconds);
        });
        Assert.False(Done(0, column: true));
        // Free to go, it gets no nearer: that is as near as it gets.
        Assert.True(Done(float.MaxValue, column: false));
    }

    /// <summary>
    /// What a train is stopped by, a loss at its wagons' end as well, stops its convoy; and what one of them tows is none of the convoy's.
    /// </summary>
    [Fact]
    public void TheyStopAsAWholeWhenATrainCantGoOn()
    {
        using var sim = World();
        var sent = Send(sim, new Vector3(0, SimWorld.Ground, 5000), (new(0, 0), Lorry, [Wagon]), (new(100, 0), Lorry, [Wagon]));
        sim.RunSeconds(12);
        Assert.All(sent.Heads, h => Assert.True(h.Route.Goal is not null));
        Assert.All(sent.All.Except(sent.Heads), v => Assert.Equal(0, v.Convoy));
        sim.Hit(sent.Heads[1].Id, 0.9f * sent.Heads[1].Definition.Health);
        sim.Run(3);
        Assert.All(sent.Heads, h => Assert.Null(h.Route.Goal));
    }
}
