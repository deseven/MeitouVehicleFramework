using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Hulls on waves (<see cref="HullDynamics"/> on <see cref="HullSea.Water"/>): they ride them, lie calm beside another hull and with a ramp down,
/// and are left to them when nothing drives them; how a hull under way is stopped; and the other vehicles move exactly as without them.
/// </summary>
public class HullSeaTests(ITestOutputHelper output)
{
    /// <summary>
    /// A swell of a few long waves from different ways and some shorter chop, <paramref name="scale"/> times about a metre high.
    /// </summary>
    static HullRide.Waves Swell(float scale) =>
        new((4, 900, 0.3f), (3, 600, 1.1f), (2, 300, -0.6f), (1, 120, 2.0f), (0.6f, 60, -1.7f)) { Scale = scale };

    static float Spread(IEnumerable<float> values)
    {
        var list = values.ToList();
        float mean = list.Average();
        return MathF.Sqrt(list.Average(x => (x - mean) * (x - mean)));
    }

    [Fact]
    public void AHullStandingOnTheOpenSeaRidesItsWavesAtItsDraft()
    {
        var sea = Swell(1);
        using var sim = HullRide.Sea(TestVehicles.BoatDefinition, sea);
        var boat = sim.Get(sim.Spawn(TestVehicles.Boat));
        sim.RunSeconds(10);
        var ride = HullRide.Run(sim, boat, 30, sea);

        float waves = Spread(ride.Select(r => r.Surface)), apart = Spread(ride.Select(r => r.Bottom - r.Surface));
        Assert.True(waves > 1, "no waves");
        Assert.True(apart < 0.5f * waves, $"it moves {apart} apart from waves of {waves}");
        // It floats at its draft in the waves as on flat water, gaining no energy from them.
        Assert.Equal(-TestVehicles.BoatDraft, ride.Average(r => r.Bottom - r.Surface), 0.5f);
        Assert.False(boat.Held, "held on the waves");
    }

    /// <summary>
    /// A ship standing in a high, steep sea rides it as the water does: the water it moves with it is carried by the waves, not held back by
    /// them, so its deck stays over the water but for brief dips. Held back (the added mass taken out of the water's forces alone), a 22 m
    /// boat in a 7 m sea lagged half the waves' height behind them and lay awash for seconds.
    /// </summary>
    [Fact]
    public void AShipStandingInAHighSeaRidesItAndItsDeckStaysOverTheWater()
    {
        var ship = TestVehicles.BoatDefinition with
        {
            Size = new Vector3(50, 24, 220), Mass = 74_000, Health = 3500, CentreOfMass = new Vector3(0, -6, 0), Power = VehiclePower.Engine(700_000),
            Hull = new WaterHull { Draft = 14, Form = new HullForm { Deadrise = 0.2f, Entrance = 0.45f, BowRise = 0.15f, Transom = 0.6f } },
        };
        const float Way = 0.5f;
        var sea = new HullRide.Waves((25, 1000, Way), (14, 600, Way + 0.4f), (9, 400, Way - 0.5f), (5, 220, Way + 0.9f), (2.5f, 110, Way - 1.1f));
        using var sim = HullRide.Sea(ship, sea);
        var hull = sim.Get(sim.Spawn(TestVehicles.Boat));
        sim.RunSeconds(15);
        var half = ship.Size / 2;
        float awash = 0, under = 0, longest = 0;
        var ride = HullRide.Run(sim, hull, 60, sea, _ =>
        {
            var origin = hull.Position - Vector3.Transform(ship.CentreOfMass, hull.Rotation);
            bool wet = false;
            foreach (var (x, z) in new[] { (-1f, -0.9f), (1f, -0.9f), (-1f, 0f), (1f, 0f), (-0.2f, 0.9f), (0.2f, 0.9f) })
            {
                var deck = origin + Vector3.Transform(new Vector3(x * half.X, half.Y, z * half.Z), hull.Rotation);
                wet |= deck.Y < sea.Height(deck.X, deck.Z, sim.Tick);
            }

            under = wet ? under + sim.World.TickSeconds : 0;
            (awash, longest) = (awash + (wet ? sim.World.TickSeconds : 0), MathF.Max(longest, under));
        });
        HullRide.Trace("high-sea", ride);

        float waves = Spread(ride.Select(r => r.Surface)), apart = Spread(ride.Select(r => r.Bottom - r.Surface));
        Assert.True(waves > 15, "no high sea");
        Assert.True(apart < 0.25f * waves, $"it moves {apart} apart from waves of {waves}");
        Assert.True(awash < 0.1f * 60, $"awash {awash} s of a minute");
        Assert.True(longest < 2, $"awash {longest} s on end");
    }

