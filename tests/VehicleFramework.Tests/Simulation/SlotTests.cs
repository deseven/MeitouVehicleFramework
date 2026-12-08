using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle's slots as the engine's item slots: the sections its components inventory declares, the rule for a move by hand in
/// and out, who reaches them, and the engine's own lift and placement swapping one component for another.
/// </summary>
public class SlotTests
{
    static Vector3 Ahead(Vehicle v, float far) => v.Position + v.Forward * far;

    static Inventory Items(SimWorld sim, CharacterId who) =>
        sim.World.Characters.TryResolveNext(who, out int slot) ? sim.World.Characters.Cold(slot)!.Inventory! : throw new InvalidOperationException();

    /// <summary>
    /// Applies <paramref name="command"/> in the next tick and returns what was posted to the player.
    /// </summary>
    static IReadOnlyList<string> Do(SimWorld sim, Func<long, SimCommand> command)
    {
        sim.World.TakeMessages();
        sim.Send(command);
        sim.Run(1);
        return sim.World.TakeMessages();
    }

    static InventoryItemToken Token(Inventory grid, ItemInstance item) =>
        new(grid.All().ToList().IndexOf(item), item.Record, item.Section, item.X, item.Y, item.Quantity, item.Quality);

    string? Asked(SimWorld sim, Vehicle car, string slot, ItemInstance item, StorageUse use, string? soFar = null)
    {
        string key = VehicleComponents.Key(car.Id);
        var section = sim.Vehicles.Sections(sim.World, key).Single(s => s.Name == slot);
        return sim.Vehicles.Refuses(sim.World, new ContainerSectionAsk(sim.Tick, key, section, item, CharacterId.None, use, soFar));
    }

