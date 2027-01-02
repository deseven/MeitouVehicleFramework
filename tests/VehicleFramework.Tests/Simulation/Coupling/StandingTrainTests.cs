using System.Numerics;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestTrailers;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A train that stands and is let go, a trailer that stands alone, and a towed one that is no mere trailer: a car with its driver in it, a broken one.
/// </summary>
public class StandingTrainTests
{
    [Theory]
    [InlineData(Lorry, Wagon, Wagon)]
    [InlineData(Lorry, Trailer, null)]
    public void ATrainStandsOnASlopeAsOneAndWhatIsLeftThereStaysToo(string head, string behind, string? last)
    {
        using var sim = World(shape: (_, z) => z > 0 ? 0.2f * z : 0);
        var (lorry, all, _) = Train(sim, head, last is null ? [behind] : [behind, last]);
        for (int t = 0; t < 1800 && lorry.Position.Z < 500; t++) Drive(sim, lorry, Math.Clamp((60 - lorry.Speed) * 0.05f, -1, 1), 0);
        Assert.True(lorry.Position.Z >= 500, "it didn't climb");
        for (int t = 0; t < 90; t++) Drive(sim, lorry, 0, 0, brake: 1);
        sim.RunSeconds(2);
        Assert.True(lorry.Held && all.All(v => v.Held && v.Coupling!.Joints.Count == 0), $"held {lorry.Held} {string.Join(" ", all.Select(v => $"{v.Held} {v.Coupling!.Joints.Count}"))}");

        // Moved on, all of them are free and joined again.
        for (int t = 0; t < 30; t++) Drive(sim, lorry, 1, 0);
        Assert.True(!lorry.Held && all.All(v => !v.Held && v.Coupling!.Joints.Count > 0));
        for (int t = 0; t < 90; t++) Drive(sim, lorry, 0, 0, brake: 1);
        sim.RunSeconds(2);

        sim.Send(tick => new UncoupleVehicle(all[0].Id) { Tick = tick });
        sim.Run(1);
        Assert.False(all[0].Towed);
        var stood = all[0].Position;
        sim.RunSeconds(5);
        Assert.True(all.All(v => v.Held) && Vector3.Distance(stood, all[0].Position) < 1, $"rolled by {Vector3.Distance(stood, all[0].Position)}");
    }

    /// <summary>
    /// A trailer, one on an axle and a jack too, put down on ground that rises or falls ahead of it or to its side: it stands along the ground at once, and a
    /// load leaves it there.
    /// </summary>
    [Theory]
    [InlineData(Trailer, 0.15f, 0)]
    [InlineData(Trailer, 0.3f, 0)]
    [InlineData(Trailer, -0.15f, 0)]
    [InlineData(Trailer, 0.1f, 0.1f)]
    [InlineData(Wagon, 0.4f, 0)]
    [InlineData(Wagon, 0, 0.4f)]
    public void AloneOnAHillsideATrailerStandsWhereItIsPut(string kind, float ahead, float aside)
    {
        float Hill(float x, float z) => SimWorld.Ground + ahead * z + aside * x;
        using var sim = World(shape: Hill);
        var trailer = sim.Get(sim.Spawn(kind));
        float fastest = 0;
        for (int t = 0; t < 150; t++)
        {
            sim.Run(1);
            fastest = MathF.Max(fastest, trailer.Velocity.Length());
        }

        Assert.True(trailer.Held && fastest < 20, $"went {fastest}");
        var left = Vector3.Transform(Vector3.UnitX, trailer.Rotation);
        Assert.Equal(ahead, trailer.Forward.Y / trailer.Forward.Z, 0.03f);
        Assert.Equal(aside, left.Y / left.X, 0.03f);

        using var loaded = World(save: sim.Save(), shape: Hill);
        loaded.RunSeconds(1);
        Assert.Equal(trailer.Position, loaded.Vehicles.All[0].Position);
    }

    [Fact]
    public void RammedAtItsEndAParkedTrainIsLetGoAsOne()
    {
        using var sim = World();
        var (lorry, all, _) = Train(sim, Lorry, Wagon, Wagon);
        sim.RunSeconds(2);
        Assert.True(lorry.Held && all.All(v => v.Held));

        var (rammer, _) = TestDrives.Manned(sim, Lorry, 0, all[1].Position.Z - 400);
        bool loose = false;
        for (int t = 0; t < 600 && !loose; t++)
        {
            Drive(sim, rammer, 1, 0);
            loose = all.Any(v => !v.Held);
        }

        Assert.True(loose, "nothing was let go");
        Assert.True(!lorry.Held && all.All(v => !v.Held && v.Coupling!.Joints.Count > 0), "only a part of it was let go");
        for (int t = 0; t < 30 && all[1].Damage == 0; t++) Drive(sim, rammer, 1, 0);
        Assert.True(all[1].Damage > 0, "the blow did nothing");
        for (int t = 0; t < 30; t++) Drive(sim, rammer, 0, 0, brake: 1);
        sim.RunSeconds(4);
        Assert.All(all, v => Assert.True(v.Towed && Gap(v) < 0.1f));
    }

    /// <summary>
    /// A towed car with somebody at its wheel, its engine and all: it goes where it is towed, and drives itself again once it is off the hitch.
    /// </summary>
    [Fact]
    public void ATowedCarWithADriverIsATrailer()
    {
        using var sim = World();
        var (car, driver) = TestDrives.Manned(sim, Towable);
        sim.RunSeconds(2);
        Assert.True(car.EngineOn);
        var lorry = sim.Get(sim.Spawn(Lorry, 0, 60));
        var at = Behind(lorry, TowableDefinition, 5);
        Put(sim, car, at);
        sim.RunSeconds(1);
        Couple(sim, lorry, car);
        sim.RunSeconds(1);
        Assert.False(car.EngineOn);
        Assert.Equal(driver, car.Driver);

        TestDrives.Order(sim, car.Position + new Vector3(300, 0, 0), driver);
        sim.World.TakeMessages();
        sim.RunSeconds(3);
        Assert.Contains(TestDrives.Text("{1} is attached to {2}: detach it first.", car, lorry.Definition.Name), sim.World.TakeMessages());
        Assert.True(Vector3.Distance(car.Position, lorry.Position) < 80);

        sim.Send(tick => new UncoupleVehicle(car.Id) { Tick = tick });
        sim.RunSeconds(1);
        TestDrives.Order(sim, car.Position + new Vector3(0, 0, -300), driver);
        sim.RunSeconds(6);
        Assert.True(car.EngineOn && Vector3.Distance(car.Position, lorry.Position) > 100);
    }

    [Fact]
    public void ABrokenOneStillRolls()
    {
        using var sim = World();
        var (lorry, all, _) = Train(sim, Lorry, Wagon);
        sim.Hit(all[0].Id, 0.85f * all[0].Definition.Health);
        Assert.True(all[0].Broken && all[0].Towed);
        var from = lorry.Position;
        Go(sim, lorry, 6, 20, 0);
        Assert.True(Vector3.Distance(from, lorry.Position) > 200 && Gap(all[0]) < 0.1f);
    }
}
