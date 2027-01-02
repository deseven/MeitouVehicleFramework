using System.Numerics;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestTrailers;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A trailer with a deck and a ramp: what its ramp does to its train, and the other way round.
/// </summary>
public class TowedDeckTests
{
    static readonly VehicleDefinition Transporter = WagonDefinition with
    {
        Id = "test-transporter", Name = "Transporter", Hitch = null, Seats = [],
        Deck = new DeckDefinition(new Vector2(-11, -25), new Vector2(11, 25), 4.5f),
        Ramp = new RampDefinition(new Vector3(0, 4.2f, -26), 18, 30) { Seconds = 1 },
    };

    static void Lower(SimWorld sim, Vehicle v, bool down = true)
    {
        sim.Send(tick => new RampOrder(v.Id, down) { Tick = tick });
        sim.RunSeconds(2);
    }

    /// <summary>
    /// With its ramp down its deck is part of the world: moved over to a hitch it would leave behind who and what is on it.
    /// </summary>
    [Fact]
    public void ItIsAttachedWithItsRampUpOnly()
    {
        using var sim = World(more: Transporter);
        var lorry = sim.Get(sim.Spawn(Lorry));
        var trailer = SpawnBehind(sim, lorry, Transporter.Id);
        sim.RunSeconds(1);
        Lower(sim, trailer);
        Assert.Null(sim.Vehicles.Couplings.Offer(lorry));
        Lower(sim, trailer, down: false);
        Assert.Same(trailer, sim.Vehicles.Couplings.Offer(lorry));
    }

    /// <summary>
    /// Two sent onto a deck, one of which has to wait for its turn at the ramp: with a trailer meanwhile it would take that aboard, where none goes.
    /// </summary>
    [Fact]
    public void OneWaitingForItsTurnAtARampIsAttachedToNothing()
    {
        using var sim = World(more: DeckLevelTests.PlatformDefinition);
        var carrier = sim.Get(sim.Spawn(DeckLevelTests.PlatformDefinition.Id));
        sim.RunSeconds(2);
        Lower(sim, carrier);
        var cars = new[] { (400f, -60f), (430f, 60f) }.Select(at =>
        {
            var v = sim.Get(sim.Spawn(Strong, at.Item1, at.Item2, -MathF.PI / 2));
            var driver = sim.AddCharacter(at.Item1 + 40, at.Item2, player: true);
            Assert.True(sim.Seat(v.Id, driver, 0));
            return (V: v, Driver: driver);
        }).ToList();
        sim.RunSeconds(1);
        TestDrives.Order(sim, BodySpace.InWorld(carrier, new Vector3(0, carrier.Definition.Deck!.FloorOr(default), 0)), [.. cars.Select(c => c.Driver)]);
        sim.RunClick();
        Vehicle? waiting = null;
        for (int t = 0; t < 60 * 30 && waiting is null; t++)
        {
            sim.Run(1);
            waiting = cars.Select(c => c.V).FirstOrDefault(v => v.Route is { Goal: null, Final: not null } && VehicleWorkers.Standing(v));
        }

        Assert.NotNull(waiting);
        SpawnBehind(sim, waiting, Trailer);
        for (int t = 0; t < 30 && waiting.Route is { Goal: null, Final: not null }; t++)
        {
            sim.Run(1);
            Assert.Null(sim.Vehicles.Couplings.Offer(waiting));
        }
    }

    /// <summary>
    /// Broken under way it rolls on with its deck closed; off the hitch its ramp falls as any broken vehicle's.
    /// </summary>
    [Fact]
    public void BrokenInTowItKeepsItsRampUpUntilItIsDetached()
    {
        using var sim = World(more: Transporter);
        var (lorry, all, _) = Train(sim, Lorry, Transporter.Id);
        Go(sim, lorry, 6, 40, 0);
        sim.Hit(all[0].Id, 0.85f * all[0].Definition.Health);
        Assert.True(all[0].Broken);
        float slowest = float.MaxValue;
        Go(sim, lorry, 4, 40, 0, () => slowest = MathF.Min(slowest, all[0].Speed));
        Assert.True(slowest > 90 && all[0].Ramps[0].Lowered == 0, $"slowed to {slowest}, its ramp at {all[0].Ramps[0].Lowered}");

        for (int t = 0; t < 120; t++) Drive(sim, lorry, 0, 0, brake: 1);
        sim.Send(tick => new UncoupleVehicle(all[0].Id) { Tick = tick });
        sim.RunSeconds(3);
        Assert.True(!all[0].Towed && all[0].DeckOpen);
    }

    /// <summary>
    /// As the ramp of a single vehicle ends its own order: the train would set off by itself once it is up again.
    /// </summary>
    [Fact]
    public void LoweringItsRampEndsTheOrderOfItsTrain()
    {
        using var sim = World(more: Transporter);
        var (lorry, all, driver) = Train(sim, Lorry, Transporter.Id);
        sim.RunSeconds(1);
        TestDrives.Order(sim, new Vector3(0, SimWorld.Ground, 3000), driver);
        for (int t = 0; t < 30 && lorry.Route.Goal is null; t++) sim.Run(1);
        Assert.NotNull(lorry.Route.Goal);
        Lower(sim, all[0]);
        Assert.Null(lorry.Route.Goal);
        Assert.True(all[0].DeckOpen);
    }
}
