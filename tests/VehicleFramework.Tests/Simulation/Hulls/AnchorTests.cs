using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Meitou.Data.World;
using Meitou.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.AnchorSea;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The rules of a hull's anchors (<see cref="VehicleAnchors"/>): how they are let go and what is refused, what they mean for a ramp and for
/// orders, and the save. How they hold the hull: <see cref="AnchorHoldTests"/>.
/// </summary>
public class AnchorTests
{
    static string Tr(string text) => global::VehicleFramework.Texts.Tr(text);

    /// <summary>
    /// Waves of two trains, 500 and 200 units long times <paramref name="stretch"/>.
    /// </summary>
    internal sealed class Swell : HullRide.Waves
    {
        public Swell(float scale, float stretch = 1) : base((6, 500 * stretch, 0.64f), (3, 200 * stretch, 1.88f)) => Scale = scale;
    }

    static void Ramp(SimWorld sim, Vehicle v, bool lower)
    {
        sim.Send(tick => new RampOrder(v.Id, lower) { Tick = tick });
        sim.RunSeconds(2);
    }

    [Fact]
    public void AnchorsLetGoFallToTheBedOneAfterTheOtherTheFirstAtOnceTheSameWayInEveryWorld()
    {
        (float[] Times, ulong Hash) LetGo()
        {
            using var sim = Sea(Ship);
            var v = sim.Get(sim.Spawn(TestVehicles.Boat));
            sim.RunSeconds(3);
            var times = new float[2];
            Order(sim, v, drop: true, seconds: 0);
            for (int t = 0; t < 40 / sim.World.TickSeconds; t++)
            {
                sim.Run(1);
                for (int i = 0; i < 2; i++)
                    if (times[i] == 0 && v.Anchors[i].Phase != AnchorPhase.Waiting) times[i] = (t + 1) * sim.World.TickSeconds;
            }

            Assert.Equal(sim.World.TickSeconds, times.Min());
            Assert.InRange(times.Max(), times.Min() + sim.World.TickSeconds, Ship.Hull!.Anchors!.LetGoSpread + 0.1f);
            Assert.True(VehicleAnchors.Anchored(v));
            Assert.All(v.Anchors, a => Assert.Equal(sim.Walk.TerrainHeight(a.Position.X, a.Position.Z), a.Position.Y, 3));
            // Straight down from its hawse: the ship lay still.
            Assert.InRange(Stray(v), 0, 10);
            return (times, sim.Hash());
        }

        var (one, two) = (LetGo(), LetGo());
        Assert.Equal(one.Times, two.Times);
        Assert.Equal(one.Hash, two.Hash);
    }

    [Fact]
    public void AnchorsAreNotLetGoOverTooDeepAWater()
    {
        using var sim = Sea(Ship.Anchored(g => g with { ChainLength = 200 }));
        var ship = sim.Get(sim.Spawn(TestVehicles.Boat));
        sim.RunSeconds(3);
        sim.World.TakeMessages();
        Order(sim, ship, drop: true);
        Assert.Contains(Tr("The water is too deep to anchor here."), sim.World.TakeMessages());
        Assert.False(VehicleAnchors.Out(ship));
    }

    [Fact]
    public void AnAnchorThatComesDownOutOfItsChainsReachIsHauledBackAndTold()
    {
        // Let go over a bed in its chain's reach that falls away under it while it falls.
        float bed = WorldWater.Height - 100;
        using var sim = Sea(Ship, bed: () => bed);
        var v = sim.Get(sim.Spawn(TestVehicles.Boat));
        sim.RunSeconds(5);
        sim.World.TakeMessages();
        Order(sim, v, drop: true, seconds: 0.5f);
        Assert.Contains(v.Anchors, a => a.Phase is not AnchorPhase.Stowed);
        bed = WorldWater.Height - 800;
        sim.RunSeconds(100);
        Assert.Contains(Tr("The water is too deep to anchor here."), sim.World.TakeMessages());
        Assert.All(v.Anchors, a => Assert.True(a.Phase is AnchorPhase.Hauling or AnchorPhase.Stowed));
    }

