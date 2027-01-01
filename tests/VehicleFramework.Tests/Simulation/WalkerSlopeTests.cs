using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Walkers on steep and rough ground, driven straight at a point as direct control does: what their feet hold on they walk and stand on, steeper
/// they slide; a step within their legs' reach they climb, a wall they stop before; one on four legs or more falls only by where its weight is.
/// </summary>
public class WalkerSlopeTests
{
    const float Degree = MathF.PI / 180;

    /// <summary>
    /// Six legs splayed round a low body, stepping in threes, on claws that hold on 60 degrees of dirt (<paramref name="dig"/>).
    /// </summary>
    internal static VehicleDefinition SixLegged(float dig = 0.9f)
    {
        var legs = new LegDefinition[6];
        for (int i = 0; i < 6; i++)
        {
            int side = i < 3 ? -1 : 1, row = i % 3 - 1;
            legs[i] = new LegDefinition(new Vector3(13 * side, -8, 13 * row))
            {
                Thigh = 26, Shin = 32, Ankle = 3, Sole = new Vector2(8, 8), Group = (i + i / 3) % 2, Knee = KneeBend.Outward,
                Splay = new Vector2(24 * side, 14 * row), Toes = MathF.Atan2(24 * side, 14 * row),
            };
        }

        return WalkerTests.FourLegged(splayed: true) with
        {
            Walker = new WalkerDefinition
            {
                Legs = legs, Stand = 0.72f, StepHeight = 8, Lean = 0.3f, AnkleTilt = 45 * Degree, Dig = dig, Collapses = true,
            },
        };
    }

    static (SimWorld Sim, Vehicle Walker) Ridden(VehicleDefinition definition, Func<float, float, float> shape, float yaw = 0, byte[]? save = null)
    {
        var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition>(TestVehicles.All) { [TestVehicles.Walker] = definition }, shape: shape, save: save);
        if (save is not null) return (sim, Assert.Single(sim.Vehicles.All));

        var id = sim.Spawn(TestVehicles.Walker, yaw: yaw);
        Assert.True(sim.Seat(id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);
        return (sim, sim.Get(id));
    }

