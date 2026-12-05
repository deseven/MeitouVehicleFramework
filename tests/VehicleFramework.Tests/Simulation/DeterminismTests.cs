using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The vehicle system's state hash (<see cref="Meitou.Simulation.IStateHashed"/>): worlds run alike hash alike every tick, and a hash tells
/// worlds apart that differ.
/// </summary>
public class DeterminismTests
{
    /// <summary>
    /// A busy world: a car driven by its driver to a point ahead, another standing that is broken on the way, and a cart.
    /// </summary>
    static SimWorld Busy()
    {
        var sim = new SimWorld();
        var car = sim.Spawn(TestVehicles.Car, yaw: 0.3f);
        var standing = sim.Spawn(TestVehicles.Car, x: 60, z: 40);
        sim.Spawn(TestVehicles.Cart, x: -60);
        var driver = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(car, driver));
        sim.Vehicles.DriveTo(car, new Vector3(100, SimWorld.Ground, 300));
        sim.World.Commands.Enqueue(new DamageVehicle(standing, 0.8f * TestVehicles.CarDefinition.Health) { Tick = 40 });
        return sim;
    }

    [Fact]
    public void TwoWorldsRunAlikeHashAlikeEveryTick()
    {
        using var one = Busy();
        using var two = Busy();

        var hashes = new HashSet<ulong>();
        for (int tick = 0; tick < 240; tick++)
        {
            one.Run(1);
            two.Run(1);
            Assert.True(one.Hash() == two.Hash(), $"the worlds parted at tick {one.Tick}");
            hashes.Add(one.Hash());
        }

        Assert.True(hashes.Count > 100, "the hash hardly changed while a car drove");
    }

    [Fact]
    public void TheHashTellsApartAWorldWithAnotherVehicleOrADamagedOne()
    {
        static SimWorld Settled(Action<SimWorld> change)
        {
            var sim = new SimWorld();
            sim.Spawn(TestVehicles.Car);
            change(sim);
            sim.RunSeconds(1);
            return sim;
        }

        using var plain = Settled(_ => { });
        using var same = Settled(_ => { });
        using var more = Settled(sim => sim.Spawn(TestVehicles.Car, x: 200));
        using var damaged = Settled(sim => sim.Send(tick => new DamageVehicle(new VehicleId(1), 1) { Tick = tick }));

        Assert.Equal(plain.Hash(), same.Hash());
        Assert.NotEqual(plain.Hash(), more.Hash());
        Assert.NotEqual(plain.Hash(), damaged.Hash());
    }
}
