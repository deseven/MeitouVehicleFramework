using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Dialogue;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.Claims;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Who takes a claimed vehicle from whom (<see cref="VehicleClaim"/>): the player's order first, then a mod, then the combat AI.
/// </summary>
public class ClaimOwnerTests
{
    public enum Order
    {
        Click, Held, Stop, StopFromTheHud, Leave, OtherSeat, Mode, Flown,
    }

    static void Give(SimWorld sim, Order order, Vehicle v, CharacterId driver, Vector3 goal)
    {
        switch (order)
        {
            case Order.Click:
                sim.Send(tick => new MoveOrder([driver], goal) { Tick = tick });
                sim.RunClick();
                break;
            case Order.Held:
                for (int k = 0; k < (PlayerMoves.HoldSeconds + 0.5f) / sim.World.TickSeconds; k++)
                {
                    sim.Send(tick => new MoveOrder([driver], goal) { Tick = tick });
                    sim.Run(1);
                }

                break;
            case Order.Stop: sim.Send(tick => new StopCommand([driver]) { Tick = tick }); break;
            case Order.StopFromTheHud: sim.Send(tick => new StopVehicle(v.Id) { Tick = tick }); break;
            case Order.Leave: sim.Send(tick => new LeaveVehicleOrder([driver]) { Tick = tick }); break;
            case Order.OtherSeat: sim.Send(tick => new BoardOrder([driver], v.Id) { SeatIndex = 1, Tick = tick }); break;
            case Order.Mode: sim.Send(tick => new FlightModeOrder(v.Id, FlightMode.Hover) { Tick = tick }); break;
            case Order.Flown: sim.Send(tick => new FlightSteerOrder(v.Id, new Vector3(1, 0, 0)) { Tick = tick }); break;
        }

        sim.Run(1);
    }

    /// <summary>
    /// Every order of the player's to the vehicle or to whoever drives it takes it from the mod, driving or standing, and is carried out.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Car, Order.Click, true)]
    [InlineData(TestVehicles.Car, Order.Click, false)]
    [InlineData(TestVehicles.Car, Order.Held, true)]
    [InlineData(TestVehicles.Car, Order.Stop, true)]
    [InlineData(TestVehicles.Car, Order.StopFromTheHud, true)]
    [InlineData(TestVehicles.Car, Order.Leave, false)]
    [InlineData(TestVehicles.Car, Order.OtherSeat, true)]
    [InlineData(TestVehicles.Heli, Order.Stop, true)]
    [InlineData(TestVehicles.Heli, Order.Mode, false)]
    [InlineData(TestVehicles.Heli, Order.Flown, true)]
    public void AnyOrderOfThePlayersTakesItFromTheMod(string kind, Order order, bool driving)
    {
        var (sim, mod) = World();
        using var _ = sim;
        var (v, driver) = Manned(sim, kind);
        var claim = Steered(sim, mod, v, new Vector3(0, SimWorld.Ground, 9000), 60);
        sim.RunSeconds(20);
        if (!driving)
        {
            mod.Do = _ => claim.Stop();
            sim.RunSeconds(15);
        }

        Assert.True(claim.Ended == ClaimEnd.None && v.GroundSpeed > 20 == driving, $"{claim.Ended} at {v.GroundSpeed}");
        var goal = v.Position + new Vector3(-2000, 0, 0);
        Give(sim, order, v, driver, goal);
        Assert.Equal(ClaimEnd.Ordered, claim.Ended);
        Assert.False(claim.Steer(new Vector3(0, SimWorld.Ground, 9000), 60));
        switch (order)
        {
            case Order.Click: Assert.True(v.Route is { Steering: false, Tactic: null } && v.Route.Goal == goal); break;
            case Order.Held: Assert.True(v.Route is { Steering: true, Tactic: null } && v.Route.Goal == goal); break;
            case Order.Leave or Order.OtherSeat:
                sim.RunSeconds(10);
                Assert.True(v.Driver.IsNone && v.GroundSpeed < 1, $"driver {v.Driver}, at {v.GroundSpeed}");
                break;
            case Order.Flown: Assert.True(v.Flight!.DirectLeft > 0); break;
            default:
                Assert.Null(v.Route.Goal);
                sim.RunSeconds(15);
                Assert.True(v.GroundSpeed < 5, $"still at {v.GroundSpeed}");
                break;
        }
    }

