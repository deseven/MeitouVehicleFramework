using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.WeaponScenes;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The player's two switches of a weapon (<see cref="WeaponSwitch"/>): a disarmed weapon does nothing and its gunner is a passenger, the weapons of
/// one mount go by their own, off at will only the ordered target is shot; saved, hashed and kept over a refit.
/// </summary>
public class WeaponSwitchTests
{
    [Fact]
    public void ADisarmedWeaponRestsAndItsGunnerIsAnOrdinaryRiderUntilItIsArmedAgain()
    {
        using var range = new Scene([GameGun], x: 200, z: 500);
        range.Load(20);
        range.Sim.RunSeconds(1);
        var station = range.Station("gun");
        Assert.True(Shots(range, "gun") > 0);
        Assert.False(station.Alerted.IsNone);
        Assert.NotEqual(0, station.Angles[0]);

        range.Switch("gun", 0, WeaponSwitch.Armed, on: false);
        range.Sim.Run(1);
        int shots = Shots(range, "gun");
        range.Sim.RunSeconds(3);

        Assert.Equal(shots, Shots(range, "gun"));
        Assert.True(station is { Worked: false, Bears: false, Target.IsNone: true, Alerted.IsNone: true });
        Assert.All(station.Angles, a => Assert.Equal(0, a, 3));
        Assert.Null(Cold(range.Sim, range.Gunner).ModGun);
        Assert.False(range.V.Mans(Passenger));
        Assert.False(CombatChoice.CanAttack(range.V));

        range.Switch("gun", 0, WeaponSwitch.Armed, on: true);
        range.Sim.RunSeconds(2);

        Assert.True(Shots(range, "gun") > shots);
        Assert.True(range.V.Mans(Passenger));
    }

    [Fact]
    public void OnlyArmedWeaponsDraw()
    {
        using var range = new Scene([Pair]);
        range.Sim.Run(1);
        Assert.Equal(5, range.V.ElectricAsked);

        range.Switch("arm", 1, WeaponSwitch.Armed, on: false);
        range.Sim.Run(1);
        Assert.Equal(2, range.V.ElectricAsked);

        range.Switch("arm", 0, WeaponSwitch.Armed, on: false);
        range.Sim.Run(1);
        Assert.Equal(0, range.V.ElectricAsked);
        Assert.False(range.Station("arm").Unpowered);
    }

    [Fact]
    public void ADisarmedWeaponKeepsWhatItHasLoaded()
    {
        using var range = new Scene([RocketStation], z: 3000);
        range.Load(2);
        range.Sim.RunSeconds(3);
        Assert.Equal(2, Rockets(range).Memory[TestSalvo.Loaded]);

        range.Switch("rockets", 0, WeaponSwitch.Armed, on: false);
        range.Load(5);
        range.Sim.RunSeconds(3);

        Assert.Equal(2, Rockets(range).Memory[TestSalvo.Loaded]);
        Assert.Equal(5, VehicleAmmo.Count(range.V.AmmoStore, Salvoes.Ammo));
    }

    [Fact]
    public void ADisarmedWeaponRestsWhileTheOtherOnItsMountShoots()
    {
        using var range = new Scene([FreePair]);
        range.Switch("arm", 0, WeaponSwitch.Armed, on: false);
        range.Load(40);

        range.Sim.RunSeconds(2);

        Assert.Equal(0, Shots(range, "arm", 0));
        Assert.True(Shots(range, "arm", 1) >= 2);
        Assert.True(range.V.Mans(Passenger));
    }

    [Fact]
    public void GunsArmedAgainTogetherShootInTurnAsBefore()
    {
        using var range = new Scene([FreePair]);
        range.Load(60);
        range.Sim.RunSeconds(1);
        for (int k = 0; k < 2; k++) range.Switch("arm", k, WeaponSwitch.Armed, on: false);
        range.Sim.RunSeconds(2);
        for (int k = 0; k < 2; k++) range.Switch("arm", k, WeaponSwitch.Armed, on: true);
        range.Sim.RunSeconds(2);

        var guns = range.Station("arm").Weapons;
        Assert.NotEqual(guns[0].FiredTick, guns[1].FiredTick);
    }

