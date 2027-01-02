using System.Numerics;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.Claims;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A mod driving a vehicle (<see cref="VehicleClaim"/>): that it goes as the mod says, what the mod is held to, and when its claim ends by itself.
/// </summary>
public class ClaimTests
{
    [Theory]
    [InlineData(TestVehicles.Car)]
    [InlineData(TestVehicles.Bike)]
    [InlineData(TestVehicles.Walker)]
    [InlineData(TestVehicles.Boat)]
    [InlineData(TestVehicles.Heli)]
    [InlineData(TestVehicles.Airship)]
    public void ItGoesWhereTheModSteersAtTheModsSpeedAndStopsWhenTold(string kind)
    {
        bool sea = kind == TestVehicles.Boat;
        var (sim, mod) = World(lake: sea);
        using var _ = sim;
        var (v, _) = Manned(sim, kind, sea ? FlatGround.LakeCentre.X : 0, sea ? -1200 : 0);
        var from = v.Position;
        const float Speed = 25;
        var claim = Steered(sim, mod, v, from + new Vector3(0, 0, 5000), Speed);
        sim.RunSeconds(40);
        Assert.InRange(v.Speed, 0.7f * Speed, 1.2f * Speed);
        Assert.True(v.Position.Z - from.Z > 300 && MathF.Abs(v.Position.X - from.X) < 60, $"from {from} to {v.Position}");

        mod.Do = _ => claim.Stop();
        sim.RunSeconds(20);
        var stood = v.Position;
        sim.RunSeconds(10);
        Assert.True(Flat(v.Position, stood) < 30, $"it went on from {stood} to {v.Position}");
        Assert.Equal(ClaimEnd.None, claim.Ended);

        claim.Release();
        Assert.Equal(ClaimEnd.Released, claim.Ended);
        Assert.False(claim.Steer(from, Speed) || claim.DriveTo(from) || claim.Stop());
        Assert.Null(v.Route.Goal);
    }

    [Fact]
    public void InReverseItBacksWithItsNoseWhereItWas()
    {
        var (sim, mod) = World();
        using var _ = sim;
        var (v, _) = Manned(sim);
        var claim = Claim(sim, v)!;
        mod.Do = _ => claim.Steer(new Vector3(0, SimWorld.Ground, -2000), 30, reverse: true);
        sim.RunSeconds(8);
        Assert.True(v.Position.Z < -80 && v.Forward.Z > 0.95f, $"at {v.Position}, nose {v.Forward}");
    }

    /// <summary>
    /// Told to stop in every tick, a hull takes its way off as it does told once.
    /// </summary>
    [Fact]
    public void AStopSaidAgainAndAgainIsOneStop()
    {
        Vector3 Stopped(bool again)
        {
            var (sim, mod) = World(lake: true);
            using var _ = sim;
            var (v, _) = Manned(sim, TestVehicles.Boat, FlatGround.LakeCentre.X, -1200);
            var claim = Steered(sim, mod, v, v.Position + new Vector3(0, 0, 5000));
            sim.RunSeconds(15);
            Assert.True(v.Speed > 20);
            mod.Do = _ => claim.Stop();
            sim.Run(1);
            if (!again) mod.Do = null;
            sim.RunSeconds(12);
            Assert.True(v.GroundSpeed < 3, $"still at {v.GroundSpeed}");
            return v.Position;
        }

        Assert.Equal(Stopped(again: false), Stopped(again: true));
    }

    [Fact]
    public void AnAircraftTakesOffForItFliesAtTheHeightAskedAndStaysUpUntilToldToLand()
    {
        var (sim, mod) = World();
        using var _ = sim;
        var (v, _) = Manned(sim, TestVehicles.Heli);
        Assert.Equal(FlightPhase.Parked, v.Flight!.Phase);
        var claim = Claim(sim, v)!;
        const float Height = 400;
        Assert.True(1.2f * v.CruiseHeight < 0.95f * Height);
        mod.Do = _ => claim.Steer(new Vector3(0, SimWorld.Ground, 20000), 60, height: Height);
        sim.RunSeconds(40);
        Assert.InRange(v.Position.Y - SimWorld.Ground, 0.8f * Height, 1.2f * Height);

        // Given up in the air it stays there, as one of the player's does.
        mod.Do = null;
        claim.Release();
        sim.RunSeconds(20);
        var hung = v.Position;
        sim.RunSeconds(10);
        Assert.True(v.Flight.Phase == FlightPhase.Hover && Flat(v.Position, hung) < 30, $"{v.Flight.Phase}, {Flat(v.Position, hung)} away");

        sim.Send(tick => new FlightModeOrder(v.Id, FlightMode.Hover) { Tick = tick });
        sim.RunSeconds(VehicleCombat.YieldSeconds + 1);
        claim = Claim(sim, v)!;
        sim.Send(tick => new FlightModeOrder(v.Id, FlightMode.Land) { Tick = tick });
        sim.RunSeconds(1);
        Assert.Equal(ClaimEnd.Ordered, claim.Ended);
        sim.RunSeconds(60);
        Assert.Equal(FlightPhase.Parked, v.Flight.Phase);
    }