    /// <summary>
    /// On waves shorter than its length a ship barely pitches where a boat takes every one (across its beam, narrow beside the waves, it
    /// rolls as a boat does).
    /// </summary>
    [Fact]
    public void AShipBridgesTheShortWavesALightBoatTakes()
    {
        var sea = new HullRide.Waves((2, 300, -0.6f), (1, 120, 2.0f), (0.6f, 60, -1.7f));
        using var small = HullRide.Sea(TestVehicles.BoatDefinition, sea);
        using var big = HullRide.Sea(TestHulls.Ship, sea);
        var boat = small.Get(small.Spawn(TestVehicles.Boat));
        var ship = big.Get(big.Spawn(TestVehicles.Boat));
        small.RunSeconds(10);
        big.RunSeconds(10);
        var (rocked, steady) = (HullRide.Run(small, boat, 20, sea), HullRide.Run(big, ship, 20, sea));
        static float Pitch(HullRide.Sample s) => MathF.Abs(s.Pitch);

        Assert.True(steady.Max(Pitch) < 0.3f * rocked.Max(Pitch), $"the ship pitches {steady.Max(Pitch)}°, the boat {rocked.Max(Pitch)}°");
    }

    [Fact]
    public void OrdinaryWavesThrowNobodyAndAskForNoRecover()
    {
        using var sim = HullRide.Sea(TestVehicles.BoatDefinition, Swell(1));
        var id = sim.Spawn(TestVehicles.Boat);
        var boat = sim.Get(id);
        for (int seat = 0; seat < boat.Definition.Seats.Count; seat++) Assert.True(sim.Seat(id, sim.AddCharacter(10 * seat, 0), seat));
        float jolt = 0;
        for (int t = 0; t < 30 / sim.World.TickSeconds; t++)
        {
            sim.Run(1);
            jolt = MathF.Max(jolt, boat.Crash.Last);
            Assert.False(VehicleSystem.Recoverable(sim.World, boat), $"Recover offered at tick {t}");
        }

        Assert.True(jolt < boat.Definition.Crashes.MinG, $"a jolt of {jolt} g");
        Assert.All(boat.Riders, r => Assert.False(r.IsNone));
        Assert.Equal(0, boat.Damage);
    }

    [Fact]
    public void AScrewOutOfTheWaterNeitherPushesNorBrakes()
    {
        var (sim, boat) = HullRide.Crewed(TestVehicles.BoatDefinition);
        using var _ = sim;
        var ahead = boat.Position + Vector3.UnitZ * 3000;
        void Steer(Vector3 goal) => sim.InTick(_ => HullRide.Steer(boat, goal));
        for (int t = 0; t < 3 / sim.World.TickSeconds; t++) Steer(ahead);
        Assert.True(boat.Speed > 50, $"only {boat.Speed}");
        Assert.Equal(1, boat.Immersion);

        // Thrown clear of the water: what it makes way with is all it has.
        var body = sim.Vehicles.Scene!.Simulation.Bodies[boat.Body];
        body.Pose.Position += new Vector3(0, 40, 0);
        body.Velocity.Linear.Y = 30;
        Steer(ahead);
        Assert.Equal(0, boat.Immersion);
        float flying = boat.GroundSpeed;
        Steer(ahead);
        Assert.Equal(flying, boat.GroundSpeed, 0.01f);
        Steer(boat.Position - boat.Forward * 300);
        Assert.Equal(flying, boat.GroundSpeed, 0.01f);

        // Back in the water its screw takes hold again.
        for (int t = 0; t < 3 / sim.World.TickSeconds && boat.Immersion < 1; t++) Steer(ahead);
        Assert.Equal(1, boat.Immersion);
    }

