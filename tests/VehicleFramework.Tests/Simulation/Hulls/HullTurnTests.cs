using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A hull's turn (<see cref="HullDynamics"/>: the rudder against the water's hold on the turn and the hull's inertia) is the one its plans count
/// on, and a big hull sent astern comes round on the side away from a coast.
/// </summary>
public class HullTurnTests(ITestOutputHelper output)
{
    /// <summary>
    /// A 13 m landing craft whose box displaces four times its mass at its draft.
    /// </summary>
    static readonly VehicleDefinition LandingCraft = TestVehicles.BoatDefinition with
    {
        Size = new Vector3(44, 14, 130), Mass = 12_800, Health = 2000, Power = VehiclePower.Engine(110_000), Braking = 2,
        CentreOfMass = new Vector3(0, -4, 0),
        Hull = new WaterHull { Draft = 9, SideDrag = 30, TurnRate = 0.35f, Form = new HullForm { Deadrise = 0, Entrance = 0, BowRise = 0.4f, Transom = 1 } },
    };

    static Vector3 Flat(Vector3 v) => Vector3.Normalize(v with { Y = 0 });

    /// <summary>
    /// The seconds <paramref name="v"/> takes to come round a half turn hard over from a straight run and its turn rate (radians a second) after
    /// it, kept at <paramref name="speed"/> as its planned turn is (left alone, it loses way in its turn): on the push that holds that speed on a
    /// straight run, its way along it given back each tick.
    /// </summary>
    static (float Half, float Rate) TurnAt(SimWorld sim, Vehicle v, float speed)
    {
        var d = v.Definition;
        float throttle = HullDynamics.Resistance(d, speed, v.Mass) / HullScrew.Thrust(d, d.Power.Watts, speed);
        void Tick(float steer)
        {
            v.Manual = new DriveInput(MathF.Min(1, throttle), 0, steer);
            if (v.Route.Goal is null) v.Route.Set(v.Position + Flat(v.Forward) * 50_000);
            (v.Route.Steering, v.Route.SinceOrder) = (true, 0);
            var body = sim.Vehicles.Scene!.Simulation.Bodies[v.Body];
            body.Velocity.Linear += Flat(v.Forward) * (speed - Vector3.Dot(body.Velocity.Linear, Flat(v.Forward)));
            sim.Run(1);
        }

        float dt = sim.World.TickSeconds, time = 0, turned = 0, half = float.NaN;
        for (float t = 0; t < 2 * HullDynamics.ResponseOf(d); t += dt) Tick(0);
        while (time < 600 && turned < 1.5f * MathF.PI)
        {
            var was = Flat(v.Forward);
            Tick(1);
            time += dt;
            turned += MathF.Acos(Math.Clamp(Vector3.Dot(was, Flat(v.Forward)), -1, 1));
            if (float.IsNaN(half) && turned >= MathF.PI) half = time;
        }

        return (half, MathF.PI / 2 / (time - half));
    }

    /// <summary>
    /// A hull's planned turn (<see cref="HullDynamics.SteadyTurn"/>, <see cref="HullDynamics.HalfTurn"/>) is the one it makes, whether its form
    /// displaces about its mass (the ship) or far more (the landing craft), at its design mass and at half of it.
    /// </summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 0.5f)]
    [InlineData(true, 1)]
    [InlineData(true, 0.5f)]
    public void AHullTurnsAsItIsPlannedTo(bool light, float laden)
    {
        var hull = light ? LandingCraft : TestHulls.Ship;
        float design = hull.Mass;
        var (sim, v) = HullRide.Crewed(hull with { Mass = laden * design, DesignLoad = (1 - laden) * design });
        using var _ = sim;
        float speed = HullDynamics.Attainable(v.Definition, v.Definition.Power.Watts, v.Mass);
        var (half, rate) = TurnAt(sim, v, speed);
        float plannedHalf = HullDynamics.HalfTurn(v.Definition, v.Mass, speed), plannedRate = HullDynamics.SteadyTurn(v.Definition, v.Mass, speed);
        output.WriteLine($"half turn {half:0.0} s (planned {plannedHalf:0.0}), {rate * 180 / MathF.PI:0.00} deg/s (planned {plannedRate * 180 / MathF.PI:0.00})");
        Assert.InRange(plannedHalf / half, 0.97f, 1.03f);
        Assert.InRange(plannedRate / rate, 0.97f, 1.03f);
    }

    /// <summary>
    /// Land from a length and a half off its middle line on one side: its turning circle toward it runs ashore.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void ABigHullSentAsternOffACoastComesRoundOnTheOpenSide(float shore)
    {
        var barge = TestHulls.Barge;
        float off = 1.5f * barge.Size.Z;
        var (sim, v) = HullRide.Crewed(barge, (x, z) => (x * shore > off ? WorldWater.Height + 50 : WorldWater.Height - 400) - SimWorld.Ground);
        using var _ = sim;
        var ahead = Flat(v.Forward);
        sim.Vehicles.DriveTo(v.Id, v.Position - ahead * 6 * barge.Size.Z);
        float time = 0, nearest = float.MaxValue;
        for (; time < 600 && Vector3.Dot(Flat(v.Forward), ahead) > -0.9f; time += sim.World.TickSeconds)
        {
            sim.Run(1);
            Assert.False(v.Aground);
            nearest = MathF.Min(nearest, off - v.Position.X * shore);
        }

        output.WriteLine($"round in {time:0} s, its middle {nearest / 10:0} m from the shore at the nearest");
        Assert.True(time < 600, "it never came round");
        // Its bow sweeps half a length past its middle: on the shore's side its middle came within 20 m of it.
        Assert.True(nearest > barge.Size.Z / 2, $"its middle came within {nearest / 10:0} m of the shore");
    }
}
