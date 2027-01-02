using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.AnchorSea;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// How a hull lies to its anchors (<see cref="VehicleAnchors"/>, <see cref="Tether"/>): held on their chains as on a leash, snatched by them
/// under way, steadier on the waves, and let go of them as they are weighed.
/// </summary>
public class AnchorHoldTests(ITestOutputHelper output)
{
    /// <summary>
    /// A light, fast planing hull (5.5 m, 600 kg on 250 kW), its line led over its stem high above the water.
    /// </summary>
    static readonly VehicleDefinition Racer = TestVehicles.BoatDefinition with
    {
        Size = new Vector3(18, 6, 55), CentreOfMass = new Vector3(0, -1.5f, -3), Mass = 600, Power = VehiclePower.Engine(250_000),
        Seats = [new SeatDefinition(new Vector3(-4, 0, -13)) { Driver = true, Secured = false }, new SeatDefinition(new Vector3(4, 0, -13)) { Secured = false }],
        Hull = new WaterHull
        {
            Draft = 1.5f, ScrewDiameter = 2, ScrewPitch = 450, Form = new HullForm { Deadrise = 0.05f, Entrance = 0.3f, BowRise = 0.5f, Transom = 1 },
            Anchors = new AnchorGear { Places = [new AnchorPlace(new Vector3(2.4f, 5.7f, 28.7f))], Size = 4, ChainLength = 800 },
        },
    };

    static readonly VehicleDefinition Skiff = TestVehicles.BoatDefinition with
    {
        Braking = 2,
        Hull = new WaterHull { Draft = TestVehicles.BoatDraft, Anchors = new AnchorGear { Places = [new AnchorPlace(new Vector3(0, 2, 17))], Size = 3, ChainLength = 800 } },
    };

    /// <summary>
    /// A small boat's grapnel on a rope: a short line hauled in slowly by hand, a light anchor sinking slowly.
    /// </summary>
    static readonly VehicleDefinition Grapnel = TestVehicles.BoatDefinition with
    {
        Hull = new WaterHull
        {
            Draft = TestVehicles.BoatDraft,
            Anchors = new AnchorGear { Places = [new AnchorPlace(new Vector3(0, 4, 17))], Size = 3, ChainLength = 250, HaulSpeed = 5, SinkSpeed = 8 },
        },
    };

    /// <summary>
    /// Runs <paramref name="v"/> for <paramref name="seconds"/> with a steady push along <paramref name="way"/>, <paramref name="times"/> what its
    /// screws give from rest; the farthest it strayed from its anchors.
    /// </summary>
    static float Pushed(SimWorld sim, Vehicle v, Vector3 way, float times, float seconds)
    {
        float push = times * HullScrew.Thrust(v.Definition, v.Definition.Power.Watts, 0) / v.Mass, most = 0;
        for (float t = 0; t < seconds; t += sim.World.TickSeconds)
        {
            sim.Send(tick => new ShoveVehicle(v.Id, way * push * sim.World.TickSeconds) { Tick = tick });
            sim.Run(1);
            most = MathF.Max(most, Stray(v));
        }

        return most;
    }

    /// <summary>
    /// Pushed ahead by its screws' push, or across by more (the water's hold slows it there). It has no brake of its own here: the chain alone
    /// holds it.
    /// </summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(90, 4)]
    public void AnAnchoredHullPushedOnIsHeldNearItsReach(float degrees, float times)
    {
        var (sim, ship) = Moored(Ship with { Braking = 0 });
        using var _ = sim;
        float a = degrees * MathF.PI / 180, reach = Leash(ship);
        float most = Pushed(sim, ship, Flat(Vector3.Transform(new Vector3(MathF.Sin(a), 0, MathF.Cos(a)), ship.Rotation)), times, 90);

        output.WriteLine($"reach {reach / 10:0.0} m, strayed {most / 10:0.0} m, lies {Stray(ship) / 10:0.0} m off at {ship.GroundSpeed / 10:0.00} m/s");
        Assert.InRange(most, reach, 1.6f * reach);
        Assert.InRange(ship.GroundSpeed, 0, 5);
    }