    /// <summary>
    /// A trip given once keeps the claim until it is over, and as long again as any call does.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Car)]
    [InlineData(TestVehicles.Walker)]
    [InlineData(TestVehicles.Heli)]
    public void ATripGivenOnceIsDrivenToItsEnd(string kind)
    {
        var (sim, _) = World();
        using var _ = sim;
        var (v, _) = Manned(sim, kind);
        var goal = new Vector3(1500, SimWorld.Ground, 1500);
        var claim = Claim(sim, v)!;
        sim.InTick(_ => Assert.True(claim.DriveTo(goal)));
        Assert.True(claim.Driving);
        int seconds = 0;
        for (; claim.Driving && seconds < 200; seconds++) sim.RunSeconds(1);
        Assert.InRange(seconds, 5, 199);
        Assert.True(Flat(v.Position, goal) < 150, $"at {v.Position}");
        Assert.Equal(ClaimEnd.None, claim.Ended);

        sim.RunSeconds(VehicleClaim.LapseSeconds + 1);
        Assert.Equal(ClaimEnd.Lapsed, claim.Ended);
    }

    [Fact]
    public void TheSameGoalAgainIsNoNewTripButAfterAStopItIs()
    {
        var (sim, mod) = World();
        using var _ = sim;
        var (v, _) = Manned(sim);
        var goal = new Vector3(1500, SimWorld.Ground, 4000);
        var claim = Claim(sim, v)!;
        mod.Do = _ => claim.DriveTo(goal);
        sim.RunSeconds(4);
        var path = v.Route.Path;
        Assert.True(path.Count > 0);
        for (int k = 0; k < 30; k++)
        {
            sim.Run(1);
            Assert.Same(path, v.Route.Path);
        }

        mod.Do = null;
        sim.InTick(_ => claim.Stop());
        Assert.True(!claim.Driving && v.Route.Goal is null);
        sim.InTick(_ => claim.DriveTo(goal));
        sim.RunSeconds(1);
        Assert.True(claim.Driving && v.Route.Goal is not null);
    }

    [Fact]
    public void BadNumbersStopIt()
    {
        var (sim, mod) = World();
        using var _ = sim;
        var (v, _) = Manned(sim);
        var claim = Steered(sim, mod, v, new Vector3(0, SimWorld.Ground, 5000));
        sim.RunSeconds(5);
        Assert.True(v.Speed > 20);
        mod.Do = _ => claim.Steer(new Vector3(float.NaN, 0, 0), 40);
        sim.RunSeconds(5);
        Assert.True(v.GroundSpeed < 1 && float.IsFinite(v.Position.X) && claim.Ended == ClaimEnd.None);
        mod.Do = _ => claim.DriveTo(new Vector3(float.PositiveInfinity, 0, 0));
        sim.RunSeconds(1);
        Assert.True(!claim.Driving && v.Route.Goal is null && claim.Ended == ClaimEnd.None);
    }

    /// <summary>
    /// The player's speed limit is the vehicle's own: a mod keeps to it, steering or sending it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThePlayersSpeedLimitHolds(bool sent)
    {
        float Fastest(SpeedLimit limit)
        {
            var (sim, mod) = World();
            using var _ = sim;
            var (v, _) = Manned(sim);
            sim.Send(tick => new SetSpeedLimit(v.Id, limit) { Tick = tick });
            sim.Run(1);
            var claim = Claim(sim, v)!;
            var goal = new Vector3(0, SimWorld.Ground, 9000);
            mod.Do = _ =>
            {
                if (sent) claim.DriveTo(goal);
                else claim.Steer(goal, float.MaxValue);
            };
            float most = 0;
            for (int k = 0; k < 20; k++)
            {
                sim.RunSeconds(1);
                most = MathF.Max(most, v.Speed);
            }

            return most;
        }

        float free = Fastest(SpeedLimit.Max);
        Assert.InRange(Fastest(SpeedLimit.Quarter), 0.2f * free, 0.32f * free);
    }

    /// <summary>
    /// A rider with a fight of its own stays in one a mod has, standing too, and gets out once that is over.
    /// </summary>
    [Fact]
    public void TheCrewStaysAboard()
    {
        var (sim, mod) = World(combat: true);
        using var _ = sim;
        var (v, driver) = Manned(sim);
        sim.RunSeconds(VehicleExits.GraceSeconds + 1);
        var claim = Claim(sim, v)!;
        mod.Do = world =>
        {
            claim.Stop();
            Assert.True(world.Characters.TryResolveNext(driver, out int slot));
            world.Characters.Cold(slot)!.InCombat = true;
        };
        sim.RunSeconds(20);
        Assert.Equal(driver, v.Driver);

        claim.Release();
        sim.RunSeconds(VehicleExits.CommitSeconds + 2);
        Assert.True(v.Driver.IsNone);
    }