    [Fact]
    public void AWeaponOffAtWillShootsWithTheOtherOnItsMountOnlyAtTheOrderedTarget()
    {
        using var range = new Scene([FreePair]);
        var behind = range.Hostile(0, -300);
        range.Load(60);
        range.Switch("arm", 1, WeaponSwitch.AtWill, on: false);
        range.Sim.RunSeconds(2);
        Assert.True(Shots(range, "arm", 0) >= 2);
        Assert.Equal(0, Shots(range, "arm", 1));

        // The ordered one is out of the arc: the gun at will goes on with the other target, which the second still leaves alone.
        range.Attack(range.Gunner, behind);
        range.Sim.RunSeconds(2);
        Assert.Equal(range.Target, range.Station("arm").Target);
        Assert.Equal(0, Shots(range, "arm", 1));

        range.Attack(range.Gunner, range.Target);
        range.Sim.RunSeconds(2);
        Assert.True(Shots(range, "arm", 1) >= 2);
    }

    [Fact]
    public void OffAtWillOnlyTheOrderedTargetIsAimedAtWhateverTheStationsTargeting()
    {
        using var range = new Scene([PassengerGun]);
        var second = range.Hostile(100, 600);
        range.Load(40);
        range.Switch("gun", 0, WeaponSwitch.AtWill, on: false);
        range.Sim.RunSeconds(1);
        Assert.True(range.Station("gun") is { Worked: true, Target.IsNone: true });

        range.Attack(range.Gunner, second);
        range.Sim.RunSeconds(2);

        Assert.Equal(second, range.Station("gun").Target);
        Assert.True(Shots(range, "gun") >= 2);
    }

    [Fact]
    public void EachWeaponsSwitchesAreHashedAndSaved()
    {
        using var before = new Scene([FreePair]);
        before.Sim.Run(1);
        var seen = new HashSet<ulong> { before.Sim.Hash() };
        foreach (var weapon in before.Station("arm").Weapons)
        {
            weapon.Armed = false;
            Assert.True(seen.Add(before.Sim.Hash()));
            (weapon.Armed, weapon.AtWill) = (true, false);
            Assert.True(seen.Add(before.Sim.Hash()));
            weapon.AtWill = true;
        }

        (before.Station("arm").Weapons[0].Armed, before.Station("arm").Weapons[1].AtWill) = (false, false);
        using var after = new Scene([FreePair], save: before.Sim.Save());

        var loaded = after.Station("arm").Weapons;
        Assert.Equal((false, true, true, false), (loaded[0].Armed, loaded[0].AtWill, loaded[1].Armed, loaded[1].AtWill));
    }

    [Fact]
    public void ARefitKeepsAKeptWeaponsSwitchesAndANewOneStartsWithBothOn()
    {
        var (sim, car) = WeaponStatusTests.Rack(TestVehicles.Harpoon);
        using var _ = sim;
        WeaponState First() => Assert.Single(sim.Get(car).Stations[TestVehicles.Mount1].Weapons);
        (First().Armed, First().AtWill) = (false, false);

        sim.Fit(car, TestVehicles.GunSlot2, TestVehicles.Rifle);
        Assert.True(First() is { Armed: false, AtWill: false });
        Assert.True(Assert.Single(sim.Get(car).Stations[TestVehicles.Mount2].Weapons) is { Armed: true, AtWill: true });

        // Another of the game's turrets in its place is another weapon, though they share one behaviour.
        sim.Fit(car, TestVehicles.GunSlot1, TestVehicles.Crossbow);
        Assert.True(First() is { Armed: true, AtWill: true });
    }
}
