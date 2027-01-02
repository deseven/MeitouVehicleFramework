using Meitou.Data.Fcs;
using Meitou.Simulation.Items;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.WeaponScenes;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What a station shoots with: the items of the vehicle's ammo store and, where its seat says so, its gunner's own before them, and of nowhere else;
/// a list of kinds in its order, a started item first.
/// </summary>
public class WeaponAmmoTests
{
    [Theory]
    [InlineData(Driver)]
    [InlineData(Passenger)]
    public void AStationShootsATargetInItsArcWithTheAmmoStoresRoundsOnly(int seat)
    {
        using var range = new Scene([Mount("gun", Pintled(Gun), seat == Driver ? WeaponOperator.Driver : WeaponOperator.Seat(seat))]);
        var who = seat == Driver ? range.Driver : range.Gunner;
        range.Arm(who, 20);
        range.Stock(20);
        range.Load(20);

        range.Sim.RunSeconds(4);

        var station = range.Station("gun");
        int shots = station.Weapons[0].Shots;
        Assert.Equal((who, range.Target), (station.Operator, station.Target));
        Assert.InRange(shots, 2, 20);
        Assert.Equal(20 - shots, VehicleAmmo.Count(range.V.AmmoStore, Gun.Ammo));
        Assert.Equal(20, Count(Cold(range.Sim, who).Inventory));
        Assert.Equal(20, Count(range.V.Inventories[0]));
        Assert.True(range.V.Mans(seat));
    }

    [Fact]
    public void WithFreeAmmoItShootsFromAnEmptyStoreAndTakesNothingFromAFullOne()
    {
        using var range = new Scene([PassengerGun]);
        var weapon = range.Station("gun").Weapons[0];
        WeaponStatus Status() => VehicleWeapons.Status(range.Sim.World, range.V, Array.IndexOf(range.V.Stations, range.Station("gun")), 0, unpowered: false);
        range.Sim.RunSeconds(2);
        Assert.Equal((0, WeaponStatus.NoAmmo), (weapon.Shots, Status()));

        range.Sim.Cheat(VehicleCheat.FreeAmmo, true);
        range.Sim.RunSeconds(4);
        int empty = weapon.Shots;
        Assert.InRange(empty, 2, 4 / Gun.Interval + 1);
        Assert.NotEqual(WeaponStatus.NoAmmo, Status());

        range.Load(20);
        range.Sim.RunSeconds(4);
        Assert.True(weapon.Shots > empty);
        Assert.Equal(20, VehicleAmmo.Count(range.V.AmmoStore, Gun.Ammo));
    }

    [Fact]
    public void AGunWithAListOfAmmunitionEmptiesTheFirstKindBeforeTheNext()
    {
        using var range = new Scene([Mount("gun", Pintled(Belted), WeaponOperator.Seat(Passenger))]);
        Load(range, Rounds(range.Sim, 10, Belt), Rounds(range.Sim, 3));

        range.Sim.RunSeconds(5);

        int shots = range.Station("gun").Weapons[0].Shots;
        Assert.InRange(shots, 4, 13);
        Assert.Equal(0, VehicleAmmo.Count(range.V.AmmoStore, [TestVehicles.Ammo.Id]));
        Assert.Equal(13 - shots, VehicleAmmo.Count(range.V.AmmoStore, [Belt]));
    }

    [Fact]
    public void AStartedItemIsFinishedBeforeAFreshOneIsOpened()
    {
        using var range = new Scene([Mount("gun", Pintled(Belted), WeaponOperator.Seat(Passenger))]);
        var started = Rounds(range.Sim, 10, Belt);
        started.Charges = 4;
        Load(range, Rounds(range.Sim, 3), started);

        range.Sim.RunSeconds(5);

        int shots = range.Station("gun").Weapons[0].Shots;
        Assert.InRange(shots, 5, 7);
        Assert.Equal(0, VehicleAmmo.Count(range.V.AmmoStore, [Belt]));
        Assert.Equal(7 - shots, VehicleAmmo.Count(range.V.AmmoStore, [TestVehicles.Ammo.Id]));
    }

