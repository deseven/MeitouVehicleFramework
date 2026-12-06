using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle steered by its sides' drive (<see cref="SkidSteering"/>) under direct control.
/// </summary>
public class SkidSteeringTests
{
    /// <summary>
    /// Runs <paramref name="seconds"/> with <paramref name="id"/>'s driver steering at <paramref name="goal"/> (an order every tick, as a held
    /// button gives them).
    /// </summary>
    static void Steer(SimWorld sim, VehicleId id, Vector3 goal, float seconds)
    {
        for (int tick = 0; tick < seconds / sim.World.TickSeconds; tick++)
        {
            sim.InTick(_ =>
            {
                var route = sim.Get(id).Route;
                if (route.Goal != goal) route.Set(goal);
                (route.Steering, route.SinceOrder) = (true, 0);
            });
        }
    }

    static VehicleId Crewed(SimWorld sim, string definition)
    {
        var id = sim.Spawn(definition);
        sim.RunSeconds(2);
        Assert.True(sim.Seat(id, sim.AddCharacter(20, 0)));
        return id;
    }

    static Vector2 Flat(Vector3 p) => new(p.X, p.Z);

    [Fact]
    public void ItTurnsRoundOnTheSpotTowardAPointBehindIt()
    {
        using var sim = new SimWorld();
        var id = Crewed(sim, TestVehicles.Crawler);
        var start = sim.Get(id).Position;
        var behind = start - sim.Get(id).Forward * 2000;

        // The engine's start, then two thirds of the half turn at its turn rate.
        Steer(sim, id, behind, 1 + MathF.PI * 2 / 3 / TestVehicles.CrawlerDefinition.Skid!.TurnRate);

        var v = sim.Get(id);
        float turned = MathF.Acos(Math.Clamp(Vector3.Dot(v.Forward, Vector3.Normalize(start - behind)), -1, 1));
        Assert.True(turned > MathF.PI / 3, $"turned only {turned} rad");
        Assert.True(Vector2.Distance(Flat(v.Position), Flat(start)) < v.Definition.Size.Z / 2, $"moved from {start} to {v.Position}");
        Assert.True(Vector3.Transform(Vector3.UnitY, v.Rotation).Y > 0.99f, "tilted");
    }

    [Fact]
    public void ItThenDrivesToThePoint()
    {
        using var sim = new SimWorld();
        var id = Crewed(sim, TestVehicles.Crawler);
        var start = sim.Get(id).Position;
        var beside = start + Vector3.Transform(new Vector3(600, 0, -100), sim.Get(id).Rotation);

        Steer(sim, id, beside, 12);

        var v = sim.Get(id);
        Assert.True(Vector2.Distance(Flat(v.Position), Flat(beside)) < 150, $"at {v.Position}, the point at {beside}");
    }

    [Fact]
    public void ItHoldsItsWayGoingStraight()
    {
        using var sim = new SimWorld();
        var id = Crewed(sim, TestVehicles.Crawler);
        var (start, forward) = (sim.Get(id).Position, sim.Get(id).Forward);

        Steer(sim, id, start + forward * 5000, 6);

        var v = sim.Get(id);
        var gone = v.Position - start;
        Assert.True(Vector3.Dot(gone, forward) > 300, $"went only {Vector3.Dot(gone, forward)}");
        Assert.True(Vector3.Dot(v.Forward, forward) > 0.999f, $"turned off its way: {v.Forward}");
    }

    [Fact]
    public void AnOptionWithMoreWheelsIsStoodOnAndDrivenAtOnce()
    {
        using var sim = new SimWorld();
        var id = Crewed(sim, TestVehicles.Crawler);
        float stood = sim.Get(id).Position.Y;

        sim.Send(tick => new ConfigureVehicle(id, TestVehicles.WheelSlot, TestVehicles.MoreWheels) { Tick = tick });
        sim.RunSeconds(2);
        var (start, forward) = (sim.Get(id).Position, sim.Get(id).Forward);
        Steer(sim, id, start + forward * 5000, 4);

        var v = sim.Get(id);
        Assert.Equal(10, v.Wheels.Length);
        Assert.All(v.Wheels, w => Assert.True(w.Grounded));
        Assert.Equal(stood, start.Y, 0.25f);
        Assert.True(Vector3.Dot(v.Position - start, forward) > 100, $"went only {Vector3.Dot(v.Position - start, forward)}");
        using var loaded = new SimWorld(save: sim.Save());
        Assert.Equal(10, loaded.Get(id).Wheels.Length);
    }

    [Fact]
    public void TwoRunsOfTheSameTurnEndInTheSameState()
    {
        ulong Run()
        {
            using var sim = new SimWorld();
            var id = Crewed(sim, TestVehicles.Crawler);
            Steer(sim, id, sim.Get(id).Position + new Vector3(700, 0, -300), 5);
            return sim.Hash();
        }

        Assert.Equal(Run(), Run());
    }
}
