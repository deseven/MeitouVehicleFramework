using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A walker on two legs: it stands on its feet and parks, walks to its goal upright at its pace, turns on the spot, catches a small shove with
/// a step, is thrown down by a hard one (Recover stands it up again) and stays in step through a save.
/// </summary>
public class WalkerTests
{
    const float Degree = MathF.PI / 180;

    static float Tilt(Vehicle v) => MathF.Acos(Math.Clamp(Vector3.Transform(Vector3.UnitY, v.Rotation).Y, -1, 1)) / Degree;

    static WalkerDefinition Legs => TestVehicles.WalkerDefinition.Walker!;

    /// <summary>
    /// How high its middle stands over the ground on its legs.
    /// </summary>
    static float Standing => Legs.HipHeight(Legs.Legs[0]) - Legs.Legs[0].Hip.Y;

    static (SimWorld Sim, Vehicle Walker) Ridden()
    {
        var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Walker);
        Assert.True(sim.Seat(id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);
        return (sim, sim.Get(id));
    }

    static void Shove(SimWorld sim, Vehicle v, Vector3 velocity) =>
        sim.Send(tick => new PlaceVehicle(v.Id, v.Position, v.Rotation) { Tick = tick, Velocity = velocity });

    static void AssertOnItsFeet(Vehicle v)
    {
        Assert.False(v.Walk!.Fallen);
        Assert.InRange(Tilt(v), 0, 1);
        Assert.All(v.Walk.Legs, leg => Assert.True(leg.Planted && MathF.Abs(leg.Foot.Y - SimWorld.Ground) < 0.5f, $"a foot at {leg.Foot}"));
        Assert.InRange(v.Position.Y - SimWorld.Ground, Standing - 1, Standing + 1);
    }

    [Fact]
    public void AWalkerWithNobodyOnItStandsOnItsFeetAndParks()
    {
        using var sim = new SimWorld();
        var walker = sim.Get(sim.Spawn(TestVehicles.Walker));

        sim.RunSeconds(5);

        AssertOnItsFeet(walker);
        Assert.True(walker.Held);
    }

