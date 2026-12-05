using System.Numerics;
using Meitou.Simulation;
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

    /// <summary>
    /// A truck with a hold and a passenger on its deck, sent down to the hold (<paramref name="down"/>) or to the deck's other end; the truck driven
    /// ahead (<paramref name="driven"/>) or standing.
    /// </summary>
    static SimWorld Hold(bool down, bool driven, out CharacterId who)
    {
        var sim = new SimWorld();
        var truck = sim.Spawn(TestVehicles.HoldTruck, yaw: 0.3f);
        sim.RunSeconds(2);
        who = DeckLevelTests.Aboard(sim, truck, new Vector3(0, TestVehicles.DeckHeight, -6));
        if (driven)
        {
            Assert.True(sim.Seat(truck, sim.AddCharacter(-40, 0)));
            sim.Vehicles.DriveTo(truck, new Vector3(300, SimWorld.Ground, 1500));
        }

        DeckLevelTests.Order(sim, who, truck, down ? new Vector3(-1, TestVehicles.HoldHeight, 7) : new Vector3(-1, TestVehicles.DeckHeight, 7));
        return sim;
    }

    [Fact]
    public void TwoWorldsWithAPassengerGoingDownToTheHoldOfADrivenTruckHashAlikeEveryTick()
    {
        using var one = Hold(down: true, driven: true, out var who);
        using var two = Hold(down: true, driven: true, out _);

        var hashes = new HashSet<ulong>();
        for (int tick = 0; tick < 300; tick++)
        {
            one.Run(1);
            two.Run(1);
            Assert.True(one.Hash() == two.Hash(), $"the worlds parted at tick {one.Tick}");
            hashes.Add(one.Hash());
        }

        Assert.Equal(TestVehicles.Hold, DeckLevelTests.Cold(one, who).Deck!.Level);
        Assert.True(hashes.Count > 100, "the hash hardly changed while the truck drove");
    }

    [Fact]
    public void TheHashTellsApartAPassengerInTheHoldFromOneOnTheDeck()
    {
        using var down = Hold(down: true, driven: false, out var below);
        using var stays = Hold(down: false, driven: false, out var above);

        down.RunSeconds(15);
        stays.RunSeconds(15);

        Assert.Equal(TestVehicles.Hold, DeckLevelTests.Cold(down, below).Deck!.Level);
        Assert.Equal(0, DeckLevelTests.Cold(stays, above).Deck!.Level);

        Assert.NotEqual(down.Hash(), stays.Hash());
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