    [Fact]
    public void AHullBesideAnotherLiesCalmAndOneInOpenWaterTakesTheWaves()
    {
        using var sim = HullRide.Sea(TestVehicles.BoatDefinition, Swell(1));
        var lone = sim.Get(sim.Spawn(TestVehicles.Boat, -600, 0));
        var moored = sim.Get(sim.Spawn(TestVehicles.Boat));
        sim.Spawn(TestVehicles.Boat, 20, 0);
        sim.RunSeconds(4);

        Assert.Equal(1, lone.SeaShare);
        Assert.Equal(0, moored.SeaShare);
    }

    /// <summary>
    /// What the display reads of the room round a hull is worked out in the tick: publishing the vehicles, as a game does every tick, changes nothing
    /// hashed.
    /// </summary>
    [Fact]
    public void PublishingChangesNothingHashed()
    {
        ulong Run(bool publish)
        {
            using var sim = HullRide.Sea(TestVehicles.BoatDefinition);
            sim.Spawn(TestVehicles.Boat);
            sim.Spawn(TestVehicles.Boat, 20, 0);
            for (int tick = 0; tick < 3 * HullRoom.Every; tick++)
            {
                sim.Run(1);
                if (publish) sim.Vehicles.Publish(sim.World);
            }

            return sim.Hash();
        }

        Assert.Equal(Run(false), Run(true));
    }

    /// <summary>
    /// The boat with a ramp at its bow, as a landing craft has.
    /// </summary>
    static readonly VehicleDefinition Lander = TestVehicles.BoatDefinition with
    {
        Ramp = new RampDefinition(new Vector3(0, 1, 18), 8, 6) { AtFront = true, Seconds = 1 },
    };

    static readonly string TooRough = global::VehicleFramework.Texts.Tr("The sea is too rough to lower the ramp: find calmer water near the coast.");

    static void Ramp(SimWorld sim, Vehicle boat, bool lower, int ramp = 0)
    {
        sim.Send(tick => new RampOrder(boat.Id, lower) { Ramp = ramp, Tick = tick });
        sim.RunSeconds(2);
    }

    /// <summary>
    /// A lander's bow ramp or a ferry's at its side.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARampIsNotLoweredOnARoughSeaAndThePlayerIsToldWhy(bool side)
    {
        using var sim = HullRide.Sea(side ? Ferry : Lander, Swell(1));
        var boat = sim.Get(sim.Spawn(TestVehicles.Boat));
        int ramp = side ? 1 : 0;
        Ramp(sim, boat, lower: false, ramp);
        sim.RunSeconds(10);
        sim.World.TakeMessages();

        Ramp(sim, boat, lower: true, ramp);
        Assert.False(boat.Ramps[ramp].Down);
        Assert.Contains(TooRough, sim.World.TakeMessages());
    }

    [Fact]
    public void ARampLoweredOnCalmWaterStaysDownAndItsHullCalmWhenTheSeaRises()
    {
        var sea = Swell(0.1f);
        using var sim = HullRide.Sea(Lander, sea);
        var boat = sim.Get(sim.Spawn(TestVehicles.Boat));
        Ramp(sim, boat, lower: false);
        sim.RunSeconds(10);
        Ramp(sim, boat, lower: true);
        Assert.True(boat.RampDown);

        sea.Scale = 3;
        sim.RunSeconds(15);
        Assert.True(boat.RampDown);
        Assert.Equal(0, boat.SeaShare);
        Assert.True(boat.Held);

        Ramp(sim, boat, lower: false);
        sim.RunSeconds(3);
        Assert.Equal(1, boat.SeaShare);
    }

