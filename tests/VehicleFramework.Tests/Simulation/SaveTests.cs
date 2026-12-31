using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The vehicles through a save (<see cref="VehicleSystem.Write"/>, <see cref="VehicleSystem.Read"/>) into a fresh world.
/// </summary>
public class SaveTests
{
    /// <summary>
    /// A world with a car that has its rack fitted, its strong engine installed and some damage, settled.
    /// </summary>
    static SimWorld Fitted(out VehicleId id)
    {
        var sim = new SimWorld();
        var car = id = sim.Spawn(TestVehicles.Car, x: 30, z: -20, yaw: 0.8f);
        sim.Fit(car, TestVehicles.RackSlot, TestVehicles.Rack);
        sim.Fit(car, TestVehicles.EngineSlot, TestVehicles.StrongEngine);
        sim.Send(tick => new DamageVehicle(car, 50) { Tick = tick });
        sim.RunSeconds(3);
        return sim;
    }

    [Fact]
    public void ALoadedCarHasItsPoseDamageAndComponents()
    {
        using var before = Fitted(out var id);
        var saved = before.Get(id);

        using var after = new SimWorld(save: before.Save());

        var loaded = Assert.Single(after.Vehicles.All);
        Assert.Equal(saved.Position, loaded.Position);
        Assert.Equal(saved.Rotation, loaded.Rotation);
        Assert.Equal(saved.Damage, loaded.Damage);
        Assert.Same(TestVehicles.Rack, loaded.Definition.Installed[TestVehicles.RackSlot]);
        Assert.Same(TestVehicles.StrongEngine, loaded.Definition.Installed[TestVehicles.EngineSlot]);
        Assert.Equal(TestVehicles.StrongEngine.Id, VehicleComponents.In(loaded.Components, TestVehicles.EngineSlot)?.Record);
        Assert.Equal(saved.Components.Items.Count, loaded.Components.Items.Count);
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
    /// <summary>
    /// What a mod saved about a vehicle by its id stays that vehicle's: it keeps it, and none put in the world later gets one that was given
    /// before, the last one's included.
    /// </summary>
    [Fact]
    public void AVehicleKeepsItsIdAndNoOtherEverGetsIt()
    {
        using var before = new SimWorld();
        var ids = Enumerable.Range(0, 5).Select(i => before.Spawn(i % 2 == 0 ? TestVehicles.Car : TestVehicles.Bike, i * 100)).ToList();
        before.InTick(world =>
        {
            before.Vehicles.Remove(world, ids[1]);
            before.Vehicles.Remove(world, ids[4]);
        });
        var kept = before.Vehicles.All.ToDictionary(v => v.Id, v => (v.Definition.Id, v.Position));
        Assert.Equal([ids[0], ids[2], ids[3]], kept.Keys.OrderBy(id => id.Value));

        using var after = new SimWorld(save: before.Save());
        Assert.Equal(kept, after.Vehicles.All.ToDictionary(v => v.Id, v => (v.Definition.Id, v.Position)));
        Assert.DoesNotContain(after.Spawn(TestVehicles.Car, 0, 300), ids);

        // One whose mod is gone keeps its id from the others too.
        using var fewer = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [TestVehicles.Car] = TestVehicles.CarDefinition }, save: before.Save());
        Assert.Equal([ids[0], ids[2]], fewer.Vehicles.All.Select(v => v.Id));
        Assert.DoesNotContain(fewer.Spawn(TestVehicles.Car, 0, 300), ids);
    }

    /// <summary>
    /// A save from before the ids were kept numbers its vehicles in their order, and one with an id twice (edited by hand) loads them all.
    /// </summary>
    [Fact]
    public void VehiclesWithoutAnIdOfTheirOwnGetOne()
    {
        using var before = new SimWorld();
        foreach (float x in new float[] { 0, 100, 200 }) before.Spawn(TestVehicles.Car, x);
        before.InTick(world => before.Vehicles.Remove(world, before.Vehicles.All[0].Id));
        before.Spawn(TestVehicles.Car, 300);

        var older = System.Text.Json.Nodes.JsonNode.Parse(before.Save())!;
        older.AsObject().Remove("LastId");
        foreach (var vehicle in older["Vehicles"]!.AsArray()) vehicle!.AsObject().Remove("Id");
        using var numbered = new SimWorld(save: System.Text.Encoding.UTF8.GetBytes(older.ToJsonString()));
        Assert.Equal([1, 2, 3], numbered.Vehicles.All.Select(v => v.Id.Value));
        Assert.Equal(before.Vehicles.All.Select(v => v.Position), numbered.Vehicles.All.Select(v => v.Position));
        Assert.Equal(4, numbered.Spawn(TestVehicles.Car, 400).Value);

        var twice = System.Text.Json.Nodes.JsonNode.Parse(before.Save())!;
        foreach (var vehicle in twice["Vehicles"]!.AsArray()) vehicle!["Id"] = 2;
        using var all = new SimWorld(save: System.Text.Encoding.UTF8.GetBytes(twice.ToJsonString()));
        Assert.Equal(3, all.Vehicles.All.Select(v => v.Id).Distinct().Count());
    }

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
