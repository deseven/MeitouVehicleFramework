using System.Numerics;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation.Bodies;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Repairing a vehicle by the player's order.
/// </summary>
public sealed class RepairTests
{
    [Fact]
    public void AVehicleDrivenOffIsMendedNoMore()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        var v = sim.Get(id);
        sim.Seat(id, sim.AddCharacter(30, 0));
        sim.RunSeconds(1);
        float hurt = 0.3f * v.Definition.Health;
        sim.Hit(id, hurt);

        var engineer = sim.AddCharacter(v.Position.X + 80, v.Position.Z);
        sim.World.Characters.TryResolveNext(engineer, out int slot);
        sim.World.Characters.Cold(slot)!.Stats = new CharacterStats { [StatsEnumerated.Engineering] = 20 };
        sim.Send(tick => new RepairVehicleOrder([engineer], id) { Tick = tick });
        for (int tick = 0; tick < 600 && v.Damage >= hurt; tick++) sim.Run(1);
        Assert.True(v.Damage < hurt);

        TestDrives.Order(sim, v.Position + new Vector3(0, 0, 1500), v.Riders[0]);
        sim.RunSeconds(5);
        float left = v.Damage;
        sim.RunSeconds(3);

        Assert.Equal(left, v.Damage);
    }

    [Fact]
    public void ARepairerWhoHasToFightLeavesItAndDoesNotComeBackByItself()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        var v = sim.Get(id);
        sim.RunSeconds(1);
        sim.Hit(id, 0.3f * v.Definition.Health);
        float hurt = v.Damage;
        var engineer = sim.AddCharacter(v.Position.X + 40, v.Position.Z);
        sim.World.Characters.TryResolveNext(engineer, out int slot);
        sim.World.Characters.Cold(slot)!.Stats = new CharacterStats { [StatsEnumerated.Engineering] = 20 };
        sim.Send(tick => new RepairVehicleOrder([engineer], id) { Tick = tick });
        for (int tick = 0; tick < 600 && v.Damage >= hurt; tick++) sim.Run(1);
        Assert.True(v.Damage < hurt);

        sim.InTick(world => world.Characters.Cold(slot)!.InCombat = true);
        float left = v.Damage;
        sim.InTick(world => world.Characters.Cold(slot)!.InCombat = false);
        sim.RunSeconds(3);

        Assert.Equal(left, v.Damage);
    }
}
