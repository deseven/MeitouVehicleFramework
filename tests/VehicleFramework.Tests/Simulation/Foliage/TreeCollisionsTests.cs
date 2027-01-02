using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle without tree collisions (<see cref="VehicleDefinition.TreeCollisions"/>) goes as if no tree stood there, by hand, on an order, on legs and in
/// the air; what the game itself gives a collision stops it as any other, and the others beside it still meet the trees.
/// </summary>
public class TreeCollisionsTests
{
    const string Through = "test-through";
    const float Trees = 500, Deep = 12;

    /// <summary>
    /// A world with <paramref name="ordinary"/> and the same vehicle without tree collisions.
    /// </summary>
    static SimWorld With(VehicleDefinition ordinary, bool workers = false) => new(workers: workers, definitions: new Dictionary<string, VehicleDefinition>(TestVehicles.All)
    {
        [ordinary.Id] = ordinary, [Through] = ordinary with { Id = Through, TreeCollisions = false },
    });

    /// <summary>
    /// A row of trunks <paramref name="high"/> across the way at <paramref name="x"/>, too close to each other to pass between: the framework's, or the
    /// game's own.
    /// </summary>
    static void Row(SimWorld sim, float x = 0, bool own = false, float high = 200)
    {
        for (int k = -6; k <= 6; k++)
            sim.Environment.Grow(StuckVehicleTests.Block(new(x + 20 * k - 4, 0, Trees), new(x + 20 * k + 4, high, Trees + Deep)), own);
    }

    static Vehicle Manned(SimWorld sim, string definition, float x = 0)
    {
        var id = sim.Spawn(definition, x);
        Assert.True(sim.Seat(id, sim.AddCharacter(x + 200, 0, player: true)));
        sim.RunSeconds(3);
        return sim.Get(id);
    }

    static VehicleDefinition Kind(string kind) => kind == "base" ? WalkerWallTests.Base() with { Id = kind } : TestVehicles.All[kind];

    /// <summary>
    /// Where it is after each second with the button held straight ahead.
    /// </summary>
    static List<Vector3> ByHand(SimWorld sim, Vehicle v, int seconds = 25)
    {
        var at = new List<Vector3>();
        for (int k = 0; k < seconds; k++)
        {
            for (int tick = 0; tick < 30; tick++) SteeredByHand.Hold(sim, v, 0);
            at.Add(v.Position);
        }

        return at;
    }

    [Theory]
    [InlineData(TestVehicles.Car)]
    [InlineData(TestVehicles.Crawler)]
    [InlineData(TestVehicles.Walker)]
    [InlineData("base")]
    public void ByHandItGoesThroughTreesAsOverOpenGround(string kind)
    {
        using var open = With(Kind(kind));
        using var wood = With(Kind(kind));
        using var stopped = With(Kind(kind));
        Row(wood);
        Row(stopped);

        var (free, v) = (ByHand(open, Manned(open, Through)), Manned(wood, Through));
        var through = ByHand(wood, v);
        Assert.True(free[^1].Z > Trees + 300, $"it only got to {free[^1]}");
        for (int k = 0; k < free.Count; k++) Assert.True(Vector3.Distance(free[k], through[k]) < 3, $"after {k + 1} s at {through[k]}, without trees at {free[k]}");
        Assert.Equal(0, v.Damage);

        var other = Manned(stopped, Kind(kind).Id);
        Assert.True(ByHand(stopped, other)[^1].Z < Trees + other.Definition.Size.Z / 2, $"an ordinary one got to {other.Position}");
    }

    [Theory]
    [InlineData(TestVehicles.Car)]
    [InlineData(TestVehicles.Walker)]
    public void WhatTheGameItselfGivesACollisionStopsIt(string kind)
    {
        using var sim = With(Kind(kind));
        Row(sim, own: true);
        var v = Manned(sim, Through);
        Assert.True(ByHand(sim, v)[^1].Z < Trees + v.Definition.Size.Z / 2, $"it got to {v.Position}");
    }

    /// <summary>
    /// How far to the side it drove to get to a goal behind the row, its way searched on other threads as in the game.
    /// </summary>
    static float Aside(string kind, bool through, bool own = false)
    {
        using var sim = With(Kind(kind), workers: true);
        Row(sim, own: own);
        var v = Manned(sim, through ? Through : Kind(kind).Id);
        sim.Vehicles.DriveTo(v.Id, new Vector3(0, SimWorld.Ground, 2 * Trees));
        // Long: in a run of all tests the search waits for a thread behind hundreds of them.
        Assert.True(SpinWait.SpinUntil(() =>
        {
            sim.Run(1);
            return v.Route.Path.Count > 0;
        }, 60000), "no way was found");
        float aside = 0;
        for (int tick = 0; tick < 60 * 30 && !v.Route.Reached; tick++)
        {
            sim.Run(1);
            aside = MathF.Max(aside, MathF.Abs(v.Position.X));
        }

        Assert.True(v.Position.Z > 1.5f * Trees && v.Damage == 0, $"it got to {v.Position}, damage {v.Damage}");
        return aside;
    }

    [Theory]
    [InlineData(TestVehicles.Car)]
    [InlineData(TestVehicles.Walker)]
    public void OnAnOrderItsWayLeadsStraightThroughTreesAndRoundTheGamesOwnRocks(string kind)
    {
        Assert.InRange(Aside(kind, through: true), 0, 10);
        Assert.True(Aside(kind, through: false) > 120);
        Assert.True(Aside(kind, through: true, own: true) > 120);
    }

