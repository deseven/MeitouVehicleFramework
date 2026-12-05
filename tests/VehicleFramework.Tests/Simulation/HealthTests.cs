using System.Numerics;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation.Bodies;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The owner's health rules: 30% left or more a vehicle works (an air vehicle 50%), under that it is broken and one with an engine burns
/// down, at none it is a wreck for good; mended past the line it works again.
/// </summary>
public class HealthTests
{
    /// <summary>
    /// A hair of a vehicle's health (a share), to land just either side of a line.
    /// </summary>
    const float Hair = 0.01f;

    [Theory]
    [InlineData(TestVehicles.Car, 0.3f)]
    [InlineData(TestVehicles.Heli, 0.5f)]
    public void AVehicleBreaksOnceItsHealthLeftFallsUnderItsLine(string definition, float line)
    {
        var listener = new RecordingListener();
        using var sim = new SimWorld([listener]);
        var id = sim.Spawn(definition);
        var v = sim.Get(id);
        float health = v.Definition.Health;

        sim.Hit(id, (1 - line - Hair) * health);
        Assert.False(v.Broken);
        Assert.Equal((1 - line - Hair) * health, v.Damage, 0.01f);

        sim.Hit(id, 2 * Hair * health);
        Assert.True(v.Broken);
        Assert.False(v.Destroyed);
        Assert.Equal(1, listener.Count("Broke"));
    }

    [Fact]
    public void ABrokenCarBurnsDownButABrokenCartWithoutAnEngineDoesNot()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        var cart = sim.Get(sim.Spawn(TestVehicles.Cart, x: 100));
        sim.Hit(car.Id, 0.8f * car.Definition.Health);
        sim.Hit(cart.Id, 0.8f * cart.Definition.Health);
        var (carDamage, cartDamage) = (car.Damage, cart.Damage);

        sim.RunSeconds(2);

        Assert.True(car.Broken && cart.Broken);
        Assert.True(car.Damage > carDamage, "the broken car lost no health");
        Assert.Equal(cartDamage, cart.Damage);
    }

    [Fact]
    public void AVehicleWithNoHealthLeftIsAWreckThatStaysTakesNoMoreDamageAndNobodyBoards()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        var v = sim.Get(id);

        sim.Hit(id, 2 * v.Definition.Health);
        sim.RunSeconds(3);
        sim.Hit(id, 100);

        Assert.True(v.Destroyed && v.Broken);
        Assert.Equal(v.Definition.Health, v.Damage);
        Assert.Same(v, sim.Vehicles.Find(id));
        Assert.True(float.IsFinite(v.Position.LengthSquared()));
        Assert.False(sim.Seat(id, sim.AddCharacter(30, 0)));
    }

    [Fact]
    public void ABrokenCarRepairedPastTheLineWorksAgain()
    {
        const float skill = 100;
        var listener = new RecordingListener();
        using var sim = new SimWorld([listener]);
        var id = sim.Spawn(TestVehicles.Car);
        var v = sim.Get(id);
        sim.RunSeconds(1);
        sim.Hit(id, 0.75f * v.Definition.Health);
        Assert.True(v.Broken);

        var engineer = sim.AddCharacter(v.Position.X + v.Definition.Size.X, v.Position.Z);
        sim.World.Characters.TryResolveNext(engineer, out int slot);
        sim.World.Characters.Cold(slot)!.Stats = new CharacterStats { [StatsEnumerated.Engineering] = skill };
        sim.Send(tick => new RepairVehicleOrder([engineer], id) { Tick = tick });
        for (int tick = 0; tick < 300 && v.Broken; tick++) sim.Run(1);

        Assert.False(v.Broken);
        Assert.True(v.Damage < v.Definition.BrokenAt * v.Definition.Health);
        Assert.Equal(1, listener.Count("Repaired"));
        Assert.True(sim.Seat(id, sim.AddCharacter(-30, 0)));
    }
}
