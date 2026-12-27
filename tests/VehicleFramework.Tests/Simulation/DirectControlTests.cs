using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What a vehicle does while the button is held on a point and once it is let go (<see cref="VehicleDriver"/>): how far the point is sets how hard
/// it is driven and nothing else does, and let go it stops wherever it is.
/// </summary>
public class DirectControlTests(ITestOutputHelper output)
{
    const string Ship = "ship", Plain = "ship without thrusters", Barge = "barge";

    static VehicleDefinition Hull(string kind) => kind switch
    {
        Barge => TestVehicles.BoatDefinition with
        {
            Size = new Vector3(280, 55, 906), Mass = 6_000_000, Health = 25000, Power = VehiclePower.Engine(1_800_000), Braking = 0.3f, CentreOfMass = new Vector3(0, -8, 0),
            Hull = new WaterHull
            {
                Draft = 32, SideDrag = 35, TurnRate = 0.06f, TurnLengths = 1.5f, ScrewDiameter = 35,
                Form = new HullForm { Deadrise = 0, Entrance = 0, BowRise = 0, Transom = 1 }, Thrusters = new HullThrusters(300_000),
            },
        },
        Ship or Plain => TestVehicles.BoatDefinition with
        {
            Size = new Vector3(80, 50, 400), Mass = 400_000, Health = 5000, Power = VehiclePower.Engine(1_500_000), Braking = 1,
            Hull = new WaterHull
            {
                Draft = 15, TurnRate = 0.3f, Form = new HullForm { Deadrise = 0.2f, Entrance = 0.45f, BowRise = 0.15f, Transom = 0.6f },
                Thrusters = kind == Ship ? new HullThrusters(40_000) : null,
            },
        },
        _ => TestVehicles.BoatDefinition,
    };

    static (SimWorld Sim, Vehicle V, CharacterId Driver) Manned(string kind, IHullWaves? waves = null)
    {
        bool water = kind is TestVehicles.Boat or Ship or Plain or Barge;
        var definitions = TestVehicles.All.ToDictionary();
        definitions[TestVehicles.Boat] = Hull(kind);
        var sim = new SimWorld(definitions: definitions, shape: water ? HullRide.Deep : null, waves: waves);
        var v = sim.Get(sim.Spawn(water ? TestVehicles.Boat : kind));
        var driver = sim.AddCharacter(-30, 0, player: true);
        Assert.True(sim.Seat(v.Id, driver));
        sim.RunSeconds(3);
        return (sim, v, driver);
    }

    static void Hold(SimWorld sim, CharacterId driver, Vector3 goal, float seconds, Action? each = null)
    {
        for (float time = 0; time < seconds; time += sim.World.TickSeconds)
        {
            sim.Send(tick => new MoveOrder([driver], goal) { Tick = tick });
            sim.Run(1);
            each?.Invoke();
        }
    }

    static Vector3 Ahead(Vehicle v, float distance) => v.Position + Vector3.Normalize(v.Forward with { Y = 0 }) * distance;

    static float Outside(Vehicle v, Vector3 point)
    {
        var local = Vector3.Transform(point - v.Position, Quaternion.Conjugate(v.Rotation));
        var half = v.Definition.Size / 2;
        return new Vector2(MathF.Max(0, MathF.Abs(local.X) - half.X), MathF.Max(0, MathF.Abs(local.Z) - half.Z)).Length();
    }

