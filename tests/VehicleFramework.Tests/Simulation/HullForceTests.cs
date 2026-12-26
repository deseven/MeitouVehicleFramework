using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A hull's motion as forces at their places (<see cref="HullPlane"/>): a 90 m barge on two screws gathering way, coming round and stopping as
/// a barge does, every hull reaching its top speed's figure, two screws apart turning it on the spot, thrusters taking it sideways with its
/// heading held and fading with its way, none without them, the same world the same way; and a hull run aground under an order, a landing craft
/// on its way off too, got off or its order ended with the player told (<see cref="HullAground"/>). On flat water only: the drawn sea is not in
/// the tests.
/// </summary>
public class HullForceTests(ITestOutputHelper output)
{
    /// <summary>
    /// A 90 m, 6,250 t barge on 1,800 kW and two 2.5 m screws 5 m off its middle line: the size of the largest stock hull.
    /// </summary>
    static readonly VehicleDefinition Barge = TestVehicles.BoatDefinition with
    {
        Size = new Vector3(280, 55, 906), Mass = 6_250_000, Health = 25000, Power = VehiclePower.Engine(1_800_000), Braking = 0.3f,
        CentreOfMass = new Vector3(0, -8, 0),
        Hull = new WaterHull
        {
            Draft = 32, SideDrag = 35, TurnRate = 0.06f, TurnLengths = 1.5f,
            Screw = new Vector3(50, -17, -432), ScrewDiameter = 25, ScrewPitch = 140,
            MoreScrews = [new ScrewDefinition(new Vector3(-50, -17, -432), 25) { Pitch = 140 }],
            Form = new HullForm { Deadrise = 0, Entrance = 0, BowRise = 0, Transom = 1 },
        },
    };

    /// <summary>
    /// The barge with one screw on its middle line (the two discs' area): no turning on the spot.
    /// </summary>
    static readonly VehicleDefinition OneScrew = Barge with
    {
        Hull = Barge.Hull! with { Screw = new Vector3(0, -17, -432), ScrewDiameter = 25 * MathF.Sqrt(2), MoreScrews = [] },
    };

    static readonly VehicleDefinition Thrusting = Barge with { Hull = Barge.Hull! with { Thrusters = new HullThrusters(300_000) } };

    static readonly VehicleDefinition Ship = TestVehicles.BoatDefinition with
    {
        Size = new Vector3(80, 50, 400), Mass = 400_000, Health = 5000, Power = VehiclePower.Engine(1_500_000), Braking = 1,
        Hull = new WaterHull { Draft = 15, TurnRate = 0.3f, Form = new HullForm { Deadrise = 0.2f, Entrance = 0.45f, BowRise = 0.15f, Transom = 0.6f } },
    };

    static (SimWorld Sim, Vehicle Hull) Crewed(VehicleDefinition hull, Func<float, float, float>? shape = null)
    {
        var definitions = TestVehicles.All.ToDictionary();
        definitions[TestVehicles.Boat] = hull;
        var sim = new SimWorld(definitions: definitions, shape: shape ?? HullRide.Deep);
        var id = sim.Spawn(TestVehicles.Boat);
        Assert.True(sim.Seat(id, sim.AddCharacter(0, 0, player: true)));
        sim.RunSeconds(3);
        return (sim, sim.Get(id));
    }

    /// <summary>
    /// <paramref name="v"/> driven by <paramref name="input"/> by hand (direct control: no order of its own to give up).
    /// </summary>
    static void Drive(Vehicle v, DriveInput input)
    {
        v.Manual = input;
        if (v.Route.Goal is null) v.Route.Set(v.Position + Flat(v.Forward) * 50_000);
        (v.Route.Steering, v.Route.SinceOrder) = (true, 0);
    }

    /// <summary>
    /// An order to <paramref name="goal"/> along a fixed way straight there (a column follower's trail: no search, which finds no way over a
    /// bank).
    /// </summary>
    static void Order(Vehicle v, Vector3 goal)
    {
        v.Route.Set(goal);
        (v.Route.Path, v.Route.Trailing) = ([goal], true);
    }

    static Vector3 Flat(Vector3 v) => Vector3.Normalize(v with { Y = 0 });

    static float Turned(Vector3 from, Vector3 to) => MathF.Acos(Math.Clamp(Vector3.Dot(Flat(from), Flat(to)), -1, 1));

    static float Kmh(float units) => units * 0.36f;

