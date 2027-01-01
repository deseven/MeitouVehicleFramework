using System.Numerics;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// How a walker that lies gets up by itself (<see cref="WalkerDynamics.Rise"/>), from whichever side it lies on: it rolls onto its belly over the ground,
/// neither in it nor over it and without a jump, and stands up on its feet. It lies where its feet don't hold well enough or walls leave it no room, and
/// one saved halfway goes on as it would have.
/// </summary>
public class WalkerRiseTests
{
    const float Degree = MathF.PI / 180;

    static VehicleDefinition Legged(string legs)
    {
        var d = legs == "two" ? TestVehicles.WalkerDefinition : WalkerTests.FourLegged(splayed: legs == "splayed");
        return d with { Walker = d.Walker! with { RiseSeconds = 3, Collapses = legs == "splayed" } };
    }

    /// <summary>
    /// Its legs, how it was put down (turned over its nose and over its right side, degrees) and the slope it lies on (degrees, rising along z).
    /// </summary>
    public static TheoryData<string, float, float, float> Lying
    {
        get
        {
            var data = new TheoryData<string, float, float, float>();
            foreach (var legs in new[] { "two", "four", "splayed" })
                foreach (var (nose, side) in new[] { (95f, 0f), (-95f, 0f), (0f, 92f), (0f, 175f) })
                    foreach (float slope in new[] { 0f, 15f, -15f }) data.Add(legs, nose, side, slope);
            return data;
        }
    }

    static Func<float, float, float> Slope(float degrees) => (_, z) => z * MathF.Tan(degrees * Degree);

    static float Rough(float x, float z) => 3 * MathF.Sin(x / 21) * MathF.Cos(z / 17);

    static SimWorld World(VehicleDefinition definition, Func<float, float, float>? shape = null, byte[]? save = null) =>
        new(definitions: new Dictionary<string, VehicleDefinition>(TestVehicles.All) { [TestVehicles.Walker] = definition }, shape: shape, save: save);

    /// <summary>
    /// A ridden walker put down over its nose and its right side (degrees), once it lies there.
    /// </summary>
    static (SimWorld Sim, Vehicle Walker) Down(VehicleDefinition definition, float nose, float side, Func<float, float, float>? shape = null)
    {
        var sim = World(definition, shape);
        var id = sim.Spawn(TestVehicles.Walker);
        Assert.True(sim.Seat(id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);
        var walker = sim.Get(id);
        var turn = Quaternion.CreateFromYawPitchRoll(0, nose * Degree, side * Degree);
        sim.Send(tick => new PlaceVehicle(id, new Vector3(0, SimWorld.Ground + definition.Size.Length() / 2, 0), turn) { Tick = tick });
        for (int tick = 0; tick < 300 && !(walker.Walk is { Fallen: true, Lain: > 0.5f }); tick++) sim.Run(1);
        Assert.True(walker.Walk is { Fallen: true, Rise: 0 }, "it does not lie");
        return (sim, walker);
    }

    static bool Halfway(Vehicle v, bool standing) => v.Walk is { Rise: > 1.5f } walk && walk.Stage == (standing ? RiseStage.Stands : RiseStage.Rolls);

    static void AssertStands(Vehicle v)
    {
        Assert.True(v.Walk is { Fallen: false, Toppling: false }, "it does not stand");
        Assert.All(v.Walk!.Legs, leg => Assert.True(leg.Planted, $"a foot hangs at {leg.Foot}"));
        Assert.False(v.Driver.IsNone, "its driver got out");
    }

    /// <summary>
    /// What it may rest on (world), and how thick it is there: the corners of its body, then its knees and the corners of its soles.
    /// </summary>
    static (Vector3 At, float Thick)[] Points(Vehicle v)
    {
        var d = v.Definition;
        var half = d.Size / 2;
        var points = new List<(Vector3, float)>();
        for (int k = 0; k < Corners; k++)
        {
            int x = (k & 1) * 2 - 1, y = (k >> 1 & 1) * 2 - 1, z = (k >> 2) * 2 - 1;
            points.Add((v.Position + Vector3.Transform(new Vector3(x * half.X, y * half.Y, z * (half.Z - (y < 0 ? VehiclePhysics.Cut(d) : 0))), v.Rotation), 0));
        }

        for (int i = 0; i < v.Walk!.Legs.Length; i++)
        {
            var leg = d.Walker!.Legs[i];
            var pose = LegDrawing.Of(leg, WalkerDynamics.View(leg, v.Walk.Legs[i]), v.Position, v.Rotation);
            points.Add((pose.Knee, WalkerLimbs.Thickness(leg) / MathF.Sqrt(2)));
            for (int k = 0; k < 4; k++)
                points.Add((pose.Ankle + Vector3.Transform(new Vector3(((k & 1) - 0.5f) * leg.Sole.X, -leg.Ankle, leg.SoleAhead + ((k >> 1) - 0.5f) * leg.Sole.Y), pose.Foot), 0));
        }

        return [.. points];
    }

    const int Corners = 8;

    static float Level(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));

