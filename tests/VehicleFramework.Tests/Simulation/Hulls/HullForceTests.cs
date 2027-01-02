using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A hull's motion as forces at their places (<see cref="HullPlane"/>): how ships gather way, turn, stop and go sideways, against what is planned of
/// them and what real ones do; and a hull run aground under an order, got off or its order ended with the player told (<see cref="HullAground"/>).
/// </summary>
public class HullForceTests(ITestOutputHelper output)
{
    /// <summary>
    /// The barge on two 2.5 m screws 5 m off its middle line, as the largest stock hull has them.
    /// </summary>
    static readonly VehicleDefinition Barge = TestHulls.Barge with
    {
        Hull = TestHulls.Barge.Hull! with
        {
            Screw = new Vector3(50, -17, -432), ScrewDiameter = 25, ScrewPitch = 140,
            MoreScrews = [new ScrewDefinition(new Vector3(-50, -17, -432), 25) { Pitch = 140 }],
        },
    };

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
    /// <paramref name="v"/> run full ahead until it makes <paramref name="speed"/>: the seconds it took.
    /// </summary>
    static float UpTo(SimWorld sim, Vehicle v, float speed)
    {
        float time = 0;
        for (Drive(v, new DriveInput(1, 0, 0)); v.Speed < speed; time += sim.World.TickSeconds)
        {
            Assert.True(time < 600, $"it only makes {Kmh(v.Speed):0.0} km/h");
            sim.Run(1);
        }

        return time;
    }

    [Fact]
    public void ABargeGathersWayComesRoundAndStopsAsABargeDoes()
    {
        var (sim, v) = HullRide.Crewed(Barge);
        using var _ = sim;
        float eight = UpTo(sim, v, 8 / 0.36f);
        output.WriteLine($"8 km/h in {eight:0} s");
        // About a minute to 8 km/h.
        Assert.InRange(eight, 30, 120);
        UpTo(sim, v, 0.95f * v.Definition.TopSpeed);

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

        // A crash stop from most of its speed: a few of its lengths.
        UpTo(sim, v, 0.9f * v.Definition.TopSpeed);
        var began = v.Position;
        Drive(v, new DriveInput(-1, 0, 0));
        for (float t = 0; t < 600 && v.Speed > 0; t += dt) sim.Run(1);
        float run = Vector3.Distance(v.Position with { Y = 0 }, began with { Y = 0 }) / Barge.Size.Z;
        output.WriteLine($"stopped in {run:0.00} L");
        Assert.InRange(run, 1.2f, 4);
    }

    /// <summary>
    /// A displacement hull's top speed is its figure (<see cref="TopSpeeds.Hull"/>): one rule for both. (A planing skiff's faces lift its stern
    /// and its screw half out of the water at speed, which the figure does not count.)
    /// </summary>
    [Fact]
    public void AShipMakesItsTopSpeedsFigure()
    {
        var (sim, v) = HullRide.Crewed(TestHulls.Ship);
        using var _ = sim;
        UpTo(sim, v, 0.97f * v.Definition.TopSpeed);
        sim.RunSeconds(60);
        Assert.InRange(v.Speed, 0.97f * v.Definition.TopSpeed, 1.03f * v.Definition.TopSpeed);
    }

    [Fact]
    public void TwoScrewsApartTurnABargeOnTheSpotAndOneDoesNot()
    {
        foreach (var (d, turns) in new[] { (Barge, true), (TestHulls.Barge, false) })
        {
            var (sim, v) = HullRide.Crewed(d);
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
    public void ThrustersTakeAHullSidewaysAtThePlannedSpeedWithItsHeadingHeld()
    {
        var hull = TestHulls.Barge.Thrusting(300_000);
        var (sim, v) = HullRide.Crewed(hull);
        using var _ = sim;
        var heading = v.Forward;
        Drive(v, new DriveInput(0, 0, 0, 1));
        sim.RunSeconds(180);
        float sideways = Vector3.Dot(v.Velocity, Vector3.Transform(Vector3.UnitX, v.Rotation)), planned = HullDynamics.StrafeSpeed(hull, v.Mass);
        output.WriteLine($"sideways {Kmh(sideways):0.00} km/h (planned {Kmh(planned):0.00}), heading off {Turned(heading, v.Forward) * 180 / MathF.PI:0.0} degrees");
        // A barge goes sideways at a walk's pace.
        Assert.InRange(Kmh(planned), 1, 3);
        Assert.InRange(sideways, 0.75f * planned, 1.25f * planned);
        Assert.True(Turned(heading, v.Forward) < 3 * MathF.PI / 180);
        Assert.True(MathF.Abs(v.Speed) < 0.2f * planned, $"along {Kmh(v.Speed):0.00} km/h");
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
        var (sim, v) = HullRide.Crewed(TestVehicles.BoatDefinition, Bank(150, 200, 0.5f));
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
    [Fact]
    public void AHullAgroundIsGotOffAndAgroundTooOftenItsOrderEnds()
    {
        var d = TestVehicles.BoatDefinition;
        float draft = d.Hull!.Draft;
        var (sim, v) = HullRide.Crewed(d, Bank(d.Size.Z, d.Size.Z / 2, draft * 0.8f));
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
        var d = TestHulls.Ship with { Hull = TestHulls.Ship.Hull! with { Beaches = true } };
        var (sim, v) = HullRide.Crewed(d, Bank(d.Size.Z, 1.5f * d.Size.Z, -20));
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