    /// <summary>
    /// <paramref name="v"/> run full ahead until its speed stops growing: the seconds to 8 km/h and its speed then.
    /// </summary>
    static (float ToEight, float Top) UpToSpeed(SimWorld sim, Vehicle v, float most = 600)
    {
        float dt = sim.World.TickSeconds, eight = float.NaN, last = -1;
        Drive(v, new DriveInput(1, 0, 0));
        for (float t = 0; t < most; t += 10)
        {
            for (int i = 0; i < 10 / dt; i++)
            {
                sim.Run(1);
                if (float.IsNaN(eight) && Kmh(v.Speed) >= 8) eight = t + i * dt;
            }

            if (t > 60 && MathF.Abs(v.Speed - last) < 0.002f * v.Speed) break;
            last = v.Speed;
        }

        return (eight, v.Speed);
    }

    [Fact]
    public void ABargeGathersWayComesRoundAndStopsAsABargeDoes()
    {
        var (sim, v) = Crewed(Barge);
        using (sim)
        {
            var (eight, top) = UpToSpeed(sim, v);
            output.WriteLine($"8 km/h in {eight:0} s, top {Kmh(top):0.0} km/h (figure {Kmh(v.Definition.TopSpeed):0.0})");
            // About a minute to 8 km/h, its figure's speed in the end.
            Assert.InRange(eight, 30, 120);
            Assert.InRange(top, 0.97f * v.Definition.TopSpeed, 1.03f * v.Definition.TopSpeed);

            // Hard over at its speed: round in two or three minutes on about three of its lengths.
            float dt = sim.World.TickSeconds, time = 0, turned = 0;
            var start = v.Position;
            var ahead = Flat(v.Forward);
            var was = ahead;
            Drive(v, new DriveInput(1, 0, 1));
            for (; time < 600 && turned < MathF.PI; time += dt)
            {
                sim.Run(1);
                turned += Turned(was, v.Forward);
                was = v.Forward;
            }

            float diameter = MathF.Abs(Vector3.Dot(v.Position - start, new Vector3(ahead.Z, 0, -ahead.X))) / Barge.Size.Z;
            output.WriteLine($"half turn in {time:0} s on {diameter:0.00} L");
            Assert.InRange(time, 90, 240);
            Assert.InRange(diameter, 1.5f, 4.5f);
        }

        // A crash stop from its speed: a few of its lengths.
        var (again, barge) = Crewed(Barge);
        using (again)
        {
            UpToSpeed(again, barge);
            var began = barge.Position;
            Drive(barge, new DriveInput(-1, 0, 0));
            for (float t = 0; t < 600 && barge.Speed > 0; t += again.World.TickSeconds) again.Run(1);
            float run = Vector3.Distance(barge.Position with { Y = 0 }, began with { Y = 0 }) / Barge.Size.Z;
            output.WriteLine($"stopped in {run:0.00} L");
            Assert.InRange(run, 1.5f, 5);
        }
    }

    /// <summary>
    /// A displacement hull's top speed is its figure (<see cref="TopSpeeds.Hull"/>): one rule for both. (A planing skiff's faces lift its stern
    /// and its screw half out of the water at speed, which the figure does not count, before this model as now.)
    /// </summary>
    [Fact]
    public void EveryDisplacementHullMakesItsTopSpeedsFigure()
    {
        foreach (var d in new[] { Ship, Barge })
        {
            var (sim, v) = Crewed(d);
            using var _ = sim;
            var (_, top) = UpToSpeed(sim, v, 900);
            output.WriteLine($"{d.Size.Z / 10} m: {Kmh(top):0.0} km/h, figure {Kmh(v.Definition.TopSpeed):0.0}");
            Assert.InRange(top, 0.97f * v.Definition.TopSpeed, 1.03f * v.Definition.TopSpeed);
        }
    }

    [Fact]
    public void TwoScrewsApartTurnABargeOnTheSpotAndOneDoesNot()
    {
        foreach (var (d, turns) in new[] { (Barge, true), (OneScrew, false) })
        {
            var (sim, v) = Crewed(d);
            using var _ = sim;
            var heading = v.Forward;
            var start = v.Position;
            Drive(v, new DriveInput(0, 0, 1));
            sim.RunSeconds(120);
            float turned = Turned(heading, v.Forward), moved = Vector3.Distance(v.Position with { Y = 0 }, start with { Y = 0 });
            output.WriteLine($"{(turns ? "two screws" : "one screw")}: {turned * 180 / MathF.PI:0} degrees in 2 min, moved {moved / 10:0} m");
            if (turns)
            {
                Assert.True(turned > MathF.PI / 4, $"turned {turned * 180 / MathF.PI:0} degrees");
                Assert.True(moved < Barge.Size.Z / 2, $"moved {moved / 10:0} m");
                Assert.True(HullDynamics.TurnsOnSpot(d) && HullDynamics.SpotTurn(d, d.DesignMass, d.Power.Watts) > 0);
            }
            else
            {
                Assert.True(turned < 0.02f, $"turned {turned * 180 / MathF.PI:0.0} degrees lying still on one screw");
                Assert.False(HullDynamics.TurnsOnSpot(d));
            }
        }
    }