    /// <summary>
    /// A mod that asks for the vehicle whenever it hasn't got it: it is given back only once the player's order is over and a while old. One the
    /// player tells the mod to take is given at once.
    /// </summary>
    [Theory]
    [InlineData(Order.Click)]
    [InlineData(Order.Stop)]
    public void AModThatAsksAgainAtOnceDoesNotUndoThePlayersOrder(Order order)
    {
        var (sim, mod) = World();
        using var _ = sim;
        var (v, driver) = Manned(sim);
        VehicleClaim? claim = null;
        int asked = 0;
        mod.Do = world =>
        {
            if (claim is not { Ended: ClaimEnd.None })
            {
                asked++;
                claim = sim.Vehicles.Claim(world, v.Id);
            }

            claim?.Steer(new Vector3(0, SimWorld.Ground, 9000), 40);
        };
        sim.RunSeconds(5);
        Assert.Equal(1, asked);

        var goal = v.Position + new Vector3(-700, 0, 0);
        Give(sim, order, v, driver, goal);
        var at = v.Position;
        float seconds = 0;
        for (; claim is not { Ended: ClaimEnd.None } && seconds < 120; seconds++)
        {
            sim.RunSeconds(1);
            if (order != Order.Click) Assert.True(Flat(v.Position, at) < 60, $"the mod took it on to {v.Position} after {seconds} s");
        }

        Assert.InRange(seconds, VehicleCombat.YieldSeconds - 2, 119);
        if (order == Order.Click) Assert.True(Flat(v.Position, goal) < 150, $"at {v.Position}, not {goal}");

        Give(sim, Order.Stop, v, driver, goal);
        Assert.Null(claim);
        mod.Do = null;
        Assert.NotNull(Claim(sim, v, ordered: true));
    }

    [Fact]
    public void AnotherModGetsItOnlyByThePlayersOrder()
    {
        var (sim, mod) = World();
        using var _ = sim;
        var (v, _) = Manned(sim);
        var first = Steered(sim, mod, v, new Vector3(0, SimWorld.Ground, 5000));
        sim.RunSeconds(1);
        Assert.Null(Claim(sim, v));
        Assert.Equal(ClaimEnd.None, first.Ended);

        var second = Claim(sim, v, ordered: true);
        Assert.NotNull(second);
        Assert.Equal((ClaimEnd.Ordered, ClaimEnd.None), (first.Ended, second.Ended));
        Assert.False(first.Stop());
    }

    /// <summary>
    /// The first of a column, one in it, one of a wedge in the air: taken by a mod it goes its own way, and the others go on to where they were sent,
    /// also when it can't go on any more.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Car, 80, 0)]
    [InlineData(TestVehicles.Car, 80, 1)]
    [InlineData(TestVehicles.Heli, 250, 0)]
    public void TakenOutOfAConvoyTheOthersGoOnWithoutIt(string kind, float gap, int taken)
    {
        var (sim, mod) = World();
        using var _ = sim;
        var all = new List<Vehicle>();
        var drivers = new List<CharacterId>();
        for (int i = 0; i < 3; i++)
        {
            var (v, driver) = Manned(sim, kind, i * gap);
            all.Add(v);
            drivers.Add(driver);
        }

        var goal = new Vector3(gap, SimWorld.Ground, 4000);
        sim.Send(tick => new MoveOrder([.. drivers], goal) { Tick = tick });
        sim.RunSeconds(15);
        var column = sim.Vehicles.Columns.Of(all[0]);
        var one = taken == 0 && column is not null ? all.MaxBy(v => v.Position.Z)! : all[taken];
        var claim = Claim(sim, one, ordered: true)!;
        mod.Do = _ => claim.Steer(new Vector3(-6000, SimWorld.Ground, one.Position.Z), 60);
        sim.RunSeconds(10);
        Assert.True(claim.Ended == ClaimEnd.None && one.Position.X < -100, $"{claim.Ended} at {one.Position}");
        sim.Hit(one.Id, one.Definition.Health * one.Definition.BrokenAt + 1);
        sim.Run(3);
        Assert.Equal(ClaimEnd.Unable, claim.Ended);

        var others = all.Where(v => v != one).ToList();
        for (int k = 0; k < 200 && others.Exists(v => v.Route.Goal is not null); k++) sim.RunSeconds(1);
        Assert.All(others, v => Assert.True(Flat(v.Position, goal) < 1000 && v.Route.Failure == RouteFailure.None, $"{v.Id.Value} at {v.Position}"));
    }

