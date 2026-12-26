using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Player;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// How far a vehicle's inventories are used from (<see cref="VehicleReach"/>): opened from anywhere, leaving whoever opens them to what it is
/// doing, and items passing between a character and the vehicle only near its body or from its seats (the engine's own moves).
/// </summary>
public class StoreReachTests
{
    /// <summary>
    /// The engine's own limit, to one spot beside the vehicle: a character farther than it moves items only as the vehicle reaches it.
    /// </summary>
    const float EngineReach = ContainerAccess.TradingRange;

    static readonly Dictionary<string, VehicleDefinition> Stored = new(TestVehicles.All)
    {
        [TestVehicles.Car] = TestVehicles.CarDefinition with { Inventory = new InventoryDefinition(10, 10) },
    };

    static ItemInstance Iron() => new() { Record = "test-iron", Name = "Iron", Type = FcsRecordType.Item, Width = 1, Height = 1 };

    static int Slot(SimWorld sim, CharacterId id) => sim.World.Characters.TryResolveNext(id, out int slot) ? slot : throw new InvalidOperationException();

    static Inventory Own(SimWorld sim, CharacterId id) => sim.World.Characters.Cold(Slot(sim, id))!.Inventory!;

    static InventoryItemToken Token(Inventory grid, ItemInstance item) =>
        new(grid.All().ToList().IndexOf(item), item.Record, item.Section, item.X, item.Y, item.Quantity, item.Quality);

    /// <summary>
    /// The player gives <paramref name="command"/> in the paused game: what it is told.
    /// </summary>
    static IReadOnlyList<string> Paused(SimWorld sim, Func<long, SimCommand> command)
    {
        sim.World.TakeMessages();
        sim.Send(command);
        sim.World.ApplyPausedInterfaceCommands();
        return sim.World.TakeMessages();
    }

    [Fact]
    public void ItemsPassWithinTheReachOfTheBodyAllRoundItAndFromItsSeats()
    {
        using var sim = new SimWorld(definitions: Stored);
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        var half = car.Definition.Size / 2;
        string[] keys = [VehicleInventories.Key(car.Id), VehicleComponents.Key(car.Id)];
        CharacterId[] near = [sim.AddCharacter(0, half.Z + VehicleReach.Items - 5), sim.AddCharacter(half.X + VehicleReach.Items - 5, 0), sim.AddCharacter(-half.X - VehicleReach.Items + 5, 0)];
        CharacterId[] far = [sim.AddCharacter(0, half.Z + VehicleReach.Items + 5), sim.AddCharacter(-half.X - VehicleReach.Items - 5, 0)];
        var rider = sim.AddCharacter(30, 0);
        sim.Run(1);

        Assert.All(keys, key =>
        {
            Assert.All(near, id => Assert.True(sim.Vehicles.Reaches(sim.World, Slot(sim, id), key)));
            Assert.All(far, id => Assert.False(sim.Vehicles.Reaches(sim.World, Slot(sim, id), key)));
        });
        Assert.False(sim.Vehicles.Reaches(sim.World, Slot(sim, near[0]), "another-mods-box"));

        // High over somebody on the ground it is out of reach too; its own rider reaches it wherever it is.
        Assert.True(sim.Seat(car.Id, rider));
        car.Position += new Vector3(0, VehicleReach.Items + 50, 0);
        Assert.False(sim.Vehicles.Reaches(sim.World, Slot(sim, near[1]), keys[0]));
        Assert.True(sim.Vehicles.Reaches(sim.World, Slot(sim, rider), keys[0]));
    }

    [Fact]
    public void AStoreOpensForTheNearestSelectedFromAfarAndLeavesItWalking()
    {
        using var sim = new SimWorld(definitions: Stored);
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        var (farther, walker) = (sim.AddCharacter(3000, 0, player: true), sim.AddCharacter(2000, 0, player: true));
        sim.Run(1);
        sim.Send(tick => new MoveOrder([walker], new Vector3(2500, SimWorld.Ground, 0)) { Tick = tick });
        sim.RunSeconds(1);
        var goal = sim.World.Characters.Next[Slot(sim, walker)].Goal;
        sim.World.Player.Selection.AddRange([farther, walker]);
        int openings = sim.World.Player.ContainerOpenings;

        Paused(sim, tick => new OpenContainerOrder([], VehicleInventories.Key(car.Id)) { Tick = tick });

        Assert.Equal(VehicleInventories.Key(car.Id), sim.World.Player.OpenContainer);
        Assert.Equal(walker, sim.World.Player.ContainerOpener);
        Assert.Equal(openings + 1, sim.World.Player.ContainerOpenings);
        Assert.Equal([farther, walker], sim.World.Player.Selection);
        float before = sim.World.Characters.Next[Slot(sim, walker)].Position.X;
        sim.RunSeconds(1);
        Assert.Equal(goal, sim.World.Characters.Next[Slot(sim, walker)].Goal);
        Assert.True(sim.World.Characters.Next[Slot(sim, walker)].Position.X > before + 5);
    }

