using System.Numerics;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.WalkerTests;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What throws a walker off its balance, how it catches itself and how it falls. How it gets up by itself: <see cref="WalkerRiseTests"/>.
/// </summary>
public class WalkerFallTests
{
    const float Degree = MathF.PI / 180;

    static void Shove(SimWorld sim, Vehicle v, Vector3 velocity) =>
        sim.Send(tick => new PlaceVehicle(v.Id, v.Position, v.Rotation) { Tick = tick, Velocity = velocity });

    [Fact]
    public void ASmallShoveIsCaughtByAStepAndCostsItBalanceThatComesBack()
    {
        var (sim, walker) = Ridden();
        using var _ = sim;
        var start = walker.Position;

        Shove(sim, walker, new Vector3(40, 0, 0));
        sim.RunSeconds(0.2f);
        float knocked = walker.Walk!.Balance;
        Assert.InRange(knocked, 0.4f, 0.99f);
        sim.RunSeconds(1);
        Assert.InRange(walker.Walk.Balance, 0.01f, knocked - 0.2f);
        sim.RunSeconds(6);

        Assert.Equal(0, walker.Walk.Balance);
        AssertOnItsFeet(walker);
        Assert.True(walker.Position.X - start.X > 10, "the shove did not move it");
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
    public void AWalkerWithNobodyOnItPutDownTiltedLandsOnItsFeetAndParks()
    {
        using var sim = new SimWorld();
        var walker = sim.Get(sim.Spawn(TestVehicles.Walker));
        sim.RunSeconds(2);

        sim.Send(tick => new PlaceVehicle(walker.Id, walker.Position + new Vector3(0, 10, 0),
            walker.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 30 * Degree)) { Tick = tick });
        sim.RunSeconds(6);

        AssertOnItsFeet(walker);
        Assert.True(walker.Held);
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
    public void ATrippedRunnersLegsHangLooseOnItsHipsAndComeToRestOnTheGroundWithinItsReach()
    {
        var (sim, walker) = Tripped();
        using var _ = sim;
        sim.RunSeconds(0.3f);
        var walk = walker.Walk!;
        Assert.True(walk.Toppling || walk.Fallen, "it did not start to fall");
        Vector3 Hip(int i) => walker.Position + Vector3.Transform(Legs.Legs[i].Hip, walker.Rotation);
        for (int tick = 0; tick < 360; tick++)
        {
            sim.Run(1);
            for (int i = 0; i < walk.Legs.Length && !walker.Held; i++)
            {
                var (leg, state) = (Legs.Legs[i], walk.Legs[i]);
                var top = state.Upper.Position + Vector3.Transform(new Vector3(0, leg.Thigh / 2, 0), state.Upper.Orientation);
                Assert.True(Vector3.Distance(Hip(i), top) < 1.5f, $"tick {tick}: thigh {i} is {Vector3.Distance(Hip(i), top)} off its hip");
                var knee = state.Upper.Position - Vector3.Transform(new Vector3(0, leg.Thigh / 2, 0), state.Upper.Orientation);
                var shin = state.Lower.Position + Vector3.Transform(new Vector3(0, leg.Shin / 2, 0), state.Lower.Orientation);
                Assert.True(Vector3.Distance(knee, shin) < 1.5f, $"tick {tick}: shin {i} is {Vector3.Distance(knee, shin)} off its knee");
                // The knee's bend, from straight toward the side it is built to bend to: never past straight.
                var down = Vector3.Transform(Vector3.Transform(-Vector3.UnitY, state.Lower.Orientation), Quaternion.Conjugate(state.Upper.Orientation));
                Assert.True(MathF.Atan2(-down.Z, -down.Y) > -0.05f, $"tick {tick}: knee {i} is bent past straight");
            }
        }

        Assert.True(walk.Fallen && walk.Settled && walker.Held, "it is not down and at rest");
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            var (leg, state) = (Legs.Legs[i], walk.Legs[i]);
            Assert.True(state.Foot.Y > SimWorld.Ground - 0.5f, $"a foot under the ground at {state.Foot}");
            Assert.True(Vector3.Distance(Hip(i), state.Foot) <= Legs.Reach(leg) + leg.Ankle + 0.5f, $"a foot {Vector3.Distance(Hip(i), state.Foot)} from its hip");
            // Its knee, drawn the way the simulation bends it, is out of the ground.
            var pose = global::VehicleFramework.Display.LegDrawing.Of(leg, WalkerDynamics.View(leg, state), walker.Position, walker.Rotation);
            Assert.True(pose.Knee.Y > SimWorld.Ground - 0.5f, $"a knee under the ground at {pose.Knee}");
        }
    }

    /// <summary>
    /// Saved as it catches itself with a step, or halfway down.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWalkerSavedOffItsBalanceGoesOnAsItWouldHave(bool falling)
    {
        var (before, walker) = falling ? Tripped() : Ridden();
        using var _ = before;
        if (!falling) Shove(before, walker, new Vector3(30, 0, 0));
        before.RunSeconds(0.45f);
        Assert.True(falling ? walker.Walk!.Toppling || walker.Walk.Fallen : walker.Walk!.Legs.Any(leg => leg.Swings));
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

        Assert.Equal(falling, loaded.Fallen);
    }
}