    [Fact]
    public void AHullPushedAcrossSwingsRoundToTheChainAtItsBow()
    {
        var (sim, ship) = Moored(Ship.Anchored(g => g with { Places = [new AnchorPlace(new Vector3(0, 15, 195))] }));
        using var _ = sim;
        var across = Flat(Vector3.Transform(Vector3.UnitX, ship.Rotation));
        Pushed(sim, ship, across, 0.3f, 180);

        // Its stern goes on and its bow is held: it turns its nose toward the anchor.
        Assert.True(Vector3.Dot(ship.Forward, across) < -0.3f, $"its bow points {Vector3.Dot(ship.Forward, across):0.00} along the push");
    }

    [Fact]
    public void AnAnchoredHullRidesTheWavesNoticeablyLessButStillRidesThem()
    {
        // How far it tilts (root mean square).
        float Ride(bool anchor)
        {
            var sea = new AnchorTests.Swell(0, stretch: 4);
            using var sim = Sea(Ship, sea);
            var v = sim.Get(sim.Spawn(TestVehicles.Boat));
            sim.RunSeconds(3);
            if (anchor)
            {
                Order(sim, v, drop: true);
                UntilDown(sim, v);
            }

            sea.Scale = 2;
            sim.RunSeconds(20);
            float squares = 0;
            int ticks = (int)(40 / sim.World.TickSeconds);
            for (int t = 0; t < ticks; t++)
            {
                sim.Run(1);
                squares += 1 - Up(v) * Up(v);
            }

            return MathF.Sqrt(squares / ticks);
        }

        float free = Ride(anchor: false), held = Ride(anchor: true);
        output.WriteLine($"tilt {free * 180 / MathF.PI:0.00} -> {held * 180 / MathF.PI:0.00} degrees");
        Assert.InRange(held / free, 0.1f, 0.8f);
    }

    /// <summary>
    /// A light hull whose anchor bites at any speed it could have (a far faster one than it makes too) stays on its line: it may pitch over
    /// its bow and capsize, but its line is never stretched past what the anchor holds before it drags by more than a tick's way (the anchor
    /// dragged after it instead), the hull never gains way on the snatch (a model of a hull under way kept on one on its end flung it off at
    /// twice its speed, its anchor dragged after it) and it ends lying at its anchor, still (driven under by a dive, it comes up again).
    /// </summary>
    [Theory]
    [InlineData(false, 300)]
    [InlineData(true, 150)]
    [InlineData(true, 600)]
    public void AHullSnatchedAtAnySpeedStaysOnItsLineAndGainsNoWay(bool racer, float speed)
    {
        var d = racer ? Racer : Skiff;
        using var sim = Sea(d);
        var v = sim.Get(sim.Spawn(TestVehicles.Boat));
        for (int s = 0; s < d.Seats.Count; s++) Assert.True(sim.Seat(v.Id, sim.AddCharacter(0, 0, player: true), s));
        sim.RunSeconds(5);
        v.Manual = new DriveInput(1, 0, 0);
        Order(sim, v, drop: true, seconds: 0);
        float bite = float.NaN, fastest = 0, past = 0;
        var late = Vector3.Zero;
        for (int tick = 0; tick < 30 * 70; tick++)
        {
            if (tick == 30 * 68) late = v.Position;
            if (float.IsNaN(bite))
            {
                // Held at the speed until the anchor takes hold.
                var off = Flat(v.Forward) * speed - (v.Velocity with { Y = 0 });
                sim.Send(t => new ShoveVehicle(v.Id, off) { Tick = t });
            }

            sim.Run(1);
            if (float.IsNaN(bite) && VehicleAnchors.Holding(v)) bite = v.Velocity.Length();
            if (float.IsNaN(bite)) continue;

            fastest = MathF.Max(fastest, v.Velocity.Length());
            var line = VehicleAnchors.TetherOf(v, 0)!.Value;
            var pose = new BepuPhysics.RigidPose(v.Position + Vector3.Transform(d.CentreOfMass, v.Rotation), v.Rotation);
            past = MathF.Max(past, line.Stretch(line.Point(pose, d.CentreOfMass)) - line.Yield(v.Mass));
        }

        output.WriteLine($"bit at {bite / 10:0.0} m/s: fastest after {fastest / 10:0.0} m/s, the line at most {past / 10:0.00} m past its yield, {Stray(v) / 10:0.0} m off its anchor, up {Up(v):0.00}");
        Assert.True(bite > 0.8f * speed, $"it bit at {bite / 10:0.0} m/s");
        Assert.True(fastest <= bite * 1.02f, $"it gained way: {bite / 10:0.0} m/s at the bite, then {fastest / 10:0.0}");
        // The anchor is dragged once a tick, before the physics: it lags the hull by that tick's way at most.
        Assert.True(past < bite * sim.World.TickSeconds + 1, $"its line stretched {past / 10:0.00} m past what the anchor holds");
        Assert.True(Stray(v) < Leash(v) + d.Size.Z, $"it lies {Stray(v) / 10:0.0} m off its anchor");
        Assert.True(Vector3.Distance(late, v.Position) < 10 && VehicleAnchors.Holding(v), "it did not come to rest at its anchor");
        Assert.True(Up(v) > 0.9f || VehicleSystem.Recoverable(sim.World, v), "it lies over and can't be recovered");
    }