    [Fact]
    public void TheComponentsInventoryDeclaresOneSectionPerSlotOfTheSlotsSizeForOneItem()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));

        var sections = sim.Vehicles.Sections(sim.World, VehicleComponents.Key(car.Id));

        Assert.Equal(car.Definition.Bare.Slots.Select(s => (s.Id, s.Width, s.Height)), sections.Select(s => (s.Name, s.Width, s.Height)));
        Assert.Empty(sim.Vehicles.Sections(sim.World, VehicleInventories.Key(car.Id)));
        Assert.Empty(sim.Vehicles.Sections(sim.World, "another-mods-box"));
    }

    [Fact]
    public void WhatGoesInIsWhatFitsTheSlotTakenOrNotAndAnotherModsAnswerIsLeftAlone()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        var who = sim.AddCharacter(-20, 0);
        var (strong, huge, rack) = (sim.Give(who, TestVehicles.StrongEngine), sim.Give(who, TestVehicles.HugeEngine), sim.Give(who, TestVehicles.Rack));

        Assert.Null(Asked(sim, car, TestVehicles.EngineSlot, strong, StorageUse.Put));
        Assert.False(string.IsNullOrEmpty(Asked(sim, car, TestVehicles.EngineSlot, rack, StorageUse.Put)));
        Assert.False(string.IsNullOrEmpty(Asked(sim, car, TestVehicles.RackSlot, strong, StorageUse.Put)));
        Assert.False(string.IsNullOrEmpty(Asked(sim, car, TestVehicles.EngineSlot, huge, StorageUse.Put)));
        Assert.False(string.IsNullOrEmpty(Asked(sim, car, TestVehicles.RackSlot, new ItemInstance { Record = "not-a-component" }, StorageUse.Put)));
        Assert.Equal("sealed", Asked(sim, car, TestVehicles.EngineSlot, strong, StorageUse.Put, "sealed"));

        var foreign = new ContainerSectionAsk(sim.Tick, "another-mods-box", new ContainerSection("engine", 4, 4), rack, who, StorageUse.Put, null);
        Assert.Null(sim.Vehicles.Refuses(sim.World, foreign));
    }

    [Fact]
    public void NothingGoesInOrOutByHandWhileTheVehicleMoves()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        var installed = VehicleComponents.In(car.Components, TestVehicles.EngineSlot)!;
        Assert.Null(Asked(sim, car, TestVehicles.EngineSlot, installed, StorageUse.Take));

        Assert.True(sim.Seat(car.Id, sim.AddCharacter(-20, 0)));
        sim.RunSeconds(2);
        sim.Vehicles.DriveTo(car.Id, Ahead(car, 3000));
        sim.RunSeconds(4);

        Assert.False(string.IsNullOrEmpty(Asked(sim, car, TestVehicles.EngineSlot, installed, StorageUse.Take)));
        Assert.False(string.IsNullOrEmpty(Asked(sim, car, TestVehicles.RackSlot, VehicleComponents.Item(null, TestVehicles.Rack), StorageUse.Put)));
    }

    [Fact]
    public void TheComponentsAreReachedFromAnywhereBesideTheVehicleAndFromItsSeats()
    {
        using var sim = new SimWorld();
        var truck = sim.Get(sim.Spawn(TestVehicles.Car));
        string key = VehicleComponents.Key(truck.Id);
        var half = truck.Definition.Size / 2;
        int Slot(CharacterId id) => sim.World.Characters.TryResolveNext(id, out int slot) ? slot : -1;

        var atNose = sim.AddCharacter(0, half.Z + VehicleComponents.Reach - 2);
        var atSide = sim.AddCharacter(half.X + VehicleComponents.Reach - 2, 0);
        var far = sim.AddCharacter(0, half.Z + VehicleComponents.Reach + 10);
        var seated = sim.AddCharacter(-20, 0);
        sim.Run(1);

        Assert.True(sim.Vehicles.Reaches(sim.World, Slot(atNose), key));
        Assert.True(sim.Vehicles.Reaches(sim.World, Slot(atSide), key));
        Assert.False(sim.Vehicles.Reaches(sim.World, Slot(far), key));
        Assert.True(sim.Seat(truck.Id, seated));
        Assert.True(sim.Vehicles.Reaches(sim.World, Slot(seated), key));
    }

    [Fact]
    public void AComponentDraggedOntoATakenSlotSwapsWithTheOneInItAndTheVehicleFollows()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        var who = sim.AddCharacter(-20, 0, player: true);
        var strong = sim.Give(who, TestVehicles.StrongEngine);
        var (own, slots) = (ItemOwner.Of(who), ItemOwner.AtSite(VehicleComponents.Key(car.Id)));
        var weak = VehicleComponents.In(car.Components, TestVehicles.EngineSlot)!;

        Assert.Empty(Do(sim, tick => new LiftItem(who, own, Token(Items(sim, who), strong), 1) { Tick = tick }));
        Assert.Empty(Do(sim, tick => new PlaceHeld(slots, TestVehicles.EngineSlot, 0, 0) { Tick = tick }));

        Assert.Equal(strong.Record, VehicleComponents.In(car.Components, TestVehicles.EngineSlot)?.Record);
        Assert.Equal(weak.Record, sim.World.Player.Held?.Item.Record);
        sim.Run(1);
        Assert.Equal(TestVehicles.StrongWatts, car.Definition.Power.Watts);
        Assert.True(car.Definition.Operable);
        Assert.Equal(0, sim.World.GroundItems.Count);

        // The old one does not go on to the rack's slot: back to the character.
        Do(sim, tick => new PlaceHeld(slots, TestVehicles.RackSlot, 0, 0) { Tick = tick });
        Assert.Null(VehicleComponents.In(car.Components, TestVehicles.RackSlot));
        Assert.Null(sim.World.Player.Held);
        Assert.Equal(weak.Record, Assert.Single(Items(sim, who).Items).Record);
    }

    [Fact]
    public void AComponentLiftedOutLeavesTheVehicleInoperableUntilItIsPutBack()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        var who = sim.AddCharacter(-20, 0, player: true);
        var (own, slots) = (ItemOwner.Of(who), ItemOwner.AtSite(VehicleComponents.Key(car.Id)));
        var engine = VehicleComponents.In(car.Components, TestVehicles.EngineSlot)!;

        Assert.Empty(Do(sim, tick => new LiftItem(who, slots, Token(car.Components, engine), 1) { Tick = tick }));
        sim.Run(1);
        Assert.False(car.Definition.Operable);
        Assert.Equal(TestVehicles.EngineSlot, Assert.Single(car.Definition.Missing).Id);

        Assert.Empty(Do(sim, tick => new PlaceHeld(slots, TestVehicles.EngineSlot, 0, 0) { Tick = tick }));
        sim.Run(1);
        Assert.True(car.Definition.Operable);
        Assert.Equal(engine.Record, VehicleComponents.In(car.Components, TestVehicles.EngineSlot)?.Record);
    }

    [Fact]
    public void AComponentMovedByHandInThePausedGameIsFollowedWithoutATick()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        var who = sim.AddCharacter(-20, 0, player: true);
        sim.Run(1);
        var slots = ItemOwner.AtSite(VehicleComponents.Key(car.Id));
        var engine = VehicleComponents.In(car.Components, TestVehicles.EngineSlot)!;
        long tick = sim.Tick;

        sim.World.Commands.Enqueue(new LiftItem(who, slots, Token(car.Components, engine), 1) { Tick = tick });
        sim.World.ApplyPausedInterfaceCommands();

        Assert.Equal(tick, sim.Tick);
        Assert.False(car.Definition.Operable);

        sim.World.Commands.Enqueue(new PlaceHeld(slots, TestVehicles.EngineSlot, 0, 0) { Tick = tick });
        sim.World.ApplyPausedInterfaceCommands();

        Assert.True(car.Definition.Operable);
    }

    [Fact]
    public void AnInstallOrderOnATakenSlotGivesTheOldComponentBack()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        var who = sim.AddCharacter(-20, 0);
        sim.Give(who, TestVehicles.StrongEngine);

        sim.Send(tick => new InstallComponent(car.Id, TestVehicles.EngineSlot) { Character = who, Item = TestVehicles.StrongEngine.Id, Tick = tick });
        sim.Run(1);

        Assert.Same(TestVehicles.StrongEngine, car.Definition.Installed[TestVehicles.EngineSlot]);
        Assert.Equal(TestVehicles.WeakEngine.Id, Assert.Single(Items(sim, who).Items).Record);
    }
}
