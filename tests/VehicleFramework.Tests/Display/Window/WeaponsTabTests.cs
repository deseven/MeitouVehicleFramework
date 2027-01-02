using VehicleFramework.Display;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The vehicle window's Weapons tab: who works a weapon, and what its switches and all weapons' switches send.
/// </summary>
public class WeaponsTabTests
{
    const long Tick = 7;

    [Fact]
    public void AWeaponNamesWhoeverWorksItAlsoWhenNobodyDoes()
    {
        static WeaponsTab.Row Row(VehicleDefinition d, WeaponStatus status = WeaponStatus.Ready) => WeaponsTab.Rows(WindowScene.Snapshot(d, WindowScene.Weapon(status)))[0];
        Assert.Equal(("Gunner", "No gunner"), (Row(WindowScene.Armed).Worker, Row(WindowScene.Armed, WeaponStatus.NoOperator).Status));
        foreach (var (vehicle, none) in new[] { (TestVehicles.CarDefinition, "No driver"), (TestVehicles.BoatDefinition, "No helmsman"), (TestVehicles.WalkerDefinition, "No pilot") })
            Assert.Equal(none, Row(WindowScene.BuiltIn(vehicle, "Launcher"), WeaponStatus.NoOperator).Status);
    }

    [Fact]
    public void WeaponsAlikeAreToldApartByTheirPlaceElseByNumber()
    {
        Assert.Equal(["Driver (Left side, Inner gun)", "Driver (Left side, Outer gun)", "Driver (Right side, Inner gun)", "Driver (Right side, Outer gun)"],
            WeaponsTab.Rows(WindowScene.Snapshot(WindowScene.TwoArmed)).Select(r => r.Worker));
        var launchers = WindowScene.BuiltIn(TestVehicles.CarDefinition, "Launcher", "Mortar", "Launcher");
        Assert.Equal(["Launcher 1", "Mortar", "Launcher 2"], WeaponsTab.Rows(WindowScene.Snapshot(launchers)).Select(r => r.Name));
    }

    /// <summary>
    /// The switches as the window draws them: each ticked as its weapon has it, all weapons' only when every one has it on, and Fire at will out
    /// of reach where nothing is armed.
    /// </summary>
    [Fact]
    public void TheSwitchesShowTheWeaponsAndAllOfThem()
    {
        var v = WindowScene.Snapshot(WindowScene.TwoArmed, WindowScene.Weapon(WeaponStatus.Disarmed, armed: false));
        var bindings = WindowScene.Draw(v, VehicleTab.Weapons).Bindings;
        bool On(WeaponSwitch which, int row) => bindings.Properties[WeaponsTab.Switch(which, row)]["Checked"] == "true";
        bool Usable(WeaponSwitch which, int row) => !bindings.Disabled.Contains(WeaponsTab.Switch(which, row));

        Assert.False(On(WeaponSwitch.Armed, 0));
        Assert.True(On(WeaponSwitch.AtWill, 0) && On(WeaponSwitch.Armed, 1));
        Assert.True(Usable(WeaponSwitch.Armed, 0) && Usable(WeaponSwitch.AtWill, 1));
        Assert.False(Usable(WeaponSwitch.AtWill, 0));

        Assert.False(On(WeaponSwitch.Armed, -1));
        Assert.True(On(WeaponSwitch.AtWill, -1) && Usable(WeaponSwitch.AtWill, -1));
    }

    [Fact]
    public void ASwitchSendsItsWeaponTheOtherWay()
    {
        var v = WindowScene.Snapshot(WindowScene.TwoArmed, WindowScene.Weapon(), WindowScene.Weapon(atWill: false));
        string station = v.Definition.Stations[1].Id;
        string action = WindowScene.Draw(v, VehicleTab.Weapons).Bindings.Actions[WeaponsTab.Switch(WeaponSwitch.AtWill, 1)];

        Assert.Equal([new SetWeaponSwitch(v.Id, station, 1, WeaponSwitch.AtWill, true) { Tick = Tick }], WeaponsTab.Commands(v, action, Tick));
        Assert.Empty(WeaponsTab.Commands(WindowScene.Snapshot(WindowScene.Unarmed), action, Tick));
        Assert.Empty(WeaponsTab.Commands(v, "tap:Use:rack", Tick));
    }

    [Fact]
    public void AllWeaponsSwitchTurnsTheRestOnAndAllOffOnlyWhenEveryOneIsOn()
    {
        var mixed = WindowScene.Snapshot(WindowScene.TwoArmed, WindowScene.Weapon(armed: false), WindowScene.Weapon(), WindowScene.Weapon(armed: false));
        string action = WindowScene.Draw(mixed, VehicleTab.Weapons).Bindings.Actions[WeaponsTab.Switch(WeaponSwitch.Armed, -1)];

        var on = WeaponsTab.Commands(mixed, action, Tick);
        Assert.Equal(2, on.Count);
        Assert.All(on, c => Assert.True(c.On));

        var off = WeaponsTab.Commands(WindowScene.Snapshot(WindowScene.TwoArmed), action, Tick);
        Assert.Equal(4, off.Count);
        Assert.All(off, c => Assert.False(c.On));
    }
}