    [Fact]
    public void ABrokenHullsRampStaysUpOnARoughSeaWithNoRetriesAndGoesDownByOrderOnceItIsCalm()
    {
        var sea = Swell(1);
        using var sim = HullRide.Sea(Lander, sea);
        var boat = sim.Get(sim.Spawn(TestVehicles.Boat));
        Ramp(sim, boat, lower: false);
        sim.RunSeconds(10);
        sim.Hit(boat.Id, 0.8f * boat.Definition.Health);
        Assert.True(boat.Broken);
        sim.World.TakeMessages();
        sim.RunSeconds(10);
        Assert.False(boat.RampDown);
        Assert.Empty(sim.World.TakeMessages());

        sea.Scale = 0.05f;
        sim.RunSeconds(40);
        Ramp(sim, boat, lower: true);
        Assert.True(boat.RampDown);
    }

    /// <summary>
    /// A ferry with a deck and a ramp at each side, as a barge loading side-on has.
    /// </summary>
    static readonly VehicleDefinition Ferry = TestVehicles.BoatDefinition with
    {
        Size = new Vector3(40, 10, 80), Mass = 20_000, Health = 2000, Power = VehiclePower.Engine(200_000), Hull = new WaterHull { Draft = 6 },
        Deck = new DeckDefinition(new Vector2(-19, -38), new Vector2(19, 38), 5),
        Ramps =
        [
            new RampDefinition(new Vector3(20, 4.5f, 0), 30, 60) { Side = RampSide.Port, Seconds = 1 },
            new RampDefinition(new Vector3(-20, 4.5f, 0), 30, 60) { Side = RampSide.Starboard, Seconds = 1 },
        ],
    };

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AFerryWithEitherSideRampDownLiesCalmAndItsEdgeIsAMetreUnderTheWater(int ramp)
    {
        using var sim = HullRide.Sea(Ferry, Swell(0.05f));
        var boat = sim.Get(sim.Spawn(TestVehicles.Boat));
        sim.RunSeconds(10);

        Ramp(sim, boat, lower: true, ramp);
        Assert.True(boat.Ramps[ramp].Open);
        Assert.Equal(0, boat.Ramps[1 - ramp].Lowered);
        sim.RunSeconds(3);
        Assert.Equal(0, boat.SeaShare);

        var edge = boat.Position + Vector3.Transform(Ferry.Ramps[ramp].Edge(1, boat.Ramps[ramp].Fit), boat.Rotation);
        Assert.Equal(WorldWater.Height - 10, edge.Y, 2f);
        Assert.True(MathF.Abs(Vector3.Transform(edge - boat.Position, Quaternion.Conjugate(boat.Rotation)).X) > 40, "the ramp does not go out sideways");
    }

    /// <summary>
    /// A hull whose captain goes down under way runs on: no hold, screw or brake stops it, it slows by the water alone.
    /// </summary>
    [Fact]
    public void AHullThatLosesItsCaptainRunsOn()
    {
        using var sim = HullRide.Sea(TestVehicles.BoatDefinition);
        var id = sim.Spawn(TestVehicles.Boat);
        var boat = sim.Get(id);
        var captain = sim.AddCharacter(boat.Position.X, boat.Position.Z);
        Assert.True(sim.Seat(id, captain));
        sim.Vehicles.DriveTo(id, boat.Position + Vector3.UnitZ * 3000);
        for (int second = 0; second < 60 && boat.GroundSpeed < 40; second++) sim.RunSeconds(1);
        float speed = boat.GroundSpeed;
        Assert.True(speed > 30, $"it only made {speed / 10:0.0} m/s");
        var let = new Vector2(boat.Position.X, boat.Position.Z);
        sim.InTick(world =>
        {
            Assert.True(world.Characters.TryResolveNext(captain, out int slot));
            (world.Characters.Cold(slot)!.Medical = new Meitou.Simulation.Bodies.MedicalState([])).KnockOut(600);
        });
        sim.Run(2);
        Assert.True(boat.Driver.IsNone && boat.Route is { Goal: null, Stopping: false });
        float last = speed;
        for (int second = 1; second <= 9; second++)
        {
            sim.RunSeconds(1);
            float now = boat.GroundSpeed;
            // Its screw first runs down to idle.
            Assert.True(second <= 2 || now <= last + 0.5f, $"it sped up by {(now - last) / 10:0.00} m/s with nothing driving it");
            Assert.True(now > last * 0.8f, $"it lost {(last - now) / 10:0.0} m/s in a second");
            last = now;
        }

        Assert.True(Vector2.Distance(new Vector2(boat.Position.X, boat.Position.Z), let) > 5 * speed, "it was stopped where it lost its captain");
    }

