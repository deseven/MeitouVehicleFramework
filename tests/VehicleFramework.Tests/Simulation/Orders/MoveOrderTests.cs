using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// How the player's move orders are taken (<see cref="PlayerMoves"/>): they wait until the button shows to be a click, then planned, or held, then
/// direct control.
/// </summary>
public class MoveOrderTests
{
    static readonly Vector3 Far = new(0, SimWorld.Ground, 3000), Aside = new(2000, SimWorld.Ground, 1500);

    static (Vehicle V, CharacterId Driver) Manned(SimWorld sim, string kind = TestVehicles.Car, float x = 0)
    {
        var v = sim.Get(sim.Spawn(kind, x));
        var driver = sim.AddCharacter(x - 30, 0, player: true);
        Assert.True(sim.Seat(v.Id, driver));
        sim.RunSeconds(1);
        return (v, driver);
    }

    /// <summary>
    /// The button down for <paramref name="seconds"/>: an order every tick, <paramref name="each"/> called after each.
    /// </summary>
    static void Press(SimWorld sim, Vector3 goal, float seconds, Action? each, params CharacterId[] drivers)
    {
        int ticks = (int)MathF.Round(seconds / sim.World.TickSeconds);
        for (int k = 0; k < ticks; k++)
        {
            sim.Send(tick => new MoveOrder(drivers, goal) { Tick = tick });
            sim.Run(1);
            each?.Invoke();
        }
    }

    [Theory]
    [InlineData(TestVehicles.Car)]
    [InlineData(TestVehicles.Walker)]
    [InlineData(TestVehicles.Heli)]
    public void AClickIsNothingUntilTheButtonIsUpAndThenAPlannedMove(string kind)
    {
        using var sim = new SimWorld();
        var (v, driver) = Manned(sim, kind);
        Press(sim, Far, 0.1f, () => Assert.True(v.Route is { Goal: null, Steering: false }), driver);
        sim.RunClick();
        Assert.True(v.Route is { Steering: false } && v.Route.Goal == Far, $"goal {v.Route.Goal}");
        for (int k = 0; k < 60; k++)
        {
            sim.Run(1);
            Assert.False(v.Route.Steering);
        }

        Assert.Equal(Far, v.Route.Goal);
    }

    [Fact]
    public void OneUnderWayGoesOnWithItsOrderWhileTheNextWaits()
    {
        using var sim = new SimWorld();
        var (v, driver) = Manned(sim);
        Press(sim, Far, 0.1f, null, driver);
        sim.RunSeconds(5);
        var path = v.Route.Path;
        float speed = v.Speed;
        Assert.True(path.Count > 0 && speed > 20);

        Press(sim, Aside, 0.45f, () => Assert.True(v.Route.Goal == Far && ReferenceEquals(path, v.Route.Path) && v.Input.Brake == 0), driver);
        Assert.True(v.Speed >= speed - 1, $"slowed from {speed} to {v.Speed}");
        sim.RunClick();
        Assert.Equal(Aside, v.Route.Goal);
        Assert.False(v.Route.Steering);
    }

    [Fact]
    public void AHeldButtonSteersAfterHalfASecondAndPlansNothing()
    {
        using var sim = new SimWorld();
        var (v, driver) = Manned(sim);
        Press(sim, Far, PlayerMoves.HoldSeconds - 0.05f, () => Assert.Null(v.Route.Goal), driver);
        Press(sim, Far, 0.15f, null, driver);
        Assert.True(v.Route.Steering);
        Press(sim, Far, 4, () => Assert.True(v.Route is { Steering: true, Request: 0, PlanRequest: 0, Asked: null, Path.Count: 0 }), driver);
        Assert.True(v.Speed > 20);

        // Let go far from the point: it stops, and goes nowhere.
        sim.RunClick();
        Assert.True(v.Route is { Steering: false, Goal: null, Final: null } && v.Input.Brake > 0);
    }

    [Fact]
    public void PressedAgainAtOnceItSteersOnAndLaterItWaitsAnew()
    {
        using var sim = new SimWorld();
        var (v, driver) = Manned(sim);
        Press(sim, Far, 2, null, driver);
        sim.RunSeconds(0.3f);
        Assert.False(v.Route.Steering);
        Press(sim, Aside, 0.04f, null, driver);
        Assert.True(v.Route.Steering && v.Route.Goal == Aside);

        sim.RunSeconds(1);
        Press(sim, Far, 0.1f, () => Assert.True(v.Route is { Steering: false, Goal: null }), driver);
        sim.RunClick();
        Assert.True(v.Route is { Steering: false } && v.Route.Goal == Far);
    }

