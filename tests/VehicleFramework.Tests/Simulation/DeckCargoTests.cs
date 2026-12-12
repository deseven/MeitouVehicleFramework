using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Movement;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The buildings on a vehicle's deck and those at work on them: taken as cargo, stowed while the deck is closed and standing again once it
/// opens, and whoever is at work on one keeps that as the deck closes.
/// </summary>
public class DeckCargoTests
{
    /// <summary>
    /// A vehicle with a deck, its ramp down, and a building standing on the deck.
    /// </summary>
    static (SimWorld Sim, Vehicle Ship, BuildSite Site) Loaded()
    {
        var sim = new SimWorld();
        var ship = sim.Get(sim.Spawn(TestVehicles.Airship));
        Ramp(sim, ship, lower: true);

        var site = new BuildSite { Id = "1-zone0.0-INGAME", Record = "test-seat", Materials = [], Complete = true };
        sim.InTick(world =>
        {
            world.Buildings.Add(site);
            world.Buildings.Move(site, OnDeck(ship, Vector3.Zero), ship.Rotation);
        });
        return (sim, ship, site);
    }

    /// <summary>
    /// The world's point over <paramref name="local"/> of the deck's floor.
    /// </summary>
    static Vector3 OnDeck(Vehicle ship, Vector3 local) =>
        ship.Position + Vector3.Transform(local with { Y = ship.Definition.Deck!.Height }, ship.Rotation);

    /// <summary>
    /// Orders the ramp and waits for it.
    /// </summary>
    static void Ramp(SimWorld sim, Vehicle ship, bool lower)
    {
        sim.Send(tick => new RampOrder(ship.Id, lower) { Tick = tick });
        sim.RunSeconds(2);
    }

    [Fact]
    public void ABuildingOnTheDeckIsCarriedStowedWhileItIsClosedAndStandsAgainOnceItOpens()
    {
        var (sim, ship, site) = Loaded();
        using var _ = sim;

        sim.RunSeconds(2);
        Assert.NotNull(site.Carried);
        Assert.False(site.Stowed);

        Ramp(sim, ship, lower: false);
        Assert.True(site.Stowed);

        Ramp(sim, ship, lower: true);
        Assert.False(site.Stowed);
        Assert.NotNull(site.Carried);
        Assert.True(Vector3.Distance(site.Position, OnDeck(ship, Vector3.Zero)) < 1);
    }

    [Fact]
    public void WhoeverIsAtWorkOnADecksBuildingKeepsItAsTheDeckCloses()
    {
        var (sim, ship, site) = Loaded();
        using var _ = sim;

        sim.RunSeconds(2);
        // The player's own: a ramp is not raised with strangers on board.
        var sitter = sim.AddCharacter(0, 0, player: true);
        var bystander = sim.AddCharacter(0, 0, player: true);
        // Put on the deck in the tick its ramp starts up: the test world has no navmesh to stand on an open deck by.
        sim.Send(tick => new RampOrder(ship.Id, false) { Tick = tick });
        for (int tick = 0; tick < 10 && ship.Aboard.Count == 0; tick++)
        {
            sim.InTick(world =>
            {
                Place(world, sitter, OnDeck(ship, Vector3.Zero), site.Id);
                Place(world, bystander, OnDeck(ship, new Vector3(0, 0, 20)), "another");
            });
        }

        Assert.Equal(2, ship.Aboard.Count);
        sim.RunSeconds(2);

        Assert.Equal(2, ship.Aboard.Count);
        Assert.Equal((byte)CharacterTask.Operate, TaskOf(sim, sitter));
        Assert.Equal((byte)CharacterTask.Idle, TaskOf(sim, bystander));
    }

    /// <summary>
    /// Puts a character at <paramref name="at"/>, at work on <paramref name="site"/>.
    /// </summary>
    static void Place(World world, CharacterId id, Vector3 at, string site)
    {
        Assert.True(world.Characters.TryResolveNext(id, out int slot));
        ref var hot = ref world.Characters.Next[slot];
        (hot.Position, hot.Task) = (at, (byte)CharacterTask.Operate);
        world.Characters.Cold(slot)!.OperateSite = site;
    }

    static byte TaskOf(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Next[slot].Task;
    }
}