    /// <summary>
    /// Let go under way, far from its point, it stops within <paramref name="lengths"/> of its own and <paramref name="seconds"/>, and stays.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Car, 10, 12, 5)]
    [InlineData(TestVehicles.Walker, 10, 6, 5)]
    [InlineData(TestVehicles.Heli, 20, 25, 15)]
    [InlineData(TestVehicles.Airship, 60, 25, 40)]
    [InlineData(TestVehicles.Boat, 15, 12, 8)]
    [InlineData(Ship, 20, 4, 60)]
    [InlineData(Plain, 20, 4, 60)]
    [InlineData(Barge, 40, 2, 100)]
    public void LetGoItStops(string kind, float held, float lengths, float seconds)
    {
        var (sim, v, driver) = Manned(kind);
        using var _ = sim;
        Hold(sim, driver, Ahead(v, 100_000), held);
        Assert.True(v.Route.Steering);
        float speed = v.GroundSpeed, length = v.Definition.Size.Z;
        Assert.True(speed > 10, $"goes at {speed}");
        var from = v.Position;
        float time = 0, still = v.Flight is null ? 1 : 5;
        while (v.GroundSpeed > still)
        {
            sim.Run(1);
            time += sim.World.TickSeconds;
            Assert.True(time < seconds, $"after {time:0} s, {Vector3.Distance(from, v.Position) / 10:0} m on, it still goes at {v.GroundSpeed}");
        }

        var stood = v.Position;
        output.WriteLine($"{kind} from {speed / 10:0.0} m/s: {Vector3.Distance(from, stood) / length:0.0} lengths ({Vector3.Distance(from, stood) / 10:0} m), {time:0.0} s");
        Assert.True(Vector3.Distance(from, stood) < lengths * length, $"it stopped {Vector3.Distance(from, stood) / length:0.0} lengths on");
        // A ship's screws are a while winding down, and it is not done before. An aircraft set to land goes to its spot after that.
        sim.RunSeconds(v.Flight is null ? seconds / 2 : 3);
        Assert.True(v.Route is { Steering: false, Stopping: false } && (v.Flight is not null || v.Route.Goal is null));
        Assert.True(Vector3.Distance(v.Position with { Y = 0 }, stood with { Y = 0 }) < MathF.Max(20, 0.1f * length), $"it went on to {Vector3.Distance(v.Position, stood)} from there");
    }

    /// <summary>
    /// However slow the game runs, a button held from a stand comes to steer and goes on steering, and let go the vehicle stops.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Car, 1)]
    [InlineData(TestVehicles.Car, 0.2f)]
    [InlineData(TestVehicles.Car, 0.05f)]
    [InlineData(TestVehicles.Boat, 0.2f)]
    [InlineData(TestVehicles.Heli, 0.2f)]
    public void HeldInSlowMotionItSteers(string kind, float speed)
    {
        var (sim, v, driver) = Manned(kind);
        using var _ = sim;
        sim.Send(tick => new SetClockSpeed(speed) { Tick = tick });
        var goal = Ahead(v, 100_000);
        Hold(sim, driver, goal, PlayerMoves.HoldSeconds + 0.1f);
        Assert.True(v.Route.Steering);
        Hold(sim, driver, goal, 20, () => Assert.True(v.Route.Steering));
        Assert.True(v.GroundSpeed > 10, $"goes at {v.GroundSpeed}");
        sim.RunSeconds(PlayerMoves.ClickSeconds + 0.1f);
        Assert.False(v.Route.Steering);
        sim.RunSeconds(15);
        Assert.True(v.GroundSpeed < 5, $"let go it still goes at {v.GroundSpeed}");
    }

    /// <summary>
    /// On low waves too a hull let go is stopped, sliding or going ahead: it goes on hardly faster than they drift it lying still.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Boat, false)]
    [InlineData(Ship, false)]
    [InlineData(Ship, true)]
    [InlineData(Barge, false)]
    [InlineData(Barge, true)]
    public void LetGoOnWavesItStops(string kind, bool sideways)
    {
        float Drift(bool steered)
        {
            var (sim, v, driver) = Manned(kind, new AnchorTests.Swell(0.15f));
            using var _ = sim;
            var size = v.Definition.Size;
            float held = kind == TestVehicles.Boat ? 10 : 25, going = 0;
            var from = v.Position;
            if (steered)
            {
                for (float time = 0; time < held; time += 0.1f)
                    Hold(sim, driver, v.Position + Vector3.Transform(sideways ? new Vector3(1.8f * size.X, 0, 0) : new Vector3(0, 0, 20 * size.Z), v.Rotation), 0.1f);
                going = Vector3.Distance(from, v.Position) / held;
            }
            else sim.RunSeconds(held);

            sim.RunSeconds(kind == TestVehicles.Boat ? 8 : 60);
            from = v.Position;
            sim.RunSeconds(20);
            float on = Vector3.Distance(from, v.Position) / 20;
            output.WriteLine($"{kind}{(sideways ? " sideways" : "")}: {(steered ? $"steered at {going / 10:0.00}, then" : "lying still")} {on / 10:0.000} m/s");
            return on;
        }

        float lying = Drift(false), after = Drift(true);
        Assert.True(after < lying + 0.8f, $"goes on at {after}, where the waves drift it at {lying}");
    }