    /// <summary>
    /// <paramref name="v"/> driven at <paramref name="share"/> of its top speed as it lets its anchors go: how long after one held it still went on
    /// (s), and the most it pitched or rolled over the next <paramref name="seconds"/> (degrees).
    /// </summary>
    static (float Took, float Tilt) Drop(SimWorld sim, Vehicle v, float share, float seconds = 30)
    {
        // At the throttle that holds about that share of its speed (a displacement hull's power goes with its speed's cube).
        v.ScrewShare = share * share * share;
        v.Manual = new DriveInput(v.ScrewShare, 0, 0);
        sim.Send(tick => new ShoveVehicle(v.Id, Flat(v.Forward) * v.Definition.TopSpeed * share) { Tick = tick });
        sim.Run(2);
        Order(sim, v, drop: true, seconds: 0);
        float took = float.NaN, tilt = 0, held = float.NaN;
        for (float t = 0; t < seconds; t += sim.World.TickSeconds)
        {
            sim.Run(1);
            tilt = MathF.Max(tilt, MathF.Max(MathF.Abs(v.Forward.Y), MathF.Abs(Vector3.Transform(Vector3.UnitX, v.Rotation).Y)));
            if (float.IsNaN(held) && VehicleAnchors.Holding(v)) held = t;
            if (float.IsNaN(took) && v.GroundSpeed < 5) took = t - held;
        }

        return (took, MathF.Asin(MathF.Min(1, tilt)) * 180 / MathF.PI);
    }

    [Fact]
    public void AShipThatDropsItsAnchorsAtFullSpeedIsStoppedByThemUnhurt()
    {
        using var sim = Sea(Ship);
        var v = sim.Get(sim.Spawn(TestVehicles.Boat));
        Assert.True(sim.Seat(v.Id, sim.AddCharacter(0, 0, player: true), 0));
        sim.RunSeconds(5);
        var (took, tilt) = Drop(sim, v, 1, seconds: 40);

        output.WriteLine($"stopped in {took:0.0} s, tilted {tilt:0.0} degrees, {MathF.Acos(Up(v)) * 180 / MathF.PI:0.0} in the end");
        Assert.InRange(took, 0, 15);
        Assert.Equal(0, v.Damage);
        Assert.True(Up(v) > MathF.Cos(2 * MathF.PI / 180), "it did not come back level");
        Assert.True(Stray(v) < 1.6f * Leash(v), $"it lies {Stray(v) / 10:0.0} m off its anchors");
    }

