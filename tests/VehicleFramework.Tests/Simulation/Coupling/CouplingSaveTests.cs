using System.Numerics;
using System.Text;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestTrailers;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Trains through a save: who hangs on whom, where the drawbars point and nothing else, and nothing at all of vehicles that hang on none.
/// </summary>
public class CouplingSaveTests
{
    static SimWorld Parked(out Vehicle lorry, out Vehicle[] all)
    {
        var sim = World();
        (lorry, all, _) = Train(sim, Lorry, Wagon, Wagon, Trailer);
        var head = lorry;
        // Left in a bend, so that the axles are turned.
        for (int t = 0; t < 240; t++) sim.InTick(_ => head.Manual = new DriveInput(head.Speed < 40 ? 1 : 0, 0, 0.8f));
        for (int t = 0; t < 90; t++) sim.InTick(_ => head.Manual = DriveInput.Hold);
        sim.InTick(world => sim.Vehicles.Unseat(world, head.Driver));
        sim.RunSeconds(3);
        Assert.True(head.Held && MathF.Abs(all[0].DrawbarTurn) > 0.05f);
        return sim;
    }

    [Fact]
    public void AParkedTrainComesBackAsItStoodAndStaysInStep()
    {
        using var before = Parked(out var lorry, out var all);
        byte[] save = before.Save();
        using var after = World(save: save);
        var loaded = after.Vehicles.All;
        Assert.Equal(save, after.Save());
        Assert.Equal(before.Hash(), after.Hash());
        for (int i = 0; i < all.Length; i++)
        {
            var (v, was) = (loaded[i + 1], all[i]);
            Assert.Same(loaded[i], v.Coupling!.Ahead);
            Assert.Same(loaded[i].Towing, v);
            Assert.Equal((was.Position, was.Rotation, was.DrawbarTurn), (v.Position, v.Rotation, v.DrawbarTurn));
        }

        for (int tick = 0; tick < 60; tick++)
        {
            before.Run(1);
            after.Run(1);
            Assert.True(before.Hash() == after.Hash(), $"the loaded world parted at tick {tick}");
        }

        Assert.All(loaded.Skip(1), v => Assert.True(Gap(v) < 0.05f));
    }

    /// <summary>
    /// Saved on its way to the hitch with that many units to go.
    /// </summary>
    [Theory]
    [InlineData(Wagon, 12)]
    [InlineData(Wagon, 1.5f)]
    [InlineData(Trailer, 1.5f)]
    public void OneSavedOnItsWayToTheHitchIsThereAfterTheLoad(string towed, float left)
    {
        byte[] save;
        using (var before = World())
        {
            var lorry = before.Get(before.Spawn(Lorry));
            before.RunSeconds(1);
            var behind = SpawnBehind(before, lorry, towed, gap: 15, aside: 5);
            before.RunSeconds(3);
            Couple(before, lorry, behind, lands: false);
            while (Gap(behind) > left) before.Run(1);
            Assert.True(lorry.Train.Moving && Gap(behind) > 0.1f);
            save = before.Save();
        }

        using var after = World(save: save);
        after.RunSeconds(2);
        var loaded = after.Vehicles.All[1];
        Assert.True(loaded.Towed && Gap(loaded) < 0.05f && loaded.Damage == 0, $"off by {Gap(loaded)}");
    }

    [Fact]
    public void WithoutTheOneItHungOnOrWhereThatNoLongerFitsItStandsAlone()
    {
        using var before = Parked(out _, out _);
        byte[] save = before.Save();

        // The lorry's mod is gone, and the wagons got a bigger drawbar than their hitches take.
        var bigger = WagonDefinition with { Drawbar = WagonDefinition.Drawbar! with { Size = CouplingSize.Heavy } };
        var left = All.Values.Where(d => d.Id is not (Lorry or Wagon)).Append(bigger).ToDictionary(d => d.Id);
        using var after = new SimWorld(definitions: left, save: save);
        after.RunSeconds(4);
        var (front, rear, trailer) = (after.Vehicles.All[0], after.Vehicles.All[1], after.Vehicles.All[2]);
        Assert.Equal((false, false, true), (front.Towed, rear.Towed, trailer.Towed));
        Assert.Same(rear, trailer.Head);
        Assert.All(after.Vehicles.All, v => Assert.True(v.Held && v.Damage == 0));
    }

    /// <summary>
    /// Parked behind a lorry whose mod is gone, a trailer comes down on its jack as one that is detached does.
    /// </summary>
    [Fact]
    public void LoadedWithoutTheOneItHungOnItStandsAsADetachedOneDoes()
    {
        using var before = World();
        var (_, all, _) = Train(before, Lorry, Trailer);
        before.RunSeconds(4);
        Assert.True(all[0].Held);
        byte[] save = before.Save();
        using var after = new SimWorld(definitions: All.Values.Where(d => d.Id != Lorry).ToDictionary(d => d.Id), save: save);
        before.Send(tick => new UncoupleVehicle(all[0].Id) { Tick = tick });
        before.RunSeconds(6);
        after.RunSeconds(6);
        var loaded = Assert.Single(after.Vehicles.All);
        Assert.True(loaded.Held && all[0].Held);
        Assert.True(Vector3.Distance(loaded.Forward, all[0].Forward) < 0.001f, $"{loaded.Forward} instead of {all[0].Forward}");
    }

    /// <summary>
    /// A vehicle that is coupled to nothing leaves no trace of the feature in a save, whatever its definition has.
    /// </summary>
    [Fact]
    public void OneThatHangsOnNothingSavesNothingOfIt()
    {
        using var sim = World();
        sim.Spawn(Lorry);
        sim.Spawn(Wagon, 200);
        sim.RunSeconds(1);
        string save = Encoding.UTF8.GetString(sim.Save());
        Assert.DoesNotContain(nameof(SavedVehicle.TowedBy), save, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(nameof(SavedVehicle.DrawbarTurn), save, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The same drive twice, hash by hash: joints are made and dropped on the way.
    /// </summary>
    [Fact]
    public void TwoTrainsDrivenAlikeHashAlikeEveryTick()
    {
        using var one = Parked(out var first, out _);
        using var two = Parked(out var second, out _);
        for (int tick = 0; tick < 300; tick++)
        {
            foreach (var (sim, v) in new[] { (one, first), (two, second) })
                sim.InTick(_ => (v.Manual, v.StillTicks) = (new DriveInput(tick < 150 ? 1 : -1, 0, MathF.Sin(tick / 40f)), 0));
            Assert.True(one.Hash() == two.Hash(), $"the worlds parted at tick {tick}");
        }
    }
}
