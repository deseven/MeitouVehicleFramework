using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Dialogue;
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
    static (SimWorld Sim, Vehicle Ship, BuildSite Site) Loaded(bool combat = false)
    {
        var sim = new SimWorld(combat: combat);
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
    /// A prisoner on somebody's shoulder, one lying on the deck and an enemy come to fight don't hold the ramp down; a bystander does.
    /// </summary>
    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    public void OnlyABystanderOnItsFeetKeepsTheRampFromBeingRaised(bool down, bool carried, bool enemy, bool raised)
    {
        var (sim, ship, _) = Loaded(combat: true);
        using var disposed = sim;
        var carrier = sim.AddCharacter(0, 0, player: true);
        var stranger = sim.AddCharacter(0, 0);
        sim.InTick(world =>
        {
            Assert.True(world.Characters.TryResolveNext(carrier, out int own));
            Assert.True(world.Characters.TryResolveNext(stranger, out int other));
            world.Characters.Next[own].Position = world.Characters.Next[other].Position = OnDeck(ship, Vector3.Zero);
            var cold = world.Characters.Cold(other)!;
            if (down) (cold.Medical = new MedicalState([])).KnockOut(600);
            var memory = world.SystemOf<CombatSystem>()!.Memory = new SquadMemory();
            cold.Faction = world.Player.Faction + 1;
            if (enemy) memory.Flag(world, world.Characters.Cold(own)!.SquadId, stranger, MemoryTag.TempEnemy);
            if (carried) (world.Characters.Cold(own)!.Carrying, cold.CarriedBy) = (stranger, carrier);
        });

        sim.Send(tick => new RampOrder(ship.Id, false) { Tick = tick });
        sim.Run(2);

        Assert.Equal(raised, !ship.Ramps[0].Down);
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

    /// <summary>
    /// The deck's building, one in it and one on the ground beside the ship, as a save would have them.
    /// </summary>
    static BuildSite[] Stand(World world, Vector3 onDeck, Vector3 onGround)
    {
        BuildSite Site(string id, Vector3 at, string? parent = null)
        {
            var site = new BuildSite { Id = id, Record = "test-seat", Materials = [], Complete = true, Parent = parent };
            world.Buildings.Add(site);
            world.Buildings.Move(site, at, Quaternion.Identity);
            return site;
        }

        return [Site("1-zone0.0-INGAME", onDeck), Site("2-zone0.0-INGAME", onDeck, parent: "1-zone0.0-INGAME"), Site("3-zone0.0-INGAME", onGround)];
    }

    /// <summary>
    /// A save of the ship with a building on its deck, and where that and the ground beside it are.
    /// </summary>
    static (byte[] Save, Vector3 OnDeck, Vector3 OnGround) Saved()
    {
        var (sim, ship, _) = Loaded();
        using var _1 = sim;
        sim.RunSeconds(2);
        return (sim.Save(), OnDeck(ship, Vector3.Zero), ship.Position with { X = ship.Position.X + 500, Y = SimWorld.Ground });
    }

    [Fact]
    public void TheDeckBuildingsOfAVehicleNoModHasAnyMoreAreClearedAfterTheLoadAndNoOther()
    {
        var (save, onDeck, onGround) = Saved();
        var without = TestVehicles.Without(TestVehicles.Airship);
        using var sim = new SimWorld(definitions: without, save: save);
        Assert.Empty(sim.Vehicles.All);
        Stand(sim.World, onDeck, onGround);

        // Saved again before they are cleared, they still are after the next load.
        sim.Run(3);
        Assert.Equal(3, sim.World.Buildings.All.Count);
        byte[] again = sim.Save();
        sim.RunSeconds(2);
        Assert.Equal("3-zone0.0-INGAME", Assert.Single(sim.World.Buildings.All).Id);

        using var next = new SimWorld(definitions: without, save: again);
        Stand(next.World, onDeck, onGround);
        next.RunSeconds(2);
        Assert.Equal("3-zone0.0-INGAME", Assert.Single(next.World.Buildings.All).Id);
    }

    [Fact]
    public void AVehicleStillKnownKeepsItsDecksBuildingsOverALoad()
    {
        var (save, onDeck, onGround) = Saved();
        using var sim = new SimWorld(save: save);
        var sites = Stand(sim.World, onDeck, onGround);
        sim.RunSeconds(3);

        Assert.Equal(3, sim.World.Buildings.All.Count);
        Assert.NotNull(sites[0].Carried);
        Assert.Null(sites[2].Carried);
    }

    [Fact]
    public void ARemovedVehicleTakesItsDecksBuildingsWithIt()
    {
        var (sim, ship, _) = Loaded();
        using var _1 = sim;
        sim.RunSeconds(2);
        sim.InTick(world => Stand2(world, ship.Position with { X = ship.Position.X + 500, Y = SimWorld.Ground }));
        sim.Send(tick => new RemoveVehicle(ship.Id) { Tick = tick });
        sim.RunSeconds(1);

        Assert.Empty(sim.Vehicles.All);
        Assert.Equal("9-zone0.0-INGAME", Assert.Single(sim.World.Buildings.All).Id);

        static void Stand2(World world, Vector3 at)
        {
            var site = new BuildSite { Id = "9-zone0.0-INGAME", Record = "test-seat", Materials = [], Complete = true };
            world.Buildings.Add(site);
            world.Buildings.Move(site, at, Quaternion.Identity);
        }
    }

    /// <summary>
    /// The engine puts a loaded save's townless buildings into the nearest outpost before anything carries them. The deck's are out of it before
    /// the first tick (when the outpost is refitted), a dropped vehicle's too; the outpost keeps its own.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADecksBuildingsAreInNoOutpostFromTheFirstTickAfterALoad(bool known)
    {
        var (save, onDeck, onGround) = Saved();
        using var sim = new SimWorld(definitions: known ? null : TestVehicles.Without(TestVehicles.Airship), save: save);
        var sites = Stand(sim.World, onDeck, onGround);
        var town = sim.World.Buildings.AddTown(onGround, 0);
        foreach (var site in sites) site.Town = town.Number;

        sim.Vehicles.Ready(sim.World, fromSave: true);

        Assert.Equal([(0, true), (0, true), (town.Number, false)], sites.Select(s => (s.Town, s.InNoTown)));
        Assert.Same(town, sim.World.Buildings.FindTown(town.Number));
        Assert.Equal(onGround, town.Position);
    }

    /// <summary>
    /// What is built over is read from the floor's grid where that settles it: everywhere the same as asked of each building.
    /// </summary>
    [Fact]
    public void APointIsBuiltOverExactlyWhereABuildingIsNear()
    {
        using var sim = new SimWorld();
        var ship = sim.Get(sim.Spawn(TestVehicles.Airship));
        var deck = ship.Definition.Deck!;
        // Round footprints of different sizes, one of them half off the deck.
        var places = new Dictionary<string, (Vector3 Local, float Radius)>
        {
            ["a"] = (new Vector3(deck.Min.X + 8, deck.Height, deck.Min.Y + 10), 6), ["b"] = (new Vector3(3, deck.Height, 2), 1.3f),
            ["c"] = (new Vector3(deck.Max.X, deck.Height, deck.Max.Y - 5), 9),
        };
        var construction = new ConstructionSystem(new Meitou.Data.GameDatabase(), Meitou.Data.Gameplay.GameConstants.Default,
            Meitou.Simulation.Bodies.BodyOptions.Default, SimWorld.Records([]), [], "", new ConstructionSettings
            {
                EdgeGap = (site, at) => MathF.Max(0, Vector2.Distance(at, new Vector2(site.Position.X, site.Position.Z)) - places[site.Id].Radius),
            });
        using var world = new World(new WorldSettings { Threads = 1, PublishSnapshots = false }, sim.Walk, [construction]);
        foreach (var (id, (local, _)) in places)
        {
            var site = new BuildSite { Id = id, Record = "test-seat", Materials = [], Complete = true };
            world.Buildings.Add(site);
            world.Buildings.Move(site, ship.Position + Vector3.Transform(local, ship.Rotation), ship.Rotation);
            site.Carried = new Meitou.Simulation.Carriers.CarriedSite(default, local, Quaternion.Identity);
            ship.Cargo.Add(id);
        }

        const float margin = 3;
        var floor = DeckFloor.Of(world, ship, deck);
        var random = new Random(5);
        int built = 0;
        for (int k = 0; k < 20_000; k++)
        {
            var at = deck.Min - new Vector2(4) + new Vector2(random.NextSingle(), random.NextSingle()) * (deck.Max - deck.Min + new Vector2(8));
            float nearest = places.Values.Min(p => MathF.Max(0, Vector2.Distance(at, new Vector2(p.Local.X, p.Local.Z)) - p.Radius));
            if (MathF.Abs(nearest - margin) < 0.01f) continue;   // on the line: rounding

            Assert.Equal(nearest < margin, floor.Built(at, deck.Height));
            if (nearest < margin) built++;
        }

        Assert.InRange(built, 100, 19_000);
    }
}
