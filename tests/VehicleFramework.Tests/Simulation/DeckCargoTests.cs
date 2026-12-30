using System.Numerics;
using System.Reflection;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Crime;
using Meitou.Simulation.Locks;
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
    static (SimWorld Sim, Vehicle Ship, BuildSite Site) Loaded(bool carrying = false)
    {
        var sim = new SimWorld(carrying: carrying);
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
    /// Whoever is on the deck is no reason to refuse the player's order: a stranger is shut in and carried as anyone.
    /// </summary>
    [Fact]
    public void ARampIsRaisedWithAStrangerOnBoardWhoIsCarriedAlong()
    {
        var (sim, ship, site) = Loaded();
        using var _ = sim;

        sim.RunSeconds(2);
        var stranger = sim.AddCharacter(0, 0);
        void Stand() => sim.InTick(world => Place(world, stranger, OnDeck(ship, new Vector3(0, 0, 20)), site.Id));

        // On the deck before the order comes, and until the closing deck takes it.
        Stand();
        sim.Send(tick => new RampOrder(ship.Id, false) { Tick = tick });
        for (int tick = 0; tick < 10 && ship.Aboard.Count == 0; tick++) Stand();

        Assert.Equal(stranger, Assert.Single(ship.Aboard));
        sim.RunSeconds(3);
        Assert.True(VehicleRamps.Up(ship));
        Assert.Equal(stranger, Assert.Single(ship.Aboard));
    }

    /// <summary>
    /// A captive is put in a cage on the closed deck by the player's order, the vehicle moving on meanwhile; a taken cage takes no second one.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACaptiveIsPutInACageOnTheClosedDeckOfAMovingVehicle(bool taken)
    {
        var (sim, ship, site) = Loaded(carrying: true);
        using var _ = sim;
        var cage = AddCage(sim, site);

        sim.RunSeconds(2);
        var carrier = sim.AddCharacter(0, 0, player: true);
        var captive = sim.AddCharacter(0, 0);
        var other = sim.AddCharacter(500, 0);
        if (taken) sim.InTick(world => Assert.True(world.Fixtures.Imprison(world, other, cage)));
        sim.Send(tick => new RampOrder(ship.Id, false) { Tick = tick });
        for (int tick = 0; tick < 10 && ship.Aboard.Count == 0; tick++) sim.InTick(world => Place(world, carrier, OnDeck(ship, new Vector3(0, 0, 25)), "another"));
        sim.RunSeconds(2);
        sim.InTick(_ =>
        {
            (Cold(sim, carrier).Medical, Cold(sim, captive).Medical) = (new MedicalState([]), new MedicalState([]));
            Cold(sim, captive).Medical!.KnockOut(600);
            (Cold(sim, carrier).Carrying, Cold(sim, captive).CarriedBy) = (captive, carrier);
        });
        Assert.Equal(carrier, Assert.Single(ship.Aboard));

        sim.Send(tick => new PutInCageOrder([carrier]) { Cage = cage.Id, Tick = tick });
        for (int tick = 0; tick < 90; tick++)
        {
            sim.Send(at => new PlaceVehicle(ship.Id, ship.Position + new Vector3(5, 0, 0), ship.Rotation) { Tick = at });
            sim.Run(1);
        }

        Assert.Equal(taken ? other : captive, cage.Occupant);
        Assert.True(cage.Lock!.Locked);
        Assert.Equal(!taken, Cold(sim, captive).IsImprisoned);
        Assert.Equal(taken, !Cold(sim, carrier).Carrying.IsNone);
        Assert.Equal(carrier, Assert.Single(ship.Aboard));
    }

    /// <summary>
    /// An open cage with a prisoner in it is locked on the closed deck of a moving vehicle by the player's order, by one of those told.
    /// </summary>
    [Fact]
    public void ACageIsLockedOnTheClosedDeckOfAMovingVehicle()
    {
        var (sim, ship, site) = Loaded();
        using var _ = sim;
        var cage = AddCage(sim, site, sim.World.Player.Faction);
        sim.RunSeconds(2);
        CharacterId[] crew = [sim.AddCharacter(0, 0, player: true), sim.AddCharacter(0, 0, player: true)];
        var prisoner = sim.AddCharacter(500, 0);
        sim.InTick(world => Assert.True(world.Fixtures.Imprison(world, prisoner, cage)));
        cage.Lock!.Locked = false;
        sim.Send(tick => new RampOrder(ship.Id, false) { Tick = tick });
        for (int tick = 0; tick < 10 && ship.Aboard.Count == 0; tick++)
            sim.InTick(world =>
            {
                Place(world, crew[0], OnDeck(ship, new Vector3(0, 0, 25)), "another");
                Place(world, crew[1], OnDeck(ship, new Vector3(0, 0, -25)), "another");
            });
        Assert.Equal(2, ship.Aboard.Count);
        sim.RunSeconds(2);

        sim.Send(tick => new DoorLockOrder(crew, cage.Id, true) { Tick = tick });
        void Drive(float seconds)
        {
            for (int tick = 0; tick < seconds / sim.World.TickSeconds; tick++)
            {
                sim.Send(at => new PlaceVehicle(ship.Id, ship.Position + new Vector3(5, 0, 0), ship.Rotation) { Tick = at });
                sim.Run(1);
            }
        }

        Drive(1);
        Assert.False(cage.Lock.Locked);
        Assert.Single(crew, c => Cold(sim, c).Deck?.Cage == cage.Id);
        Drive(6);
        Assert.True(cage.Lock.Locked);
        Assert.Equal(prisoner, cage.Occupant);
        Assert.All(crew, c => Assert.Null(Cold(sim, c).Deck!.Cage));
    }

    /// <summary>
    /// The engine makes a carried cage anew, unlocked and empty, as the deck opens: its prisoner stays locked in, over the next closing and opening
    /// too, and one the old cage did not know of yet (just loaded) is taken by the new one.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACageMadeAnewOnTheDeckKeepsItsLockAndItsPrisoner(bool known)
    {
        var (sim, ship, site) = Loaded();
        using var _ = sim;
        var cage = AddCage(sim, site);
        sim.RunSeconds(2);
        var prisoner = sim.AddCharacter(0, 0);
        sim.InTick(world => Assert.True(world.Fixtures.Imprison(world, prisoner, cage)));
        sim.Run(1);
        if (!known) cage.Occupant = CharacterId.None;

        for (int time = 0; time < 2; time++)
        {
            sim.World.Fixtures.Unregister(site.Id);
            var anew = AddCage(sim, site);
            sim.Run(1);

            Assert.Contains(site.Id, ship.Cargo);
            Assert.True(anew.Lock!.Locked);
            Assert.Equal(prisoner, anew.Occupant);

            Ramp(sim, ship, lower: false);
            Assert.True(anew.Lock.Locked);
            Ramp(sim, ship, lower: true);
        }
    }

    /// <summary>
    /// The building <paramref name="site"/> as a cage, unlocked and empty: made as the engine does from its record, which the test world lacks.
    /// </summary>
    static Fixture AddCage(SimWorld sim, BuildSite site, int owner = -1)
    {
        var cage = new Fixture { Id = site.Id, Building = site.Id, Kind = FixtureKind.Cage, Owner = owner, UseRange = 8, Lock = new LockState { Level = 10 } };
        typeof(FixtureRegistry).GetMethod("IndexBuilding", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(sim.World.Fixtures, [site.Id, new List<Fixture> { cage }]);
        return cage;
    }

    static CharacterCold Cold(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Cold(slot)!;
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