    /// <summary>
    /// At three times the speed the button is down three times as long in game time.
    /// </summary>
    [Fact]
    public void AFastGameTakesTheButtonByThePlayersTime()
    {
        using var sim = new SimWorld();
        var (v, driver) = Manned(sim);
        sim.Send(tick => new SetClockSpeed(3) { Tick = tick });
        Press(sim, Far, 0.3f, null, driver);
        sim.RunSeconds(0.3f);
        Assert.Null(v.Route.Goal);
        sim.RunSeconds(0.2f);
        Assert.True(v.Route is { Steering: false } && v.Route.Goal == Far);

        Press(sim, Aside, 1.4f, () => Assert.True(v.Route is { Steering: false } && v.Route.Goal == Far), driver);
        Press(sim, Aside, 0.2f, null, driver);
        Assert.True(v.Route.Steering);
        sim.RunSeconds(0.3f);
        Assert.True(v.Route.Steering);
        sim.RunSeconds(0.3f);
        Assert.False(v.Route.Steering);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStopEndsAWaitingOrderToo(bool vehicles)
    {
        using var sim = new SimWorld();
        var (v, driver) = Manned(sim);
        void Stop() => sim.Send(tick => vehicles ? new StopVehicle(v.Id) { Tick = tick } : new StopCommand([driver]) { Tick = tick });
        Press(sim, Far, 0.1f, null, driver);
        Stop();
        sim.RunSeconds(1);
        Assert.True(v.Route.Goal is null && v.PlayerMove is null);

        // And the one it was under way by.
        Press(sim, Far, 0.1f, null, driver);
        sim.RunSeconds(2);
        Press(sim, Aside, 0.1f, null, driver);
        Stop();
        sim.Run(1);
        Assert.Null(v.Route.Goal);
        sim.RunSeconds(1);
        Assert.Null(v.Route.Goal);
    }

    [Fact]
    public void WithItsDriverGoneAWaitingOrderIsNothing()
    {
        using var sim = new SimWorld();
        var (v, driver) = Manned(sim);
        Press(sim, Far, 0.1f, null, driver);
        sim.InTick(world => sim.Vehicles.Unseat(world, driver, LeaveReason.Down));
        sim.RunSeconds(1);
        Assert.True(v.Route.Goal is null && v.PlayerMove is null);
    }

    /// <summary>
    /// The vehicles of one order wait and go as one: no places nor column while it is not known what the button is.
    /// </summary>
    [Fact]
    public void AGroupsOrderWaitsAsAWhole()
    {
        using var sim = new SimWorld();
        var cars = Enumerable.Range(0, 3).Select(k => Manned(sim, x: k * 40)).ToArray();
        CharacterId[] drivers = [.. cars.Select(c => c.Driver)];
        Press(sim, Far, 0.1f, () => Assert.All(cars, c => Assert.True(c.V.Route.Goal is null && sim.Vehicles.Columns.Of(c.V) is null)), drivers);
        sim.RunClick();
        Assert.All(cars, c => Assert.NotNull(c.V.Route.Goal));
        Assert.NotNull(sim.Vehicles.Columns.Of(cars[0].V));

        // One of them told something else meanwhile goes its own way, the others the order's.
        Press(sim, Aside, 0.06f, null, drivers);
        Press(sim, new Vector3(-2000, SimWorld.Ground, 0), 0.04f, null, drivers[0]);
        sim.RunSeconds(0.3f);
        Assert.True(cars[0].V.Route.Goal!.Value.X < -1900);
        Assert.All(cars.Skip(1), c => Assert.True(c.V.Route.Goal!.Value.X > 1500));
    }

    [Fact]
    public void AGroupUnderDirectControlSteersAsAWhole()
    {
        using var sim = new SimWorld();
        var cars = Enumerable.Range(0, 3).Select(k => Manned(sim, x: k * 80)).ToArray();
        CharacterId[] drivers = [.. cars.Select(c => c.Driver)];
        Press(sim, Far, 0.6f, null, drivers);
        Press(sim, Far, 3, () => Assert.All(cars, c => Assert.True(c.V.Route.Steering)), drivers);
        Assert.Contains(cars, c => c.V.Speed > 20);

        // Let go, they all stop where they are: none closes up.
        sim.RunClick();
        Assert.All(cars, c => Assert.True(c.V.Route is { Steering: false, Goal: null } && c.V.Input.Throttle == 0));
        sim.RunSeconds(3);
        Assert.All(cars, c => Assert.True(c.V.Route.Goal is null && c.V.GroundSpeed < 1 && sim.Vehicles.Columns.Of(c.V) is null));
        Assert.Empty(sim.World.TakeMessages());
    }

    /// <summary>
    /// A vehicle the combat AI drives is let go at the first order: it rolls on without its brakes until the order is carried out.
    /// </summary>
    [Fact]
    public void TheCombatAiLetsGoAtOnceAndTheVehicleRollsOn()
    {
        using var sim = new SimWorld();
        var (v, driver) = Manned(sim);
        for (int k = 0; k < 120; k++) sim.InTick(_ => v.Route.Steer(Far, new TacticalSteer(100, false)));
        Assert.True(VehicleCombat.Drives(v) && v.Speed > 20);

        Press(sim, Aside, 0.1f, () =>
        {
            Assert.True(v.Route is { Goal: null, Tactic: null });
            Assert.Equal(default, v.Input);
            Assert.True(VehicleCombat.Ordered(v));
        }, driver);
        sim.RunClick();
        Assert.Equal(Aside, v.Route.Goal);
    }

    [Fact]
    public void ARefusalIsToldAtOnceAndOnceForAPress()
    {
        using var sim = new SimWorld();
        var (v, driver) = Manned(sim);
        sim.Fit(v.Id, TestVehicles.EngineSlot, null);
        Assert.True(!v.Definition.Operable && v.Driver == driver);
        sim.World.TakeMessages();
        Press(sim, Far, 0.04f, null, driver);
        Assert.Single(sim.World.TakeMessages());
        Press(sim, Far, 2, null, driver);
        Assert.Empty(sim.World.TakeMessages());

        sim.RunSeconds(1);
        Press(sim, Far, 0.1f, null, driver);
        Assert.Single(sim.World.TakeMessages());
    }
}
