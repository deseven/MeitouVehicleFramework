using System.Numerics;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.WeaponScenes;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A station at work (<see cref="VehicleWeapons"/>): what keeps it from shooting, two weapons on one carriage, how fast that turns, and who counts
/// as its gunner.
/// </summary>
public class WeaponFireTests
{
    [Fact]
    public void AStationWithoutTheElectricityItDrawsIsNotWorked()
    {
        using var range = new Scene([Mount("gun", Pintled(Gun, draw: 1), WeaponOperator.Seat(Passenger))]);
        range.Load(20);

        range.Sim.RunSeconds(4);

        var station = range.Station("gun");
        Assert.True(station.Unpowered);
        Assert.False(station.Worked);
        Assert.False(range.V.Mans(Passenger));
        Assert.Equal(0, station.Weapons[0].Shots);
    }

    [Fact]
    public void AnOperatorWhoIsDownOrLeftWorksNothingAndIsNoGunner()
    {
        using var range = new Scene([PassengerGun]);
        range.Load(20);
        range.Sim.RunSeconds(1);
        Assert.NotNull(Cold(range.Sim, range.Gunner).ModGun);

        range.Sim.InTick(_ => Cold(range.Sim, range.Gunner).Medical!.KnockOut(600));
        int shots = range.Station("gun").Weapons[0].Shots;
        range.Sim.RunSeconds(3);

        var station = range.Station("gun");
        Assert.False(station.Worked);
        Assert.Equal(shots, station.Weapons[0].Shots);
        Assert.Null(Cold(range.Sim, range.Gunner).ModGun);
        Assert.False(range.V.Mans(Passenger));

        range.Sim.InTick(_ => Cold(range.Sim, range.Gunner).Medical = new MedicalState([]));
        range.Sim.RunSeconds(1);
        Assert.NotNull(Cold(range.Sim, range.Gunner).ModGun);
        range.Sim.InTick(world => Assert.True(range.Sim.Vehicles.Unseat(world, range.Gunner)));
        range.Sim.RunSeconds(1);

        Assert.Null(Cold(range.Sim, range.Gunner).ModGun);
        Assert.False(station.Worked);
    }

    [Fact]
    public void AGunTakenOffWhileItShootsLeavesItsGunnerAPlainRider()
    {
        var definitions = new Dictionary<string, VehicleDefinition>(TestVehicles.All) { [TestVehicles.Powered] = TestVehicles.PoweredDefinition };
        using var sim = new SimWorld(definitions: definitions, combat: true);
        var gunner = sim.AddCharacter(-20, 10, player: true);
        var target = sim.AddCharacter(0, -Ahead);
        var car = sim.Spawn(TestVehicles.Powered);
        sim.Fit(car, TestVehicles.RackSlot, TestVehicles.GunRack);
        sim.Fit(car, TestVehicles.GunSlot1, TestVehicles.Rifle);
        Assert.True(sim.Seat(car, gunner, TestVehicles.Gunner1));
        sim.Send(tick => new AttackOrder([gunner], target) { Tick = tick, Picked = true });
        sim.RunSeconds(3);
        var station = sim.Get(car).Stations[TestVehicles.Mount1];
        Assert.True(station.Weapons[0].Shots > 0);
        Assert.NotNull(Cold(sim, gunner).ModGun);

        sim.Fit(car, TestVehicles.GunSlot1, null);
        sim.RunSeconds(1);

        Assert.False(sim.Get(car).Stations[TestVehicles.Mount1].Worked);
        Assert.Null(Cold(sim, gunner).ModGun);

        sim.Fit(car, TestVehicles.GunSlot1, TestVehicles.Rifle);
        sim.RunSeconds(1);
        Assert.NotNull(Cold(sim, gunner).ModGun);

        // The rack goes, and its stations and its gunner's seat with it.
        sim.Fit(car, TestVehicles.RackSlot, null);
        sim.RunSeconds(1);

        Assert.Empty(sim.Get(car).Stations);
        Assert.Empty(sim.Get(car).Unalerted);
        Assert.Null(Cold(sim, gunner).ModGun);
    }

    [Fact]
    public void OfTwoWeaponsOnOneCarriageOnlyTheOneThatReachesShoots()
    {
        using var range = new Scene([Arm]);
        range.Load(40);

        range.Sim.RunSeconds(4);

        var station = range.Station("arm");
        Assert.True(station.Bears);
        Assert.True(station.Weapons[0].Shots >= 2);
        Assert.Equal(0, station.Weapons[1].Shots);
    }

    [Fact]
    public void TwoGunsOnOneCarriageShootInTurn()
    {
        var pair = Arm with { Places = [new WeaponPlace(new Vector3(-1, 0, 0)) { Weapon = GunWeapon.Of(Gun) }, new WeaponPlace(new Vector3(1, 0, 0)) { Weapon = GunWeapon.Of(Gun) }] };
        using var turn = new Scene([pair]);
        turn.Load(40);

        turn.Sim.RunSeconds(4);

        var (first, second) = (turn.Station("arm").Weapons[0], turn.Station("arm").Weapons[1]);
        Assert.True(first.Shots >= 2 && second.Shots >= 2);
        // Half the interval apart, to a tick.
        float apart = Math.Abs(second.FiredTick - first.FiredTick) % (Gun.Interval * 30);
        Assert.InRange(apart, Gun.Interval * 15 - 2, Gun.Interval * 15 + 2);
    }

    [Fact]
    public void AnArmsCarriageTurnsOntoATargetNoFasterThanItsTurnRate()
    {
        const float rate = 0.5f;
        var slow = Arm with { Id = "slow", Carriage = Pintle with { TurnRate = rate } };
        using var range = new Scene([slow], x: 300, z: 300);
        range.Load(100);
        float step = rate * range.Sim.World.TickSeconds;
        range.Sim.Run(1);
        var (yaw, pitch) = (range.Station("slow").Angles[0], range.Station("slow").Angles[1]);
        int ticks = 1;
        while (!range.Station("slow").Bears && ticks < 300)
        {
            range.Sim.Run(1);
            ticks++;
            var angles = range.Station("slow").Angles;
            Assert.True(MathF.Abs(angles[0] - yaw) <= step * 1.001f, $"turned {angles[0] - yaw} in a tick");
            Assert.True(MathF.Abs(angles[1] - pitch) <= step * 1.001f, $"tilted {angles[1] - pitch} in a tick");
            (yaw, pitch) = (angles[0], angles[1]);
        }

        // The target stands 45 degrees off the rest: a quarter turn at the rate, less the gun's tolerance.
        Assert.True(range.Station("slow").Bears);
        Assert.InRange(ticks / 30f, (MathF.PI / 4 - Gun.Tolerance * MathF.PI / 180) / rate - 0.2f, MathF.PI / 4 / rate + 0.5f);
    }
}