    [Theory]
    [MemberData(nameof(Lying))]
    public void HoweverItLiesItRollsOverTheGroundOntoItsBellyAndStandsUp(string legs, float nose, float side, float slope)
    {
        var shape = Slope(slope);
        var (sim, walker) = Down(Legged(legs), nose, side, shape);
        using var _ = sim;
        float Over((Vector3 At, float Thick) p) => p.At.Y - p.Thick - SimWorld.Ground - shape(p.At.X, p.At.Z);

        var before = Points(walker);
        bool rises = false, rolled = false;
        for (int tick = 0, stood = 0; tick < 450 && stood < 30; tick++)
        {
            sim.Run(1);
            var (now, last, walk) = (Points(walker), before, walker.Walk!);
            before = now;
            if (!walk.Fallen) stood++;
            else if (!(walk.Rise > 0)) continue;

            float Moved(Range which) => now[which].Zip(last[which], (a, b) => Vector3.Distance(a.At, b.At)).Max();
            float deep = -now[..Corners].Min(Over), body = Moved(..Corners), leg = Moved(Corners..);
            Assert.True(deep < 0.5f, $"its body is {deep} units in the ground at tick {tick}");
            if (rises) Assert.True(body < 5 && leg < 8, $"its body jumps {body} units and its legs {leg} at tick {tick}");
            if (walk.Stage == RiseStage.Rolls && stood == 0)
            {
                float lowest = now.Min(Over);
                Assert.True(lowest < 1, $"it hangs {lowest} units over the ground at tick {tick}");
                // Its legs drawn in, some point of it stays where it is on the ground.
                if (rises && walk.Rise > 0.4f * walker.Definition.Walker!.RiseSeconds)
                {
                    rolled = true;
                    Assert.True(now.Zip(last).Any(p => Over(p.First) < 1 && Over(p.Second) < 1 && Level(p.First.At, p.Second.At) < 0.3f), $"it slides over the ground at tick {tick}");
                }
            }

            rises = true;
        }

        Assert.True(rolled, "it did not roll");
        sim.RunSeconds(5);
        AssertStands(walker);
    }

    [Theory]
    [InlineData(5f, true)]
    [InlineData(12f, false)]
    public void ItGetsUpOnlyWhereItsFeetHoldWell(float slope, bool rises)
    {
        var two = Legged("two");
        // Soles that rest flat on up to 15 degrees and don't dig in.
        var (sim, walker) = Down(two with { Walker = two.Walker! with { AnkleTilt = 15 * Degree, Dig = 0 } }, 0, 92, Slope(slope));
        using var _ = sim;

        sim.RunSeconds(12);

        if (rises) AssertStands(walker);
        else Assert.True(walker.Walk is { Fallen: true, Rises: false, Rise: 0 }, "it got up");
        sim.InTick(world => Assert.Equal(!rises, VehicleSystem.Recoverable(world, walker)));
    }

