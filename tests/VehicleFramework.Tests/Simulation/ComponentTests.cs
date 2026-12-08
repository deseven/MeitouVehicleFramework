using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Components in the world: items in a vehicle's components inventory, which the vehicle is fitted to.
/// </summary>
public class ComponentTests
{
    static Vector3 Ahead(Vehicle v, float far) => v.Position + v.Forward * far;

    static Meitou.Simulation.Items.Inventory Items(SimWorld sim, CharacterId who) =>
        sim.World.Characters.TryResolveNext(who, out int slot) ? sim.World.Characters.Cold(slot)!.Inventory! : throw new InvalidOperationException();

    [Fact]
    public void ASpawnedVehicleHasItsStockComponentsAsItems()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));

        Assert.Equal(TestVehicles.WeakEngine.Id, VehicleComponents.In(car.Components, TestVehicles.EngineSlot)?.Record);
        Assert.Equal(TestVehicles.SmallWheels.Id, VehicleComponents.In(car.Components, TestVehicles.WheelSlot)?.Record);
        Assert.Null(VehicleComponents.In(car.Components, TestVehicles.RackSlot));
        Assert.Equal(TestVehicles.WeakEngine.Weight, VehicleComponents.In(car.Components, TestVehicles.EngineSlot)!.Weight);
        Assert.True(car.Definition.Operable);
        Assert.Equal(TestVehicles.CarMass, car.Definition.Mass);
        Assert.Equal(TestVehicles.WeakWatts, car.Definition.Power.Watts);
    }

    [Fact]
    public void TheVehicleIsFittedToWhateverLiesInItsSlots()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));

        sim.Fit(car.Id, TestVehicles.EngineSlot, TestVehicles.StrongEngine);
        sim.Fit(car.Id, TestVehicles.RackSlot, TestVehicles.Rack);

        Assert.Equal(TestVehicles.StrongWatts, car.Definition.Power.Watts);
        Assert.Equal(TestVehicles.CarMass - TestVehicles.WeakEngine.Weight + TestVehicles.StrongEngine.Weight + TestVehicles.Rack.Weight, car.Definition.Mass);
        sim.RunSeconds(2);
        Assert.Equal(car.Definition.Mass, car.BodyMass, 1);
    }

    [Fact]
    public void WhatDoesNotBelongInASlotIsPutOutBesideTheVehicle()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        var before = car.Definition;

        sim.Fit(car.Id, TestVehicles.RackSlot, TestVehicles.StrongEngine);
        sim.Fit(car.Id, "no-such-slot", TestVehicles.Rack);
        sim.InTick(_ => VehicleComponents.Put(car.Components, TestVehicles.RackSlot, new Meitou.Simulation.Items.ItemInstance { Record = "not-a-component" }));

        Assert.Same(before, car.Definition);
        Assert.Equal(2, car.Components.Items.Count);
        Assert.Equal(3, sim.World.GroundItems.Count);
    }

    [Fact]
    public void ACarWithoutItsEngineTakesNoDriveButKeepsItsSeats()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        var driver = sim.AddCharacter(-20, 0);
        sim.Fit(car.Id, TestVehicles.EngineSlot, null);
        Assert.False(car.Definition.Operable);

        Assert.True(sim.Seat(car.Id, driver));
        var start = car.Position;
        sim.Send(tick => new MoveOrder([driver], Ahead(car, 500)) { Tick = tick });
        sim.RunSeconds(6);

        Assert.Equal(driver, car.Driver);
        Assert.Null(car.Route.Goal);
        Assert.False(car.EngineOn);
        Assert.True(Vector3.Distance(start, car.Position) < 1, $"moved {Vector3.Distance(start, car.Position)}");
    }

    [Fact]
    public void WithItsEngineBackItDrivesAgain()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        var driver = sim.AddCharacter(-20, 0);
        sim.Fit(car.Id, TestVehicles.EngineSlot, null);
        sim.Fit(car.Id, TestVehicles.EngineSlot, TestVehicles.StrongEngine);
        Assert.True(sim.Seat(car.Id, driver));
        sim.RunSeconds(2);

        var start = car.Position;
        sim.Vehicles.DriveTo(car.Id, Ahead(car, 600));
        sim.RunSeconds(6);

        Assert.True(Vector3.Distance(start, car.Position) > 200, $"went only {Vector3.Distance(start, car.Position)}");
    }

    [Fact]
    public void ACarUnderWayThatLosesItsEngineGivesItsGoalUp()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        Assert.True(sim.Seat(car.Id, sim.AddCharacter(-20, 0)));
        sim.RunSeconds(2);
        sim.Vehicles.DriveTo(car.Id, Ahead(car, 3000));
        sim.RunSeconds(4);
        Assert.NotNull(car.Route.Goal);

        sim.Fit(car.Id, TestVehicles.EngineSlot, null);
        sim.RunSeconds(8);

        Assert.Null(car.Route.Goal);
        Assert.True(MathF.Abs(car.Speed) < 5, $"still going {car.Speed}");
    }

    [Fact]
    public void WithoutItsWheelsACarLiesOnItsBodyAndStandsUpAgainWithThem()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        sim.RunSeconds(3);
        float stood = car.Position.Y;

        sim.Fit(car.Id, TestVehicles.WheelSlot, null);
        sim.RunSeconds(4);

        Assert.Empty(car.Wheels);
        Assert.False(car.Definition.Operable);
        Assert.Equal(SimWorld.Ground + TestVehicles.CarDefinition.Size.Y / 2, car.Position.Y, 0.5f);

        sim.Fit(car.Id, TestVehicles.WheelSlot, TestVehicles.SmallWheels);
        sim.RunSeconds(4);

        Assert.Equal(4, car.Wheels.Length);
        Assert.All(car.Wheels, w => Assert.True(w.Grounded));
        Assert.Equal(stood, car.Position.Y, 0.5f);
        Assert.True(Vector3.Transform(Vector3.UnitY, car.Rotation).Y > 0.999f);
    }

    [Fact]
    public void AComponentIsInstalledFromACharactersInventoryAndRemovedIntoIt()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        var who = sim.AddCharacter(-20, 0);
        sim.Give(who, TestVehicles.Rack);
        Assert.Equal(TestVehicles.Rack.Id, Assert.Single(Items(sim, who).Items).Record);

        sim.Send(tick => new InstallComponent(car.Id, TestVehicles.RackSlot) { Character = who, Item = TestVehicles.Rack.Id, Tick = tick });
        sim.Run(1);

        Assert.Empty(Items(sim, who).Items);
        Assert.Same(TestVehicles.Rack, car.Definition.Installed[TestVehicles.RackSlot]);

        sim.Send(tick => new RemoveComponent(car.Id, TestVehicles.RackSlot) { Character = who, Tick = tick });
        sim.Run(1);

        Assert.Equal(TestVehicles.Rack.Id, Assert.Single(Items(sim, who).Items).Record);
        Assert.False(car.Definition.Installed.ContainsKey(TestVehicles.RackSlot));
        Assert.Null(VehicleComponents.In(car.Components, TestVehicles.RackSlot));
    }

    [Fact]
    public void AComponentRemovedWithNobodyToTakeItLiesBesideTheVehicleAndIsInstalledFromThere()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));

        sim.Send(tick => new RemoveComponent(car.Id, TestVehicles.EngineSlot) { Tick = tick });
        sim.Run(1);

        var lying = Assert.Single(sim.World.GroundItems.All);
        Assert.Equal(TestVehicles.WeakEngine.Id, lying.Item.Record);
        Assert.True(Vector3.Distance(lying.Position, car.Position) < 40);
        Assert.False(car.Definition.Operable);

        sim.Send(tick => new InstallComponent(car.Id, TestVehicles.EngineSlot) { GroundItem = lying.Id, Tick = tick });
        sim.Run(1);

        Assert.Equal(0, sim.World.GroundItems.Count);
        Assert.True(car.Definition.Operable);
    }

    [Fact]
    public void ASlotRefusesWhatDoesNotFitItButNotForBeingTaken()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        var who = sim.AddCharacter(-20, 0);
        foreach (var c in (ComponentDefinition[])[TestVehicles.HugeEngine, TestVehicles.StrongEngine, TestVehicles.Rack])
            sim.Give(who, c);
        var items = Items(sim, who);
        Meitou.Simulation.Items.ItemInstance Item(ComponentDefinition c) => items.Items.Single(i => i.Record == c.Id);

        Assert.Null(sim.Vehicles.Refusal(car.Id, TestVehicles.EngineSlot, Item(TestVehicles.StrongEngine)));      // taken: a swap
        Assert.NotNull(sim.Vehicles.Refusal(car.Id, TestVehicles.RackSlot, Item(TestVehicles.StrongEngine)));     // another kind
        Assert.NotNull(sim.Vehicles.Refusal(car.Id, "no-such-slot", Item(TestVehicles.Rack)));
        Assert.NotNull(sim.Vehicles.Refusal(car.Id, TestVehicles.RackSlot, new Meitou.Simulation.Items.ItemInstance { Record = "not-a-component" }));
        Assert.Null(sim.Vehicles.Refusal(car.Id, TestVehicles.RackSlot, Item(TestVehicles.Rack)));
        sim.Fit(car.Id, TestVehicles.EngineSlot, null);
        Assert.NotNull(sim.Vehicles.Refusal(car.Id, TestVehicles.EngineSlot, Item(TestVehicles.HugeEngine)));     // another size
        Assert.Null(sim.Vehicles.Refusal(car.Id, TestVehicles.EngineSlot, Item(TestVehicles.StrongEngine)));

        sim.Send(tick => new InstallComponent(car.Id, TestVehicles.EngineSlot) { Character = who, Item = TestVehicles.HugeEngine.Id, Tick = tick });
        sim.Run(1);

        Assert.Equal(3, items.Items.Count);
        Assert.False(car.Definition.Operable);
    }

    [Fact]
    public void NothingIsChangedOnAVehicleUnderWayOrAWreck()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        Assert.True(sim.Seat(car.Id, sim.AddCharacter(-20, 0)));
        sim.RunSeconds(2);
        sim.Vehicles.DriveTo(car.Id, Ahead(car, 3000));
        sim.RunSeconds(4);

        sim.Send(tick => new RemoveComponent(car.Id, TestVehicles.EngineSlot) { Tick = tick });
        sim.Run(1);
        Assert.True(car.Definition.Operable);

        sim.Hit(car.Id, 10000);
        sim.RunSeconds(12);
        Assert.True(car.Destroyed);
        var wreck = car.Definition;
        sim.Send(tick => new RemoveComponent(car.Id, TestVehicles.EngineSlot) { Tick = tick });
        sim.Run(1);

        Assert.Same(wreck, car.Definition);
        Assert.NotNull(VehicleComponents.In(car.Components, TestVehicles.EngineSlot));
    }

    [Fact]
    public void ARiderOfASeatItsComponentTakesAwayGetsOut()
    {
        using var sim = new SimWorld();
        var bike = sim.Get(sim.Spawn(TestVehicles.Bike));
        sim.Fit(bike.Id, TestVehicles.SidecarSlot, TestVehicles.Sidecar);
        var rider = sim.AddCharacter(-20, 0);
        var passenger = sim.AddCharacter(-20, 10);
        Assert.True(sim.Seat(bike.Id, rider, 0));
        Assert.True(sim.Seat(bike.Id, passenger, 1));

        sim.Fit(bike.Id, TestVehicles.SidecarSlot, null);

        Assert.Equal(rider, Assert.Single(bike.Riders));
        Assert.True(sim.World.Characters.TryResolveNext(passenger, out int slot));
        Assert.Null(sim.World.Characters.Cold(slot)!.Riding);
    }

    [Fact]
    public void AVehicleSavedWithoutAComponentItNeedsComesBackWithoutIt()
    {
        using var before = new SimWorld();
        var car = before.Get(before.Spawn(TestVehicles.Car));
        before.Fit(car.Id, TestVehicles.WheelSlot, null);
        before.RunSeconds(4);

        using var after = new SimWorld(save: before.Save());
        var loaded = Assert.Single(after.Vehicles.All);

        Assert.False(loaded.Definition.Operable);
        Assert.Empty(loaded.Wheels);
        Assert.Null(VehicleComponents.In(loaded.Components, TestVehicles.WheelSlot));
        Assert.Equal(car.Position, loaded.Position);
        for (int tick = 0; tick < 100; tick++)
        {
            before.Run(1);
            after.Run(1);
            Assert.True(before.Hash() == after.Hash(), $"the loaded world parted at tick {tick}");
        }
    }

    [Fact]
    public void ASaveFromBeforeTheComponentsGivesTheVehicleItsStockOnes()
    {
        const string old = """[{"Definition":"test-car","Pose":[0,1010,0,0,0,0,1],"Riders":["",""],"RampDown":false,"Damage":0,"Items":null}]""";

        using var sim = new SimWorld(save: System.Text.Encoding.UTF8.GetBytes(old));
        var car = Assert.Single(sim.Vehicles.All);

        Assert.True(car.Definition.Operable);
        Assert.Equal(TestVehicles.WeakEngine.Id, VehicleComponents.In(car.Components, TestVehicles.EngineSlot)?.Record);
    }

    [Fact]
    public void TheSameChangesOfComponentsEndInTheSameStateAndOtherComponentsInAnother()
    {
        static ulong Run(ComponentDefinition engine)
        {
            using var sim = new SimWorld();
            var car = sim.Get(sim.Spawn(TestVehicles.Car));
            var who = sim.AddCharacter(-20, 0);
            sim.Give(who, engine);
            sim.Send(tick => new RemoveComponent(car.Id, TestVehicles.EngineSlot) { Character = who, Tick = tick });
            sim.Run(2);
            sim.Send(tick => new InstallComponent(car.Id, TestVehicles.EngineSlot) { Character = who, Item = engine.Id, Tick = tick });
            sim.Fit(car.Id, TestVehicles.WheelSlot, TestVehicles.BigWheels);
            Assert.True(sim.Seat(car.Id, who));
            sim.RunSeconds(2);
            sim.Vehicles.DriveTo(car.Id, Ahead(car, 800));
            sim.RunSeconds(8);
            return sim.Hash();
        }

        Assert.Equal(Run(TestVehicles.StrongEngine), Run(TestVehicles.StrongEngine));
        Assert.NotEqual(Run(TestVehicles.StrongEngine), Run(TestVehicles.WeakEngine));
    }

    [Fact]
    public void TheSnapshotShowsTheSlotsWithWhatIsInThemAndWhatIsMissing()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        sim.Fit(car.Id, TestVehicles.EngineSlot, null);

        var view = sim.Vehicles.View(sim.World, car.Id)!;

        Assert.Equal([TestVehicles.EngineSlot, TestVehicles.WheelSlot, TestVehicles.RackSlot], view.Slots.Select(s => s.Slot.Id));
        Assert.Equal([null, TestVehicles.SmallWheels, null], view.Slots.Select(s => s.Component));
        Assert.False(view.Operable);
        Assert.Equal(TestVehicles.EngineSlot, Assert.Single(view.Missing).Id);
        Assert.Equal(VehicleComponents.Key(car.Id), view.ComponentsKey);
        Assert.Same(car.Components, sim.Vehicles.Container(sim.World, view.ComponentsKey)?.Contents);
    }
}