    [Fact]
    public void AnAnchorInAHawsePipeRunsOutOfItBeforeItFallsAndBackIntoItAfterItIsHauled()
    {
        var place = new AnchorPlace(new Vector3(0, 15, -195)) { Stowed = new Vector3(0, 26.6f, -195) };
        using var sim = Sea(Ship.Anchored(g => g with { Places = [place], LetGoSpread = 0 }));
        var ship = sim.Get(sim.Spawn(TestVehicles.Boat));
        sim.RunSeconds(3);
        int InPipe(AnchorPhase phase, Func<bool> until)
        {
            int ticks = 0;
            for (int t = 0; t < 900 && !until(); t++)
            {
                sim.Run(1);
                if (VehicleAnchors.View(ship, 0) is not { Out: > 0 and < 1 } view) continue;
                ticks++;
                Assert.Equal(phase, view.Phase);
                Assert.Equal(0, view.Chain);
            }

            return ticks;
        }

        Order(sim, ship, drop: true, seconds: 0);
        Assert.True(InPipe(AnchorPhase.Falling, () => VehicleAnchors.Anchored(ship)) > 5, "it did not run out of its pipe");
        Assert.Equal(1, VehicleAnchors.View(ship, 0).Out);
        Order(sim, ship, drop: false, seconds: 0);
        Assert.True(InPipe(AnchorPhase.Hauling, () => !VehicleAnchors.Out(ship)) > 5, "it did not go back into its pipe");
        Assert.Equal(0, VehicleAnchors.View(ship, 0).Out);
    }

    [Fact]
    public void ARampIsLoweredOnlyAtAnchorAndTheAnchorIsNotWeighedWhileItIsDown()
    {
        using var sim = Sea(Lander);
        var boat = sim.Get(sim.Spawn(TestVehicles.Boat));
        sim.RunSeconds(3);
        sim.World.TakeMessages();

        Ramp(sim, boat, lower: true);
        Assert.False(boat.RampDown);
        Assert.Contains(Tr("The ramp can only be lowered at anchor or aground."), sim.World.TakeMessages());

        Order(sim, boat, drop: true);
        UntilDown(sim, boat);
        Ramp(sim, boat, lower: true);
        Assert.True(boat.RampDown);

        Order(sim, boat, drop: false, seconds: 1);
        Assert.Contains(Tr("The anchor can't be weighed while the ramp is down."), sim.World.TakeMessages());
        Assert.True(VehicleAnchors.Anchored(boat));

        Ramp(sim, boat, lower: false);
        sim.RunSeconds(2);
        Order(sim, boat, drop: false, seconds: 20);
        Assert.False(VehicleAnchors.Out(boat));
    }

    [Fact]
    public void ARampIsLoweredTouchingTheBottomWithoutAnchoring()
    {
        float bed = WorldWater.Height - 100;
        using var sim = Sea(Lander, bed: () => bed);
        var boat = sim.Get(sim.Spawn(TestVehicles.Boat));
        sim.RunSeconds(3);
        // The bed comes up under its bottom.
        bed = boat.Position.Y - Lander.Size.Y / 2;
        Ramp(sim, boat, lower: true);
        Assert.True(boat.RampDown);
        Assert.False(VehicleAnchors.Out(boat));
    }

    [Fact]
    public void AtAnchorTooARampIsNotLoweredOnARoughSea()
    {
        var sea = new Swell(0);
        using var sim = Sea(Lander, sea);
        var boat = sim.Get(sim.Spawn(TestVehicles.Boat));
        sim.RunSeconds(3);
        Order(sim, boat, drop: true);
        UntilDown(sim, boat);
        sea.Scale = 0.3f;
        sim.RunSeconds(30);
        sim.World.TakeMessages();
        Ramp(sim, boat, lower: true);
        Assert.False(boat.RampDown);
        Assert.Contains(Tr("The sea is too rough to lower the ramp: find calmer water near the coast."), sim.World.TakeMessages());
    }

