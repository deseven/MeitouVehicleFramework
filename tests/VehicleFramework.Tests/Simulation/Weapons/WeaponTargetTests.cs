using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Player;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.WeaponScenes;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Whom an operator shoots at: the one the player ordered first, else the game's choice among what its stations can bear on, one for all of them; and
/// what an attack order does to riders who work no weapon.
/// </summary>
public class WeaponTargetTests
{
    /// <summary>
    /// The player's Attack Target, Attack All (which the engine marks neither as picked nor with a source or a cause) and Shoot At.
    /// </summary>
    static OrderCommand AttackBy(string kind, CharacterId who, CharacterId target, long tick) => kind switch
    {
        "target" => new AttackOrder([who], target) { Tick = tick, Picked = true },
        "all" => new AttackOrder([who], target) { Tick = tick },
        _ => new ShootAtOrder([who], target) { Tick = tick },
    };

    [Theory]
    [InlineData("target")]
    [InlineData("all")]
    public void AnAttackOrderToTheOperatorIsItsStationsTargetUntilThatTargetIsDown(string kind)
    {
        using var range = new Scene([PassengerGun with { Targeting = null }]);
        range.Switch("gun", 0, WeaponSwitch.AtWill, on: false);
        range.Load(20);
        range.Sim.RunSeconds(2);
        Assert.Equal(0, range.Station("gun").Weapons[0].Shots);

        range.Sim.Send(tick => AttackBy(kind, range.Gunner, range.Target, tick));
        range.Sim.RunSeconds(3);

        var station = range.Station("gun");
        Assert.Equal(range.Target, station.Ordered);
        Assert.Equal(range.Target, station.Target);
        Assert.Equal(range.Gunner, range.V.Riders[Passenger]);
        Assert.True(station.Weapons[0].Shots >= 2);

        range.Sim.InTick(_ => Cold(range.Sim, range.Target).Medical!.KnockOut(600));
        range.Sim.RunSeconds(1);

        Assert.True(station.Ordered.IsNone);
        Assert.True(station.Target.IsNone);
    }

    [Fact]
    public void AnAttackOrderToARiderWhoWorksNoStationStillGetsItOut()
    {
        using var range = new Scene([Mount("front", Pintled(Gun), WeaponOperator.Driver)]);
        range.Sim.RunSeconds(1);

        range.Attack(range.Gunner, range.Target);
        range.Sim.RunSeconds(3);

        Assert.True(range.V.Riders[Passenger].IsNone);
        Assert.True(range.Station("front").Ordered.IsNone, $"ordered onto {range.Station("front").Ordered} by {range.Station("front").Operator}");
    }

    [Fact]
    public void AnAttackOrderToAGunnerWithNothingArmedGetsItOut()
    {
        using var range = new Scene([GameGun]);
        range.Load(20);
        range.Switch("gun", 0, WeaponSwitch.Armed, on: false);
        range.Sim.RunSeconds(1);

        range.Attack(range.Gunner, range.Target);
        range.Sim.RunSeconds(3);

        Assert.True(range.V.Riders[Passenger].IsNone);
        Assert.True(range.Station("gun").Ordered.IsNone);
    }

    [Theory]
    [InlineData("target")]
    [InlineData("all")]
    [InlineData("shoot")]
    public void AnAttackOrderToTheDriverIsAllItsGunnersAndNobodyGetsOut(string kind)
    {
        using var range = new Scene([PassengerGun with { Targeting = null }, Mount("front", Pintled(Gun), WeaponOperator.Driver) with { Targeting = null }]);
        foreach (string station in new[] { "gun", "front" }) range.Switch(station, 0, WeaponSwitch.AtWill, on: false);
        range.Load(40);
        range.Sim.RunSeconds(1);
        range.Sim.World.TakeMessages();

        range.Sim.Send(tick => AttackBy(kind, range.Driver, range.Target, tick));
        range.Sim.RunSeconds(3);

        Assert.Equal((range.Driver, range.Gunner), (range.V.Riders[Driver], range.V.Riders[Passenger]));
        foreach (string station in new[] { "gun", "front" })
        {
            Assert.Equal(range.Target, range.Station(station).Ordered);
            Assert.True(range.Station(station).Weapons[0].Shots >= 2, station);
        }
        Assert.Empty(range.Sim.World.TakeMessages());

        range.Sim.Send(tick => new StopCommand([range.Driver]) { Tick = tick });
        range.Sim.Run(2);
        Assert.All(range.V.Stations, s => Assert.True(s.Ordered.IsNone));
    }

    [Fact]
    public void ADriverWithNobodyToShootKeepsDrivingAndThePlayerIsTold()
    {
        using var range = new Scene([PassengerGun]);
        range.Switch("gun", 0, WeaponSwitch.Armed, on: false);
        var goal = new Vector3(0, 0, 3000);
        range.Sim.Send(tick => new MoveOrder([range.Driver], goal) { Tick = tick });
        range.Sim.RunSeconds(3);
        Assert.True(VehicleOrders.Ordered(range.V));
        float before = range.V.Position.Z;
        range.Sim.World.TakeMessages();

        range.Attack(range.Driver, range.Target);
        range.Sim.RunSeconds(3);

        Assert.Single(range.Sim.World.TakeMessages());
        Assert.Equal(range.Driver, range.V.Riders[Driver]);
        Assert.True(VehicleOrders.Ordered(range.V), "it lost its way");
        Assert.True(range.V.Position.Z > before + 50, $"it went from {before} to {range.V.Position.Z}");
    }

