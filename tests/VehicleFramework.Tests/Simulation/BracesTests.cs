using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle's braces (<see cref="BracesDefinition"/>, <see cref="VehicleBraces"/>): they stand it upright on a slope over the same spot, its low side
/// raised and nothing of it in the ground; as far as they reach; it drives only with them drawn in, and they move only with its ramp up; saved on
/// their way; and docking at a wall it is planned, braced and then lowers its ramp upright.
/// </summary>
public class BracesTests
{
    const string Tower = "test-braced-tower";
    const float Wall = DockingTests.Wall, Walkway = 92, Seconds = 4;

    internal static VehicleDefinition Definition(float reach = 60)
    {
        var d = DockingTests.OnHighWheels();
        return d with
        {
            Id = Tower,
            Ramps = [d.Ramps[0] with { Lowered = 0.4f }],
            Deck = d.Deck! with { Doors = [new DeckDoor(new Vector2(0, -52), 20, 10)] },
            Braces = new BracesDefinition([.. new[] { -50f, 50 }.SelectMany(z => new[] { new BraceLeg(new Vector3(24, -2, z)), new BraceLeg(new Vector3(-24, -2, z)) })], reach)
            {
                Seconds = Seconds, DrawnIn = 3,
            },
        };
    }

    static SimWorld World(float across = 0, float ahead = 0, float reach = 60, byte[]? save = null) =>
        new(definitions: new Dictionary<string, VehicleDefinition> { [Tower] = Definition(reach) }, save: save, shape: (x, z) => x * across + (z - Wall) * ahead);

    static (Vehicle Vehicle, CharacterId Driver) Crewed(SimWorld sim, float x = 0, float z = 0, float yaw = 0)
    {
        var v = sim.Get(sim.Spawn(Tower, x, z, yaw));
        var driver = sim.AddCharacter(x + 60, z, player: true);
        Assert.True(sim.Seat(v.Id, driver));
        // Set down level, it drops onto the slope.
        sim.RunSeconds(4);
        return (v, driver);
    }

    static void Brace(SimWorld sim, Vehicle v, bool down = true)
    {
        sim.Send(tick => new BraceOrder(v.Id, down) { Tick = tick });
        sim.RunSeconds(Seconds + 0.5f);
    }

    static float Lean(Vehicle v) => MathF.Acos(MathF.Min(1, Vector3.Transform(Vector3.UnitY, v.Rotation).Y));

    [Theory]
    [InlineData(0.3f, 0)]
    [InlineData(-0.3f, 0)]
    [InlineData(0, 0.2f)]
    [InlineData(0.2f, -0.2f)]
    public void TheyStandItUprightWithItsLowSideRaisedAndLetItDownAgain(float across, float ahead)
    {
        using var sim = World(across, ahead);
        var (v, _) = Crewed(sim, yaw: 0.4f);
        var (stood, turned, forward) = (v.Position, v.Rotation, v.Forward);
        Assert.InRange(Lean(v), 0.15f, 0.4f);

        Brace(sim, v);

        Assert.True(VehicleBraces.Set(v), string.Join(" ", sim.World.TakeMessages()));
        Assert.True(v.Held);
        Assert.InRange(Lean(v), 0, 0.001f);
        Assert.InRange(Vector2.Distance(new(v.Position.X, v.Position.Z), new(stood.X, stood.Z)), 0, 0.01f);
        Assert.InRange(MathF.Abs(forward.X * v.Forward.Z - forward.Z * v.Forward.X), 0, 0.001f);
        float lowest = float.MaxValue;
        foreach (var w in v.Definition.Wheels)
        {
            var sole = v.Position + Vector3.Transform(w.Mount - new Vector3(0, w.Travel * (1 - w.Rest) + w.Radius, 0), v.Rotation);
            lowest = MathF.Min(lowest, sole.Y - sim.Walk.Terrain(sole.X, sole.Z));
        }

        // Its highest wheel stands on the ground, the others hang over it.
        Assert.InRange(lowest, -0.01f, 2);
        for (int i = 0; i < v.Braces.Feet.Length; i++)
        {
            var (mount, foot) = VehicleBraces.Leg(v.Definition.Braces!, i, v.Braces.Feet[i], v.Braces.Share, v.Position, v.Rotation);
            Assert.Equal(sim.Walk.Terrain(foot.X, foot.Z), foot.Y, 0.1f);
            Assert.InRange(Vector2.Distance(new(mount.X, mount.Z), new(foot.X, foot.Z)), 0, 0.1f);
        }

        Brace(sim, v, down: false);
        sim.RunSeconds(2);
        Assert.True(VehicleBraces.Up(v));
        Assert.InRange(Vector3.Distance(v.Position, stood), 0, 2);
        Assert.InRange(MathF.Abs(Quaternion.Dot(v.Rotation, turned)), 0.999f, 1.001f);
    }