    /// <summary>
    /// The framework's own rules for riders read the stop as it comes: let go at a crawl (2 m/s) a light hull lies back on its chain gently and
    /// those standing on its deck and sitting in its open seats stay; at full speed the chain snatches it, the deck tilts past its limit and
    /// throws those standing on it (no rule of the anchors' own).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFastDropThrowsWhoStandsOnALightHullsDeckAndASlowOneNobody(bool fast)
    {
        float z = Skiff.Size.Z / 4, floor = Skiff.Size.Y / 2 - 1;
        var d = Skiff with
        {
            Seats = [new SeatDefinition(new Vector3(0, -1, -z)) { Driver = true }, new SeatDefinition(new Vector3(0, -1, z)) { Secured = false }],
            Deck = new DeckDefinition(new Vector2(-Skiff.Size.X / 2 + 1, -Skiff.Size.Z / 2 + 2), new Vector2(Skiff.Size.X / 2 - 1, Skiff.Size.Z / 2 - 2), floor),
            Ramp = new RampDefinition(new Vector3(0, floor, Skiff.Size.Z / 2), Skiff.Size.X / 2, Skiff.Size.X / 2) { AtFront = true, Seconds = 1 },
        };
        using var sim = Sea(d);
        var v = sim.Get(sim.Spawn(TestVehicles.Boat));
        var rider = sim.AddCharacter(0, 0, player: true);
        Assert.True(sim.Seat(v.Id, sim.AddCharacter(0, 0, player: true), 0) && sim.Seat(v.Id, rider, 1));
        CharacterId[] standing = [sim.AddCharacter(0, 0, player: true), sim.AddCharacter(0, 0, player: true)];
        sim.RunSeconds(2);
        sim.InTick(world =>
        {
            for (int i = 0; i < standing.Length; i++)
            {
                Assert.True(world.Characters.TryResolveNext(standing[i], out int slot));
                world.Characters.Next[slot].Position = v.Position + Vector3.Transform(new Vector3(0, floor, (i - 0.5f) * z), v.Rotation);
            }
        });
        sim.RunSeconds(5);
        Assert.Equal(2, v.Aboard.Count);

        var (_, tilt) = Drop(sim, v, fast ? 1 : 20 / d.TopSpeed);
        float limit = d.Deck!.TiltLimit * 180 / MathF.PI;
        output.WriteLine($"tilted {tilt:0.0} degrees (a deck throws from {limit:0}), {v.Aboard.Count} of 2 on their feet");
        if (fast)
        {
            Assert.True(tilt > limit, "its deck was not thrown about");
            Assert.True(v.Aboard.Count < 2, "nobody was thrown off their feet");
        }
        else
        {
            Assert.Equal(2, v.Aboard.Count);
            Assert.Equal(rider, v.Riders[1]);
            Assert.True(tilt < limit / 2, "a drop at a crawl was not gentle");
        }
    }

    /// <summary>
    /// Weighed lying off its anchor at its leash's end over a shallow bed, a hull nothing drives is drawn over its anchor by its shortening line
    /// before the anchor breaks out, against a steady push (a wind).
    /// </summary>
    [Fact]
    public void WeighedAtItsLeashsEndAHullIsDrawnOverItsAnchorBeforeItBreaksOut()
    {
        using var sim = Sea(Ship, bed: () => WorldWater.Height - 60);
        var v = sim.Get(sim.Spawn(TestVehicles.Boat));
        sim.RunSeconds(3);
        Order(sim, v, drop: true, seconds: 0);
        UntilDown(sim, v);
        var way = -Flat(v.Forward);
        Pushed(sim, v, way, 3, 15);
        float before = Stray(v), heaving = 0;
        Order(sim, v, drop: false, seconds: 0);
        while (v.Anchors.Any(a => a.Phase == AnchorPhase.Heaving) || heaving == 0)
        {
            Pushed(sim, v, way, 3, sim.World.TickSeconds);
            heaving += sim.World.TickSeconds;
            Assert.True(heaving < 60, "it never broke out");
        }

        float after = Stray(v);
        output.WriteLine($"lay {before / 10:0.0} m off its anchor, drawn to {after / 10:0.0} m over {heaving:0.0} s before it broke out");
        Assert.True(before > Leash(v) * 0.5f, "it did not lie off its anchor");
        Assert.True(after < before * 0.6f, "it was not drawn over its anchor");
        Assert.False(VehicleAnchors.Holding(v));
    }

