using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The vehicles through a save (<see cref="VehicleSystem.Write"/>, <see cref="VehicleSystem.Read"/>) into a fresh world.
/// </summary>
public class SaveTests
{
    /// <summary>
    /// A world with a car that has its rack fitted, its strong engine picked and some damage, settled.
    /// </summary>
    static SimWorld Fitted(out VehicleId id)
    {
        var sim = new SimWorld();
        var car = id = sim.Spawn(TestVehicles.Car, x: 30, z: -20, yaw: 0.8f);
        sim.Send(tick => new AttachVehicle(car, TestVehicles.Rack) { Tick = tick });
        sim.Send(tick => new ConfigureVehicle(car, TestVehicles.EngineSlot, TestVehicles.StrongEngine) { Tick = tick });
        sim.Send(tick => new DamageVehicle(car, 50) { Tick = tick });
        sim.RunSeconds(3);
        return sim;
    }

    [Fact]
    public void ALoadedCarHasItsPoseDamageAttachmentAndChosenParts()
    {
        using var before = Fitted(out var id);
        var saved = before.Get(id);

        using var after = new SimWorld(save: before.Save());

        var loaded = Assert.Single(after.Vehicles.All);
        Assert.Equal(saved.Position, loaded.Position);
        Assert.Equal(saved.Rotation, loaded.Rotation);
        Assert.Equal(saved.Damage, loaded.Damage);
        Assert.Equal(TestVehicles.Rack, loaded.Definition.Attached?.Id);
        Assert.Equal(TestVehicles.StrongEngine, loaded.Definition.Chosen[TestVehicles.EngineSlot]);
        Assert.Equal(saved.Definition.Power.Watts, loaded.Definition.Power.Watts);
        Assert.Equal(saved.Definition.Mass, loaded.Definition.Mass);
    }

    [Fact]
    public void AWorldLoadedFromASaveStaysInStepWithTheWorldItWasSavedFrom()
    {
        using var before = Fitted(out _);
        using var after = new SimWorld(save: before.Save());

        for (int tick = 0; tick < 150; tick++)
        {
            before.Run(1);
            after.Run(1);
            Assert.True(before.Hash() == after.Hash(), $"the loaded world parted at tick {tick}");
        }
    }

    [Fact]
    public void ALoadedParkedCarComesBackToRestWhereItWasAndIsHeldAgain()
    {
        const float near = 0.1f;
        using var before = Fitted(out var id);
        var saved = before.Get(id);
        Assert.True(saved.Held);

        using var after = new SimWorld(save: before.Save());
        after.RunSeconds(3);

        var loaded = Assert.Single(after.Vehicles.All);
        Assert.True(loaded.Held);
        Assert.True(Vector3.Distance(saved.Position, loaded.Position) < near, $"moved from {saved.Position} to {loaded.Position}");
    }

    [Fact]
    public void TwoWorldsLoadedFromOneSaveStayInStep()
    {
        using var before = Fitted(out _);
        byte[] save = before.Save();
        using var one = new SimWorld(save: save);
        using var two = new SimWorld(save: save);

        for (int tick = 0; tick < 150; tick++)
        {
            one.Run(1);
            two.Run(1);
            Assert.True(one.Hash() == two.Hash(), $"the loaded worlds parted at tick {tick}");
        }
    }

    [Fact]
    public void APassengerInTheHoldIsAboardThereAgainAfterALoadAndTheWorldsStayInStep()
    {
        var onDeck = new Vector3(0, TestVehicles.DeckHeight, -6);
        var inHold = new Vector3(-1, TestVehicles.HoldHeight, 7);
        using var before = new SimWorld();
        var id = before.Spawn(TestVehicles.HoldTruck, x: 30, z: -20, yaw: 0.8f);
        before.RunSeconds(2);
        var who = DeckLevelTests.Aboard(before, id, onDeck);
        DeckLevelTests.Order(before, who, id, inHold);
        before.RunSeconds(15);
        var place = DeckLevelTests.Cold(before, who).Deck!;
        Assert.Equal(TestVehicles.Hold, place.Level);
        var at = DeckLevelTests.Position(before, who);

        // The engine brings its characters back from its own save: the passenger stands where it stood, and is taken aboard there.
        using var after = new SimWorld(save: before.Save());
        var again = after.AddCharacter(at.X, at.Z);
        Assert.Equal(who, again);
        after.InTick(world =>
        {
            Assert.True(world.Characters.TryResolveNext(again, out int slot));
            world.Characters.Next[slot].Position = at;
        });
        before.Run(1);

        var loaded = DeckLevelTests.Cold(after, again).Deck;
        Assert.NotNull(loaded);
        Assert.Equal(TestVehicles.Hold, loaded.Level);
        Assert.Equal(id.LevelCarrier(TestVehicles.Hold), loaded.Carrier);
        Assert.True(Vector3.Distance(place.Local, loaded.Local) < 0.01f, $"in the hold at {loaded.Local}, saved at {place.Local}");
        for (int tick = 0; tick < 100; tick++)
        {
            before.Run(1);
            after.Run(1);
            Assert.True(before.Hash() == after.Hash(), $"the loaded world parted at tick {tick}");
        }
    }

    [Fact]
    public void AWreckIsLoadedAsAWreck()
    {
        using var before = new SimWorld();
        var id = before.Spawn(TestVehicles.Car);
        before.Hit(id, 2 * TestVehicles.CarDefinition.Health);
        before.RunSeconds(1);

        using var after = new SimWorld(save: before.Save());
        after.RunSeconds(1);

        var wreck = Assert.Single(after.Vehicles.All);
        Assert.True(wreck.Destroyed && wreck.Broken);
        Assert.Equal(wreck.Definition.Health, wreck.Damage);
    }

    [Fact]
    public void ASavedVehicleWhoseDefinitionIsGoneIsDroppedAndTheRestLoad()
    {
        using var before = new SimWorld();
        before.Spawn(TestVehicles.Cart);
        before.Spawn(TestVehicles.Car, x: 100);
        before.Spawn(TestVehicles.Cart, x: 200);
        before.RunSeconds(1);

        using var after = new SimWorld(definitions: TestVehicles.Without(TestVehicles.Cart), save: before.Save());
        after.RunSeconds(1);

        var left = Assert.Single(after.Vehicles.All);
        Assert.Equal(TestVehicles.Car, left.Definition.Id);
        Assert.Equal(100, left.Position.X, 1f);
    }

    /// <summary>
    /// A notice read stays read in the games loaded from its save, with or without vehicles, and is never set back by an older number.
    /// </summary>
    [Fact]
    public void ANoticeReadIsKeptByTheSaveAndNotSetBack()
    {
        using var before = new SimWorld();
        Assert.Equal(0, before.Vehicles.NoticeRead);

        before.Send(tick => new ReadVehicleNotice(2) { Tick = tick });
        before.Send(tick => new ReadVehicleNotice(1) { Tick = tick });
        before.Run(2);
        using var after = new SimWorld(save: before.Save());

        Assert.Equal(2, before.Vehicles.NoticeRead);
        Assert.Equal(2, after.Vehicles.NoticeRead);
        Assert.Equal(before.Hash(), after.Hash());
    }
}