    /// <summary>
    /// A mod that stops using it (its system stopped by the engine, say) keeps no vehicle: it stops, and whoever asks gets it.
    /// </summary>
    [Fact]
    public void OneAModNoLongerUsesStopsAndIsFree()
    {
        var (sim, mod) = World();
        using var _ = sim;
        var (v, _) = Manned(sim);
        var claim = Steered(sim, mod, v, new Vector3(0, SimWorld.Ground, 9000));
        sim.RunSeconds(5);
        Assert.True(v.Speed > 20);
        mod.Do = null;
        sim.RunSeconds(VehicleClaim.LapseSeconds - 0.2f);
        Assert.Equal(ClaimEnd.None, claim.Ended);
        sim.RunSeconds(0.4f);
        Assert.Equal(ClaimEnd.Lapsed, claim.Ended);
        sim.RunSeconds(5);
        Assert.True(v.GroundSpeed < 1, $"still at {v.GroundSpeed}");
        Assert.NotNull(Claim(sim, v));
    }

    public enum Loss
    {
        Fuel, Broken, Destroyed, Driver, Part, Removed,
    }

    [Theory]
    [InlineData(Loss.Fuel)]
    [InlineData(Loss.Broken)]
    [InlineData(Loss.Destroyed)]
    [InlineData(Loss.Driver)]
    [InlineData(Loss.Part)]
    [InlineData(Loss.Removed)]
    public void ItEndsWithAVehicleThatCantGoOnWhichNoModGets(Loss loss)
    {
        using var sim = FuelTests.World();
        var v = sim.Get(sim.Spawn(FuelTests.FuelCar));
        Assert.True(sim.Seat(v.Id, sim.AddCharacter(-40, 0, player: true)));
        sim.RunSeconds(1);
        var claim = Claim(sim, v)!;
        sim.InTick(_ => claim.DriveTo(new Vector3(0, SimWorld.Ground, 5000)));
        sim.RunSeconds(4);
        Assert.True(claim.Driving && v.Speed > 20);
        sim.World.TakeMessages();
        switch (loss)
        {
            case Loss.Fuel: FuelTests.SetFuel(sim, v.Id, 0); break;
            case Loss.Broken: sim.Hit(v.Id, v.Definition.Health * v.Definition.BrokenAt + 1); break;
            case Loss.Destroyed: sim.Hit(v.Id, v.Definition.Health * 2); break;
            case Loss.Driver: sim.InTick(world => sim.Vehicles.Unseat(world, v.Driver, LeaveReason.Down)); break;
            case Loss.Part: sim.Fit(v.Id, TestVehicles.EngineSlot, null); break;
            case Loss.Removed: sim.InTick(world => sim.Vehicles.Remove(world, v.Id)); break;
        }

        sim.Run(2);
        Assert.Equal(ClaimEnd.Unable, claim.Ended);
        Assert.False(claim.Driving || claim.DriveTo(new Vector3(0, SimWorld.Ground, 5000)));
        // The player is told why it stands, once.
        var told = sim.World.TakeMessages();
        if (loss is Loss.Fuel or Loss.Part or Loss.Broken) Assert.Single(told, m => m == VehicleOrders.Refusal(v));

        Assert.Null(Claim(sim, v));
        Assert.Empty(sim.World.TakeMessages());
        Assert.Null(Claim(sim, v, ordered: true));
        if (loss is not (Loss.Removed or Loss.Driver)) Assert.Contains(VehicleOrders.Refusal(v), sim.World.TakeMessages());
        if (loss is Loss.Removed) return;

        sim.RunSeconds(8);
        Assert.True(v.GroundSpeed < 5, $"still at {v.GroundSpeed}");
    }

    /// <summary>
    /// The same mod in the same world: the same run, and what a claim holds is in the state it is compared by.
    /// </summary>
    [Fact]
    public void AClaimIsPartOfTheStateAndRunsTheSameAgain()
    {
        List<ulong> Run(float speed)
        {
            var (sim, mod) = World();
            using var _ = sim;
            var (v, _) = Manned(sim);
            var hashes = new List<ulong> { sim.Hash() };
            var claim = Claim(sim, v)!;
            hashes.Add(sim.Hash());
            claim.Steer(new Vector3(500, SimWorld.Ground, 3000), speed);
            hashes.Add(sim.Hash());
            mod.Do = _ => claim.Steer(new Vector3(500, SimWorld.Ground, 3000), speed);
            sim.RunSeconds(5);
            hashes.Add(sim.Hash());
            return hashes;
        }

        var slow = Run(30);
        Assert.Equal(slow, Run(30));
        var fast = Run(40);
        Assert.Equal(slow[..2], fast[..2]);
        Assert.NotEqual(slow[2], fast[2]);
    }
}