    /// <summary>
    /// A hull nothing drives is left to a rough sea though its captain is aboard (decided by the user): nothing holds it, its screw idles and it
    /// drifts.
    /// </summary>
    [Fact]
    public void AHullNothingDrivesDriftsOnTheWavesWithItsCaptainAboard()
    {
        var (sim, boat) = HullRide.Crewed(TestVehicles.BoatDefinition, waves: Swell(2));
        using var _ = sim;
        var start = boat.Position;
        float most = 0;
        for (int second = 0; second < 60; second++)
        {
            sim.RunSeconds(1);
            most = MathF.Max(most, Vector3.Distance(boat.Position with { Y = 0 }, start with { Y = 0 }));
            Assert.Equal(0, boat.ScrewShare);
            Assert.False(boat.Held);
        }

        output.WriteLine($"drifted {most / 10:0.0} m in a minute");
        Assert.True(most > boat.Definition.Size.Z, $"it only wandered {most / 10:0.0} m");
    }

    public enum Told { Stop, StopVehicle, DriveTo, GetOut }

    /// <summary>
    /// However a hull under way is told to stop, its captain takes its way off with its screws, and it stays where that leaves it (decided by the
    /// user).
    /// </summary>
    [Theory]
    [InlineData(Told.Stop)]
    [InlineData(Told.StopVehicle)]
    [InlineData(Told.DriveTo)]
    [InlineData(Told.GetOut)]
    public void AHullToldToStopIsStoppedByItsScrews(Told how)
    {
        using var sim = HullRide.Sea(TestVehicles.BoatDefinition);
        var (boat, captain) = UnderWay(sim);
        float speed = boat.GroundSpeed;
        var from = boat.Position;
        if (how == Told.DriveTo) sim.Vehicles.DriveTo(boat.Id, null);
        else
        {
            sim.Send(tick => how switch
            {
                Told.Stop => new StopCommand([captain]) { Tick = tick },
                Told.StopVehicle => new StopVehicle(boat.Id) { Tick = tick },
                _ => new LeaveVehicleOrder([captain]) { Tick = tick },
            });
        }

        sim.RunSeconds(1);
        Assert.True(boat.Route is { Goal: null, Stopping: true } && boat.Input.Throttle < 0);
        sim.RunSeconds(9);
        var stood = boat.Position;
        Assert.True(Vector3.Distance(from, stood) < 3 * speed, $"from {speed / 10:0.0} m/s it ran on {Vector3.Distance(from, stood) / 10:0} m");
        sim.RunSeconds(20);
        Assert.False(boat.Route.Stopping);
        Assert.True(Vector3.Distance(boat.Position, stood) < 10, $"it did not stay: {Vector3.Distance(boat.Position, stood) / 10:0.0} m off");
        Assert.Equal(how == Told.GetOut, boat.Driver.IsNone);
    }