    [Fact]
    public void TheyStraightenItAsFarAsTheyReach()
    {
        using var sim = World(across: 0.35f);
        var (full, _) = Crewed(sim);
        Brace(sim, full);
        float longest = Longest(full);

        float reach = longest * 0.75f;
        using var less = World(across: 0.35f, reach: reach);
        var (v, _) = Crewed(less);
        float lean = Lean(v);
        Brace(less, v);

        Assert.True(VehicleBraces.Set(v));
        Assert.InRange(Lean(v), 0.03f, lean - 0.05f);
        Assert.InRange(Longest(v), reach * 0.8f, reach + 0.01f);

        static float Longest(Vehicle v) => Enumerable.Range(0, v.Braces.Feet.Length)
            .Max(i => Vector3.Distance(v.Position + Vector3.Transform(v.Definition.Braces!.Legs[i].Mount, v.Rotation), v.Braces.Feet[i]));
    }

    [Fact]
    public void WhereTheyReachNothingTheyAreRefused()
    {
        using var sim = World(across: 0.3f, reach: 4);
        var (v, _) = Crewed(sim);
        Brace(sim, v);
        Assert.True(VehicleBraces.Up(v));
        Assert.Contains(sim.World.TakeMessages(), m => m.Contains("braces", StringComparison.Ordinal));
    }

    [Fact]
    public void ItDrivesOffOnlyOnceTheyAreDrawnIn()
    {
        using var sim = World(across: 0.2f);
        var (v, _) = Crewed(sim);
        Brace(sim, v);
        var stood = v.Position;

        sim.InTick(_ => v.Route.Goal = v.Position + new Vector3(0, 0, 300));
        sim.RunSeconds(Seconds / 2);
        Assert.True(VehicleBraces.Moving(v));
        Assert.InRange(Vector2.Distance(new(v.Position.X, v.Position.Z), new(stood.X, stood.Z)), 0, 0.01f);

        sim.RunSeconds(15);
        Assert.True(VehicleBraces.Up(v));
        Assert.True(v.Position.Z > stood.Z + 50, $"still at {v.Position}");
    }

