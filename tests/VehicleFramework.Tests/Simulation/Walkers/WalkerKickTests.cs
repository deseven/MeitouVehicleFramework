using System.Numerics;
using Meitou.Simulation.Bodies;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A walker's kick (<see cref="WalkerDynamics.Strike"/>): on four legs or more one leg strikes out and comes back where it stood while the
/// others keep it standing, one leg at a time, only standing still; it hits a character as any leg does, stays in step across worlds and
/// goes on from a save made halfway.
/// </summary>
public class WalkerKickTests
{
    /// <summary>
    /// The splayed four-legged walker standing with a driver, and a point out beyond its left fore foot.
    /// </summary>
    static readonly Dictionary<string, VehicleDefinition> Four = new() { [TestVehicles.Walker] = WalkerTests.FourLegged(true) };

    static (SimWorld Sim, Vehicle Walker, Vector2 Target) Standing(Dictionary<string, VehicleDefinition>? definitions = null)
    {
        var sim = new SimWorld(definitions: definitions ?? Four);
        var id = sim.Spawn(TestVehicles.Walker);
        Assert.True(sim.Seat(id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(3);
        var walker = sim.Get(id);
        Assert.True(walker.Walk!.Legs.All(l => l.Planted), "it does not stand on all its feet");
        var fore = walker.Walk.Legs[1].Foot;
        var out_ = Vector2.Normalize(new Vector2(fore.X - walker.Position.X, fore.Z - walker.Position.Z));
        return (sim, walker, new Vector2(fore.X, fore.Z) + out_ * 15);
    }

    [Fact]
    public void OneLegStrikesOutAndComesBackWhereItStoodWhileTheOthersKeepItStanding()
    {
        var (sim, walker, target) = Standing();
        using var _ = sim;
        var walk = walker.Walk!;
        var stood = walk.Legs.Select(l => l.Foot).ToArray();
        float height = walker.Position.Y;
        WalkerDynamics.Strike(walker, target);
        int kicking = -1, ticks = 0, most = 0;
        float furthest = 0;
        for (int tick = 0; tick < 90; tick++)
        {
            // Asked again mid-kick, for another point: still one leg at a time.
            if (tick == 10) WalkerDynamics.Strike(walker, new Vector2(walker.Position.X, walker.Position.Z) - (target - new Vector2(walker.Position.X, walker.Position.Z)));
            sim.Run(1);
            if (walk.Striking >= 0) (kicking, ticks) = (walk.Striking, ticks + 1);
            most = Math.Max(most, walk.Legs.Count(l => !l.Planted));
            if (kicking >= 0) furthest = MathF.Max(furthest, Vector2.Distance(new(walk.Legs[kicking].Foot.X, walk.Legs[kicking].Foot.Z), new(stood[kicking].X, stood[kicking].Z)));
            Assert.False(walk.Fallen || walk.Toppling, $"it fell at tick {tick}");
            Assert.True(walk.Balance < 0.05f, $"it lost {walk.Balance} of its balance at tick {tick}");
            Assert.True(MathF.Abs(walker.Position.Y - height) < 1.5f, $"its body went from {height} to {walker.Position.Y}");
        }

        Assert.Equal(1, kicking);
        Assert.InRange(ticks, 15, 40);
        Assert.Equal(1, most);
        Assert.True(furthest > 8, $"its foot went only {furthest} out");
        Assert.Equal(-1, walk.Striking);
        Assert.True(walk.Legs.All(l => l.Planted), "a foot did not come down again");
        for (int i = 0; i < stood.Length; i++)
            Assert.True(Vector3.Distance(stood[i], walk.Legs[i].Foot) < 1, $"foot {i} stands at {walk.Legs[i].Foot}, not {stood[i]}");
    }

    [Fact]
    public void ItKicksOnlyStandingStillOnFourLegsOrMoreAndOnlyWhatALegReaches()
    {
        var (sim, walker, target) = Standing();
        using (sim)
        {
            var at = new Vector2(walker.Position.X, walker.Position.Z);
            Assert.True(WalkerDynamics.Reaches(walker, target));
            Assert.False(WalkerDynamics.Reaches(walker, at + (target - at) * 4));
            WalkerDynamics.Strike(walker, at + (target - at) * 4);
            sim.Run(5);
            Assert.Equal(-1, walker.Walk!.Striking);

            sim.Vehicles.DriveTo(walker.Id, new Vector3(0, SimWorld.Ground, 3000));
            sim.RunSeconds(2);
            Assert.True(walker.Speed > 10);
            for (int tick = 0; tick < 30; tick++)
            {
                WalkerDynamics.Strike(walker, new Vector2(walker.Walk.Legs[1].Foot.X, walker.Walk.Legs[1].Foot.Z));
                sim.Run(1);
                Assert.Equal(-1, walker.Walk.Striking);
            }
        }

        using var two = new SimWorld();
        var biped = two.Get(two.Spawn(TestVehicles.Walker));
        two.RunSeconds(3);
        var foot = biped.Walk!.Legs[0].Foot;
        Assert.False(WalkerDynamics.Reaches(biped, new Vector2(foot.X, foot.Z)));
        WalkerDynamics.Strike(biped, new Vector2(foot.X + 5, foot.Z));
        two.Run(5);
        Assert.Equal(-1, biped.Walk.Striking);
    }

    [Fact]
    public void AKickHitsACharacterItReaches()
    {
        var definitions = new Dictionary<string, VehicleDefinition> { [TestVehicles.Walker] = WalkerTests.FourLegged(true) with { Impacts = new CharacterImpacts() } };
        var (sim, walker, target) = Standing(definitions);
        using var _ = sim;
        var at = new Vector2(walker.Position.X, walker.Position.Z);
        target = at + (target - at) * 0.9f;
        var victim = sim.AddCharacter(target.X, target.Y);
        Assert.True(sim.World.Characters.TryResolveNext(victim, out int slot));
        sim.World.Characters.Cold(slot)!.Medical = new MedicalState([]);
        sim.Run(1);
        long before = walker.StruckTick;
        WalkerDynamics.Strike(walker, target);
        sim.RunSeconds(1.5f);
        Assert.True(walker.StruckTick > before, "the kick never struck");
        Assert.NotNull(sim.World.Characters.Cold(slot)!.Strike);
    }

    [Fact]
    public void AFallMidKickEndsTheKick()
    {
        var (sim, walker, target) = Standing();
        using var _ = sim;
        WalkerDynamics.Strike(walker, target);
        sim.Run(8);
        Assert.True(walker.Walk!.Striking >= 0, "it did not kick");

        // Its balance gone mid-kick, with another kick asked in the tick it falls.
        walker.Walk.Balance = 2;
        WalkerDynamics.Strike(walker, target);
        sim.Run(1);

        Assert.True(walker.Walk.Toppling, "it did not fall");
        Assert.Equal(-1, walker.Walk.Striking);
        Assert.Null(walker.Walk.StrikeAsk);
    }

    [Fact]
    public void TwoWorldsKickingAlikeStayInStepAndAKickSavedHalfwayGoesOn()
    {
        var (one, a, target) = Standing();
        var (two, b, _) = Standing();
        using (one)
        using (two)
        {
            WalkerDynamics.Strike(a, target);
            WalkerDynamics.Strike(b, target);
            for (int tick = 0; tick < 12; tick++)
            {
                one.Run(1);
                two.Run(1);
                Assert.True(one.Hash() == two.Hash(), $"the worlds parted at tick {tick}");
            }

            Assert.True(a.Walk!.Striking >= 0);
            byte[] save = one.Save();
            using var three = new SimWorld(definitions: Four, save: save);
            using var four = new SimWorld(definitions: Four, save: save);
            var loaded = Assert.Single(three.Vehicles.All).Walk!;
            Assert.Equal((a.Walk.Striking, a.Walk.StrikeAt), (loaded.Striking, loaded.StrikeAt));
            Assert.Equal(a.Walk.Legs, loaded.Legs);
            for (int tick = 0; tick < 90; tick++)
            {
                three.Run(1);
                four.Run(1);
                Assert.True(three.Hash() == four.Hash(), $"the loaded worlds parted at tick {tick}");
            }

            Assert.Equal(-1, loaded.Striking);
            Assert.True(loaded.Legs.All(l => l.Planted));
        }
    }
}