    [Fact]
    public void AGunnerWhoLoadsByHandEmptiesItsOwnItemsThenItsBackpackThenTheAmmoStore()
    {
        using var range = new Scene([BeltedGun], loads: Passenger);
        var bag = new ItemInstance
        {
            Record = "test-bag", Name = "Bag", Type = FcsRecordType.Container, Section = "backpack_attach", Width = 1, Height = 1, Contents = new Inventory(4, 4),
        };
        Assert.True(bag.Contents!.Add(Rounds(range.Sim, 2)));
        var own = Cold(range.Sim, range.Gunner).Inventory!;
        range.Sim.InTick(_ =>
        {
            own.Items.Add(bag);
            Assert.True(own.Add(Rounds(range.Sim, 2)) && range.V.AmmoStore!.Add(Rounds(range.Sim, 20)));
        });
        Assert.Equal((20, 4 - Shots(range, "gun")), (Shown(range).Stored, Shown(range).Carried));

        while (Shots(range, "gun") < 2) range.Sim.Run(1);
        Assert.Equal((0, 2, 20), (own.Items.Count(i => i.Record == TestVehicles.Ammo.Id), VehicleAmmo.Count(bag.Contents, Gun.Ammo), VehicleAmmo.Count(range.V.AmmoStore, Gun.Ammo)));

        while (Shots(range, "gun") < 6) range.Sim.Run(1);
        Assert.Empty(bag.Contents.Items);
        Assert.Equal((18, 0), (Shown(range).Stored, Shown(range).Carried));
    }

    [Fact]
    public void WithAnEmptyStoreTheGunnersOwnRoundsMakeItReadyAndAnotherSeatsDoNot()
    {
        using var range = new Scene([BeltedGun], loads: Passenger);
        range.Arm(range.Driver, 20);
        range.Sim.RunSeconds(1);
        Assert.False(range.Station("gun").Ready);
        Assert.Equal((WeaponStatus.NoAmmo, 0, 0), (Shown(range).Status, Shown(range).Stored, Shown(range).Carried));
        Assert.Equal("no ammunition", range.Unarmed);

        range.Arm(range.Gunner, 20);
        range.Sim.RunSeconds(1);

        Assert.True(range.Station("gun").Ready);
        Assert.True(Shots(range, "gun") > 0);
        Assert.Equal(WeaponStatus.Ready, Shown(range).Status);
        Assert.Null(range.Unarmed);
        Assert.Equal(20, Count(Cold(range.Sim, range.Driver).Inventory));
    }

    [Fact]
    public void TheSeatSaysWhetherItsRidersRoundsAreUsedWhicheverWeaponItWorks()
    {
        using var range = new Scene([PassengerGun, Arm, Mount("front", Pintled(Gun), WeaponOperator.Driver)], z: 3000, loads: Passenger);
        range.Arm(range.Gunner, 20);
        range.Arm(range.Driver, 20);
        range.Sim.Run(1);
        Assert.Equal([20, 20, 20, -1], Carried());
        Assert.Equal((WeaponStatus.Ready, WeaponStatus.Ready, WeaponStatus.NoAmmo), (Status(0), Status(1), Status(2)));

        range.Move(range.Target, 0, 200);
        range.Sim.RunSeconds(3);
        int[] shots = [Shots(range, "gun"), Shots(range, "arm"), Shots(range, "arm", 1), Shots(range, "front")];
        Assert.All(shots[..3], s => Assert.True(s > 0));
        Assert.Equal(0, shots[3]);
        Assert.Equal((20 - shots.Sum(), 20), (Count(Cold(range.Sim, range.Gunner).Inventory), Count(Cold(range.Sim, range.Driver).Inventory)));

        WeaponStatus Status(int station) => Shown(range.Sim, range.Car, station).Weapons[0].Status;
        int[] Carried() => [.. range.Sim.Vehicles.View(range.Sim.World, range.Car)!.Stations.SelectMany(s => s.Weapons).Select(w => w.Carried)];
    }
}