    [Fact]
    public void AHullSpawnedWithARampAndAnchorsLetsThemGoAndLowersItsRampWhereItsChainReaches()
    {
        foreach (float chain in new[] { 500f, 100 })
        {
            using var sim = Sea(Lander.Anchored(g => g with { ChainLength = chain }));
            sim.Send(tick => new SpawnVehicle(TestVehicles.Boat, new Vector3(0, SimWorld.Ground, 0), 0) { Tick = tick });
            sim.RunSeconds(40);
            var boat = Assert.Single(sim.Vehicles.All);
            Assert.Equal(chain > 300, VehicleAnchors.Anchored(boat));
            Assert.Equal(chain > 300, VehicleAnchors.Out(boat));
            Assert.Equal(chain > 300, boat.RampDown);
        }
    }

    /// <summary>
    /// Until an anchor is down on the bed the hull is an ordinary one under way: its order is kept and driven, a new one taken; the moment the
    /// first takes hold its order ends silently, its screws go to idle and move orders are refused with the reason.
    /// </summary>
    [Fact]
    public void AHullGoesOnUnderItsOrderUntilAnAnchorTakesHold()
    {
        using var sim = Sea(Ship);
        var v = sim.Get(sim.Spawn(TestVehicles.Boat));
        var who = sim.AddCharacter(0, 0, player: true);
        Assert.True(sim.Seat(v.Id, who, 0));
        sim.RunSeconds(5);
        Way(v, v.Position + new Vector3(0, 0, 20000));
        sim.RunSeconds(40);
        float going = v.GroundSpeed;
        Assert.True(going > 0.5f * v.Definition.TopSpeed, $"it made only {going / 10:0.0} m/s");
        Order(sim, v, drop: true, seconds: 1);

        // While they fall: a new order is taken like any other.
        sim.World.TakeMessages();
        var goal = new Vector3(v.Position.X + 2000, WorldWater.Height, v.Position.Z + 20000);
        sim.Send(tick => new MoveOrder([who], goal) { Tick = tick });
        sim.RunClick();
        Assert.DoesNotContain(sim.World.TakeMessages(), m => m.Contains("lies at anchor", StringComparison.Ordinal));
        Assert.NotNull(v.Route.Goal);
        Way(v, v.Route.Goal!.Value);
        float least = float.MaxValue;
        while (!VehicleAnchors.Holding(v))
        {
            Assert.NotNull(v.Route.Goal);
            least = MathF.Min(least, v.GroundSpeed);
            sim.Run(1);
        }

        Assert.True(least > 0.9f * going, "it slowed for its falling anchors");

        // Once one holds: the order is over, silently, and new ones are refused.
        Assert.Null(v.Route.Goal);
        Assert.Empty(sim.World.TakeMessages());
        sim.Send(tick => new MoveOrder([who], goal) { Tick = tick });
        sim.RunClick();
        Assert.Null(v.Route.Goal);
        Assert.Contains(sim.World.TakeMessages(), m => m.Contains("lies at anchor", StringComparison.Ordinal));
        // Its screw winds down to idle over its response, never put astern.
        float lowest = v.ScrewShare;
        for (float t = 0; t < HullDynamics.ResponseOf(v.Definition) + 1; t += sim.World.TickSeconds)
        {
            sim.Run(1);
            lowest = MathF.Min(lowest, v.ScrewShare);
        }

        Assert.True(lowest >= 0 && v.ScrewShare < 0.01f, $"its screw at {v.ScrewShare:0.000}, at least {lowest:0.000}");
    }

    [Fact]
    public void AnAnchoredHullTakesNoMoveOrderAndKeepsTheOthersSentWithItWhereTheyAre()
    {
        using var sim = Sea(Lander);
        var first = sim.Get(sim.Spawn(TestVehicles.Boat, x: -100));
        var second = sim.Get(sim.Spawn(TestVehicles.Boat, x: 100));
        var a = sim.AddCharacter(-200, 0, player: true);
        var b = sim.AddCharacter(200, 0, player: true);
        Assert.True(sim.Seat(first.Id, a, 0));
        Assert.True(sim.Seat(second.Id, b, 0));
        sim.RunSeconds(3);
        Order(sim, first, drop: true);
        UntilDown(sim, first);
        sim.World.TakeMessages();

        var goal = new Vector3(0, WorldWater.Height, 800);
        sim.Send(tick => new MoveOrder([a, b], goal) { Tick = tick });
        sim.RunClick();
        Assert.Null(first.Route.Goal);
        Assert.Null(second.Route.Goal);
        Assert.Equal(b, second.Riders[0]);
        Assert.Contains(sim.World.TakeMessages(), m => m.Contains("lies at anchor", StringComparison.Ordinal));

        Order(sim, first, drop: false, seconds: 20);
        Assert.False(VehicleAnchors.Out(first));
        sim.Send(tick => new MoveOrder([a, b], goal) { Tick = tick });
        sim.RunClick();
        Assert.NotNull(first.Route.Goal ?? first.Route.Final);
        Assert.NotNull(second.Route.Goal ?? second.Route.Final);
    }