    static void Attacked(SimWorld sim, float seconds, CharacterId foe, Vehicle v, Action? watch = null)
    {
        for (int tick = 0; tick < seconds / sim.World.TickSeconds; tick++)
        {
            sim.InTick(world =>
            {
                VehicleCombat.Hurt(world, v);
                Assert.True(world.Characters.TryResolveNext(foe, out int slot));
                if (!v.Driver.IsNone) world.SystemOf<CombatSystem>()!.Memory!.Flag(world, world.Characters.Cold(slot)!.SquadId, v.Driver, MemoryTag.TempEnemy);
            });
            watch?.Invoke();
        }
    }

    /// <summary>
    /// The combat AI leaves one a mod has alone, whichever of them had it first, and drives it again once it is given up; its gunner shoots all along.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheCombatAiKeepsOffOneAModHas(bool first)
    {
        var (sim, mod) = World(combat: true);
        using var _ = sim;
        var (v, _) = Manned(sim, GunCar);
        var foe = sim.AddCharacter(200, 200);
        if (!first)
        {
            Attacked(sim, 3, foe, v);
            Assert.True(VehicleCombat.Drives(v));
        }

        int shots = v.Stations[0].Weapons[0].Shots;
        var from = v.Position;
        var claim = Steered(sim, mod, v, from + new Vector3(0, 0, -3000), 30);
        Attacked(sim, 12, foe, v, () => Assert.False(VehicleCombat.Drives(v)));
        Assert.Equal(ClaimEnd.None, claim.Ended);
        Assert.True(v.Position.Z < from.Z - 200, $"it didn't go where the mod steers: {v.Position}");
        Assert.True(v.Stations[0].Weapons[0].Shots > shots, "its gunner holds its fire");

        claim.Release();
        Attacked(sim, 1, foe, v);
        Assert.True(VehicleCombat.Drives(v));
        mod.Do = null;
        sim.RunSeconds(40);
        Assert.False(v.Combat is { Engaged: true } or { Fighting: true });
    }

    /// <summary>
    /// The fight over while a mod has the vehicle, it is the mod's still: the AI does not take it back to its place.
    /// </summary>
    [Fact]
    public void AFightThatEndsLeavesItToTheMod()
    {
        var (sim, mod) = World(combat: true);
        using var _ = sim;
        var (v, _) = Manned(sim, GunCar);
        var foe = sim.AddCharacter(200, 200);
        Attacked(sim, 3, foe, v);
        var claim = Claim(sim, v)!;
        mod.Do = _ => claim.Stop();
        Attacked(sim, 2, foe, v);
        var at = v.Position;
        sim.InTick(world =>
        {
            Assert.True(world.Characters.TryResolveNext(foe, out int slot));
            world.Characters.Next[slot].Alive = false;
        });
        for (int k = 0; k < 40; k++)
        {
            sim.RunSeconds(1);
            Assert.False(VehicleCombat.Drives(v));
        }

        Assert.True(claim.Ended == ClaimEnd.None && Flat(v.Position, at) < 60, $"{claim.Ended} at {v.Position}, was at {at}");
        Assert.False(v.Combat is { Engaged: true });
    }
}