    [Fact]
    public void ARiddenWalkerGoesUprightAtItsTopSpeedAndStopsAtItsGoal()
    {
        var (sim, walker) = Ridden();
        using var _ = sim;
        var goal = new Vector3(0, SimWorld.Ground, 1500);
        sim.Vehicles.DriveTo(walker.Id, goal);

        float fastest = 0, most = 0;
        for (int tick = 0; tick < 2400 && walker.Route.Goal is not null; tick++)
        {
            sim.Run(1);
            (fastest, most) = (MathF.Max(fastest, walker.Speed), MathF.Max(most, Tilt(walker)));
        }

        Assert.Null(walker.Route.Goal);
        sim.RunSeconds(6);
        Assert.True(Vector2.Distance(new Vector2(walker.Position.X, walker.Position.Z), new Vector2(goal.X, goal.Z)) < 40, $"stopped at {walker.Position}");
        Assert.True(fastest > 0.9f * walker.Definition.TopSpeed, $"walked at {fastest} at most, its top speed {walker.Definition.TopSpeed}");
        // It leans into its run and over a foot pushing off, on purpose, but nowhere near falling.
        Assert.True(most < 20, $"leaned {most} degrees");
        AssertOnItsFeet(walker);
        Assert.True(walker.Held);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.3f)]
    public void AFootIsAlwaysDownWalkingAndRunningBothAreUpOnlyWithAFlight(float flight)
    {
        // Strong enough to run as fast as its legs carry it.
        var fast = TestVehicles.WalkerDefinition with
        {
            Power = VehiclePower.Engine(3000000),
            Resistance = 1,
            Walker = TestVehicles.WalkerDefinition.Walker! with { Flight = flight },
        };
        using var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [TestVehicles.Walker] = fast });
        var id = sim.Spawn(TestVehicles.Walker);
        Assert.True(sim.Seat(id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);
        var walker = sim.Get(id);
        var legs = fast.Walker!;
        sim.Vehicles.DriveTo(walker.Id, new Vector3(0, SimWorld.Ground, 20000));

        bool flewSlow = false, flewFast = false;
        float fastest = 0;
        for (int tick = 0; tick < 900; tick++)
        {
            sim.Run(1);
            bool flying = walker.Walk!.Legs.All(leg => !leg.Planted);
            fastest = MathF.Max(fastest, walker.Speed);
            if (walker.Speed < 0.7f * legs.Pace) flewSlow |= flying;
            else if (walker.Speed > 0.95f * legs.Pace) flewFast |= flying;
        }

        Assert.True(fastest > 0.95f * legs.Pace, $"it ran at {fastest} of {legs.Pace}");
        Assert.False(flewSlow, "both feet up well under its pace");
        Assert.Equal(flight > 0, flewFast);
    }

    [Fact]
    public void ItsBodyNeverBouncesHarderThanGravityBringsItDown()
    {
        var (sim, walker) = Ridden();
        using var _ = sim;
        sim.Vehicles.DriveTo(walker.Id, new Vector3(0, SimWorld.Ground, 3000));

        // Its rise's change from tick to tick, smoothed over three: a body thrown up by its legs comes down no faster than it falls.
        float hardest = 0, fastest = 0, dt = sim.World.TickSeconds;
        var heights = new Queue<float>();
        for (int tick = 0; tick < 600; tick++)
        {
            sim.Run(1);
            heights.Enqueue(walker.Position.Y);
            fastest = MathF.Max(fastest, walker.Speed);
            if (heights.Count < 7) continue;

            float[] y = [.. heights];
            heights.Dequeue();
            hardest = MathF.Max(hardest, -(y[6] - 2 * y[3] + y[0]) / (9 * dt * dt));
        }

        Assert.True(fastest > 0.9f * walker.Definition.TopSpeed, "it never ran");
        Assert.True(hardest < 1.5f * VehiclePhysics.Gravity, $"its body was pulled down at {hardest / VehiclePhysics.Gravity} g");
    }

    [Fact]
    public void ItsOwnBouncingIsNoCrashForItsRiders()
    {
        var (sim, walker) = Ridden();
        using var _ = sim;
        sim.Vehicles.DriveTo(walker.Id, new Vector3(0, SimWorld.Ground, 3000));

        float most = 0, fastest = 0;
        for (int tick = 0; tick < 600; tick++)
        {
            sim.Run(1);
            (most, fastest) = (MathF.Max(most, walker.Crash.Last), MathF.Max(fastest, walker.Speed));
        }

        Assert.True(fastest > 0.9f * walker.Definition.TopSpeed, "it never ran");
        Assert.True(most < walker.Definition.Crashes.MinG, $"its gait jolted it {most} g");
        Assert.False(walker.Riders[0].IsNone, "its rider left it");
    }

    [Fact]
    public void AtItsTopSpeedItsSwingingFeetStayInReachLeaveAndLandAtRestAndItsBodyNeverJerks()
    {
        // Strong enough to run as fast as its legs carry it, its run its size's but its quickest step's time: one that no whole
        // number of physics steps makes, so a step ends past its time.
        var fast = TestVehicles.WalkerDefinition with
        {
            Power = VehiclePower.Engine(3000000),
            Resistance = 1,
            Walker = TestVehicles.WalkerDefinition.Walker! with { RunFrom = null, RunFull = null, RunSeconds = 0.31f },
        };
        using var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [TestVehicles.Walker] = fast });
        var id = sim.Spawn(TestVehicles.Walker);
        Assert.True(sim.Seat(id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);
        var walker = sim.Get(id);
        var legs = walker.Definition.Walker!;
        Assert.Equal(legs.Pace, walker.Definition.TopSpeed, 1);
        sim.Vehicles.DriveTo(walker.Id, new Vector3(0, SimWorld.Ground, 20000));

        float stretched = 0, jerk = 0, touch = 0, left = 0, before = walker.Position.Y;
        var feet = new LegView[legs.Legs.Count];
        for (int tick = 0; tick < 900; tick++)
        {
            sim.Run(1);
            float rise = (walker.Position.Y - before) / sim.World.TickSeconds;
            before = walker.Position.Y;
            bool running = walker.Speed >= 0.9f * walker.Definition.TopSpeed;
            for (int i = 0; i < legs.Legs.Count; i++)
            {
                // A foot as drawn, the tick it touches down or leaves the ground: how far it moved for how far the body did.
                var view = WalkerDynamics.View(legs.Legs[i], walker.Walk!.Legs[i]);
                float moved = Vector3.Distance(view.Foot, feet[i].Foot) / (walker.Speed * sim.World.TickSeconds);
                if (running && view.Planted && !feet[i].Planted) touch = MathF.Max(touch, moved);
                if (running && !view.Planted && feet[i].Planted) left = MathF.Max(left, moved);
                feet[i] = view;
            }

            if (!running) continue;

            jerk = MathF.Max(jerk, MathF.Abs(rise));
            for (int i = 0; i < legs.Legs.Count; i++)
            {
                if (!walker.Walk!.Legs[i].Swings) continue;
                var hip = walker.Position + Vector3.Transform(legs.Legs[i].Hip, walker.Rotation);
                var foot = walker.Walk.Legs[i];
                var toes = new Vector3(MathF.Sin(foot.Yaw), 0, MathF.Cos(foot.Yaw));
                var ankle = foot.Foot + foot.Normal * legs.Legs[i].Ankle - toes * legs.Legs[i].SoleAhead;
                stretched = MathF.Max(stretched, Vector3.Distance(hip, ankle) / legs.Reach(legs.Legs[i]));
            }
        }

        Assert.False(walker.Walk!.Fallen || walker.Walk.Toppling, "it fell");
        Assert.True(stretched > 0, "it never ran");
        Assert.True(stretched < 1.05f, $"a swinging foot was {stretched} of its leg from its hip");
        Assert.True(jerk < 150, $"its body rose or sank at {jerk} units a second");
        // Down nearly at rest; off the ground it is drawn along sooner, or it would trail past its leg's length.
        Assert.True(touch < 0.5f, $"a foot touched down moving {touch} of the body's way in that tick");
        Assert.True(left < 0.9f, $"a foot left the ground moving {left} of the body's way in that tick");
    }

    [Fact]
    public void WalkingAWindingWayItsBodyNeverSinksFarUnderItsHeight()
    {
        // A big walker with its gait its size's: turning as it set a foot down, it sank for a step.
        var leg = new LegDefinition(new Vector3(11, -16, -1)) { Thigh = 24, Shin = 26, Ankle = 4, Sole = new Vector2(11, 20), SoleAhead = 3 };
        var big = TestVehicles.WalkerDefinition with
        {
            Size = new Vector3(36, 24, 30),
            Mass = 18500,
            CentreOfMass = new Vector3(0, -6, 0),
            Power = VehiclePower.Engine(700000),
            Resistance = 4.7f,
            Walker = new WalkerDefinition { Legs = [leg with { Group = 0 }, leg with { Hip = leg.Hip with { X = -11 }, Group = 1 }], Stand = 0.8f, StepHeight = 8 },
        };
        using var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [TestVehicles.Walker] = big });
        var id = sim.Spawn(TestVehicles.Walker);
        Assert.True(sim.Seat(id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);
        var walker = sim.Get(id);
        float standing = walker.Position.Y - SimWorld.Ground;
        Vector3[] goals = [new(0, 0, 400), new(300, 0, 900), new(-200, 0, 1300), new(-600, 0, 600), new(0, 0, 3000)];
        int goal = 0;
        sim.Vehicles.DriveTo(walker.Id, goals[0] with { Y = SimWorld.Ground });

        float lowest = float.MaxValue;
        for (int tick = 0; tick < 3000; tick++)
        {
            sim.Run(1);
            if (goal < goals.Length - 1 && Vector2.Distance(new(walker.Position.X, walker.Position.Z), new(goals[goal].X, goals[goal].Z)) < 60)
                sim.Vehicles.DriveTo(walker.Id, goals[++goal] with { Y = SimWorld.Ground });
            lowest = MathF.Min(lowest, walker.Position.Y - SimWorld.Ground);
        }

        Assert.True(goal > 2, "it never got round its way");
        // Its run's crouch and the give of its legs, no more.
        Assert.True(lowest > 0.85f * standing, $"its body sank to {lowest} over the ground (standing: {standing})");
    }

    /// <summary>
    /// The big walker's body on four legs: splayed round it with knees out and up, stepping one at a time, or under it as a
    /// beast's, the diagonal pairs stepping together.
    /// </summary>
    internal static VehicleDefinition FourLegged(bool splayed)
    {
        LegDefinition[] legs = new LegDefinition[4];
        // Left hind, left fore, right hind, right fore: each foot follows the one behind it, then the other side.
        (float X, float Z)[] corners = [(-1, -1), (-1, 1), (1, -1), (1, 1)];
        for (int i = 0; i < 4; i++)
        {
            var (x, z) = corners[i];
            legs[i] = splayed
                ? new LegDefinition(new Vector3(13 * x, -10, 11 * z))
                {
                    Thigh = 24, Shin = 30, Ankle = 3, Sole = new Vector2(9, 9), Group = i, Knee = KneeBend.Outward,
                    Splay = new Vector2(18 * x, 12 * z), Toes = MathF.Atan2(18 * x, 12 * z),
                }
                : new LegDefinition(new Vector3(10 * x, -14, 12 * z))
                {
                    Thigh = 22, Shin = 24, Ankle = 4, Sole = new Vector2(9, 12), SoleAhead = 2, Group = x * z > 0 ? 0 : 1,
                    Knee = z > 0 ? KneeBend.Forward : KneeBend.Backward,
                };
        }

        return TestVehicles.WalkerDefinition with
        {
            Size = new Vector3(36, 24, 30),
            Mass = 18500,
            CentreOfMass = new Vector3(0, -6, 0),
            Power = VehiclePower.Engine(700000),
            Resistance = 4.7f,
            Walker = new WalkerDefinition { Legs = legs, Stand = splayed ? 0.75f : 0.85f, StepHeight = 7, Lean = 0.3f },
        };
    }

    /// <summary>
    /// One leg's bad footing costs a walker on four legs or more nothing (decided by the user), a leg on its middle line included: it holds
    /// neither side up, so its trip leaves no side without a foot.
    /// </summary>
    [Fact]
    public void ALegOnTheMiddleLineTripsAsAnyOtherDoes()
    {
        var four = FourLegged(splayed: true);
        var legs = four.Walker!.Legs;
        var tail = legs[0] with { Hip = new Vector3(0, -10, -13), Splay = new Vector2(0, -20), Toes = MathF.PI, Group = 4 };
        var definition = four with { Walker = four.Walker! with { Legs = [.. legs, tail] } };
        Assert.Null(definition.Problem());
        using var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [TestVehicles.Walker] = definition });
        var walker = sim.Get(sim.Spawn(TestVehicles.Walker));
        Assert.True(sim.Seat(walker.Id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);
        sim.Vehicles.DriveTo(walker.Id, new Vector3(0, SimWorld.Ground, 3000));

        int trips = 0;
        for (int tick = 0; tick < 600; tick++)
        {
            sim.Run(1);
            Assert.False(walker.Walk!.Toppling, $"it fell at tick {tick} after {trips} trips");
            ref var leg = ref walker.Walk.Legs[4];
            if (tick < 150 || tick % 60 != 0 || !leg.Swings) continue;

            leg.Blocked = true;   // something stood in the stepping foot's way
            trips++;
        }

        Assert.True(trips > 0, "it never tripped");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWalkerOnFourLegsStandsWalksAndTurnsOnThem(bool splayed)
    {
        var definition = FourLegged(splayed);
        Assert.Null(definition.Problem());
        using var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [TestVehicles.Walker] = definition });
        var id = sim.Spawn(TestVehicles.Walker);
        Assert.True(sim.Seat(id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);
        var walker = sim.Get(id);
        var legs = definition.Walker!;
        float standing = walker.Position.Y - SimWorld.Ground;
        Assert.InRange(standing, legs.HipHeight(legs.Legs[0]) - legs.Legs[0].Hip.Y - 1, legs.HipHeight(legs.Legs[0]) - legs.Legs[0].Hip.Y + 1);
        for (int i = 0; i < 4; i++)
        {
            var from = Vector3.Transform(walker.Walk!.Legs[i].Foot - walker.Position, Quaternion.Conjugate(walker.Rotation));
            var stood = WalkerDynamics.Stood(legs, legs.Legs[i]);
            Assert.True(Vector2.Distance(new(from.X, from.Z), new(stood.X, stood.Z)) < 1.5f, $"foot {i} stands at {from}, not {stood}");
        }

        Vector3[] goals = [new(0, 0, 1200), new(600, 0, 1800), new(-300, 0, 2400), new(0, 0, 6000)];
        int goal = 0, least = 4;
        float lowest = float.MaxValue, fastest = 0, tilted = 0;
        sim.Vehicles.DriveTo(walker.Id, goals[0] with { Y = SimWorld.Ground });
        for (int tick = 0; tick < 2400; tick++)
        {
            sim.Run(1);
            if (goal < goals.Length - 1 && Vector2.Distance(new(walker.Position.X, walker.Position.Z), new(goals[goal].X, goals[goal].Z)) < 60)
                sim.Vehicles.DriveTo(walker.Id, goals[++goal] with { Y = SimWorld.Ground });
            lowest = MathF.Min(lowest, walker.Position.Y - SimWorld.Ground);
            fastest = MathF.Max(fastest, walker.Walk!.Speed);
            tilted = MathF.Max(tilted, Tilt(walker));
            least = Math.Min(least, walker.Walk.Legs.Count(l => l.Planted));
            Assert.False(walker.Walk.Toppling, $"it lost its balance at tick {tick}");
            for (int i = 0; i < 4; i++)
            {
                var leg = walker.Walk.Legs[i];
                float far = Vector3.Distance(walker.Position + Vector3.Transform(legs.Legs[i].Hip, walker.Rotation), leg.Foot + leg.Normal * legs.Legs[i].Ankle);
                Assert.True(far < 1.08f * legs.Reach(legs.Legs[i]), $"leg {i} stretched to {far} at tick {tick}");
            }

            // No foot is put down into another that stands: a hind foot coming up to the fore one of its side goes beside it.
            for (int i = 0; i < 4; i++)
                for (int k = i + 1; k < 4; k++)
                {
                    var (a, b) = (walker.Walk.Legs[i], walker.Walk.Legs[k]);
                    if (!a.Planted || !b.Planted) continue;

                    float apart = Vector2.Distance(new(a.Foot.X, a.Foot.Z), new(b.Foot.X, b.Foot.Z));
                    Assert.True(apart > 0.95f * MathF.Min(legs.Legs[i].Sole.X, legs.Legs[i].Sole.Y), $"feet {i} and {k} stand {apart} apart at tick {tick}");
                }
        }

        Assert.True(goal >= 2, $"it never got round its way (goal {goal})");
        Assert.True(lowest > 0.85f * standing, $"its body sank to {lowest} over the ground (standing: {standing})");
        Assert.True(tilted < 12, $"it tilted {tilted} degrees");
        Assert.True(fastest > 0.8f * MathF.Min(legs.Pace, definition.TopSpeed), $"it got to {fastest} of {legs.Pace} / {definition.TopSpeed}");
        // One at a time, two feet stand at the least (three but as one's step runs into the next's).
        Assert.True(least >= (splayed ? 2 : 0), $"only {least} feet stood");
    }

    [Fact]
    public void AWalkerTurnsOnTheSpotToAGoalBehindIt()
    {
        var (sim, walker) = Ridden();
        using var _ = sim;
        var start = walker.Position;
        sim.Vehicles.DriveTo(walker.Id, new Vector3(0, SimWorld.Ground, -300));

        for (int tick = 0; tick < 300 && MathF.Abs(MathF.Abs(walker.Yaw) - MathF.PI) > 20 * Degree; tick++) sim.Run(1);

        Assert.True(MathF.Abs(MathF.Abs(walker.Yaw) - MathF.PI) <= 20 * Degree, $"faces {walker.Yaw}");
        Assert.True(Vector3.Distance(start, walker.Position) < 30, $"went from {start} to {walker.Position} turning");
        Assert.False(walker.Walk!.Fallen);
    }

    [Fact]
    public void ASmallShoveIsCaughtByAStep()
    {
        var (sim, walker) = Ridden();
        using var _ = sim;
        var start = walker.Position;

        Shove(sim, walker, new Vector3(30, 0, 0));
        sim.RunSeconds(8);

        AssertOnItsFeet(walker);
        Assert.True(walker.Position.X - start.X > 10, "the shove did not move it");
    }

    [Fact]
    public void AShoveCostsItBalanceThatComesBackWhileItStands()
    {
        var (sim, walker) = Ridden();
        using var _ = sim;

        Shove(sim, walker, new Vector3(40, 0, 0));
        sim.RunSeconds(0.2f);
        float knocked = walker.Walk!.Balance;
        Assert.InRange(knocked, 0.4f, 0.99f);

        sim.RunSeconds(1);
        Assert.InRange(walker.Walk.Balance, 0.01f, knocked - 0.2f);

        sim.RunSeconds(6);
        Assert.Equal(0, walker.Walk.Balance);
        AssertOnItsFeet(walker);
    }

    [Fact]
    public void AFallenWalkerWithItsDriverAboardGetsUpByItselfAndWithoutOneLies()
    {
        var rising = TestVehicles.WalkerDefinition with { Walker = TestVehicles.WalkerDefinition.Walker! with { RiseSeconds = 3 } };
        using var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [TestVehicles.Walker] = rising });
        var ridden = sim.Get(sim.Spawn(TestVehicles.Walker));
        var empty = sim.Get(sim.Spawn(TestVehicles.Walker, 300, 0));
        Assert.True(sim.Seat(ridden.Id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);

        Shove(sim, ridden, new Vector3(80, 0, 0));
        Shove(sim, empty, new Vector3(80, 0, 0));
        bool fell = false;
        for (int tick = 0; tick < 600; tick++)
        {
            sim.Run(1);
            fell |= ridden.Walk!.Fallen;
        }

        Assert.True(fell, "the shove did not throw it down");
        AssertOnItsFeet(ridden);
        Assert.False(ridden.Driver.IsNone, "its driver got out while it lay");
        Assert.True(empty.Walk!.Fallen, "one with nobody aboard got up");
    }

    [Fact]
    public void AHardShoveThrowsItDownAndRecoverStandsItUp()
    {
        var (sim, walker) = Ridden();
        using var _ = sim;

        Shove(sim, walker, new Vector3(80, 0, 0));
        sim.RunSeconds(6);

        Assert.True(walker.Walk!.Fallen);
        Assert.True(VehicleSystem.Recoverable(sim.World, walker));

        sim.Send(tick => new RecoverVehicle(walker.Id) { Tick = tick });
        sim.RunSeconds(5);

        AssertOnItsFeet(walker);
        Assert.False(VehicleSystem.Recoverable(sim.World, walker));
    }

    [Fact]
    public void AWalkerPutDownTiltedOverTheGroundLandsOnItsFeet()
    {
        using var sim = new SimWorld();
        var walker = sim.Get(sim.Spawn(TestVehicles.Walker));
        sim.RunSeconds(2);

        sim.Send(tick => new PlaceVehicle(walker.Id, walker.Position + new Vector3(0, 10, 0),
            walker.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 30 * Degree)) { Tick = tick });
        sim.RunSeconds(6);

        AssertOnItsFeet(walker);
    }

    /// <summary>
    /// A walker running, then struck from behind harder than it stands.
    /// </summary>
    [Fact]
    public void AWalkerThatCollapsedGetsUpFromItsBelly()
    {
        var four = FourLegged(splayed: true);
        var definition = four with { Walker = four.Walker! with { Collapses = true, RiseSeconds = 3 } };
        using var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [TestVehicles.Walker] = definition });
        var id = sim.Spawn(TestVehicles.Walker);
        Assert.True(sim.Seat(id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);
        var walker = sim.Get(id);
        float standing = walker.Position.Y - SimWorld.Ground;
        sim.Send(tick => new ShoveVehicle(walker.Id, new Vector3(120, 0, 0)) { Tick = tick });
        bool fell = false;
        for (int tick = 0; tick < 600; tick++)
        {
            sim.Run(1);
            fell |= walker.Walk!.Fallen;
        }

        Assert.True(fell, "the shove did not bring it down");
        Assert.False(walker.Walk!.Fallen, "it still lies");
        Assert.True(walker.Walk.Legs.All(l => l.Planted));
        Assert.InRange(walker.Position.Y - SimWorld.Ground, 0.9f * standing, 1.1f * standing);
    }

    [Fact]
    public void AWalkerThatCollapsesComesDownOnItsBodyBetweenItsFeet()
    {
        var four = FourLegged(splayed: true);
        var definition = four with { Walker = four.Walker! with { Collapses = true, RiseSeconds = 0 } };
        using var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [TestVehicles.Walker] = definition });
        var id = sim.Spawn(TestVehicles.Walker);
        Assert.True(sim.Seat(id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);
        var walker = sim.Get(id);
        float standing = walker.Position.Y - SimWorld.Ground;
        sim.Vehicles.DriveTo(walker.Id, new Vector3(0, SimWorld.Ground, 5000));
        sim.RunSeconds(4);
        sim.Send(tick => new ShoveVehicle(walker.Id, new Vector3(120, 0, 0)) { Tick = tick });
        float tilted = 0;
        for (int tick = 0; tick < 150; tick++)
        {
            sim.Run(1);
            tilted = MathF.Max(tilted, Tilt(walker));
        }

        Assert.True(walker.Walk!.Fallen, "it is not down");
        Assert.True(tilted < 25, $"it tilted {tilted} degrees on its way down");
        Assert.InRange(Tilt(walker), 0, 8);
        // On its body: its main box's bottom on the ground.
        Assert.InRange(walker.Position.Y - SimWorld.Ground, definition.Size.Y / 2 - 1, definition.Size.Y / 2 + 2);
        Assert.True(walker.Position.Y - SimWorld.Ground < 0.6f * standing);
        Assert.True(walker.Speed < 1, $"it still moves at {walker.Speed}");
        var legs = definition.Walker!;
        for (int i = 0; i < 4; i++)
        {
            var leg = walker.Walk.Legs[i];
            Assert.True(leg.Foot.Y > SimWorld.Ground - 0.5f, $"foot {i} at {leg.Foot}");
            float far = Vector3.Distance(walker.Position + Vector3.Transform(legs.Legs[i].Hip, walker.Rotation), leg.Foot);
            Assert.True(far < 1.1f * legs.Reach(legs.Legs[i]) + legs.Legs[i].Ankle, $"leg {i} reaches {far}");
        }
    }

    static (SimWorld Sim, Vehicle Walker) Tripped()
    {
        var (sim, walker) = Ridden();
        sim.Vehicles.DriveTo(walker.Id, new Vector3(0, SimWorld.Ground, 5000));
        sim.RunSeconds(4);
        Assert.True(walker.Speed > 30, $"it ran at {walker.Speed}");
        sim.Send(tick => new ShoveVehicle(walker.Id, new Vector3(0, 0, 80)) { Tick = tick });
        sim.Run(2);
        return (sim, walker);
    }

    [Fact]
    public void ATrippedRunnerFallsItsLegsGoLooseAndComeToRestOnTheGroundWithinItsReach()
    {
        var (sim, walker) = Tripped();
        using var _ = sim;

        sim.RunSeconds(0.3f);
        Assert.True(walker.Walk!.Toppling || walker.Walk.Fallen, "it did not start to fall");
        sim.RunSeconds(12);

        var walk = walker.Walk;
        Assert.True(walk.Fallen && walk.Settled, "it is not down and at rest");
        Assert.True(walker.Held, "it never came to rest");
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            var (leg, state) = (Legs.Legs[i], walk.Legs[i]);
            var hip = walker.Position + Vector3.Transform(leg.Hip, walker.Rotation);
            Assert.False(state.Planted || state.Swings);
            Assert.True(state.Foot.Y > SimWorld.Ground - 0.5f, $"a foot under the ground at {state.Foot}");
            Assert.True(Vector3.Distance(hip, state.Foot) <= Legs.Reach(leg) + leg.Ankle + 0.5f, $"a foot {Vector3.Distance(hip, state.Foot)} from its hip");
            // Its knee, drawn the way the simulation bends it, is out of the ground.
            var pose = global::VehicleFramework.Display.LegDrawing.Of(leg, WalkerDynamics.View(leg, state), walker.Position, walker.Rotation);
            Assert.True(pose.Knee.Y > SimWorld.Ground - 0.5f, $"a knee under the ground at {pose.Knee}");
        }
    }

    [Fact]
    public void AFallingWalkersLegsHangOnItsHipsAndTurnOnlyALittleAtHipAndKnee()
    {
        var (sim, walker) = Tripped();
        using var _ = sim;
        sim.RunSeconds(0.3f);
        Assert.True(walker.Walk!.Toppling || walker.Walk.Fallen, "it did not start to fall");
        for (int tick = 0; tick < 240 && !walker.Held; tick++)
        {
            sim.Run(1);
            for (int i = 0; i < walker.Walk.Legs.Length; i++)
            {
                var (leg, state) = (Legs.Legs[i], walker.Walk.Legs[i]);
                Assert.True(state.Jointed, "a leg is no body");
                var hip = walker.Position + Vector3.Transform(leg.Hip, walker.Rotation);
                var top = state.Upper.Position + Vector3.Transform(new Vector3(0, leg.Thigh / 2, 0), state.Upper.Orientation);
                Assert.True(Vector3.Distance(hip, top) < 1.5f, $"tick {tick}: thigh {i} is {Vector3.Distance(hip, top)} off its hip");
                var knee = state.Upper.Position - Vector3.Transform(new Vector3(0, leg.Thigh / 2, 0), state.Upper.Orientation);
                var shin = state.Lower.Position + Vector3.Transform(new Vector3(0, leg.Shin / 2, 0), state.Lower.Orientation);
                Assert.True(Vector3.Distance(knee, shin) < 1.5f, $"tick {tick}: shin {i} is {Vector3.Distance(knee, shin)} off its knee");
                // The knee's bend, from straight toward the side it is built to bend to: never past straight, near where it locked.
                var down = Vector3.Transform(Vector3.Transform(-Vector3.UnitY, state.Lower.Orientation), Quaternion.Conjugate(state.Upper.Orientation));
                float bent = MathF.Atan2(-down.Z, -down.Y);
                Assert.True(bent > -0.05f, $"tick {tick}: knee {i} is bent {bent} past straight");
                Assert.True(MathF.Abs(bent - state.Lock.Y) < 0.5f, $"tick {tick}: knee {i} turned {bent - state.Lock.Y}");
                // Drawn as it is.
                var pose = global::VehicleFramework.Display.LegDrawing.Of(leg, WalkerDynamics.View(leg, state), walker.Position, walker.Rotation);
                Assert.True(Vector3.Distance(pose.Knee, knee) < 3, $"tick {tick}: knee {i} is drawn {Vector3.Distance(pose.Knee, knee)} off");
            }
        }
    }

    [Fact]
    public void AFallSavedHalfwayGoesOnAsItWouldHave()
    {
        var (before, walker) = Tripped();
        using var _ = before;
        before.RunSeconds(0.5f);
        Assert.True(walker.Walk!.Toppling || walker.Walk.Fallen);
        byte[] save = before.Save();

        using var one = new SimWorld(save: save);
        using var two = new SimWorld(save: save);
        Assert.Equal(walker.Walk.Legs, Assert.Single(one.Vehicles.All).Walk!.Legs);
        for (int tick = 0; tick < 150; tick++)
        {
            one.Run(1);
            two.Run(1);
            Assert.True(one.Hash() == two.Hash(), $"the loaded worlds parted at tick {tick}");
        }

        Assert.True(Assert.Single(one.Vehicles.All).Walk!.Fallen);
    }

    [Fact]
    public void AWalkerSavedMidStepIsLoadedMidStepAndTwoWorldsLoadedFromItStayInStep()
    {
        var (before, walker) = Ridden();
        using var _ = before;
        Shove(before, walker, new Vector3(30, 0, 0));
        before.RunSeconds(0.4f);
        Assert.Contains(walker.Walk!.Legs, leg => leg.Swings);
        byte[] save = before.Save();

        using var one = new SimWorld(save: save);
        using var two = new SimWorld(save: save);
        var loaded = Assert.Single(one.Vehicles.All).Walk!;
        Assert.Equal((walker.Walk.Swinging, walker.Walk.Phase, walker.Walk.Next, walker.Walk.Fallen), (loaded.Swinging, loaded.Phase, loaded.Next, loaded.Fallen));
        Assert.Equal(walker.Walk.Legs, loaded.Legs);
        for (int tick = 0; tick < 150; tick++)
        {
            one.Run(1);
            two.Run(1);
            Assert.True(one.Hash() == two.Hash(), $"the loaded worlds parted at tick {tick}");
        }
    }

    /// <summary>
    /// A walker under way and another vehicle of <paramref name="mass"/>, too high to step over, put down across its right leg's path, 5 m ahead of it.
    /// </summary>
    static (SimWorld Sim, Vehicle Walker, Vehicle Other) Meeting(float mass)
    {
        const float Tall = 24;
        var cart = TestVehicles.CartDefinition;
        var definitions = new Dictionary<string, VehicleDefinition>
        {
            [TestVehicles.Walker] = TestVehicles.WalkerDefinition,
            [TestVehicles.Cart] = cart with
            {
                Mass = mass, Size = cart.Size with { Y = Tall },
                Wheels = [.. cart.Wheels.Select(w => w with { Mount = w.Mount with { Y = w.Mount.Y - (Tall - cart.Size.Y) / 2 } })],
            },
        };
        var sim = new SimWorld(definitions: definitions);
        var id = sim.Spawn(TestVehicles.Walker);
        Assert.True(sim.Seat(id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);
        var walker = sim.Get(id);
        sim.Vehicles.DriveTo(walker.Id, new Vector3(0, SimWorld.Ground, 3000));
        sim.RunSeconds(3);
        AssertUnderWay(walker);
        var other = sim.Get(sim.Spawn(TestVehicles.Cart, 10, walker.Position.Z + 50, MathF.PI / 2));
        return (sim, walker, other);

        static void AssertUnderWay(Vehicle v) => Assert.True(v.Speed > 10 && !v.Walk!.Fallen, $"it went at {v.Speed}");
    }

    [Fact]
    public void ItsLegKicksALightVehicleOutOfItsWayAndItWalksOn()
    {
        var (sim, walker, cart) = Meeting(TestVehicles.CarMass);
        using var _ = sim;
        var start = cart.Position;
        float health = cart.Damage, most = 0;

        for (int tick = 0; tick < 150; tick++)
        {
            sim.Run(1);
            most = MathF.Max(most, walker.Walk!.Balance);
        }

        Assert.False(walker.Walk!.Fallen, "a cart knocked it down");
        Assert.True(walker.Position.Z > start.Z + 50, $"it stopped at {walker.Position.Z}, the cart stood at {start.Z}");
        Assert.True(Vector3.Distance(cart.Position, start) > 10, $"the cart stayed at {cart.Position}");
        Assert.True(most < 0.5f, $"a cart cost it {most} of its balance");
        Assert.True(cart.Damage >= health);
    }

    [Fact]
    public void AHeavyVehicleInItsLegsWayTripsItAndHardlyMoves()
    {
        var (sim, walker, block) = Meeting(200000);
        using var _ = sim;
        var start = block.Position;
        float most = 0;

        for (int tick = 0; tick < 150; tick++)
        {
            sim.Run(1);
            most = MathF.Max(most, walker.Walk!.Balance);
        }

        Assert.True(walker.Walk!.Fallen || most > 0.3f, $"it lost only {most} of its balance");
        Assert.True(Vector3.Distance(block.Position, start) < 20, $"it was thrown to {block.Position} from {start}");
        Assert.True(walker.Position.Z < start.Z + 60, $"it went on through it to {walker.Position.Z}, the block stood at {start.Z}");
    }

    [Fact]
    public void WalkingOverCarsCrushesThemAndNeverThrowsItIntoTheAir()
    {
        // Rows of them, each met a little later in its step: which of them a foot lands on is chance.
        int crushed = 0;
        foreach (float further in (float[])[0, 8, 16, 24])
        {
            var (sim, walker) = Ridden();
            using var _ = sim;
            sim.Vehicles.DriveTo(walker.Id, new Vector3(0, SimWorld.Ground, 3000));
            sim.RunSeconds(3);
            var cars = Enumerable.Range(0, 5)
                .Select(k => sim.Get(sim.Spawn(TestVehicles.Car, k % 2 == 0 ? 10 : -10, walker.Position.Z + 60 + further + 50 * k, MathF.PI / 2))).ToList();

            float highest = 0, before = 0;
            for (int tick = 0; tick < 150; tick++)
            {
                sim.Run(1);
                highest = MathF.Max(highest, walker.Position.Y - SimWorld.Ground);
                // A foot put down on a car can lift it within one tick: thrown, it goes on as fast.
                float speed = walker.Velocity.Length();
                Assert.True(MathF.Min(speed, before) < 150, $"it was thrown at {walker.Velocity} at tick {tick}");
                before = speed;
            }

            Assert.True(highest < Standing + 15, $"it rose to {highest}, standing at {Standing}");
            crushed += cars.Count(c => c.Destroyed);
        }

        Assert.True(crushed > 0, "not one of the cars was crushed");
    }

    [Fact]
    public void TwoWorldsWalkingTheSameWayStayInStep()
    {
        var (one, first) = Ridden();
        var (two, second) = Ridden();
        using var _ = one;
        using var __ = two;
        var goal = new Vector3(200, SimWorld.Ground, 300);
        one.Vehicles.DriveTo(first.Id, goal);
        two.Vehicles.DriveTo(second.Id, goal);

        for (int tick = 0; tick < 300; tick++)
        {
            one.Run(1);
            two.Run(1);
            Assert.True(one.Hash() == two.Hash(), $"the worlds parted at tick {tick}");
        }
    }
}