    /// <summary>
    /// With its screws dead nothing holds a hull let go: it is no more driven than one without a captain.
    /// </summary>
    [Fact]
    public void AHullLetGoWithADeadEngineRunsOn()
    {
        var (sim, v, driver) = Manned(Ship);
        using var _ = sim;
        Hold(sim, driver, Ahead(v, 100_000), 15);
        sim.RunSeconds(0.3f);
        Assert.True(v.Route.Stopping && !HullDynamics.Idle(v));
        v.EngineRuns = false;
        Assert.True(HullDynamics.Idle(v));
    }

    /// <summary>
    /// A new order takes a hull that is still stopping.
    /// </summary>
    [Fact]
    public void AHullStillStoppingIsSteeredOnAtOnce()
    {
        var (sim, v, driver) = Manned(Ship);
        using var _ = sim;
        Hold(sim, driver, Ahead(v, 100_000), 15);
        sim.RunSeconds(0.3f);
        Assert.True(v.Route.Stopping && v.Input.Throttle < 0);
        Hold(sim, driver, Ahead(v, 100_000), 0.1f);
        Assert.True(v.Route is { Steering: true, Stopping: false } && v.Input.Throttle > 0);
    }

    /// <summary>
    /// The button held on a point that goes along with the vehicle, as under a camera that follows it: <paramref name="far"/> units off its body,
    /// <paramref name="degrees"/> to the left of the way it faces now.
    /// </summary>
    static void Along(SimWorld sim, Vehicle v, CharacterId driver, float degrees, float far, float seconds, Action? each = null)
    {
        float way = v.Yaw + degrees * MathF.PI / 180;
        for (float time = 0; time < seconds; time += sim.World.TickSeconds)
        {
            float off = way - v.Yaw;
            var half = v.Definition.Size / 2;
            float body = MathF.Min(half.X / MathF.Max(MathF.Abs(MathF.Sin(off)), 1e-3f), half.Z / MathF.Max(MathF.Abs(MathF.Cos(off)), 1e-3f));
            Hold(sim, driver, v.Position + new Vector3(MathF.Sin(way), 0, MathF.Cos(way)) * (body + far), sim.World.TickSeconds / 2, each);
        }
    }

    static float Turned(float from, float to) => MathF.Abs(MathF.IEEERemainder(to - from, MathF.Tau)) * 180 / MathF.PI;

    /// <summary>
    /// How far off its body the point is sets how fast it goes, ahead and backwards, and nothing more is had from beyond the point of full power.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Car, 40)]
    [InlineData(TestVehicles.Crawler, 40)]
    [InlineData(TestVehicles.Walker, 25)]
    [InlineData(TestVehicles.Boat, 40)]
    public void ItGoesAsFastAsThePointIsFar(string kind, float seconds)
    {
        float Settles(float degrees, float far)
        {
            var (sim, v, driver) = Manned(kind);
            using var _ = sim;
            // One backs to a point near behind it and goes on backing with it a little further.
            Along(sim, v, driver, degrees, 55, 1);
            Along(sim, v, driver, degrees, far, seconds);
            float most = degrees == 0 ? v.Makes : TopSpeeds.Astern(v.Definition);
            output.WriteLine($"{kind} {(degrees == 0 ? "ahead" : "backwards")}, the point {far / 10:0.0} m off: {v.Speed / 10:0.0} of {most / 10:0.0} m/s");
            Assert.Equal(degrees == 0 ? 1 : -1, MathF.Sign(v.Speed));
            return MathF.Abs(v.Speed) / most;
        }

        foreach (float degrees in (float[])[0, 180])
        {
            Assert.InRange(Settles(degrees, 55), 0.42f, 0.55f);
            // The boat's stern squats: it makes a little less than its figure backwards.
            Assert.InRange(Settles(degrees, 100), 0.85f, 1.1f);
        }

        Assert.InRange(Settles(0, 1000), 0.95f, 1.1f);
    }

