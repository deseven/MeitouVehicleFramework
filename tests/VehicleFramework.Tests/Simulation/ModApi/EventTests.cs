using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What the mods' listeners are told (<see cref="IVehicleListener"/>): each thing once, in order, none for a loaded save, and one listener
/// that throws spoils nothing for the others.
/// </summary>
public class EventTests
{
    [Fact]
    public void ASpawnAndARemovalAreToldOnceEach()
    {
        var listener = new RecordingListener();
        using var sim = new SimWorld([listener]);
        sim.Send(tick => new SpawnVehicle(TestVehicles.Car, new Vector3(0, SimWorld.Ground, 0), 0) { Tick = tick });
        sim.RunSeconds(1);
        var id = Assert.Single(sim.Vehicles.All).Id;

        sim.Send(tick => new RemoveVehicle(id) { Tick = tick });
        sim.RunSeconds(1);

        Assert.Equal([$"Spawned {id.Value}", $"Removed {id.Value}"], listener.Events);
        Assert.Equal(0, sim.Vehicles.Count);
    }

    [Fact]
    public void OneBlowThatDestroysIsToldAsDamagedBrokeDestroyedOnceEachAndNothingAfter()
    {
        var listener = new RecordingListener();
        using var sim = new SimWorld([listener]);
        var id = sim.Spawn(TestVehicles.Car);
        listener.Events.Clear();

        sim.Hit(id, 10 * sim.Get(id).Definition.Health);
        sim.RunSeconds(3);

        Assert.Equal([$"Damaged {id.Value}", $"Broke {id.Value}", $"Destroyed {id.Value}"], listener.Events);
    }

    [Fact]
    public void LoadingASaveTellsNothingEvenAsItsRidersAreSeatedAgain()
    {
        const float riderX = -30;
        byte[] save;
        using (var before = new SimWorld())
        {
            // The lasting id first, at the same game time as the loaded world's: it is made from the time.
            var driver = before.AddCharacter(riderX, 0);
            before.World.LastingIds.GetOrGive(driver);
            var car = before.Spawn(TestVehicles.Car);
            before.Hit(before.Spawn(TestVehicles.Car, x: 100), 0.2f * TestVehicles.CarDefinition.Health);
            Assert.True(before.Seat(car, driver));
            before.RunSeconds(1);
            save = before.Save();
        }

        var listener = new RecordingListener();
        using var after = new SimWorld([listener], save: save);
        var again = after.AddCharacter(riderX, 0);
        after.World.LastingIds.GetOrGive(again);
        after.RunSeconds(1);

        Assert.Equal(2, after.Vehicles.Count);
        Assert.Equal(again, after.Vehicles.All[0].Driver);
        Assert.Empty(listener.Events);
    }

    [Fact]
    public void AListenerThatSpawnsAndRemovesVehiclesInTheMiddleOfTheStepHasThemComeAndGoInThatTick()
    {
        var recording = new RecordingListener();
        var replacing = new ReplacingListener();
        using var sim = new SimWorld([recording, replacing]);
        var burning = sim.Spawn(TestVehicles.Car);
        var bystander = sim.Spawn(TestVehicles.Car, x: 400);
        // Broken but not destroyed: it burns down in the vehicles' own step, while they are walked through.
        sim.Hit(burning, 0.95f * TestVehicles.CarDefinition.Health);
        Assert.False(sim.Get(burning).Destroyed);

        for (int k = 0; k < 3000 && replacing.Made.IsNone; k++) sim.Run(1);

        Assert.False(replacing.Made.IsNone, "the car never burnt down");
        Assert.False(replacing.FoundAtOnce);
        Assert.Equal([bystander, replacing.Made], sim.Vehicles.All.Select(v => v.Id));
        Assert.Equal([$"Destroyed {burning.Value}", $"Removed {burning.Value}", $"Spawned {replacing.Made.Value}"], recording.Events.TakeLast(3));
        sim.RunSeconds(2);
        Assert.Equal(2, sim.Vehicles.Count);
    }

    [Fact]
    public void AListenerThatThrowsStopsNeitherTheTickNorTheListenersAfterIt()
    {
        var listener = new RecordingListener();
        using var sim = new SimWorld([new ThrowingListener(), listener]);
        var id = sim.Spawn(TestVehicles.Car);
        sim.Hit(id, 10 * sim.Get(id).Definition.Health);
        var other = sim.Spawn(TestVehicles.Car, x: 200);

        sim.RunSeconds(3);

        Assert.Equal([$"Spawned {id.Value}", $"Damaged {id.Value}", $"Broke {id.Value}", $"Destroyed {id.Value}", $"Spawned {other.Value}"],
            listener.Events);
        Assert.True(sim.Get(other).Held, "the tick did not go on");
    }
}
