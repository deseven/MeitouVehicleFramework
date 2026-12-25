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

    /// <summary>
    /// A car saved coasting (shoved, nobody driving) coasts on as far in the world loaded from the save, where the ground round it is not
    /// built yet at the first step: read as standing, it was held dead there.
    /// </summary>
    [Fact]
    public void ACarSavedCoastingCoastsOnInTheLoadedWorld()
    {
        const float shove = 60, share = 0.9f;
        using var before = new SimWorld();
        var id = before.Spawn(TestVehicles.Car, x: 10, z: 5, yaw: 0.3f);
        before.RunSeconds(3);
        before.Send(tick => new ShoveVehicle(id, new Vector3(0, 0, shove)) { Tick = tick });
        before.Run(10);
        var car = before.Get(id);
        var start = car.Position;

        using var after = new SimWorld(save: before.Save());
        var loaded = Assert.Single(after.Vehicles.All);
        before.RunSeconds(3);
        after.RunSeconds(3);

        float went = Vector3.Distance(start, car.Position), loadedWent = Vector3.Distance(start, loaded.Position);
        Assert.True(went > shove / 10, $"the car coasted only {went}");
        Assert.True(loadedWent > share * went, $"the loaded car went {loadedWent}, the one it was saved from {went}");
    }

    /// <summary>
    /// A load changed by less than the least change the body is given (fuel burnt a little) is kept as it was, and so is it through a save: counted
    /// anew in the loaded world, it was hashed otherwise there from the first tick and gave the body another mass once it moved.
    /// </summary>
    [Fact]
    public void AParkedCarWhoseLoadWasKeptStaysInStepThroughASave()
    {
        const float burnt = 0.4f;
        using var before = FuelTests.World();
        var id = before.Spawn(FuelTests.FuelCar, 30, -20, 0.6f);
        FuelTests.SetFuel(before, id, FuelTests.ChassisTank);
        before.RunSeconds(2);
        FuelTests.SetFuel(before, id, FuelTests.ChassisTank - burnt);
        before.RunSeconds(3);
        var car = before.Get(id);
        Assert.NotEqual(FuelTests.InTanks(car) * VehicleDefinition.FuelDensity, car.Load);

        using var after = FuelTests.World(before.Save());
        Assert.Equal(car.Load, Assert.Single(after.Vehicles.All).Load);
        for (int tick = 0; tick < 150; tick++)
        {
            before.Run(1);
            after.Run(1);
            Assert.True(before.Hash() == after.Hash(), $"the loaded world parted at tick {tick}");
        }
    }

    /// <summary>
    /// A car saved coasting with a load its body was given has that mass in its body in the loaded world, not its definition's.
    /// </summary>
    [Fact]
    public void ACarSavedCoastingHasItsBodysMassInTheLoadedWorld()
    {
        using var before = FuelTests.World();
        var id = before.Spawn(FuelTests.FuelCar, 30, -20, 0.6f);
        before.RunSeconds(3);
        before.Send(tick => new ShoveVehicle(id, new Vector3(0, 0, 40)) { Tick = tick });
        before.Run(5);
        var car = before.Get(id);
        Assert.False(car.Held);
        Assert.True(car.BodyMass > car.Definition.Mass);

        using var after = FuelTests.World(before.Save());
        var loaded = Assert.Single(after.Vehicles.All);
        Assert.Equal(car.BodyMass, loaded.BodyMass);
        Assert.Equal(before.Vehicles.Scene!.Simulation.Bodies[car.Body].LocalInertia, after.Vehicles.Scene!.Simulation.Bodies[loaded.Body].LocalInertia);
    }

    /// <summary>
    /// A car saved while it waits, coasting, for the ground round it to be built (as at the first steps of a loaded world) coasts on in the world
    /// loaded from that save as far as in the world it was saved from: saved held without its motion, it stood dead.
    /// </summary>
    [Fact]
    public void ACarSavedWhileItWaitsForTheGroundCoastsOnWhenLoaded()
    {
        const float shove = 60, share = 0.9f;
        using var first = new SimWorld();
        var id = first.Spawn(TestVehicles.Car, x: 10, z: 5, yaw: 0.3f);
        first.RunSeconds(3);
        first.Send(tick => new ShoveVehicle(id, new Vector3(0, 0, shove)) { Tick = tick });
        first.Run(10);

        using var before = new SimWorld(save: first.Save());
        before.Run(1);
        var car = Assert.Single(before.Vehicles.All);
        Assert.True(car.Paused);
        var start = car.Position;

        using var after = new SimWorld(save: before.Save());
        var loaded = Assert.Single(after.Vehicles.All);
        before.RunSeconds(3);
        after.RunSeconds(3);

        float went = Vector3.Distance(start, car.Position), loadedWent = Vector3.Distance(start, loaded.Position);
        Assert.True(went > shove / 10, $"the car coasted only {went}");
        Assert.True(loadedWent > share * went, $"the loaded car went {loadedWent}, the one it was saved from {went}");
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