    /// <summary>
    /// One tick of going straight on along <paramref name="yaw"/> at <paramref name="speed"/> (units per second).
    /// </summary>
    static void Go(SimWorld sim, Vehicle walker, float speed, float yaw = 0)
    {
        var far = walker.Position + new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw)) * 20000;
        sim.InTick(_ => walker.Route.Steer(far, new TacticalSteer(speed, false)));
    }

    static bool Down(Vehicle walker) => walker.Walk!.Toppling || walker.Walk.Fallen;

    static float Level(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));

    static Func<float, float, float> Slope(float degrees) => (_, z) => z * MathF.Tan(degrees * Degree);

    /// <summary>
    /// Ground as rough as a six-legged one's feet still find their way on.
    /// </summary>
    static float Rough(float x, float z) => 7 * MathF.Sin(x / 21) * MathF.Cos(z / 17) + 4 * MathF.Sin(x / 9 + z / 13);

    [Theory]
    [InlineData(0f)]
    [InlineData(90f)]
    [InlineData(180f)]
    public void SixLegsThatDigInGoUpAcrossAndDown50DegreesAndStandThereWithTheirPilot(float heading)
    {
        var (sim, walker) = Ridden(SixLegged(), Slope(50), heading * Degree);
        using var _ = sim;
        var start = walker.Position;
        for (int tick = 0; tick < 240; tick++)
        {
            Go(sim, walker, 30, heading * Degree);
            Assert.False(Down(walker), $"it fell at tick {tick}");
        }

        Assert.True(Level(walker.Position, start) > 80, $"it only got from {start} to {walker.Position}");
        sim.InTick(_ => walker.Route.Set(null));
        sim.RunSeconds(4);
        var stood = walker.Position;
        sim.RunSeconds(3);
        Assert.True(Level(walker.Position, stood) < 2, $"it did not stay: {stood}, then {walker.Position}");
        Assert.False(walker.Driver.IsNone);
        sim.InTick(world => Assert.False(VehicleSystem.Recoverable(world, walker)));
    }

    [Fact]
    public void FeetThatDigInStandWhereTheirGripAloneSlides()
    {
        float Slid(float dig)
        {
            var (sim, walker) = Ridden(SixLegged(dig), Slope(48));
            using var _ = sim;
            var stood = walker.Position;
            sim.RunSeconds(3);
            return stood.Z - walker.Position.Z;
        }

        Assert.InRange(Slid(0.9f), -2, 2);
        Assert.True(Slid(0) > 30);
    }

    [Fact]
    public void FeetDigIntoEarthLessIntoSandAndNotIntoHardGround()
    {
        float Dug(GroundType type) => WalkerDynamics.Hold(SixLegged(), type) - WalkerDynamics.Hold(SixLegged(dig: 0), type);

        Assert.True(Dug(GroundType.Dirt) > Dug(GroundType.Sand) && Dug(GroundType.Sand) > 0);
        Assert.All(new[] { GroundType.Concrete, GroundType.Wood, GroundType.Metal }, type => Assert.Equal(0, Dug(type)));
    }

    [Theory]
    [InlineData(30f, false)]
    [InlineData(55f, true)]
    public void TwoLegsStandOnASlopeTheyHoldOnAndSlideOffTheirFeetOnASteeperOne(float degrees, bool falls)
    {
        var (sim, walker) = Ridden(TestVehicles.WalkerDefinition, Slope(degrees));
        using var _ = sim;

        sim.RunSeconds(5);

        Assert.Equal(falls, Down(walker));
        if (!falls) Assert.Equal(Vector2.Zero, walker.Walk!.Slide);
    }

    [Theory]
    [InlineData(false, 14, true)]
    [InlineData(false, 70, false)]
    [InlineData(true, 20, true)]
    [InlineData(true, 80, false)]
    public void ItClimbsAStepItsLegsReachAndStopsBeforeAWall(bool six, float high, bool climbs)
    {
        const float Edge = 150;
        var (sim, walker) = Ridden(six ? SixLegged() : WalkerTests.FourLegged(splayed: false), (_, z) => z > Edge ? high : 0);
        using var _ = sim;
        for (int tick = 0; tick < 420; tick++)
        {
            Go(sim, walker, 40);
            Assert.False(Down(walker), $"it fell at tick {tick} at {walker.Position}");
        }

        if (climbs) Assert.True(walker.Position.Z > Edge + 100, $"it stopped at {walker.Position}");
        else Assert.InRange(walker.Position.Z, 20, Edge);
    }

    [Fact]
    public void ARidgeBetweenItsFeetNeverTouchesItsBelly()
    {
        const float High = 32;
        static float Ridge(float x, float z) => MathF.Max(0, High - MathF.Abs(x) * 1.2f) * Math.Clamp((z - 60) / 60, 0, 1);

        var (sim, walker) = Ridden(SixLegged(), Ridge);
        using var _ = sim;
        float nearest = float.MaxValue, belly = walker.Definition.Size.Y / 2;
        for (int tick = 0; tick < 420; tick++)
        {
            Go(sim, walker, 30);
            Assert.False(Down(walker), $"it fell at tick {tick}");
            nearest = MathF.Min(nearest, walker.Position.Y - belly - SimWorld.Ground - Ridge(walker.Position.X, walker.Position.Z));
        }

        Assert.True(walker.Position.Z > 200, $"it only got to {walker.Position}");
        Assert.True(nearest > 0, $"the ridge came {-nearest} units into it");
    }

    [Fact]
    public void WithNoGroundInReachOfItsFeetOnOneSideItGoesOverThatSide()
    {
        var (sim, walker) = Ridden(WalkerTests.FourLegged(splayed: false), (x, z) => x > -4 && z > 100 ? -400 : 0);
        using var _ = sim;

        for (int tick = 0; tick < 300 && !Down(walker); tick++) Go(sim, walker, 30);

        Assert.True(Down(walker), $"it went on to {walker.Position} with nothing under its left feet");
        Assert.True(walker.Walk!.Toward.X > 0 || walker.Walk.Toward.Y > 0, $"it fell toward {walker.Walk.Toward}, away from the drop");
    }

    [Fact]
    public void OnRoughGroundTwoWorldsStayInStepAndWhatItsFeetDoIsSavedHalfway()
    {
        var (one, first) = Ridden(SixLegged(), Rough);
        var (two, second) = Ridden(SixLegged(), Rough);
        using var _ = one;
        using var __ = two;
        bool marked = false;
        for (int tick = 0; tick < 400 && !(tick > 150 && marked); tick++)
        {
            Go(one, first, 40, 0.5f);
            Go(two, second, 40, 0.5f);
            Assert.True(one.Hash() == two.Hash(), $"the worlds parted at tick {tick}");
            Assert.False(Down(first), $"it fell at tick {tick}");
            marked = first.Walk!.Legs.Any(l => l is { Swings: true, Marked: true });
        }

        Assert.True(marked, "no foot ever looked for a better foothold: the ground is not rough enough for this test");
        byte[] save = one.Save();
        var (three, third) = Ridden(SixLegged(), Rough, save: save);
        var (four, fourth) = Ridden(SixLegged(), Rough, save: save);
        using var ___ = three;
        using var ____ = four;
        Assert.Equal(first.Walk!.Legs, third.Walk!.Legs);
        Assert.Equal((first.Walk.Lies, first.Walk.Slide, first.Walk.Aloft, first.Walk.Pull), (third.Walk.Lies, third.Walk.Slide, third.Walk.Aloft, third.Walk.Pull));
        for (int tick = 0; tick < 100; tick++)
        {
            Go(three, third, 40, 0.5f);
            Go(four, fourth, 40, 0.5f);
            Assert.True(three.Hash() == four.Hash(), $"the loaded worlds parted at tick {tick}");
        }
    }

    /// <summary>
    /// <paramref name="save"/> with one number less of its one walker's legs than there are today.
    /// </summary>
    internal static byte[] OtherNumbers(byte[] save)
    {
        var json = JsonNode.Parse(save)!;
        json["Vehicles"]![0]!["Walk"]!.AsArray().RemoveAt(0);
        return Encoding.UTF8.GetBytes(json.ToJsonString());
    }

    /// <summary>
    /// Numbers of its legs that are not today's say nothing: it stands anew, on a slope as well.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    public void OneSavedWithOtherNumbersStandsAnewWhereItWas(float degrees)
    {
        var definition = SixLegged();
        var (sim, walker) = Ridden(definition, Slope(degrees));
        using var _ = sim;

        var (loaded, same) = Ridden(definition, Slope(degrees), save: OtherNumbers(sim.Save()));
        using var __ = loaded;
        Assert.Null(same.Walk);
        Assert.True(loaded.Seat(same.Id, loaded.AddCharacter(-30, 0)));
        for (int tick = 0; tick < 150; tick++)
        {
            loaded.Run(1);
            Assert.False(same.Walk is { Toppling: true } or { Fallen: true }, $"it fell at tick {tick}");
        }

        Assert.All(same.Walk!.Legs, leg => Assert.True(leg.Planted, $"a foot hangs at {leg.Foot}"));
        Assert.InRange(Vector3.Distance(walker.Position, same.Position), 0, 5);
    }
}