    [Fact]
    public void ThrustersTakeAHullSidewaysWithItsHeadingHeld()
    {
        var (sim, v) = Crewed(Thrusting);
        using (sim)
        {
            var heading = v.Forward;
            Drive(v, new DriveInput(0, 0, 0, 1));
            sim.RunSeconds(180);
            var across = Vector3.Transform(Vector3.UnitX, v.Rotation);
            float sideways = Vector3.Dot(v.Velocity, across), expected = HullDynamics.StrafeSpeed(Thrusting, v.Mass);
            output.WriteLine($"sideways {Kmh(sideways):0.00} km/h (expected {Kmh(expected):0.00}), heading off {Turned(heading, v.Forward) * 180 / MathF.PI:0.0} degrees");
            Assert.True(HullDynamics.Strafes(Thrusting));
            // A barge goes sideways at a walk's pace, toward +x, its heading kept.
            Assert.InRange(Kmh(expected), 1, 3);
            Assert.InRange(sideways, 0.75f * expected, 1.25f * expected);
            Assert.True(Turned(heading, v.Forward) < 3 * MathF.PI / 180);
            Assert.True(MathF.Abs(v.Speed) < 0.2f * expected, $"along {Kmh(v.Speed):0.00} km/h");
        }

        // Without thrusters the side asked is nothing.
        var (bare, plain) = Crewed(Barge);
        using (bare)
        {
            var at = plain.Position;
            Drive(plain, new DriveInput(0, 0, 0, 1));
            bare.RunSeconds(60);
            Assert.False(HullDynamics.Strafes(Barge));
            Assert.Equal(0, HullDynamics.StrafeSpeed(Barge, plain.Mass));
            Assert.True(Vector3.Distance(plain.Position with { Y = 0 }, at with { Y = 0 }) < 5, $"moved {Vector3.Distance(plain.Position, at)}");
        }
    }

    [Fact]
    public void ThrustersFadeWithTheWay()
    {
        float rest = HullThrust.Push(Thrusting, 0), knots = 0.5144f * 10;
        Assert.True(rest > 0);
        Assert.InRange(HullThrust.Push(Thrusting, 2 * knots) / rest, 0.4f, 0.6f);
        Assert.True(HullThrust.Push(Thrusting, 4 * knots) < 0.25f * rest);
        Assert.Equal(0, HullThrust.Push(Barge, 0));
        // More power pushes harder, and a strafe goes faster but by less than the push grows (the water's drag across grows as its square).
        var stronger = Barge with { Hull = Barge.Hull! with { Thrusters = new HullThrusters(600_000) } };
        Assert.True(HullThrust.Push(stronger, 0) > rest);
        float slow = HullDynamics.StrafeSpeed(Thrusting, Barge.DesignMass), fast = HullDynamics.StrafeSpeed(stronger, Barge.DesignMass);
        Assert.True(fast > slow && fast < slow * MathF.Sqrt(2.01f), $"{slow} {fast}");
    }

    [Fact]
    public void TheSameWorldGoesTheSameWay()
    {
        ulong Run()
        {
            var (sim, v) = Crewed(Thrusting);
            using var _ = sim;
            Drive(v, new DriveInput(0.5f, 0, 1, -0.5f));
            sim.RunSeconds(60);
            Drive(v, new DriveInput(-1, 0, -1, 1));
            sim.RunSeconds(30);
            return sim.Hash();
        }

        Assert.Equal(Run(), Run());
    }

    /// <summary>
    /// Deep water to <paramref name="from"/> units ahead of the hull's middle, then a bank rising over <paramref name="over"/> units to
    /// <paramref name="least"/> units under the surface.
    /// </summary>
    static Func<float, float, float> Bank(float from, float over, float least) =>
        (x, z) => WorldWater.Height - Math.Clamp(300 - (z - from) * 300 / over, least, 300) - SimWorld.Ground;