    /// <summary>
    /// Saved while its anchors fall, lie on the bed or come up.
    /// </summary>
    [Theory]
    [InlineData(1.5f, false)]
    [InlineData(30, false)]
    [InlineData(30, true)]
    public void AHullWithItsAnchorsOutGoesThroughASaveInStep(float seconds, bool weighed)
    {
        using var before = Sea(Ship);
        var ship = before.Get(before.Spawn(TestVehicles.Boat));
        before.RunSeconds(3);
        Order(before, ship, drop: true, seconds: seconds);
        if (weighed) Order(before, ship, drop: false, seconds: 5);
        Assert.All(ship.Anchors, a => Assert.NotEqual(AnchorPhase.Stowed, a.Phase));
        using var after = Sea(Ship, save: before.Save());
        for (int tick = 0; tick < 1200; tick++)
        {
            before.Run(1);
            after.Run(1);
            Assert.True(before.Hash() == after.Hash(), $"the loaded world parted at tick {tick}");
        }

        Assert.Equal(!weighed, VehicleAnchors.Anchored(Assert.Single(after.Vehicles.All)));
    }

    /// <summary>
    /// A save from before there were anchors, its ramp down or not.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOlderSavesHullLoadsWithItsAnchorsStowedAndDropsAndWeighsThemAsEver(bool rampDown)
    {
        float bed = WorldWater.Height - 100;
        using var before = Sea(Lander, bed: () => bed);
        var boat = before.Get(before.Spawn(TestVehicles.Boat));
        before.RunSeconds(3);
        if (rampDown)
        {
            bed = boat.Position.Y - Lander.Size.Y / 2;
            Ramp(before, boat, lower: true);
            bed = WorldWater.Height - 100;
        }

        var older = JsonNode.Parse(before.Save())!;
        foreach (var entry in older["Vehicles"]!.AsArray()) entry!.AsObject().Remove("Anchors");
        using var after = Sea(Lander, bed: () => bed, save: Encoding.UTF8.GetBytes(older.ToJsonString()));
        var loaded = Assert.Single(after.Vehicles.All);
        after.RunSeconds(2);
        Assert.False(VehicleAnchors.Out(loaded));
        Assert.Equal(rampDown, loaded.RampDown);

        Order(after, loaded, drop: true, seconds: 0);
        UntilDown(after, loaded);
        if (rampDown) Ramp(after, loaded, lower: false);
        Order(after, loaded, drop: false, seconds: 30);
        Assert.False(VehicleAnchors.Out(loaded));
    }

    [Fact]
    public void AHullWhoseAnchorsStayStowedMovesExactlyAsOneWithoutThem()
    {
        (Vector3 At, Quaternion Turn, string Save) Run(VehicleDefinition d)
        {
            using var sim = Sea(d, new Swell(0.5f));
            var v = sim.Get(sim.Spawn(TestVehicles.Boat));
            sim.RunSeconds(5);
            sim.Send(tick => new ShoveVehicle(v.Id, v.Forward * 20 + Vector3.Transform(Vector3.UnitX, v.Rotation) * 10) { Tick = tick });
            sim.RunSeconds(20);
            return (v.Position, v.Rotation, Encoding.UTF8.GetString(sim.Save()));
        }

        var with = Run(Ship);
        var without = Run(TestHulls.Ship);
        Assert.Equal((without.At, without.Turn), (with.At, with.Turn));
        Assert.DoesNotContain("\"Anchors\"", without.Save, StringComparison.Ordinal);
    }
}
