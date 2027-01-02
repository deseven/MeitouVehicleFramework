using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A walker backed by the combat AI's steer (<see cref="TacticalDriver.Drive"/>) at its share of its top speed
/// (<see cref="WalkerDefinition.BackShare"/>): a big fast walker's run backward keeps its balance and its feet in reach, on rolling ground as
/// well, and the AI's look behind (<see cref="WalkerGround.Backable"/>) backs it no faster than lets it stop before what is there.
/// </summary>
public class WalkerBackingTests
{
    const float Degree = MathF.PI / 180;

    /// <summary>
    /// A big walker that runs fast (two legs of 5 m under a 3.6 m body, its gait its size's, held to its legs' pace of 66 km/h), its
    /// knees bending forward or <paramref name="backward"/>.
    /// </summary>
    static VehicleDefinition Fast(bool backward)
    {
        var leg = new LegDefinition(new Vector3(11, -16, -1))
        {
            Thigh = 24, Shin = 26, Ankle = 4, Sole = new Vector2(11, 20), SoleAhead = 3, Knee = backward ? KneeBend.Backward : KneeBend.Forward,
        };
        var walker = new WalkerDefinition
        {
            Legs = [leg with { Group = 0 }, leg with { Hip = leg.Hip with { X = -11 }, Group = 1 }],
            Stand = 0.84f, StepHeight = 8, RunLift = 0.2f, Flight = 0, RiseSeconds = 0,
        };
        return TestVehicles.WalkerDefinition with
        {
            Size = new Vector3(36, 24, 30), Mass = 20000, CentreOfMass = new Vector3(0, -6, 0), MassSize = new Vector3(36, 50, 30),
            Braking = 60, Resistance = 4.7f, Power = VehiclePower.Engine(600000), Walker = walker.Paced(66 / 0.36f),
            Seats = [new SeatDefinition(new Vector3(0, -4, 7)) { Name = "Pilot", Driver = true }],
        };
    }

    /// <summary>
    /// The walker ridden, standing at the origin facing +z.
    /// </summary>
    static (SimWorld Sim, Vehicle Walker) Ridden(VehicleDefinition definition, Func<float, float, float>? shape = null)
    {
        var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition>(TestVehicles.All) { [TestVehicles.Walker] = definition },
            shape: shape);
        var id = sim.Spawn(TestVehicles.Walker);
        Assert.True(sim.Seat(id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);
        return (sim, sim.Get(id));
    }

    /// <summary>
    /// How a backing went: its fastest back (a speed), the most balance it lost, the farthest a swinging foot was from its hip (of its
    /// leg's reach) and the fastest its body rose or sank (units a second) while it backed at speed.
    /// </summary>
    record struct Backed(float Fastest, float Lost, float Stretched, float Jerk);

