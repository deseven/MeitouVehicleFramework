using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Walkers running on two legs and on four: the body flies from step to step as a thrown one does, body and feet go their way without a leap as they
/// set off, run and stop, they keep their feet on slopes down, on rough ground, over steps and off low edges, and fly off high ones.
/// </summary>
public class WalkerRunTests
{
    /// <summary>
    /// Fast legs under a strong engine, that leave the ground between their steps for as long as is natural at their size; four stand far enough
    /// apart for a runner's stride.
    /// </summary>
    static VehicleDefinition Runner(bool four, float pace = 150)
    {
        var made = TestVehicles.WalkerDefinition;
        if (four)
        {
            made = WalkerTests.FourLegged(splayed: false);
            made = made with { Size = made.Size with { Z = 70 }, Walker = made.Walker! with { Legs = [.. made.Walker.Legs.Select(l => l with { Hip = l.Hip with { Z = 2.5f * l.Hip.Z } })] } };
        }

        var legs = made.Walker! with { RunFrom = null, RunFull = null, Flight = 0.5f };
        return made with { Power = VehiclePower.Engine(3000000), Resistance = 1, Braking = 60, Walker = legs.Paced(pace) };
    }

    static (SimWorld Sim, Vehicle Walker) Ridden(bool four, Func<float, float, float>? shape = null, float tick = 1f / 30, float pace = 150)
    {
        var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [TestVehicles.Walker] = Runner(four, pace) }, shape: shape, tick: tick);
        var id = sim.Spawn(TestVehicles.Walker);
        Assert.True(sim.Seat(id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);
        return (sim, sim.Get(id));
    }

    /// <summary>
    /// One tick of going straight ahead at up to <paramref name="speed"/> (units per second; 0: it stops).
    /// </summary>
    static void Go(SimWorld sim, Vehicle walker, float speed = 1000)
    {
        var to = walker.Position + Vector3.UnitZ * (speed > 0 ? 20000 : 0.01f);
        sim.InTick(_ => walker.Route.Steer(to, new TacticalSteer(speed, false)));
        Assert.False(walker.Walk!.Toppling || walker.Walk.Fallen, $"it fell at {walker.Position}");
    }

    static bool Up(Vehicle walker) => walker.Walk!.Legs.All(leg => !leg.Planted);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ItFliesFromStepToStepAsAThrownBodyAndGivesOnTheLegsItLandsOn(bool four)
    {
        // It is up for a few hundredths of a second: ticks as short as the physics' steps.
        var (sim, walker) = Ridden(four, tick: 1f / 60);
        using var _ = sim;
        for (int tick = 0; tick < 600; tick++) Go(sim, walker);
        Assert.True(walker.Speed > 0.9f * walker.Definition.TopSpeed, $"it ran at {walker.Speed} of {walker.Definition.TopSpeed}");

        var ticks = new List<(float Height, float Lift, bool Up)>();
        for (int tick = 0; tick < 300; tick++)
        {
            Go(sim, walker);
            ticks.Add((walker.Position.Y, walker.Velocity.Y, Up(walker)));
        }

        // What pulls it down (g) over the ticks it begins and ends with all its feet up, and with one down.
        float gravity = sim.World.TickSeconds * VehiclePhysics.Gravity;
        List<float> flying = [], standing = [];
        for (int k = 1; k < ticks.Count; k++)
            if (ticks[k - 1].Up == ticks[k].Up) (ticks[k].Up ? flying : standing).Add((ticks[k].Lift - ticks[k - 1].Lift) / gravity);

        Assert.True(flying.Count > 5, $"all its feet were up in {flying.Count} ticks");
        Assert.True(standing.Count > 50, $"it stood in {standing.Count} ticks");
        Assert.All(flying, pull => Assert.InRange(pull, -1.1f, -0.9f));
        Assert.True(standing.Average() > 0.1f, $"its legs pushed it up at {standing.Average()} g");
        Assert.True(ticks.Where(t => t.Up).Average(t => t.Height) > ticks.Where(t => !t.Up).Average(t => t.Height), "it was higher over the feet it stood on");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SettingOffRunningAndStoppingNeitherItsBodyNorAFootLeaps(bool four)
    {
        var (sim, walker) = Ridden(four);
        using var _ = sim;
        int legs = walker.Walk!.Legs.Length;
        Vector3 at = walker.Position, going = default;
        Vector3[] feet = new Vector3[legs], went = new Vector3[legs];
        int[] air = new int[legs];
        float body = 0, foot = 0, fastest = 0;
        for (int tick = 0; tick < 450; tick++)
        {
            Go(sim, walker, tick < 270 ? 1000 : 0);
            fastest = MathF.Max(fastest, walker.Speed);
            var way = walker.Position - at;
            if (tick > 1) body = MathF.Max(body, Vector3.Distance(way, going));
            (at, going) = (walker.Position, way);
            for (int i = 0; i < legs; i++)
            {
                var leg = walker.Walk.Legs[i];
                // From its body, how its way changed since the last tick, once it is under way.
                var from = leg.Foot - walker.Position;
                air[i] = leg.Swings ? air[i] + 1 : 0;
                if (air[i] > 2) foot = MathF.Max(foot, Vector3.Distance(from - feet[i], went[i]));
                (feet[i], went[i]) = (from, from - feet[i]);
            }
        }

        Assert.True(fastest > 0.9f * walker.Definition.TopSpeed, $"it ran at {fastest}");
        Assert.True(walker.Speed < 5, "it did not stop");
        Assert.True(body < 1, $"its body's way changed by {body} units in a tick");
        Assert.True(foot < 8, $"a foot's way changed by {foot} units in a tick");
    }

    [Theory]
    [InlineData(false, 15f)]
    [InlineData(false, 25f)]
    [InlineData(true, 15f)]
    [InlineData(true, 30f)]
    public void ComingToASlopeDownAtFullSpeedItKeepsItsFeet(bool four, float degrees)
    {
        const float Edge = 500;
        float grade = MathF.Tan(degrees * MathF.PI / 180);
        var (sim, walker) = Ridden(four, (_, z) => -grade * Math.Clamp(z - Edge, 0, 600));
        using var _ = sim;

        float fastest = 0;
        for (int tick = 0; tick < 1200 && walker.Position.Z < Edge + 300; tick++)
        {
            Go(sim, walker);
            if (walker.Position.Z < Edge) fastest = MathF.Max(fastest, walker.Speed);
        }

        Assert.True(fastest > 0.8f * walker.Definition.TopSpeed, $"it came at {fastest}");
        Assert.True(walker.Position.Z >= Edge + 300, $"it only got to {walker.Position}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RunningOverRoughGroundItStaysUpAndNoLegIsLeftHanging(bool four)
    {
        var (sim, walker) = Ridden(four, (x, z) => 5 * MathF.Sin(x / 23) * MathF.Cos(z / 19) + 3 * MathF.Sin(x / 11 + z / 15));
        using var _ = sim;
        int[] hangs = new int[walker.Walk!.Legs.Length];
        int longest = 0;
        for (int tick = 0; tick < 600; tick++)
        {
            Go(sim, walker);
            for (int i = 0; i < hangs.Length; i++)
            {
                hangs[i] = walker.Walk.Legs[i] is { Planted: false, Swings: false } ? hangs[i] + 1 : 0;
                longest = Math.Max(longest, hangs[i]);
            }
        }

        Assert.True(walker.Position.Z > 1200, $"it only got to {walker.Position}");
        Assert.True(longest * sim.World.TickSeconds < 0.5f, $"a leg hung for {longest} ticks");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SavedAtAnyMomentOfItsStepItRunsOnFromThere(bool four)
    {
        const int Ticks = 7;
        var definitions = new Dictionary<string, VehicleDefinition> { [TestVehicles.Walker] = Runner(four) };
        var (sim, walker) = Ridden(four);
        using var _ = sim;
        for (int tick = 0; tick < 300; tick++) Go(sim, walker);
        for (int k = 0; k < 5; k++)
        {
            byte[] save = sim.Save();
            using var one = new SimWorld(save: save, definitions: definitions);
            using var two = new SimWorld(save: save, definitions: definitions);
            var (loaded, other) = (Assert.Single(one.Vehicles.All), Assert.Single(two.Vehicles.All));
            Assert.Equal(walker.Walk!.Run!.Write(), loaded.Walk!.Run!.Write());
            Assert.True(one.Seat(loaded.Id, one.AddCharacter(-30, 0)) && two.Seat(other.Id, two.AddCharacter(-30, 0)));

            // It waits for its ground first, then goes the way it would have gone.
            for (int moved = 0, tick = 0; moved < Ticks; tick++)
            {
                Assert.True(tick < 60, "it never went on");
                var from = loaded.Position;
                Go(one, loaded);
                Go(two, other);
                Assert.True(one.Hash() == two.Hash(), $"the loaded worlds parted at tick {tick}");
                if (loaded.Position == from) continue;

                moved++;
                Go(sim, walker);
                Assert.True(Vector3.Distance(loaded.Position, walker.Position) < 1, $"it was at {loaded.Position} and not at {walker.Position}");
                for (int i = 0; i < walker.Walk.Legs.Length; i++)
                {
                    var (mine, theirs) = (walker.Walk.Legs[i], loaded.Walk.Legs[i]);
                    Assert.True(mine.Planted == theirs.Planted && Vector3.Distance(mine.Foot, theirs.Foot) < 1, $"a foot was at {theirs.Foot} and not at {mine.Foot}");
                }
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HeldInItsRunWhileItsDriverSleepsItGoesOnFromRest(bool four)
    {
        var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [TestVehicles.Walker] = Runner(four) });
        using var _ = sim;
        var id = sim.Spawn(TestVehicles.Walker);
        var driver = sim.AddCharacter(-30, 0);
        Assert.True(sim.Seat(id, driver));
        sim.RunSeconds(2);
        var walker = sim.Get(id);
        for (int k = 0; k < 4; k++)
        {
            for (int tick = 0; tick < 240 + k; tick++) Go(sim, walker);
            Assert.True(walker.Speed > 0.9f * 150, $"it ran at {walker.Speed}");
            Sleeps(true);
            for (int tick = 0; tick < 100; tick++) Go(sim, walker);
            Assert.True(walker.Held, "it was not held");
            Sleeps(false);
            for (int tick = 0; tick < 30; tick++) Go(sim, walker);
        }

        void Sleeps(bool asleep) => sim.InTick(world =>
        {
            Assert.True(world.Characters.TryResolveNext(driver, out int slot));
            world.Characters.Next[slot].Dormant = asleep;
        });
    }

    [Theory]
    [InlineData(false, 0.5f)]
    [InlineData(false, 2)]
    [InlineData(true, 0.5f)]
    [InlineData(true, 2)]
    public void OneOfAnotherSizeRunsAlikeInItsOwnTime(bool four, float size)
    {
        var (steps, rise, clear) = Measured(Runner(four), 1);
        var (theirs, risen, cleared) = Measured(Sized(Runner(four), size), size);

        Assert.InRange(theirs / steps, 0.93f, 1.07f);
        Assert.InRange(risen / rise, 0.8f, 1.25f);
        Assert.InRange(cleared / clear, 0.8f, 1.25f);

        // How many steps it takes in the time its size makes of ten seconds, and of its size how far its body goes up and down and the highest a foot is lifted.
        static (float Steps, float Rise, float Clear) Measured(VehicleDefinition d, float size)
        {
            using var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [TestVehicles.Walker] = d }, tick: 1f / 60);
            var id = sim.Spawn(TestVehicles.Walker);
            Assert.True(sim.Seat(id, sim.AddCharacter(-100, 0)));
            sim.RunSeconds(2);
            var walker = sim.Get(id);
            float slow = MathF.Sqrt(size), lowest = float.MaxValue, highest = 0, foot = 0;
            for (int tick = 0; tick < 480 * slow; tick++) Go(sim, walker);
            Assert.True(walker.Speed > 0.95f * d.Walker!.Pace, $"it ran at {walker.Speed} of {d.Walker.Pace}");

            int steps = 0;
            bool[] stood = [.. walker.Walk!.Legs.Select(l => l.Planted)];
            for (int tick = 0; tick < 600 * slow; tick++)
            {
                Go(sim, walker);
                (lowest, highest) = (MathF.Min(lowest, walker.Position.Y), MathF.Max(highest, walker.Position.Y));
                for (int i = 0; i < stood.Length; i++)
                {
                    var leg = walker.Walk.Legs[i];
                    if (leg.Planted && !stood[i]) steps++;
                    stood[i] = leg.Planted;
                    foot = MathF.Max(foot, leg.Foot.Y - SimWorld.Ground);
                }
            }

            return (steps, (highest - lowest) / size, foot / size);
        }

        // The same machine built so many times as big: its power moves it at the speed its size makes of the same.
        static VehicleDefinition Sized(VehicleDefinition d, float by)
        {
            float slow = MathF.Sqrt(by), heavy = by * by * by;
            var legs = d.Walker! with
            {
                Legs = [.. d.Walker.Legs.Select(l => l with { Hip = l.Hip * by, Thigh = l.Thigh * by, Shin = l.Shin * by, Ankle = l.Ankle * by, Sole = l.Sole * by, SoleAhead = l.SoleAhead * by })],
                StepHeight = d.Walker.StepHeight * by,
            };
            return d with
            {
                Size = d.Size * by, CentreOfMass = d.CentreOfMass * by, Mass = d.Mass * heavy, Power = VehiclePower.Engine(d.Power.Watts * heavy * slow), Resistance = d.Resistance * by * by,
                Walker = legs.Paced(150 * slow),
            };
        }
    }

    [Theory]
    [InlineData(false, 0.8f, true)]
    [InlineData(false, 2.2f, false)]
    [InlineData(true, 1.6f, true)]
    [InlineData(true, 3.5f, false)]
    public void ItsLegsStopAFallOfAboutTheirLengthOnFourOfMoreAndFoldUnderADeepOne(bool four, float legs, bool stays)
    {
        var walker = Runner(four).Walker!;
        float deep = legs * walker.Reach(walker.Legs[0]);
        for (int k = 0; k < 4; k++)
        {
            // Another foot is the last on the edge each time.
            float edge = 700 + 15 * k;
            Assert.True(Falls(four, deep, edge).Fell != stays, $"off an edge of {deep} units at {edge} it {(stays ? "fell" : "stayed up")}");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OverAnEdgeWithNoGroundInReachItFliesOnAsItCameAndItsLegsStopMoving(bool four)
    {
        var (_, before, after, legs) = Falls(four, 400, 700);
        Assert.True(before > 0.95f * Runner(four).Walker!.Pace, $"it came to the edge at {before}");
        Assert.True(after > 0.95f * before, $"it flew on at {after} of {before}");
        Assert.True(legs < 0.5f, $"a foot in the air moved {legs} units a tick");
    }

    /// <summary>
    /// One that runs off an edge <paramref name="deep"/> units high at <paramref name="edge"/>: whether it fell, its speed at the edge and in the middle of its flight, and how far its feet
    /// moved from its body in a tick by then.
    /// </summary>
    static (bool Fell, float Before, float After, float Legs) Falls(bool four, float deep, float edge)
    {
        var (sim, walker) = Ridden(four, (_, z) => z > edge ? -deep : 0);
        using var _ = sim;
        float before = 0, after = 0, moved = 0;
        int air = 0;
        var feet = new Vector3[walker.Walk!.Legs.Length];
        for (int tick = 0; tick < 600; tick++)
        {
            var to = walker.Position + Vector3.UnitZ * 20000;
            sim.InTick(_ => walker.Route.Steer(to, new TacticalSteer(1000, false)));
            if (walker.Walk.Fallen || walker.Walk.Toppling) return (true, before, after, moved);

            if (walker.Position.Z < edge) before = walker.Speed;
            air = Up(walker) ? air + 1 : 0;
            for (int i = 0; i < feet.Length; i++)
            {
                var from = Vector3.Transform(walker.Walk.Legs[i].Foot - walker.Position, Quaternion.Conjugate(walker.Rotation));
                if (air == 18) moved = MathF.Max(moved, Vector3.Distance(from, feet[i]));
                feet[i] = from;
            }

            if (air == 18) after = walker.Speed;
        }

        return (false, before, after, moved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DrivenByHandNothingHoldsItsWalkBackBeforeAnEdgeAndItsLegsTakeItDown(bool four)
    {
        const float Pace = 40, Edge = 400;
        float deep = 0.6f * Runner(four).Walker!.Reach(Runner(four).Walker!.Legs[0]);
        float byHand = Slowest(true), ordered = Slowest(false);
        Assert.True(byHand > 0.75f * Pace, $"by hand it was slowed to {byHand}");
        Assert.True(ordered < 0.5f * Pace, $"ordered it came to the edge at {ordered}");

        // Its slowest over the last of its way to the edge.
        float Slowest(bool hand)
        {
            var (sim, walker) = Ridden(four, (_, z) => z > Edge ? -deep : 0, pace: Pace);
            using var _ = sim;
            float slowest = float.MaxValue;
            for (int tick = 0; tick < 900 && walker.Position.Z < (hand ? Edge + 100 : Edge); tick++)
            {
                if (hand) SteeredByHand.Hold(sim, walker, 0);
                else Go(sim, walker);
                Assert.False(walker.Walk!.Fallen || walker.Walk.Toppling, $"it fell at {walker.Position}");
                if (walker.Position.Z is > Edge - 60 and < Edge) slowest = MathF.Min(slowest, walker.Speed);
            }

            return slowest;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OverUnevenStepsAFifthOfItsLegsHighItStaysUpAndKeepsItsPace(bool four)
    {
        // Up five of them and down five, each as high and as deep as it comes.
        (float At, float High)[] steps = [(700, 6), (735, 13), (762, 21), (800, 28), (829, 36), (1000, 29), (1031, 20), (1070, 13), (1098, 5), (1130, 0)];
        var (sim, walker) = Ridden(four, (_, z) => steps.LastOrDefault(s => z >= s.At).High);
        using var _ = sim;
        float slowest = float.MaxValue;
        for (int tick = 0; tick < 900 && walker.Position.Z < 1300; tick++)
        {
            Go(sim, walker);
            if (walker.Position.Z > 690) slowest = MathF.Min(slowest, walker.Speed);
        }

        Assert.True(walker.Position.Z >= 1300, $"it only got to {walker.Position}");
        Assert.True(slowest > 0.8f * walker.Definition.TopSpeed, $"it was slowed to {slowest}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RunningAcrossASlopeItSlidesDownOnlyWhereItsFeetDoNotHold(bool four)
    {
        Assert.True(MathF.Abs(Aside(35)) < 10, $"it went {Aside(35)} units aside on ground its feet hold on");
        Assert.True(Aside(55) < -20, $"it went {Aside(55)} units aside on ground too steep for them");

        float Aside(float degrees)
        {
            float grade = MathF.Tan(degrees * MathF.PI / 180);
            var (sim, walker) = Ridden(four, (x, z) => grade * x * Math.Clamp((z - 500) / 150, 0, 1));
            using var _ = sim;
            for (int tick = 0; tick < 900 && walker.Position.Z < 650 && !walker.Walk!.Fallen; tick++) Go(sim, walker);
            float from = walker.Position.X;
            for (int tick = 0; tick < 90; tick++) sim.InTick(_ => walker.Route.Steer(walker.Position + Vector3.UnitZ * 20000, new TacticalSteer(1000, false)));
            return walker.Position.X - from;
        }
    }
}