    /// <summary>
    /// A captain still stopping a hull has a task; one whose engine died meanwhile has none, or the crew could never get out to see to it.
    /// </summary>
    [Fact]
    public void ACrewMayGetOutOfAHullWhoseEngineDiedWhileItWasBeingStopped()
    {
        using var sim = HullRide.Sea(TestVehicles.BoatDefinition with { Burn = 40, FuelCapacity = 100 });
        var (boat, _) = UnderWay(sim);
        sim.Send(tick => new StopVehicle(boat.Id) { Tick = tick });
        sim.RunSeconds(0.5f);
        FuelTests.SetFuel(sim, boat.Id, 0);
        for (int second = 0; second < 300 && VehicleExits.Moving(boat); second++) sim.RunSeconds(1);
        sim.RunSeconds(VehicleExits.CommitSeconds + 1);
        bool may = false;
        sim.InTick(world => may = VehicleExits.MayLeave(world, boat, 0, ordered: false));
        sim.Run(1);
        Assert.True(may, $"kept aboard at {boat.GroundSpeed / 10:0.00} m/s, stopping: {boat.Route.Stopping}");
    }

    /// <summary>
    /// Hulls sent together stop together, each with its own screws.
    /// </summary>
    [Fact]
    public void AStoppedHullsConvoyIsStoppedByItsScrewsToo()
    {
        using var sim = HullRide.Sea(TestVehicles.BoatDefinition);
        var hulls = new[] { sim.Get(sim.Spawn(TestVehicles.Boat)), sim.Get(sim.Spawn(TestVehicles.Boat, 200)) };
        var captains = hulls.Select(v => sim.AddCharacter(v.Position.X, v.Position.Z, player: true)).ToArray();
        for (int i = 0; i < 2; i++) Assert.True(sim.Seat(hulls[i].Id, captains[i]));
        sim.Send(tick => new MoveOrder(captains, hulls[0].Position + Vector3.UnitZ * 6000) { Tick = tick });
        for (int second = 0; second < 60 && hulls.Any(v => v.GroundSpeed < 30); second++) sim.RunSeconds(1);
        Assert.All(hulls, v => Assert.True(v.Route.Goal is not null && v.GroundSpeed >= 30));

        sim.Send(tick => new StopVehicle(hulls[0].Id) { Tick = tick });
        sim.RunSeconds(0.5f);
        Assert.All(hulls, v => Assert.True(v.Route is { Goal: null, Stopping: true } && v.Input.Throttle < 0));
        sim.RunSeconds(15);
        Assert.All(hulls, v => Assert.True(v.GroundSpeed < 2, $"it still goes at {v.GroundSpeed / 10:0.0} m/s"));
    }

    /// <summary>
    /// A boat making way to a far goal, and its captain.
    /// </summary>
    static (Vehicle Boat, CharacterId Captain) UnderWay(SimWorld sim)
    {
        var boat = sim.Get(sim.Spawn(TestVehicles.Boat));
        var captain = sim.AddCharacter(boat.Position.X, boat.Position.Z, player: true);
        Assert.True(sim.Seat(boat.Id, captain));
        sim.Send(tick => new MoveOrder([captain], boat.Position + Vector3.UnitZ * 6000) { Tick = tick });
        for (int second = 0; second < 60 && boat.GroundSpeed < 40; second++) sim.RunSeconds(1);
        Assert.True(boat.GroundSpeed >= 40, $"it only made {boat.GroundSpeed / 10:0.0} m/s");
        return (boat, captain);
    }

    /// <summary>
    /// A ship under way on the swell, its thrusters at work too, and another lying there.
    /// </summary>
    [Fact]
    public void TheSameWavesGiveTheSameWorldAlsoFromASave()
    {
        SimWorld Going(byte[]? save = null)
        {
            var sim = HullRide.Sea(TestHulls.Ship.Thrusting(40_000), Swell(2), save: save);
            if (save is null)
            {
                sim.Spawn(TestVehicles.Boat);
                sim.Spawn(TestVehicles.Boat, 2000, 100, 1);
            }

            sim.Get(new VehicleId(1)).Manual = new DriveInput(1, 0, 0.3f, 1);
            return sim;
        }

        using var one = Going();
        using var two = Going();
        one.RunSeconds(8);
        two.RunSeconds(8);
        Assert.Equal(one.Hash(), two.Hash());
        byte[] save = one.Save();
        using var a = Going(save);
        using var b = Going(save);
        for (int tick = 0; tick < 90; tick++)
        {
            a.Run(1);
            b.Run(1);
            Assert.True(a.Hash() == b.Hash(), $"the loaded worlds parted at tick {tick}");
        }
    }