    /// <summary>
    /// Runs <paramref name="v"/> under an order straight ahead onto the bank on <paramref name="throttle"/> (given by hand on top of the order,
    /// as its driver would) until the order ends: the seconds it took, whether its helmsman got it off the bank and the messages.
    /// </summary>
    static (float Time, bool Freed, List<string> Messages) Aground(SimWorld sim, Vehicle v, float throttle)
    {
        sim.World.TakeMessages();
        Order(v, v.Position + Flat(v.Forward) * 50 * v.Definition.Size.Z);
        v.Manual = new DriveInput(throttle, 0, 0);
        float dt = sim.World.TickSeconds, time = 0;
        bool refloating = false, freed = false;
        for (; time < 900 && v.Route.Goal is not null; time += dt)
        {
            sim.Run(1);
            freed |= refloating && v.Route.Refloat == 0 && v.Route.Goal is not null;
            refloating = v.Route.Refloat > 0;
        }

        return (time, freed, [.. sim.World.TakeMessages()]);
    }

    /// <summary>
    /// A boat under an order driven hard up a bank to a few centimetres under the surface: its helmsman tries astern for a bounded time and
    /// cannot get it off; the order ends there, the player told it ran aground.
    /// </summary>
    [Fact]
    public void AHullThatCannotGetOffTheBedGivesItsOrderUpSayingSo()
    {
        var (sim, v) = Crewed(TestVehicles.BoatDefinition, Bank(150, 200, 0.5f));
        using var _ = sim;
        var (time, freed, messages) = Aground(sim, v, 1);
        output.WriteLine($"ended after {time:0} s: {string.Join(" / ", messages)}");
        Assert.Null(v.Route.Goal);
        Assert.False(v.Route.Reached);
        Assert.False(freed);
        Assert.True(time < HullAground.TrySeconds(v.Definition) + 30, $"gave up only after {time:0} s");
        Assert.Contains(messages, m => m.Contains("aground"));
    }

    /// <summary>
    /// A hull run gently onto a bank just shallower than its draft is backed off it by its helmsman and handed back to its order; driven onto
    /// it again and again, the order ends at the third time, the player told why, within a bounded time.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHullAgroundIsGotOffAndAgroundTooOftenItsOrderEnds(bool barge)
    {
        var d = barge ? Barge : TestVehicles.BoatDefinition;
        float draft = d.Hull!.Draft;
        var (sim, v) = Crewed(d, Bank(d.Size.Z, d.Size.Z / 2, draft * 0.8f));
        using var _ = sim;
        var (time, freed, messages) = Aground(sim, v, 0.4f);
        output.WriteLine($"ended after {time:0} s, got off {freed}: {string.Join(" / ", messages)}");
        Assert.True(freed, "never got off the bank");
        Assert.Null(v.Route.Goal);
        // Each time: its try, and backing off and coming back at a crawl (by hand here: an order's driver goes round the closed spot).
        Assert.True(time < 3 * (HullAground.TrySeconds(d) + 90), $"gave up only after {time:0} s");
        Assert.Contains(messages, m => m.Contains("aground"));
    }

    /// <summary>
    /// A landing craft's order ends as it lands. Sent away again it is backed straight off the beach, not turned on the end that lies on it.
    /// </summary>
    [Fact]
    public void ALandingCraftSentAwayIsBackedOffItsBeach()
    {
        var d = Ship with { Hull = Ship.Hull! with { Beaches = true } };
        var (sim, v) = Crewed(d, Bank(d.Size.Z, 1.5f * d.Size.Z, -20));
        using var _ = sim;
        Order(v, v.Position + Flat(v.Forward) * 10 * d.Size.Z);
        for (int i = 0; i < 300 && v.Route.Goal is not null; i++) sim.RunSeconds(1);
        Assert.True(v.Route.Reached && VehicleSystem.Grounded(sim.World, v), "it did not land");
        sim.RunSeconds(10);
        var (at, ahead) = (v.Position, v.Forward);

        Order(v, v.Position - Flat(v.Forward) * 30 * d.Size.Z);
        float time = 0, turned = 0;
        for (; time < HullAground.TrySeconds(d) && VehicleSystem.Grounded(sim.World, v); time += 1)
        {
            sim.RunSeconds(1);
            turned = MathF.Max(turned, Turned(ahead, v.Forward));
        }

        output.WriteLine($"off after {time:0} s, {Vector3.Distance(at, v.Position):0} units away, turned {turned * 57.3f:0} degrees");
        Assert.False(VehicleSystem.Grounded(sim.World, v), "it still lies on the beach");
        Assert.NotNull(v.Route.Goal);
        Assert.True(turned < 0.2f, $"it turned by {turned * 57.3f} degrees on the beach");
    }
}
