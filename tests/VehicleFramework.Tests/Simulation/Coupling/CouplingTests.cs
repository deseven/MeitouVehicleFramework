using System.Numerics;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestTrailers;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Attaching a vehicle to another's hitch and taking it off again: which one is offered, what stands in the way, how it gets there and who is told.
/// </summary>
public class CouplingTests
{
    static VehicleId Offer(SimWorld sim, Vehicle ahead)
    {
        VehicleId offer = default;
        sim.InTick(_ => offer = sim.Vehicles.Couplings.View(ahead)!.Offer);
        return offer;
    }

    /// <summary>
    /// What the player is told as <paramref name="ahead"/> is ordered to attach what it is offered, or <paramref name="towed"/>.
    /// </summary>
    static IReadOnlyList<string> Attach(SimWorld sim, Vehicle ahead, Vehicle? towed = null)
    {
        sim.World.TakeMessages();
        sim.Send(tick => new CoupleVehicle(ahead.Id) { Towed = towed?.Id ?? VehicleId.None, Tick = tick });
        sim.Run(1);
        return [.. sim.World.TakeMessages()];
    }

    static Vehicle Standing(SimWorld sim, string definition, float x = 0, float z = 0)
    {
        var v = sim.Get(sim.Spawn(definition, x, z));
        sim.RunSeconds(1);
        return v;
    }

    [Fact]
    public void TheNearestInReachThatFitsIsOffered()
    {
        using var sim = World();
        var lorry = Standing(sim, Lorry);
        SpawnBehind(sim, lorry, Wagon, gap: 24);
        sim.RunSeconds(1);
        Assert.True(Offer(sim, lorry).IsNone);

        // Side by side behind it, the one's eye a little nearer than the other's.
        var further = SpawnBehind(sim, lorry, Trailer, gap: 3, aside: 15);
        sim.RunSeconds(1);
        Assert.Equal(further.Id, Offer(sim, lorry));
        var nearer = SpawnBehind(sim, lorry, Trailer, gap: 3, aside: -11);
        sim.RunSeconds(1);
        Assert.Equal(nearer.Id, Offer(sim, lorry));
    }

    [Fact]
    public void AHitchTakesItsOwnSizeAndSmallerOnes()
    {
        using var sim = World();
        var car = Standing(sim, Towable);
        var wagon = SpawnBehind(sim, car, Wagon, gap: 5);
        sim.RunSeconds(1);
        Assert.True(Offer(sim, car).IsNone);
        Assert.Equal([TestDrives.Text("There is nothing near {1} to attach to it.", car)], Attach(sim, car, wagon));

        sim.InTick(world => sim.Vehicles.Remove(world, wagon.Id));
        var trailer = SpawnBehind(sim, car, Trailer, gap: 5);
        sim.RunSeconds(1);
        Assert.Equal(trailer.Id, Offer(sim, car));
        Assert.Empty(Attach(sim, car));
        Assert.Same(car, trailer.Head);
    }

    [Theory]
    [InlineData(Wagon, 15, 0, 0)]
    [InlineData(Wagon, 8, 10, 0.5f)]
    [InlineData(Trailer, 15, 0, 0)]
    [InlineData(Trailer, 8, -10, -0.6f)]
    [InlineData(Towable, 10, 8, 0.4f)]
    public void TheTowedOneComesOverInAMomentAndHangsOnTheHitchUnhurt(string towed, float gap, float aside, float turned)
    {
        var listener = new RecordingListener();
        using var sim = World([listener]);
        var lorry = Standing(sim, Lorry);
        var v = SpawnBehind(sim, lorry, towed, gap, aside, turned);
        sim.RunSeconds(1);
        var stood = lorry.Position;
        listener.Events.Clear();

        Assert.Empty(Attach(sim, lorry));
        Assert.Equal([$"Coupled {lorry.Id.Value} to {v.Id.Value}"], listener.Events);
        Assert.True(v.Towed && lorry.Towing == v && v.Head == lorry && lorry.Train.Moving);
        float most = 0;
        int ticks = 0;
        for (; lorry.Train.Moving; ticks++)
        {
            var was = v.Position;
            sim.Run(1);
            most = MathF.Max(most, Vector3.Distance(was, v.Position) / sim.World.TickSeconds);
            Assert.True(ticks < 60, "never got there");
        }

        sim.RunSeconds(2);
        Assert.True(most < 100, $"moved at {most}");
        Assert.True(Gap(v) < 0.05f, $"off the hitch by {Gap(v)}");
        Assert.True(Vector3.Distance(stood, lorry.Position) < 1, $"the lorry moved by {Vector3.Distance(stood, lorry.Position)}");
        Assert.True(Vector3.Transform(Vector3.UnitY, v.Rotation).Y > 0.999f, "it doesn't stand level");
        Assert.True(v.Damage == 0 && lorry.Damage == 0);
        Assert.True(v.Held && lorry.Held, "they aren't parked");
    }