    [Fact]
    public void WavesComingAndGoingAreEasedInAndHurtNobody()
    {
        var sea = Swell(3);
        sea.Gone = true;
        using var sim = HullRide.Sea(TestVehicles.BoatDefinition, sea);
        var id = sim.Spawn(TestVehicles.Boat);
        var boat = sim.Get(id);
        for (int seat = 0; seat < boat.Definition.Seats.Count; seat++) Assert.True(sim.Seat(id, sim.AddCharacter(10 * seat, 0), seat));
        sim.RunSeconds(3);
        Assert.Equal(0, boat.SeaShare);
        float Draft() => WorldWater.Height - (boat.Position.Y - boat.Definition.Size.Y / 2);
        float calm = Draft();

        // The waves come under it (a load, the camera coming near): eased in over two seconds, nobody thrown, nothing hurt.
        sea.Gone = false;
        sim.RunSeconds(1);
        Assert.InRange(boat.SeaShare, 0.3f, 0.7f);
        sim.RunSeconds(3);
        Assert.Equal(1, boat.SeaShare);
        Assert.All(boat.Riders, r => Assert.False(r.IsNone));
        Assert.Equal(0, boat.Damage);

        // And gone again: it eases onto flat water.
        sea.Gone = true;
        sim.RunSeconds(1);
        Assert.InRange(boat.SeaShare, 0.3f, 0.7f);
        sim.RunSeconds(5);
        Assert.Equal(0, boat.SeaShare);
        Assert.Equal(calm, Draft(), 0.3f);
    }

    [Fact]
    public void ALoadedHullEasesBackOntoTheWaves()
    {
        var sea = Swell(2);
        using var before = HullRide.Sea(TestVehicles.BoatDefinition, sea);
        var id = before.Spawn(TestVehicles.Boat);
        before.RunSeconds(6);
        Assert.Equal(1, before.Get(id).SeaShare);

        using var after = HullRide.Sea(TestVehicles.BoatDefinition, sea, save: before.Save());
        var boat = after.Get(id);
        Assert.Equal(0, boat.SeaShare);
        after.RunSeconds(4);
        Assert.Equal(1, boat.SeaShare);
        Assert.Equal(0, boat.Damage);
    }

    [Fact]
    public void GroundAndAirVehiclesMoveExactlyAsWithoutTheSea()
    {
        (Vector3, Quaternion)[] Run(IHullWaves? waves)
        {
            using var sim = new SimWorld(lakeBed: WorldWater.Height - 50, waves: waves);
            var car = sim.Spawn(TestVehicles.Car);
            var heli = sim.Spawn(TestVehicles.Heli, -400, 0);
            sim.Spawn(TestVehicles.Boat, FlatGround.LakeCentre.X, FlatGround.LakeCentre.Y);
            // The tiles round the boat built up front: the boat drifts on the waves and builds the tiles its drift reaches, and a static
            // scene with other tiles anywhere changes a wheel's sweeps by a few hundred-thousandths (a side channel of the scene, not the sea's code).
            int budget = int.MaxValue;
            sim.Vehicles.Scene!.Tiles.Cover(new Vector3(FlatGround.LakeCentre.X, WorldWater.Height, FlatGround.LakeCentre.Y), 600,
                new Meitou.Simulation.Ragdolls.WalkabilityEnvironment(sim.World.Walkability), sim.World.Tick, ref budget);
            Assert.True(sim.Seat(car, sim.AddCharacter(0, 0)));
            sim.Vehicles.DriveTo(car, new Vector3(0, SimWorld.Ground, 2000));
            sim.RunSeconds(10);
            Assert.True(sim.Get(car).Position.Z > 200, "the car did not drive");
            return [.. new[] { car, heli }.Select(id => (sim.Get(id).Position, sim.Get(id).Rotation))];
        }

        Assert.Equal(Run(null), Run(Swell(3)));
    }
}