    /// <summary>
    /// Backs it toward <paramref name="aim"/> (re-aimed every tick when given as a function of the walker) as the AI does, for
    /// <paramref name="seconds"/>.
    /// </summary>
    static Backed Back(SimWorld sim, Vehicle walker, Func<Vehicle, Vector3> aim, float seconds)
    {
        var legs = walker.Definition.Walker!;
        float fastest = 0, lost = 0, stretched = 0, jerk = 0, before = walker.Position.Y;
        for (int tick = 0, ticks = (int)(seconds / sim.World.TickSeconds); tick < ticks; tick++)
        {
            var to = aim(walker) with { Y = SimWorld.Ground };
            sim.InTick(_ => walker.Route.Steer(to, new TacticalSteer(1000, true)));
            sim.Run(1);
            (fastest, lost) = (MathF.Min(fastest, walker.Speed), MathF.Max(lost, walker.Walk!.Balance));
            float rise = (walker.Position.Y - before) / sim.World.TickSeconds;
            before = walker.Position.Y;
            if (walker.Speed > -0.5f * VehicleDriver.Backing(walker.Definition)) continue;

            jerk = MathF.Max(jerk, MathF.Abs(rise));
            for (int i = 0; i < legs.Legs.Count; i++)
            {
                if (!walker.Walk.Legs[i].Swings) continue;
                var hip = walker.Position + Vector3.Transform(legs.Legs[i].Hip, walker.Rotation);
                var foot = walker.Walk.Legs[i];
                var toes = new Vector3(MathF.Sin(foot.Yaw), 0, MathF.Cos(foot.Yaw));
                var ankle = foot.Foot + foot.Normal * legs.Legs[i].Ankle - toes * legs.Legs[i].SoleAhead;
                stretched = MathF.Max(stretched, Vector3.Distance(hip, ankle) / legs.Reach(legs.Legs[i]));
            }
        }

        return new Backed(-fastest, lost, stretched, jerk);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ItRunsBackAtItsShareOfItsTopSpeedKeepingItsBalanceAndItsFeetInReach(bool backward)
    {
        var (sim, walker) = Ridden(Fast(backward));
        using var _ = sim;
        var start = walker.Position;
        float back = VehicleDriver.Backing(walker.Definition);
        // Well past where its run starts: it runs backward.
        Assert.True(back > 1.5f * walker.Definition.Walker!.RunStart, $"backs at {back}");

        var backed = Back(sim, walker, _ => new Vector3(0, 0, -20000), 10);

        Assert.InRange(backed.Fastest, 0.95f * back, 1.05f * back);
        Assert.True(backed.Lost < 0.05f, $"lost {backed.Lost} of its balance");
        Assert.False(walker.Walk!.Fallen || walker.Walk.Toppling, "it fell");
        Assert.True(backed.Stretched is > 0 and < 1.05f, $"a swinging foot was {backed.Stretched} of its leg from its hip");
        Assert.True(backed.Jerk < 150, $"its body rose or sank at {backed.Jerk} units a second");
        Assert.True(start.Z - walker.Position.Z > 6 * back, $"backed from {start} to {walker.Position}");
        Assert.InRange(MathF.Abs(GroundFeel.Angle(walker.Yaw)), 0, 5 * Degree);
    }

    /// <summary>
    /// Rolling ground of crests and dips <paramref name="degrees"/> steep at most (300 units apart), shifted by <paramref name="phase"/>.
    /// </summary>
    static Func<float, float, float> Rolling(float degrees, float phase) =>
        (_, z) => MathF.Tan(degrees * Degree) * 300 / (2 * MathF.PI) * MathF.Sin(2 * MathF.PI * (z + phase) / 300);

    /// <summary>
    /// Drives it straight back (or ahead) at <paramref name="speed"/> for <paramref name="seconds"/>: the most balance it lost, whether it
    /// fell and its fastest over the ground (level) while it stood.
    /// </summary>
    static (float Lost, bool Fell, float Fastest) Straight(SimWorld sim, Vehicle walker, bool back, float speed, float seconds)
    {
        float lost = 0, fastest = 0;
        bool fell = false;
        for (int tick = 0; tick < (int)(seconds / sim.World.TickSeconds); tick++)
        {
            var to = walker.Position with { Y = SimWorld.Ground, Z = back ? -40000 : 40000 };
            sim.InTick(_ => walker.Route.Steer(to, new TacticalSteer(speed, back)));
            var was = walker.Position;
            sim.Run(1);
            fell |= walker.Walk!.Fallen || walker.Walk.Toppling;
            lost = MathF.Max(lost, walker.Walk.Balance);
            if (!fell) fastest = MathF.Max(fastest, new Vector2(walker.Position.X - was.X, walker.Position.Z - was.Z).Length() / sim.World.TickSeconds);
        }

        return (lost, fell, fastest);
    }

    /// <summary>
    /// Backing as it stepped ahead, its heel caught the ground and it tripped on every slope from 23 degrees, and fell on 28.
    /// </summary>
    [Theory]
    [InlineData(0.4f)]
    [InlineData(0.66f)]
    public void BackingDownSlopesOf28DegreesItKeepsItsFeetAndGoesNoFasterThanAsked(float share)
    {
        foreach (float phase in new[] { 0f, 100f, 200f })
        {
            var (sim, walker) = Ridden(Fast(true), Rolling(28, phase));
            using var _ = sim;
            float asked = share * walker.Definition.TopSpeed;
            var start = walker.Position;

            var (lost, fell, fastest) = Straight(sim, walker, true, asked, 10);

            Assert.False(fell, $"it fell (from {phase})");
            Assert.True(lost < 0.1f, $"lost {lost} of its balance (from {phase})");
            Assert.True(start.Z - walker.Position.Z > 4 * asked, $"backed from {start} to {walker.Position}");
            Assert.True(fastest < 1.02f * asked, $"went back at {fastest} over the ground, asked {asked} (from {phase})");
        }
    }

    [Fact]
    public void ItTurnsItsTailTowardAPointAsItRunsBack()
    {
        var (sim, walker) = Ridden(Fast(true));
        using var _ = sim;
        var start = walker.Position;

        // Its tail always aimed 10 degrees to its left of straight back (the driver slows for more): it keeps turning as it backs, round a circle.
        Backed backed = default;
        float turned = 0;
        for (int second = 0; second < 12; second++)
        {
            float yaw = walker.Yaw;
            var part = Back(sim, walker, w => w.Position - w.Forward * 1000 + new Vector3(-w.Forward.Z, 0, w.Forward.X) * 176, 1);
            turned += GroundFeel.Angle(walker.Yaw - yaw);
            backed = new Backed(MathF.Max(backed.Fastest, part.Fastest), MathF.Max(backed.Lost, part.Lost), MathF.Max(backed.Stretched, part.Stretched),
                MathF.Max(backed.Jerk, part.Jerk));
        }

        // Its nose turns the other way to its tail.
        Assert.True(turned > MathF.PI, $"turned {turned} radians");
        Assert.True(backed.Fastest > 0.8f * VehicleDriver.Backing(walker.Definition), $"backed at {backed.Fastest} at most");
        Assert.True(backed.Lost < 0.2f, $"lost {backed.Lost} of its balance");
        Assert.True(backed.Stretched < 1.05f, $"a swinging foot was {backed.Stretched} of its leg from its hip");
        Assert.False(walker.Walk!.Fallen || walker.Walk.Toppling, "it fell");
        Assert.True(Vector3.Distance(start, walker.Position) > 200, $"stayed at {walker.Position}");
    }

    [Fact]
    public void BackedAsTheAiDoesItStopsBeforeABuildingBehindItFromFullSpeed()
    {
        // Too tall for its feet to take it for ground: only the ground's map sees it, and the AI's look behind (WalkerGround.Backable)
        // stops it; driven into it at speed, it fell.
        var (sim, walker) = Ridden(Fast(true));
        using var _ = sim;
        const float Face = -900;
        sim.Environment.Build(new Vector3(-300, SimWorld.Ground, Face - 100), new Vector3(300, SimWorld.Ground + 80, Face));
        float full = VehicleDriver.Backing(walker.Definition), fastest = 0;
        var state = new CombatState();
        for (int tick = 0; tick < (int)(16 / sim.World.TickSeconds); tick++)
        {
            if (tick % VehicleCombat.LookTicks == 0)
            {
                int budget = GroundFeel.BlockBudget;
                var c = new TacticContext(sim.World, walker, state, state.Picture, sim.Vehicles.GroundMap);
                float speed = WalkerGround.Backable(c, Vector2.UnitY, full, ref budget);
                var to = walker.Position with { Y = SimWorld.Ground } - Vector3.UnitZ * 1000;
                sim.InTick(_ => walker.Route.Steer(to, new TacticalSteer(MathF.Max(speed, 0), true)));
            }

            sim.Run(1);
            fastest = MathF.Max(fastest, -walker.Speed);
        }

        Assert.True(fastest > 0.95f * full, $"backed at {fastest} at most");
        Assert.False(walker.Walk!.Fallen || walker.Walk.Toppling, "it fell");
        Assert.Equal(0, walker.Damage);
        Assert.True(walker.Position.Z - walker.Definition.Size.Z / 2 > Face, $"its tail at {walker.Position.Z - walker.Definition.Size.Z / 2}, the wall at {Face}");
        Assert.True(MathF.Abs(walker.Speed) < 5, $"still going at {walker.Speed}");
        Assert.True(walker.Position.Z < Face + 200, $"stopped at {walker.Position.Z}, far short of the wall");
    }

    [Fact]
    public void ItBacksNoFasterThanTheGroundKnownOpenBehindItLetsItStopIn()
    {
        var (sim, walker) = Ridden(Fast(true));
        using var _ = sim;
        float full = VehicleDriver.Backing(walker.Definition), z = walker.Position.Z, tail = z - walker.Definition.Size.Z / 2;

        // A face rising steeply behind it, its foot so far behind its tail: the speed it may back at.
        float Backable(float behind, int budget = 64)
        {
            float foot = tail - behind;
            var map = new GroundMap(Paths.SyntheticWorld.Terrain((_, at) => Paths.SyntheticWorld.Land + 1000 + 3 * MathF.Max(0, foot - at)), null);
            var state = new CombatState();
            return WalkerGround.Backable(new TacticContext(sim.World, walker, state, state.Picture, map), Vector2.UnitY, full, ref budget);
        }

        Assert.Equal(full, Backable(2000));
        float near = Backable(WalkerGround.Need(walker, full) / 2);
        Assert.InRange(near, 0.1f, 0.99f * full);
        // Whatever it backs at, it stops short of the face.
        Assert.True(WalkerGround.Need(walker, near) - walker.Definition.Size.Z / 2 < WalkerGround.Need(walker, full) / 2, $"backs at {near}");
        Assert.True(Backable(GroundMap.Cell) < 0, "backs against the face");
        // Ground the map has not worked out is no way back.
        Assert.True(Backable(2000, budget: 0) < 0, "backs blind");
    }
}