    [Fact]
    public void TheyAndTheRampWaitForEachOther()
    {
        using var sim = World(across: 0.2f);
        var (v, _) = Crewed(sim);
        sim.Send(tick => new BraceOrder(v.Id, true) { Tick = tick });
        sim.RunSeconds(1);
        sim.Send(tick => new RampOrder(v.Id, true) { Tick = tick });
        sim.RunSeconds(1);
        Assert.False(v.RampDown);

        sim.RunSeconds(Seconds);
        sim.Send(tick => new RampOrder(v.Id, true) { Tick = tick });
        sim.RunSeconds(2);
        Assert.True(v.RampDown);

        Brace(sim, v, down: false);
        Assert.True(VehicleBraces.Set(v));
        Assert.InRange(Lean(v), 0, 0.001f);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public void ASaveKeepsThemOnTheirWay(float seconds)
    {
        using var sim = World(across: 0.25f);
        var (v, _) = Crewed(sim);
        ulong drawn = sim.Hash();
        sim.Send(tick => new BraceOrder(v.Id, true) { Tick = tick });
        sim.RunSeconds(seconds);
        Assert.NotEqual(drawn, sim.Hash());

        using var loaded = World(across: 0.25f, save: sim.Save());
        var again = Assert.Single(loaded.Vehicles.All);
        Assert.Equal((v.Braces.Down, v.Braces.Share), (again.Braces.Down, again.Braces.Share));
        Assert.Equal(v.Braces.Feet, again.Braces.Feet);

        loaded.RunSeconds(Seconds + 1);
        Assert.True(VehicleBraces.Set(again) && again.Held);
        Assert.InRange(Lean(again), 0, 0.001f);

        // As the one that was never saved, let down again.
        sim.RunSeconds(Seconds + 1);
        Assert.InRange(Vector3.Distance(v.Position, again.Position), 0, 0.01f);
        Brace(sim, v, down: false);
        Brace(loaded, again, down: false);
        Assert.InRange(Vector3.Distance(v.Position, again.Position), 0, 0.5f);
    }

    [Fact]
    public void ASaveOfOtherBracesLoadsWithThemDrawnIn()
    {
        Assert.False(BraceState.Read([1, 1, 0, 0], 4, 6).Down);
        Assert.False(BraceState.Read(null, 4, 6).Down);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BrokenWhileTheyMoveItsRampFallsOnceTheyStandStill(bool down)
    {
        using var sim = World(across: 0.2f);
        var (v, _) = Crewed(sim);
        if (!down) Brace(sim, v);
        sim.Send(tick => new BraceOrder(v.Id, down) { Tick = tick });
        sim.RunSeconds(1);
        sim.Hit(v.Id, v.Definition.Health * (v.Definition.BrokenAt + 1) / 2);
        sim.RunSeconds(1);
        Assert.True(v.Broken && VehicleBraces.Moving(v) && !v.RampDown);

        sim.RunSeconds(Seconds);

        Assert.Equal(down, VehicleBraces.Set(v));
        Assert.True(v.RampOpen);
    }

    /// <summary>
    /// On a walkway that ends just behind the ramp's free edge whoever stands on the plate as it rises is left on the wall, not put down past it.
    /// </summary>
    [Fact]
    public void WhoStandsOnThePlateIsLeftOnTheWallAsItRises()
    {
        using var sim = World();
        DockingTests.Raise(sim, Walkway, parapet: 0);
        var (v, _) = Crewed(sim, 0, 300);
        var walker = sim.AddCharacter(100, 300, player: true);
        sim.Send(tick => new DockOrder(v.Id, new Vector3(0, SimWorld.Ground, Wall)) { Tick = tick });
        DockingTests.Finish(sim, v);
        Assert.True(v.RampOpen);

        var edge = v.Position + Vector3.Transform(v.Definition.Ramps[0].Edge(1, v.RampFit), v.Rotation);
        sim.Walk.Floors = (_, z) => z > Wall && z < edge.Z + 2 ? SimWorld.Ground + Walkway : null;
        sim.InTick(world =>
        {
            Assert.True(world.Characters.TryResolveNext(walker, out int slot));
            world.Characters.Next[slot].Position = edge - new Vector3(0, 0, 6);
            VehicleRamps.Order(world, v, lower: false);
            Assert.Equal(SimWorld.Ground + Walkway, world.Characters.Next[slot].Position.Y, 0.1f);
        });
    }

    /// <summary>
    /// Parked with its doorway open, on its braces, docked, and with the ramp up again: the loaded world stays in step with the one it was saved from.
    /// </summary>
    [Theory]
    [InlineData("parked")]
    [InlineData("braced")]
    [InlineData("docked")]
    [InlineData("raised")]
    public void ALoadedTowerStaysInStep(string state)
    {
        using var before = World(across: state == "braced" ? 0.2f : 0);
        DockingTests.Raise(before, Walkway, parapet: 0);
        var (v, driver) = Crewed(before, 0, 300);
        if (state == "braced") Brace(before, v);
        if (state is "docked" or "raised")
        {
            before.Send(tick => new DockOrder(v.Id, new Vector3(0, SimWorld.Ground, Wall)) { Tick = tick });
            DockingTests.Finish(before, v);
            Assert.True(v.RampOpen && v.Ramps[0].OffSides != default);
        }

        if (state == "raised") before.Send(tick => new RampOrder(v.Id, false) { Tick = tick });
        // Its driver is no part of the vehicles' save.
        before.Send(tick => new LeaveVehicleOrder([driver]) { Tick = tick });
        before.RunSeconds(5);
        Assert.Equal(state != "docked", VehicleRamps.Up(v));

        using var after = World(across: state == "braced" ? 0.2f : 0, save: before.Save());
        DockingTests.Raise(after, Walkway, parapet: 0);
        before.Run(1);
        after.Run(1);
        for (int tick = 0; tick < 150; tick++)
        {
            Assert.True(before.Hash() == after.Hash(), $"the loaded world parted at tick {tick}");
            before.Run(1);
            after.Run(1);
        }
    }

    [Fact]
    public void AWreckStandsOnThemNoMore()
    {
        using var sim = World(across: 0.25f);
        var (v, _) = Crewed(sim);
        Brace(sim, v);
        sim.Hit(v.Id, v.Definition.Health * 2);
        sim.RunSeconds(1);
        Assert.True(v.Destroyed && VehicleBraces.Up(v));
    }

    [Fact]
    public void PutElsewhereItStandsOnItsWheelsThere()
    {
        using var sim = World(across: 0.25f);
        var (v, _) = Crewed(sim);
        Brace(sim, v);
        var there = new Vector3(400, sim.Walk.Terrain(400, 100) + 20, 100);
        sim.Send(tick => new PlaceVehicle(v.Id, there, Quaternion.Identity) { Tick = tick });
        sim.RunSeconds(4);
        Assert.True(VehicleBraces.Up(v));
        Assert.InRange(v.Position.X, 350, 450);
    }

    [Fact]
    public void ItsDoorwaysStepsReachTheGroundAsFarAsItIsRaised()
    {
        using var sim = World(ahead: 0.3f);
        var (v, _) = Crewed(sim);
        Brace(sim, v);
        sim.RunSeconds(5);
        Assert.True(v.DoorsOpen);
        var view = sim.Vehicles.View(sim.World, v.Id)!;
        Assert.True(view.Braces!.Value.Steps > 10, $"{view.Braces.Value.Steps} farther");

        // The steps out of the back: the walkable slab that reaches farthest out behind.
        float low = float.MaxValue, ground = 0;
        foreach (var box in VehicleDeckNav.Shape(view)!.Boxes.Where(b => b.Walkable))
        {
            var foot = box.Centre + Vector3.Transform(new Vector3(0, 0, -box.Half.Z), box.Rotation);
            var other = box.Centre + Vector3.Transform(new Vector3(0, 0, box.Half.Z), box.Rotation);
            foreach (var end in new[] { foot, other })
                if (end.Y < low) (low, ground) = (end.Y, sim.Walk.Terrain(end.X, end.Z));
        }

        Assert.True(low < ground, $"the steps end at {low}, the ground there is at {ground}");
    }

    /// <summary>
    /// On ground so steep along the wall that the ramp of a leaning tower strikes or misses it, it docks standing upright.
    /// </summary>
    [Theory]
    [InlineData(0.3f, 0)]
    [InlineData(-0.35f, 100)]
    [InlineData(0.2f, -100)]
    public void ItDocksUprightOnSteepGround(float along, float x)
    {
        using var sim = World(along);
        DockingTests.Raise(sim, Walkway, parapet: 0);
        var (v, _) = Crewed(sim, x, 300);
        sim.Send(tick => new DockOrder(v.Id, new Vector3(x, SimWorld.Ground, Wall)) { Tick = tick });
        DockingTests.Finish(sim, v);

        Assert.True(v.DeckOpen && v.RampOpen, $"at {v.Position} its ramp is not down: {string.Join(" ", sim.World.TakeMessages())}");
        Assert.True(VehicleBraces.Set(v));
        Assert.InRange(Lean(v), 0, 0.001f);

        // Sent elsewhere, it raises the ramp, draws them in and goes.
        sim.Send(tick => new RampOrder(v.Id, false) { Tick = tick });
        sim.RunSeconds(2);
        sim.InTick(_ => v.Route.Goal = v.Position - new Vector3(0, 0, 200));
        sim.RunSeconds(Seconds + 15);
        Assert.True(VehicleBraces.Up(v));
        Assert.True(v.Position.Z < Wall - 100, $"still at {v.Position}");
    }

    /// <summary>
    /// Standing a little beside the only gap in the battlements its ramp fits through, it is pushed before it while it is raised.
    /// </summary>
    [Theory]
    [InlineData(10, true)]
    [InlineData(0, false)]
    public void TheyPushItBeforeTheGapItStandsBeside(float shift, bool docks)
    {
        // Where it docks when it stands before the gap to begin with.
        using var first = BeforeTheGap(shift);
        var (straight, _) = Crewed(first, 0, 300);
        first.Send(tick => new DockOrder(straight.Id, new Vector3(0, SimWorld.Ground, Wall)) { Tick = tick });
        DockingTests.Finish(first, straight);
        Assert.True(straight.RampOpen, $"at {straight.Position}: {string.Join(" ", first.World.TakeMessages())}");

        using var sim = BeforeTheGap(shift);
        var (v, _) = Crewed(sim, straight.Position.X + 8, straight.Position.Z);
        var stood = v.Position;
        sim.Send(tick => new DockOrder(v.Id, new Vector3(0, SimWorld.Ground, Wall)) { Tick = tick });
        sim.RunSeconds(3);

        // Else it drives off for another try.
        Assert.Equal(docks, v.Braces.Down);
        if (!docks) return;

        Assert.InRange(MathF.Abs(v.Position.X - stood.X), 0, 1);
        DockingTests.Finish(sim, v);
        Assert.True(v.RampOpen);
        Assert.InRange(stood.X - v.Position.X, 2, shift);
    }

    /// <summary>
    /// Sloping ground before a wall with two merlons on it, twice <paramref name="half"/> apart about <paramref name="middle"/>: the ramp is 20 wide.
    /// </summary>
    static SimWorld BeforeTheGap(float shift, float half = 13, float middle = 0)
    {
        var d = Definition();
        var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [Tower] = d with { Braces = d.Braces! with { Shift = shift } } },
            shape: (x, _) => x * 0.15f);
        DockingTests.Raise(sim, Walkway, parapet: 0);
        foreach (var (from, to) in new[] { (-200f, middle - half), (middle + half, 200f) })
            sim.Environment.Build(new Vector3(from, SimWorld.Ground, Wall), new Vector3(to, SimWorld.Ground + 200, Wall + 4));
        return sim;
    }

