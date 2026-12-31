using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Dialogue;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A mod driving a vehicle (<see cref="VehicleClaim"/>): that it goes as the mod says, who takes it from whom (the player's order, then a mod, then
/// the combat AI), and that a claim nobody keeps ends.
/// </summary>
public class ClaimTests
{
    const string GunCar = "test-claim-car";

    static readonly Dictionary<string, VehicleDefinition> Definitions = new(TestVehicles.All)
    {
        [GunCar] = TestVehicles.CarDefinition with
        {
            Id = GunCar,
            Weapons =
            [
                new WeaponStationDefinition("gun", new Vector3(0, 5, 0), 0)
                {
                    Operator = WeaponOperator.Driver, Targeting = Hostile.Instance,
                    Places = [new WeaponPlace(Vector3.Zero) { Weapon = TestVehicles.Rifle.Weapon! with { Carriage = new CarriageDefinition { TurnRate = 3, Down = 1.4f } } }],
                },
            ],
        },
    };

    sealed class Hostile : IWeaponTargeting
    {
        public static readonly Hostile Instance = new();

        public int Choose(StationTick tick)
        {
            var table = tick.World.Characters;
            for (int s = 0; s < table.HighWater; s++)
                if (table.Previous[s].Alive && table.Cold(s) is { IsPlayer: false, Riding: null }) return s;

            return -1;
        }
    }

    /// <summary>
    /// A mod's own system, which runs after the vehicles' one: what it does every tick.
    /// </summary>
    sealed class Mod : ITickSystem
    {
        public Action<World>? Do;

        public void SlowWorld(World world) => Do?.Invoke(world);
    }

    static (SimWorld Sim, Mod Mod) World(bool lake = false, bool combat = false)
    {
        var sim = new SimWorld(definitions: Definitions, lakeBed: lake ? -100 : null, combat: combat);
        if (combat) sim.World.SystemOf<CombatSystem>()!.Memory = new SquadMemory();
        var mod = new Mod();
        sim.World.AddSystem(mod);
        return (sim, mod);
    }

    static (Vehicle V, CharacterId Driver) Manned(SimWorld sim, string kind = TestVehicles.Car, float x = 0, float z = 0)
    {
        var v = sim.Get(sim.Spawn(kind, x, z));
        var driver = sim.AddCharacter(x - 40, z, player: true);
        Assert.True(sim.Seat(v.Id, driver, 0));
        sim.RunSeconds(1);
        return (v, driver);
    }

    static VehicleClaim? Claim(SimWorld sim, Vehicle v, bool ordered = false)
    {
        VehicleClaim? claim = null;
        sim.InTick(world => claim = sim.Vehicles.Claim(world, v.Id, ordered));
        return claim;
    }

    /// <summary>
    /// <paramref name="v"/> claimed by a mod that steers it at <paramref name="point"/> every tick as long as it may.
    /// </summary>
    static VehicleClaim Steered(SimWorld sim, Mod mod, Vehicle v, Vector3 point, float speed = 40)
    {
        var claim = Claim(sim, v) ?? throw new InvalidOperationException("not given");
        mod.Do = _ => claim.Steer(point, speed);
        return claim;
    }

    static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));

    #region What a mod does with it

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
    public void AnAircraftTakesOffForItFliesAtTheHeightAskedAndLandsByItsMode()
    {
        var (sim, mod) = World();
        using var _ = sim;
        var (v, _) = Manned(sim, TestVehicles.Heli);
        Assert.Equal(FlightPhase.Parked, v.Flight!.Phase);
        var claim = Claim(sim, v)!;
        foreach (float height in new float[] { 150, 400 })
        {
            mod.Do = _ => claim.Steer(new Vector3(0, SimWorld.Ground, 20000), 60, height: height);
            sim.RunSeconds(40);
            Assert.InRange(v.Position.Y - SimWorld.Ground, 0.8f * height, 1.2f * height);
        }

        // Given up in the air it stays there, as one of the player's does.
        mod.Do = null;
        claim.Release();
        sim.RunSeconds(20);
        Assert.True(v.Flight.Phase == FlightPhase.Hover && v.GroundSpeed < 5, $"{v.Flight.Phase} at {v.GroundSpeed}");

        sim.Send(tick => new FlightModeOrder(v.Id, FlightMode.Hover) { Tick = tick });
        sim.RunSeconds(VehicleCombat.YieldSeconds + 1);
        claim = Claim(sim, v)!;
        sim.Send(tick => new FlightModeOrder(v.Id, FlightMode.Land) { Tick = tick });
        sim.RunSeconds(1);
        Assert.Equal(ClaimEnd.Ordered, claim.Ended);
        sim.RunSeconds(60);
        Assert.Equal(FlightPhase.Parked, v.Flight.Phase);

        sim.RunSeconds(VehicleCombat.YieldSeconds);
        var goal = v.Position with { X = v.Position.X + 1500 };
        claim = Claim(sim, v)!;
        claim.DriveTo(goal);
        sim.RunSeconds(90);
        Assert.True(v.Flight.Phase == FlightPhase.Parked && Flat(v.Position, goal) < 200, $"{v.Flight.Phase} at {v.Position}, sent to {goal}");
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
            for (int k = 0; k < 40; k++)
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

    #endregion

    #region Who has it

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
    [InlineData(TestVehicles.Car, Order.Click)]
    [InlineData(TestVehicles.Car, Order.Held)]
    [InlineData(TestVehicles.Car, Order.Stop)]
    [InlineData(TestVehicles.Car, Order.StopFromTheHud)]
    [InlineData(TestVehicles.Car, Order.Leave)]
    [InlineData(TestVehicles.Car, Order.OtherSeat)]
    [InlineData(TestVehicles.Heli, Order.Click)]
    [InlineData(TestVehicles.Heli, Order.Stop)]
    [InlineData(TestVehicles.Heli, Order.Mode)]
    [InlineData(TestVehicles.Heli, Order.Flown)]
    public void AnyOrderOfThePlayersTakesItFromTheMod(string kind, Order order)
    {
        foreach (bool driving in new[] { true, false })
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
            Assert.True(claim.Ended == ClaimEnd.Ordered, $"{order}, driving {driving}: {claim.Ended}");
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
    }

    /// <summary>
    /// A mod that asks for the vehicle whenever it hasn't got it: it is given back only once the player's order is over and a while old. One the
    /// player tells the mod to take is given at once.
    /// </summary>
    [Theory]
    [InlineData(Order.Click)]
    [InlineData(Order.Stop)]
    [InlineData(Order.StopFromTheHud)]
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
    [InlineData(TestVehicles.Heli, 250, 1)]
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

        var goal = new Vector3(gap, SimWorld.Ground, 6000);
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

    #endregion

    #region How it ends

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

    #endregion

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