    /// <summary>
    /// Asked for full power it gives all of it, whatever is ahead: it slows neither for a turn nor for the point itself, until that is nearer than
    /// the point of full power.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Car)]
    [InlineData(TestVehicles.Crawler)]
    [InlineData(TestVehicles.Bike)]
    [InlineData(TestVehicles.Walker)]
    [InlineData(TestVehicles.Boat)]
    public void AtFullPowerNothingSlowsIt(string kind)
    {
        var (sim, v, driver) = Manned(kind);
        using var _ = sim;
        void Pulls() => Assert.True(v.Input is { Throttle: 1, Brake: 0 }, $"{v.Input} at {v.Speed}");
        Along(sim, v, driver, 0, 600, 10);
        foreach (float degrees in (float[])[80, -120]) Along(sim, v, driver, degrees, 600, 3, Pulls);

        var goal = Ahead(v, 1500);
        for (int tick = 0; tick < 600 && Outside(v, goal) > 130; tick++) Hold(sim, driver, goal, sim.World.TickSeconds / 2, Pulls);
        Assert.True(Outside(v, goal) <= 130, $"still {Outside(v, goal)} off the point");
    }

    /// <summary>
    /// What turns on the spot stands and turns to a point aside before it sets off, and under way turns as it goes; anything else sets off at once.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Crawler, true)]
    [InlineData(TestVehicles.Walker, true)]
    [InlineData(Ship, true)]
    [InlineData(TestVehicles.Car, false)]
    [InlineData(Plain, false)]
    public void WhatTurnsOnTheSpotDoesSoFromAStandstillOnly(string kind, bool spot)
    {
        var (sim, v, driver) = Manned(kind);
        using var _ = sim;
        var from = v.Position;
        float yaw = v.Yaw, round = -1, time = 0, seconds = kind is Ship or Plain ? 120 : 20;
        Along(sim, v, driver, 100, 600, seconds, () =>
        {
            time += sim.World.TickSeconds;
            if (round < 0 && Turned(yaw, v.Yaw) > 60) round = Vector3.Distance(from, v.Position) / v.Definition.Size.Z;
        });
        output.WriteLine($"{kind}: {round:0.00} lengths from where it stood when it had turned, then at {v.Speed / 10:0.0} m/s");
        Assert.True(round >= 0, $"turned by {Turned(yaw, v.Yaw)}");
        Assert.Equal(spot, round < 0.3f);
        Assert.True(v.Speed > 0.3f * v.Makes, $"goes at {v.Speed}");
        if (kind is Ship or Plain) return;

        // Under way.
        float full = v.Speed, least = full;
        Along(sim, v, driver, 80, 600, 5, () => least = MathF.Min(least, v.Speed));
        Assert.True(least > 0.4f * full, $"slowed from {full} to {least}");
    }

    /// <summary>
    /// A hull never goes astern toward a point beside it, not even one it can only circle.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Boat)]
    [InlineData(Plain)]
    public void AHullGoesAheadToAPointBesideIt(string kind)
    {
        var (sim, v, driver) = Manned(kind);
        using var _ = sim;
        var size = v.Definition.Size;
        for (float time = 0; time < 20; time += 0.1f)
        {
            Hold(sim, driver, v.Position + Vector3.Transform(new Vector3(2.5f * size.X, 0, 0), v.Rotation), 0.1f);
            Assert.True(v.Input.Throttle >= 0 && !v.Route.Backing, $"{v.Input}");
        }

        Assert.True(v.Speed > 1, $"goes at {v.Speed}");
    }

    /// <summary>
    /// Beside it a hull with thrusters slides with all they give, however near its side the point is.
    /// </summary>
    [Fact]
    public void AHullSlidesAtFullPowerFromTheFirstMetreOn()
    {
        var (sim, v, driver) = Manned(Ship);
        using var _ = sim;
        foreach (float far in (float[])[15, 0.9f * HelmZones.Reach(v.Definition.Size)])
        foreach (int side in (int[])[1, -1])
        {
            Along(sim, v, driver, 90 * side, far, 5);
            Assert.Equal(Helm.Strafe, v.Route.Helm);
            Assert.Equal(side, v.Input.Side, 0.01f);
        }
    }

    /// <summary>
    /// With the point at its body it stops, from any speed.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Car)]
    [InlineData(TestVehicles.Walker)]
    [InlineData(TestVehicles.Boat)]
    public void WithThePointAtItsBodyItStops(string kind)
    {
        var (sim, v, driver) = Manned(kind);
        using var _ = sim;
        Along(sim, v, driver, 0, 600, 8);
        Assert.True(v.Speed > 30, $"goes at {v.Speed}");
        Along(sim, v, driver, 0, 5, 10);
        Assert.True(v.Route.Steering && v.GroundSpeed < 2, $"still goes at {v.GroundSpeed}");
    }
}