    [Fact]
    public void OfAHostileInTheDeadZoneAndOneInTheArcTheOneInTheArcIsShotWithinASecond()
    {
        // The one behind is nearer and seen first: the game's turret would take it and keep it.
        using var range = new Scene([GameGun], z: -100);
        var ahead = range.Hostile(0, 700);
        range.Load(20);

        range.Sim.RunSeconds(1);

        var station = range.Station("gun");
        Assert.Equal(ahead, station.Target);
        Assert.True(station.Weapons[0].Shots > 0);
    }

    [Fact]
    public void ATargetThatLeavesTheArcIsDroppedAtOnceForOneInIt()
    {
        using var range = new Scene([GameGun]);
        var other = range.Hostile(300, 500);
        range.Load(40);
        range.Sim.RunSeconds(1);
        Assert.Equal(range.Target, range.Station("gun").Target);

        range.Move(range.Target, 0, -300);
        range.Sim.Run(2);

        var station = range.Station("gun");
        Assert.Equal(other, station.Target);
        int shots = station.Weapons[0].Shots;
        range.Sim.RunSeconds(1.5f);
        Assert.True(station.Bears);
        Assert.True(station.Weapons[0].Shots > shots);
    }

    [Fact]
    public void WithOnlyATargetItCannotBearOnItTurnsToItsStopAndDoesNotShoot()
    {
        using var range = new Scene([GameGun], x: -300, z: -300);
        range.Load(20);

        range.Sim.RunSeconds(3);

        var station = range.Station("gun");
        Assert.Equal(range.Target, station.Target);
        Assert.Equal(-Pintle.Left, station.Angles[0], 3);
        Assert.False(station.Bears);
        Assert.Equal(0, station.Weapons[0].Shots);
    }

    [Fact]
    public void TheOrderedTargetComesFirstAndWhileItCannotBeBorneOnTheStationShootsWhatItCan()
    {
        using (var range = new Scene([GameGun], x: 200, z: 600))
        {
            range.Hostile(0, 300);
            range.Load(20);
            range.Attack(range.Gunner, range.Target);

            range.Sim.RunSeconds(1.5f);

            Assert.Equal(range.Target, range.Station("gun").Target);
            Assert.True(range.Station("gun").Weapons[0].Shots > 0);
        }

        using var behind = new Scene([GameGun], z: -300);
        var ahead = behind.Hostile(0, 600);
        behind.Load(20);
        behind.Attack(behind.Gunner, behind.Target);

        behind.Sim.RunSeconds(1.5f);

        var station = behind.Station("gun");
        Assert.Equal(behind.Target, station.Ordered);
        Assert.Equal(ahead, station.Target);
        Assert.True(station.Weapons[0].Shots > 0);
    }

    /// <summary>
    /// A carriage that turns 0.6 each way: two of them facing either side have arcs apart.
    /// </summary>
    static readonly CarriageDefinition Narrow = new() { Left = 0.6f, Right = 0.6f, Up = 0.6f, TurnRate = 3 };

    /// <summary>
    /// A station of the passenger's on the game's choice, facing <paramref name="yaw"/> on <see cref="Narrow"/>.
    /// </summary>
    static WeaponStationDefinition Side(string id, float x, float yaw) => new(id, new Vector3(x, 5, 0), yaw)
    {
        Operator = WeaponOperator.Seat(Passenger), Carriage = Narrow, Places = [new WeaponPlace(Vector3.Zero) { Weapon = GunWeapon.Of(Gun) }],
    };

    [Fact]
    public void AnOperatorsStationsShareOneTargetAndOnlyTheOneThatBearsOnItShoots()
    {
        using var range = new Scene([Side("left", -5, -MathF.PI / 2), Side("right", 5, MathF.PI / 2)], x: -400, z: 0);
        var right = range.Hostile(600, 0);
        range.Load(40);
        for (int i = 0; i < 12; i++)
        {
            range.Sim.RunSeconds(0.25f);
            Assert.Equal(range.Station("left").Target, range.Station("right").Target);
        }

        Assert.Equal(range.Target, range.Station("left").Target);
        Assert.True(range.Station("left").Weapons[0].Shots > 0);
        Assert.False(range.Station("right").Bears);
        Assert.Equal(0, range.Station("right").Weapons[0].Shots);

        range.Move(range.Target, 0, -500);
        range.Sim.Run(2);

        Assert.Equal(right, range.Station("left").Target);
        Assert.Equal(right, range.Station("right").Target);
        range.Sim.RunSeconds(1.5f);
        Assert.True(range.Station("right").Weapons[0].Shots > 0);
        Assert.Equal(range.Station("left").Target, range.Station("right").Target);
    }
}