    [Fact]
    public void ARiderOfAnotherVehicleOpensItFromItsSeatAndOneBesideItByTheGamesOrder()
    {
        using var sim = new SimWorld(definitions: Stored);
        var (car, other) = (sim.Get(sim.Spawn(TestVehicles.Car)), sim.Get(sim.Spawn(TestVehicles.Car, x: 1000)));
        var (rider, beside) = (sim.AddCharacter(1030, 0, player: true), sim.AddCharacter(30, 0, player: true));
        Assert.True(sim.Seat(other.Id, rider));
        string key = VehicleInventories.Key(car.Id);

        Paused(sim, tick => new OpenContainerOrder([rider], key) { Tick = tick });

        Assert.Equal((key, rider), (sim.World.Player.OpenContainer, sim.World.Player.ContainerOpener));
        sim.RunSeconds(1);
        Assert.Contains(rider, other.Riders);

        // With one beside it told too, the order goes to that one alone, and the engine carries it out.
        var order = new OpenContainerOrder([rider, beside], key) { Tick = sim.Tick };
        IReadOnlyList<SimCommand> left = [];
        sim.InTick(world => left = sim.Vehicles.Take(world, [order]));
        Assert.Equal([beside], Assert.IsType<OpenContainerOrder>(Assert.Single(left)).Characters);
    }

    [Fact]
    public void NothingIsPutInOrTakenOutFromAfarAndBothWorkUpToTheReach()
    {
        using var sim = new SimWorld(definitions: Stored);
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        float half = car.Definition.Size.X / 2;
        Assert.True(VehicleReach.Items > EngineReach + 20);
        var (near, far) = (sim.AddCharacter(half + VehicleReach.Items - 5, 0, player: true), sim.AddCharacter(half + VehicleReach.Items + 5, 0, player: true));
        var (stored, carried, brought) = (Iron(), Iron(), Iron());
        sim.InTick(_ => Assert.True(car.Inventories[0].Add(stored) && Own(sim, far).Add(carried) && Own(sim, near).Add(brought)));
        string key = VehicleInventories.Key(car.Id);
        var store = ItemOwner.AtSite(key);

        Assert.Empty(Paused(sim, tick => new OpenContainerOrder([far], key) { Tick = tick }));
        Assert.Equal([VehicleReach.OutOfReach], Paused(sim, tick => new LiftItem(far, store, Token(car.Inventories[0], stored), 1) { Tick = tick }));
        Assert.Null(sim.World.Player.Held);
        Assert.Empty(Paused(sim, tick => new LiftItem(far, ItemOwner.Of(far), Token(Own(sim, far), carried), 1) { Tick = tick }));
        Assert.Equal([VehicleReach.OutOfReach], Paused(sim, tick => new PlaceHeld(store, "main", 5, 5) { Tick = tick }));
        Assert.Null(sim.World.Player.Held);
        Assert.Equal([stored], car.Inventories[0].Items);
        Assert.Equal([carried], Own(sim, far).Items);

        // Past the engine's own distance, still in the vehicles'.
        Assert.Empty(Paused(sim, tick => new LiftItem(near, ItemOwner.Of(near), Token(Own(sim, near), brought), 1) { Tick = tick }));
        Assert.Empty(Paused(sim, tick => new PlaceHeld(store, "main", 5, 5) { Tick = tick }));
        Assert.Contains(brought, car.Inventories[0].Items);
        Assert.Empty(Paused(sim, tick => new LiftItem(near, store, Token(car.Inventories[0], stored), 1) { Tick = tick }));
        Assert.Empty(Paused(sim, tick => new PlaceHeld(ItemOwner.Of(near), "main", 0, 0) { Tick = tick }));
        Assert.Equal([stored], Own(sim, near).Items);
    }

    [Fact]
    public void NothingPassesToAVehicleInTheAirFromTheGroundUnderIt()
    {
        using var sim = new SimWorld(definitions: Stored);
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        var under = sim.AddCharacter(-car.Definition.Size.X / 2 - 10, 0, player: true);
        var (stored, carried) = (Iron(), Iron());
        sim.InTick(_ => Assert.True(car.Inventories[0].Add(stored) && Own(sim, under).Add(carried)));
        string key = VehicleInventories.Key(car.Id);
        var store = ItemOwner.AtSite(key);
        car.Position += new Vector3(0, VehicleReach.Items + 50, 0);
        Assert.Empty(Paused(sim, tick => new OpenContainerOrder([under], key) { Tick = tick }));
        Assert.Equal(key, sim.World.Player.OpenContainer);

        // It stands where the engine reaches the store from: only the vehicles' own rule keeps it off.
        var spot = sim.Vehicles.Container(sim.World, key)!.Position;
        var at = sim.World.Characters.Next[Slot(sim, under)].Position;
        Assert.True(Vector2.Distance(new(spot.X, spot.Z), new(at.X, at.Z)) < EngineReach);

        Assert.Equal([VehicleReach.OutOfReach], Paused(sim, tick => new LiftItem(under, store, Token(car.Inventories[0], stored), 1) { Tick = tick }));
        Assert.Empty(Paused(sim, tick => new LiftItem(under, ItemOwner.Of(under), Token(Own(sim, under), carried), 1) { Tick = tick }));
        Assert.Equal([VehicleReach.OutOfReach], Paused(sim, tick => new PlaceHeld(store, "main", 5, 5) { Tick = tick }));
        Assert.Equal([stored], car.Inventories[0].Items);
        Assert.Equal([carried], Own(sim, under).Items);
    }
}