    [Fact]
    public void WhatItTowsComesAlong()
    {
        using var sim = World();
        var (front, wagons, _) = Train(sim, Lorry, Wagon, Wagon);
        sim.InTick(world => sim.Vehicles.Couplings.Uncouple(world, wagons[0]));
        Put(sim, front, front.Position + new Vector3(3, 0, 12));
        sim.RunSeconds(2);
        Assert.True(wagons[1].Head == wagons[0] && !wagons[0].Towed);

        Assert.Empty(Attach(sim, front));
        Assert.True(wagons.All(w => w.Coupling!.Move is not null));
        sim.RunSeconds(3);
        Assert.Equal([front, wagons[0], wagons[1]], Members(front));
        Assert.All(wagons, w => Assert.True(Gap(w) < 0.05f && w.Damage == 0, $"gap {Gap(w)}, damage {w.Damage}"));
    }

    static List<Vehicle> Members(Vehicle head)
    {
        var all = new List<Vehicle>();
        foreach (var v in head.Train) all.Add(v);
        return all;
    }

    [Fact]
    public void ATrainIsNeverCoupledToItself()
    {
        using var sim = World();
        var (lorry, wagons, _) = Train(sim, Lorry, Wagon);
        // The wagon's own hitch brought right to where its lorry's drawbar would be, had it one: nothing but other trains is offered.
        Assert.True(Offer(sim, wagons[0]).IsNone);
        Assert.True(Offer(sim, lorry).IsNone);
    }

    /// <summary>
    /// What stands between them, in the way of the wagon's corner as it comes 15 units nearer to the lorry, or just beside it.
    /// </summary>
    [Theory]
    [InlineData(15, true)]
    [InlineData(5, false)]
    public void ABuildingInTheWayKeepsItOff(float x, bool free)
    {
        using var sim = World();
        sim.Environment.Build(new Vector3(x, SimWorld.Ground, -62), new Vector3(x + 20, SimWorld.Ground + 40, -50));
        ComesOnlyIf(free, sim, "{1} can't be attached to {2}: something is in the way.");
    }

    [Theory]
    [InlineData(27, true)]
    [InlineData(17, false)]
    public void AnotherVehicleInTheWayKeepsItOff(float x, bool free)
    {
        using var sim = World();
        sim.Spawn(TestVehicles.Car, x, -54, MathF.PI / 2);
        ComesOnlyIf(free, sim, "{1} can't be attached to {2}: something is in the way.");
    }

    [Theory]
    [InlineData(18, true)]
    [InlineData(8, false)]
    public void SomebodyInTheWayKeepsItOff(float x, bool free)
    {
        using var sim = World();
        sim.AddCharacter(x, -62);
        ComesOnlyIf(free, sim, "{1} can't be attached to {2}: somebody is in the way.");
    }

    static void ComesOnlyIf(bool free, SimWorld sim, string refusal)
    {
        var lorry = Standing(sim, Lorry);
        var wagon = SpawnBehind(sim, lorry, Wagon, gap: 15);
        sim.RunSeconds(1);
        var stood = wagon.Position;
        Assert.Equal(wagon.Id, Offer(sim, lorry));
        string[] told = free ? [] : [TestDrives.Text(refusal, wagon, lorry.Definition.Name)];
        Assert.Equal(told, Attach(sim, lorry));
        sim.RunSeconds(2);
        Assert.Equal((free, free), (wagon.Towed, lorry.Towing is not null));
        Assert.Equal(free ? 15 : 0, Vector3.Distance(stood, wagon.Position), 0.5f);
        Assert.True(wagon.Damage == 0 && lorry.Damage == 0);
    }