    /// <summary>
    /// Weighed over a shallow bed, its line long out, a hull is steered off at once: it makes way while the anchor is still on the bed, never drawn
    /// back to it, and has it home in the end. Let go again before it broke out, the anchor holds it and the player's hand is off it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WeighedItMakesWayWhileItsAnchorComesUp(bool droppedAgain)
    {
        using var sim = Sea(Ship.Anchored(g => g with { Leash = 400 }), bed: () => WorldWater.Height - 60);
        var v = sim.Get(sim.Spawn(TestVehicles.Boat));
        var who = sim.AddCharacter(0, 0, player: true);
        Assert.True(sim.Seat(v.Id, who, 0));
        sim.RunSeconds(3);
        Order(sim, v, drop: true, seconds: 0);
        UntilDown(sim, v);
        var goal = v.Position + Flat(v.Forward) * 50_000;
        void Held(float seconds, Func<bool>? until = null)
        {
            for (float t = 0; t < seconds && until?.Invoke() != true; t += sim.World.TickSeconds)
            {
                sim.Send(tick => new MoveOrder([who], goal) { Tick = tick });
                sim.Run(1);
            }
        }

        Held(1);
        Assert.False(v.Route.Steering);
        Order(sim, v, drop: false);
        sim.World.TakeMessages();
        Held(8);
        Assert.All(v.Anchors, a => Assert.Equal(AnchorPhase.Heaving, a.Phase));
        Assert.True(v.Route.Steering && v.Speed > 1, $"goes at {v.Speed}");
        Assert.Empty(sim.World.TakeMessages());
        if (droppedAgain)
        {
            Order(sim, v, drop: true);
            Assert.True(VehicleAnchors.Anchored(v));
            Assert.True(v.Route is { Steering: false, Goal: null });
            return;
        }

        var from = v.Position;
        float fastest = v.Speed;
        Held((Leash(v) + 60) / v.Definition.Hull!.Anchors!.HaulSpeed + 5, () =>
        {
            Assert.True(v.Speed >= fastest - 1, $"held back to {v.Speed} from {fastest}");
            fastest = MathF.Max(fastest, v.Speed);
            return !VehicleAnchors.Out(v);
        });
        Assert.False(VehicleAnchors.Out(v));
        Assert.True(Vector3.Distance(from, v.Position) > 100, $"only {Vector3.Distance(from, v.Position) / 10:0} m on");
    }

    /// <summary>
    /// A weighed anchor always ends stowed within the time its line takes to come in, never further from its hawse than the line out, whatever
    /// the hull does meanwhile; weighed on the bed, mid-fall or coming down out of reach.
    /// </summary>
    [Theory]
    [InlineData("waves", "down")]
    [InlineData("driven", "down")]
    [InlineData("shoved", "down")]
    [InlineData("driven", "falling")]
    [InlineData("shoved", "out of reach")]
    public void AWeighedAnchorComesHomeWhateverTheHullDoes(string hull, string from)
    {
        float bed = WorldWater.Height - 120;
        using var sim = Sea(Grapnel, hull == "waves" ? new AnchorTests.Swell(1) : null, bed: () => bed);
        var v = sim.Get(sim.Spawn(TestVehicles.Boat));
        Assert.True(sim.Seat(v.Id, sim.AddCharacter(0, 0, player: true), 0));
        sim.RunSeconds(3);
        var gear = Grapnel.Hull!.Anchors!;
        Order(sim, v, drop: true, seconds: 0);
        if (from == "down") UntilDown(sim, v);
        else
        {
            while (v.Anchors[0] is not { Phase: AnchorPhase.Falling, Out: >= 1 }) sim.Run(1);
            sim.RunSeconds(0.5f);
        }

        if (from == "out of reach") bed = WorldWater.Height - 300;
        else Order(sim, v, drop: false, seconds: 0);
        sim.Run(1);
        // An out-of-reach one's fall to the end of its line, then the line's time to come in.
        float bound = gear.ChainLength / gear.SinkSpeed + (gear.ChainLength + Leash(v)) / (0.25f * gear.HaulSpeed) + 5, took = 0, side = 1;
        bool free = false;
        while (v.Anchors[0].Phase != AnchorPhase.Stowed)
        {
            Assert.True(took < bound, $"not home after {took:0} s: {v.Anchors[0].Phase}");
            var a = v.Anchors[0];
            if (a.Phase is AnchorPhase.Heaving or AnchorPhase.Hauling && a.Out >= 1)
            {
                // As the last step left it (the hull has gone on since by a step).
                float away = Vector3.Distance(VehicleAnchors.View(v, 0).Hawse, a.Position);
                Assert.True(away <= a.Chain + v.GroundSpeed * sim.World.TickSeconds + 1, $"{away / 10:0.0} m from its hawse on {a.Chain / 10:0.0} m of line");
            }

            if (hull == "shoved" && (int)(took / sim.World.TickSeconds) % 60 == 0)
            {
                sim.Send(tick => new ShoveVehicle(v.Id, new Vector3(side * 30, 0, 10)) { Tick = tick });
                side = -side;
            }

            // Driven off, turning away to its side, as soon as the hull is free.
            if (hull == "driven" && !VehicleAnchors.Holding(v) && !free)
            {
                free = true;
                Way(v, v.Position + new Vector3(3000, 0, 0));
            }

            sim.Run(1);
            took += sim.World.TickSeconds;
        }

        Assert.Equal(hull == "driven", free);
    }
}