    /// <summary>
    /// A gap hardly wider than the ramp, between the places looked at first, does where there is no better place.
    /// </summary>
    [Fact]
    public void ItTakesATightGapWhereThereIsNoOther()
    {
        using var sim = BeforeTheGap(shift: 10, half: 12, middle: 1);
        var (v, _) = Crewed(sim, 0, 300);
        sim.Send(tick => new DockOrder(v.Id, new Vector3(0, SimWorld.Ground, Wall)) { Tick = tick });
        DockingTests.Finish(sim, v);
        Assert.True(v.RampOpen, $"at {v.Position}: {string.Join(" ", sim.World.TakeMessages())}");
    }

    /// <summary>
    /// A lip before the walkway that the ramp would strike: the vehicle is raised over it, as little as does, and one too high is left.
    /// </summary>
    [Fact]
    public void ItIsRaisedOverALipInTheRampsWay()
    {
        var d = Definition();
        var ramp = d.Ramps[0];
        float stance = VehicleFitting.Stance(d), front = DockPlan.Front(d, ramp), top = 0;
        const float Before = 8, Lip = 2;
        DockGround With(float lip) => new(
            (_, z) => z < front + Before ? 0 : z < front + Before + Lip ? top + lip : top,
            (_, z, _) => z < front + Before ? 0 : top);
        (Vector3 Position, Quaternion) At(float lip, out DockPlan.Landing landing, out DockPlan.Landing low)
        {
            var ground = With(lip);
            var braced = DockPlan.Braced(d, ramp, front, new Vector3(0, stance, 0), Quaternion.Identity, ground);
            landing = braced.Landing;
            low = DockPlan.Lands(ramp, new Vector3(0, stance, 0), Quaternion.Identity, ground, out _, out _);
            return braced.Stance;
        }

        top = stance + ramp.Hinge.Y - 14;
        var stood = At(0, out var landing, out var low);
        Assert.Equal((DockPlan.Landing.Lies, DockPlan.Landing.Lies), (landing, low));
        Assert.Equal(stance, stood.Position.Y, 0.1f);

        float lip = 0;
        while (low == DockPlan.Landing.Lies) stood = At(++lip, out landing, out low);
        Assert.Equal(DockPlan.Landing.Lies, landing);
        Assert.InRange(stood.Position.Y - stance, 1, 5);

        At(lip + 30, out landing, out _);
        Assert.NotEqual(DockPlan.Landing.Lies, landing);
    }

    [Fact]
    public void WrongBracesAreAProblem()
    {
        var d = Definition();
        Assert.Null(d.Problem());
        Assert.NotNull((d with { Braces = d.Braces! with { Legs = [] } }).Problem());
        Assert.NotNull((d with { Braces = d.Braces! with { Reach = 0 } }).Problem());
        Assert.NotNull((d with { Braces = d.Braces! with { Seconds = 0 } }).Problem());
        Assert.NotNull((d with { Braces = d.Braces! with { DrawnIn = 100 } }).Problem());
        Assert.NotNull((d with { Braces = d.Braces! with { Shift = 100 } }).Problem());
        Assert.NotNull((TestVehicles.All.Values.First(v => v.Medium == VehicleMedium.Water) with { Braces = d.Braces }).Problem());
    }
}