    /// <summary>
    /// One on its right side, its belly toward +x: it rolls that way, with a wall there the other way, over its back, and between two it lies.
    /// </summary>
    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, -1)]
    [InlineData(true, true, 0)]
    public void ItRollsTheWayThatHasRoom(bool wallAhead, bool wallBehind, int way)
    {
        const float Away = 40, High = 60, Long = 100;
        var (sim, walker) = Down(Legged("two"), 0, 92);
        using var _ = sim;
        var lay = walker.Position with { Y = SimWorld.Ground };
        if (wallAhead) sim.Environment.Build(lay + new Vector3(Away, 0, -Long), lay + new Vector3(Away + 10, High, Long));
        if (wallBehind) sim.Environment.Build(lay + new Vector3(-Away - 10, 0, -Long), lay + new Vector3(-Away, High, Long));

        sim.RunSeconds(15);

        if (way == 0) Assert.True(walker.Walk is { Fallen: true, Rises: false, Rise: 0 }, "it got up between the walls");
        else
        {
            AssertStands(walker);
            Assert.True((walker.Position.X - lay.X) * way > 10, $"from {lay} it got to {walker.Position}");
        }
    }

    /// <summary>
    /// One down in a gully gets up on its floor or lies: neither do its legs in a steep side lift it, nor does it roll up one, though it is level on top.
    /// </summary>
    [Theory]
    [InlineData(-95f, 0f, 30f, 70f, 90f)]
    [InlineData(0f, 92f, 45f, 45f, 60f)]
    public void ItDoesNotLeaveAGullyOverItsSteepSides(float nose, float side, float wide, float steep, float high)
    {
        const float Aside = 15;
        var (sim, walker) = Down(Legged("four"), nose, side, (x, z) => Math.Clamp((MathF.Abs(x - Aside) - wide / 2) * MathF.Tan(steep * Degree), 0, high));
        using var _ = sim;

        for (int tick = 0; tick < 450 && walker.Walk!.Fallen; tick++) sim.Run(1);

        Assert.All(walker.Walk!.Legs, leg => Assert.True(walker.Walk.Fallen || leg.Foot.Y - SimWorld.Ground < 10, $"it stands on {leg.Foot}"));
    }

    /// <summary>
    /// One on its back at the bottom of a hollow: the ground that rises round it is no wall.
    /// </summary>
    [Theory]
    [InlineData("two")]
    [InlineData("four")]
    public void ItRollsUpTheSideOfAHollow(string legs)
    {
        const float Bottom = 15, Rising = 21;
        var (sim, walker) = Down(Legged(legs), 0, 175, (x, z) => MathF.Max(0, new Vector2(x, z).Length() - Bottom) * MathF.Tan(Rising * Degree));
        using var _ = sim;

        sim.RunSeconds(15);

        AssertStands(walker);
    }

    [Theory]
    [InlineData("two", false)]
    [InlineData("two", true)]
    [InlineData("four", false)]
    [InlineData("four", true)]
    public void TwoWorldsStayInStepAndOneSavedHalfwayGetsUpAsItWouldHave(string legs, bool standing)
    {
        var definition = Legged(legs);
        var (one, first) = Down(definition, 0, 175, Rough);
        var (two, _) = Down(definition, 0, 175, Rough);
        using var disposed = one;
        using var disposedToo = two;
        for (int tick = 0; tick < 450 && !Halfway(first, standing); tick++)
        {
            one.Run(1);
            two.Run(1);
            Assert.True(one.Hash() == two.Hash(), $"the worlds parted at tick {tick}");
        }

        Assert.True(Halfway(first, standing), "it never got that far");
        byte[] save = one.Save();
        using var three = World(definition, Rough, save);
        using var four = World(definition, Rough, save);
        var third = Assert.Single(three.Vehicles.All);
        static object Rising(WalkState w) => (w.Stage, w.Rise, w.RiseFrom, w.RiseTo, w.RiseTurn, w.RiseYaw, w.RollWay, w.RollSpin, w.RollStill);
        Assert.Equal(Rising(first.Walk!), Rising(third.Walk!));
        Assert.Equal(first.Walk!.Legs, third.Walk!.Legs);
        // The test world saves no characters: a pilot sits down as it is loaded.
        foreach (var sim in new[] { three, four }) Assert.True(sim.Seat(third.Id, sim.AddCharacter(-30, 0)));
        for (int tick = 0; tick < 400; tick++)
        {
            one.Run(1);
            three.Run(1);
            four.Run(1);
            Assert.True(three.Hash() == four.Hash(), $"the loaded worlds parted at tick {tick}");
        }

        AssertStands(first);
        AssertStands(third);
        Assert.True(Vector3.Distance(first.Position, third.Position) < 0.1f, $"it stands at {first.Position}, the loaded one at {third.Position}");
    }

    [Fact]
    public void OneSavedHalfwayUpWithOtherNumbersLiesAndGetsUpAnew()
    {
        var definition = Legged("two");
        var (sim, walker) = Down(definition, 0, 92);
        using var _ = sim;
        for (int tick = 0; tick < 450 && !Halfway(walker, standing: false); tick++) sim.Run(1);

        using var loaded = World(definition, save: WalkerSlopeTests.OtherNumbers(sim.Save()));
        var same = Assert.Single(loaded.Vehicles.All);
        Assert.Null(same.Walk);
        loaded.RunSeconds(1);
        Assert.True(loaded.Seat(same.Id, loaded.AddCharacter(-30, 0)));
        loaded.RunSeconds(15);
        AssertStands(same);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithItsDriverGoneHalfwayItLiesAgainUntilAnotherSitsDown(bool standing)
    {
        var (sim, walker) = Down(Legged("two"), 0, 92);
        using var _ = sim;
        for (int tick = 0; tick < 450 && !Halfway(walker, standing); tick++) sim.Run(1);

        sim.InTick(world => Assert.True(sim.Vehicles.Unseat(world, walker.Driver)));
        sim.RunSeconds(8);

        Assert.True(walker.Walk is { Fallen: true, Rise: 0 }, "it got up with nobody aboard");
        Assert.True(sim.Seat(walker.Id, sim.AddCharacter(-60, 0)));
        sim.RunSeconds(15);
        AssertStands(walker);
    }

    [Fact]
    public void OneHalfwayUpIsRecoveredAsOneThatLies()
    {
        var (sim, walker) = Down(Legged("two"), 0, 92);
        using var _ = sim;
        for (int tick = 0; tick < 450 && !Halfway(walker, standing: false); tick++) sim.Run(1);

        sim.InTick(world => Assert.True(VehicleSystem.Recoverable(world, walker)));
        sim.Send(tick => new RecoverVehicle(walker.Id) { Tick = tick });
        sim.RunSeconds(3);

        AssertStands(walker);
    }

    /// <summary>
    /// A body that is no number ends the whole program in the next physics step (a stack overflow in Bepu's tree): the vehicle's own and a fallen
    /// walker's leg are put back before it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFallenWalkerWhoseBodyBreaksIsPutBack(bool leg)
    {
        var (sim, walker) = Down(Legged("four"), 0, 92);
        using var _ = sim;
        var scene = sim.Vehicles.Scene!.Simulation;
        Assert.NotNull(walker.Limbs);
        ref var bodies = ref scene.Bodies.ActiveSet;
        for (int i = 0; i < bodies.Count; i++)
        {
            var handle = bodies.IndexToHandle[i];
            if (handle.Value == walker.Body.Value != leg) scene.Bodies[handle].Velocity.Linear.Y = float.NaN;
        }

        var lay = walker.Position;
        sim.RunSeconds(1);
        Assert.True(Vector3.Distance(lay, walker.Position) < walker.Definition.Size.Length(), $"it is at {walker.Position}, it lay at {lay}");
        Assert.All(walker.Walk!.Legs, l => Assert.True(float.IsFinite(l.Foot.LengthSquared()), $"a foot at {l.Foot}"));
    }
}