    [Fact]
    public void AConvoyGoesRoundTheTreesThatStopOneOfIt()
    {
        var (car, through) = (GroundMap.Reach.Of(TestVehicles.CarDefinition), GroundMap.Reach.Of(TestVehicles.CarDefinition with { TreeCollisions = false }));
        Assert.True(through.ThroughTrees && through.With(through).ThroughTrees);
        Assert.Equal(car, through.With(car));
        Assert.Equal(car, car.With(through));
    }

    /// <summary>
    /// The scene stands round an ordinary one, trees and all, before the first comes that goes through them.
    /// </summary>
    [Fact]
    public void TheOthersStillMeetTheTreesItGoesThrough()
    {
        using var sim = With(TestVehicles.CarDefinition);
        Row(sim);
        var ordinary = Manned(sim, TestVehicles.Car, -40);
        for (int tick = 0; tick < 60; tick++) SteeredByHand.Hold(sim, ordinary, 0);

        var through = Manned(sim, Through, 40);
        ByHand(sim, through);
        Assert.True(through.Position.Z > Trees + 300 && through.Damage == 0, $"it got to {through.Position}, damage {through.Damage}");
        ByHand(sim, ordinary);
        Assert.True(ordinary.Position.Z < Trees + 20, $"an ordinary one got to {ordinary.Position}");

        // So does what a mod sees of the scene for the one and for the others.
        var eye = new Vector3(0, SimWorld.Ground + 30, Trees - 60);
        for (int tick = 0; tick < 30; tick++) sim.InTick(world => sim.Vehicles.SceneReady(world, eye, 100));
        sim.InTick(world => Assert.True(sim.Vehicles.SceneReady(world, eye, 100)));
        Assert.Equal(60, sim.Vehicles.Raycast(eye, Vector3.UnitZ, 100) is { Building: true } hit ? hit.Distance : 0, 0.1f);
        Assert.Null(sim.Vehicles.Raycast(eye, Vector3.UnitZ, 100, except: through.Id));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(28, false)]
    [InlineData(0, true)]
    [InlineData(28, true)]
    public void PutWhereATreeStandsItStaysThere(float x, bool own)
    {
        using var sim = With(TestVehicles.CarDefinition);
        sim.Environment.Grow(StuckVehicleTests.Block(new(-30, 0, -30), new(30, 25, 30)), own);
        var v = sim.Get(sim.Spawn(Through, x));
        var at = v.Position;
        Assert.Equal(own, VehicleRoom.Stuck(sim.Environment, v.Definition, at, v.Rotation));
        sim.RunSeconds(5);
        float moved = Vector3.Distance(v.Position, at);
        Assert.True(own ? moved > 5 : moved < 1, $"it went from {at} to {v.Position}");
        Assert.Equal(0, v.Damage);
    }

    [Fact]
    public void AComponentMayLetItThrough()
    {
        var blade = TestVehicles.Rack with { Id = "test-blade", Apply = d => d with { TreeCollisions = false } };
        using var sim = new SimWorld(components: [blade]);
        Row(sim);
        var v = Manned(sim, TestVehicles.Car);
        sim.Fit(v.Id, TestVehicles.RackSlot, blade);
        for (int tick = 0; tick < 1200 && v.Position.Z < Trees + 50; tick++) SteeredByHand.Hold(sim, v, 0);
        Assert.True(v.Position.Z >= Trees + 50 && v.Damage == 0, $"it got to {v.Position}, damage {v.Damage}");

        // Taken off in the middle of a tree, it comes to stand beside it, and the next ones stop it.
        sim.RunSeconds(20);
        float at = v.Position.Z, next = at + 500;
        sim.Environment.Grow(StuckVehicleTests.Block(new(-20, 0, at - 20), new(20, 50, at + 20)).Concat(StuckVehicleTests.Block(new(-400, 0, next), new(400, 200, next + Deep))));
        sim.RunSeconds(3);
        Assert.Equal(at, v.Position.Z, 1f);

        sim.Fit(v.Id, TestVehicles.RackSlot, null);
        sim.RunSeconds(3);
        Assert.False(VehicleRoom.Stuck(sim.Environment, v.Definition, v.Position, v.Rotation), $"it still stands in it at {v.Position}");
        Assert.Equal(0, v.Damage);
        Assert.True(ByHand(sim, v)[^1].Z < next, $"it got to {v.Position}");
    }

    /// <summary>
    /// The highest over the ground it flew on its way at its lowest cruise height, over a goal behind trees taller than that.
    /// </summary>
    static float Flown(bool through)
    {
        using var sim = With(TestVehicles.HeliDefinition);
        Row(sim, high: 400);
        var v = Manned(sim, through ? Through : TestVehicles.Heli);
        sim.Send(tick => new SetFlightHeight(v.Id, FlightHeights.Steps[0]) { Tick = tick });
        sim.Vehicles.DriveTo(v.Id, new Vector3(0, SimWorld.Ground, 4 * Trees));
        float highest = 0;
        for (int tick = 0; tick < 60 * 30 && !v.Route.Reached; tick++)
        {
            sim.Run(1);
            highest = MathF.Max(highest, v.Position.Y - SimWorld.Ground);
        }

        Assert.True(v.Position.Z > 3 * Trees && v.Damage == 0, $"it got to {v.Position}, damage {v.Damage}");
        return highest;
    }

    [Fact]
    public void ItsPilotFliesThroughTreesAnotherClimbsOver()
    {
        float through = Flown(through: true), over = Flown(through: false);
        Assert.True(through < 300 && over > 400, $"{through} through them, {over} over them");
    }
}