    [Fact]
    public void TheyStandWhileTheyAreCoupledAndUncoupled()
    {
        using var sim = World();
        var (lorry, driver) = TestDrives.Manned(sim, Lorry);
        var wagon = SpawnBehind(sim, lorry, Wagon, gap: 5);
        sim.RunSeconds(1);
        SteeredByHand.Hold(sim, lorry, 0);
        for (int i = 0; i < 12; i++) SteeredByHand.Hold(sim, lorry, 0);
        Assert.True(VehicleExits.Moving(lorry), $"goes {lorry.Speed}");
        Assert.True(Offer(sim, lorry).IsNone);
        sim.InTick(_ => lorry.Route.Set(null));
        sim.RunSeconds(4);

        Put(sim, wagon, Behind(lorry, WagonDefinition, 15));
        sim.RunSeconds(1);
        Couple(sim, lorry, wagon, lands: false);
        StaysOn();
        sim.RunSeconds(2);
        for (int i = 0; i < 60; i++) SteeredByHand.Hold(sim, lorry, 0);
        StaysOn();

        // Neither on its way over nor under way.
        void StaysOn()
        {
            sim.World.TakeMessages();
            sim.Send(tick => new UncoupleVehicle(wagon.Id) { Tick = tick });
            sim.Run(1);
            Assert.Equal([TestDrives.Text("{1} can't be detached while it is moving.", wagon)], sim.World.TakeMessages());
            Assert.True(wagon.Towed);
        }

        sim.InTick(_ => lorry.Route.Set(null));
        sim.RunSeconds(8);
        sim.Send(tick => new UncoupleVehicle(wagon.Id) { Tick = tick });
        sim.Run(1);
        Assert.Empty(sim.World.TakeMessages());
        Assert.False(wagon.Towed);
        Assert.Null(lorry.Towing);

        // Left behind, it stays where it is.
        var left = wagon.Position;
        for (int i = 0; i < 150; i++) SteeredByHand.Hold(sim, lorry, 0);
        Assert.True(Vector3.Distance(lorry.Position, wagon.Position) > 250);
        Assert.True(Vector3.Distance(left, wagon.Position) < 1 && wagon.Held && wagon.Damage == 0);
        Assert.Equal(driver, lorry.Driver);
    }

    [Fact]
    public void ADestroyedOrRemovedOneComesOffBothSides()
    {
        var listener = new RecordingListener();
        using var sim = World([listener]);
        var (lorry, wagons, _) = Train(sim, Lorry, Wagon, Wagon, Wagon);
        listener.Events.Clear();
        sim.Hit(wagons[1].Id, 10 * wagons[1].Definition.Health);
        sim.Run(1);
        Assert.Contains($"Uncoupled {wagons[0].Id.Value} from {wagons[1].Id.Value}", listener.Events);
        Assert.Contains($"Uncoupled {wagons[1].Id.Value} from {wagons[2].Id.Value}", listener.Events);
        Assert.Equal([lorry, wagons[0]], Members(lorry));
        Assert.False(wagons[1].InTrain || wagons[2].InTrain);

        sim.InTick(world => sim.Vehicles.Remove(world, lorry.Id));
        Assert.False(wagons[0].InTrain);
        sim.RunSeconds(3);
        Assert.All(new[] { wagons[0], wagons[2] }, w => Assert.True(w.Held && w.Damage == 0));
    }

    [Fact]
    public void TheEndOfADrawbarIsOfferedWhereTheHitchIsNotWhereTheBodiesAre()
    {
        using var sim = World();
        var lorry = Standing(sim, Lorry);
        // Crosswise behind the lorry, near its hitch with its flank but not with its drawbar.
        var z = lorry.Position.Z - 78f / 2 - 26;
        sim.Spawn(Wagon, 0, z, MathF.PI / 2);
        sim.RunSeconds(1);
        Assert.True(Offer(sim, lorry).IsNone);
    }
}
