using VehicleFramework.Display;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The vehicle window's tabs: which a vehicle has, the one it opens on, their widths, and that every page keeps its widgets inside it and clear of each other.
/// </summary>
public class VehicleTabsTests
{
    const string Choose = "tab:";

    [Fact]
    public void AVehicleHasATabForEachThingItHas()
    {
        Assert.Equal(Enum.GetValues<VehicleTab>().Where(t => t != VehicleTab.Electricity), VehicleTabs.Of(WindowScene.Snapshot(WindowScene.Armed)));
        Assert.Equal([VehicleTab.Overview, VehicleTab.Inventory, VehicleTab.Fuel, VehicleTab.Drive, VehicleTab.Parts],
            VehicleTabs.Of(WindowScene.Snapshot(WindowScene.Unarmed)));
        Assert.Equal([VehicleTab.Overview, VehicleTab.Drive, VehicleTab.Electricity, VehicleTab.Parts],
            VehicleTabs.Of(WindowScene.Snapshot(TestVehicles.PoweredDefinition.Stocked)));
        Assert.Equal([VehicleTab.Overview, VehicleTab.Drive], VehicleTabs.Of(WindowScene.Snapshot(TestVehicles.BoatDefinition)));
        Assert.Equal([VehicleTab.Overview], VehicleTabs.Of(WindowScene.Snapshot(TestTrailers.TrailerDefinition)));
    }

    [Fact]
    public void TheTabOnWhatAVehicleRunsOnIsNamedAfterIt()
    {
        static string Caption(VehicleSnapshot v) =>
            WindowScene.Draw(v, VehicleTab.Fuel).Bindings.Text[VehicleWindowLayout.Tab(VehicleTabs.Of(v).ToList().IndexOf(VehicleTab.Fuel))];
        Assert.Equal(["FUEL", "BOILER", "BATTERY"], new[] { WindowScene.Snapshot(WindowScene.Unarmed), DriveViews.Steam(), DriveViews.Electric() }.Select(Caption));
    }

    [Fact]
    public void TheWindowHasNothingToShowOnceItsVehicleIsDestroyedOrGone()
    {
        var shown = WindowScene.Snapshot(WindowScene.Armed);
        var other = shown with { Id = new VehicleId(shown.Id.Value + 1) };
        Assert.Same(shown, VehicleWindow.Find([other, shown], shown.Id));
        Assert.Same(shown, VehicleWindow.Find([other with { Destroyed = true }, shown], shown.Id));
        // A breakdown can be repaired: the window stays.
        Assert.NotNull(VehicleWindow.Find([other, shown with { Broken = true, Health = 0 }], shown.Id));

        Assert.Null(VehicleWindow.Find([other, shown with { Destroyed = true }], shown.Id));
        Assert.Null(VehicleWindow.Find([other], shown.Id));
    }

    [Fact]
    public void TheFuelTabTellsTheRangeOnTheWayAndTheHoursWhileItStands()
    {
        var v = WindowScene.Snapshot(WindowScene.Armed) with { Fuel = 50 };
        Assert.All(FuelTab.Burns(v), row => Assert.Equal("-", row.Value));
        Assert.Equal(["8.0 l/100 km", "625 km"], FuelTab.Burns(v with { FuelPer100Km = 8 }).Select(row => row.Value));
        Assert.Equal(["3.0 l/h", "17 h"], FuelTab.Burns(v with { FuelPer100Km = 8, FuelRate = 3 }).Select(row => row.Value));
    }

    /// <summary>
    /// Water and carbon no boiler of its own uses are for others, as a transport tank's fuel is: workers may take them and fill them, and the engine has no say.
    /// </summary>
    [Fact]
    public void WhatAVehicleCarriesForOthersIsOnItsFuelTabWithoutAUse()
    {
        static ComponentDefinition Cargo(int i) => TestDrives.WaterTank with { Id = "cargo" + i, Kind = "cargo", Water = 0, FuelCargo = 50 };
        static VehicleSnapshot Of(VehicleDefinition chassis, params ComponentDefinition[] stores)
        {
            var d = (chassis with { Slots = [.. chassis.Slots, .. stores.Select((s, i) => Carrying.Holding("store" + i, s))] }).Stocked;
            return WindowScene.Snapshot(d) with { Tanks = [.. d.FuelSlots.Select((s, i) => new TankView(i, FuelTanks.PoolOf(s), s.Capacity, 5, s.Default))] };
        }

        var trailer = Of(TestTrailers.TrailerDefinition, TestDrives.WaterTank, TestDrives.Bunker);
        Assert.Equal([VehicleTab.Overview, VehicleTab.Fuel, VehicleTab.Parts], VehicleTabs.Of(trailer));
        Assert.Equal([("Transport tanks", ""), ("store0", $"5 / {TestDrives.Water} l"), ("store1", $"5 / {TestDrives.Carbon} kg")], FuelTab.Of(trailer).Rows);

        // Several of a kind have their sum first.
        var full = Of(TestTrailers.TrailerDefinition, Cargo(0), TestDrives.WaterTank, TestDrives.WaterTank, TestDrives.Bunker);
        Assert.Equal(["Transport tanks", "store0", "Water", "store1", "store2", "store3"], FuelTab.Of(full).Rows.Select(r => r.Name));

        foreach (var v in new[] { full, trailer, Of(FuelTests.FuelCarDefinition, TestDrives.Bunker, Cargo(0)), Of(TestDrives.ElectricCar, TestDrives.WaterTank) })
        {
            var page = EnergyTab.Has(v) ? EnergyTab.Of(v) : FuelTab.Of(v);
            var carried = page.Switches.Values.Where(s => s.Slot.StartsWith("store", StringComparison.Ordinal)).ToList();
            Assert.Equal(v.Definition.FuelSlots.Count(s => s.Slot.StartsWith("store", StringComparison.Ordinal)), carried.Count);
            Assert.All(carried, s => Assert.False(s.Use));
            StaysInItsPageAndApart(WindowScene.Draw(v, VehicleTab.Fuel).Bindings, VehicleWindowLayout.FiguresPage);
        }
    }

    [Fact]
    public void TheTabLastChosenStaysOpenAndAVehicleWithoutItOpensOnItsFirst()
    {
        var tabs = new VehicleTabs();
        var armed = VehicleTabs.Of(WindowScene.Snapshot(WindowScene.Armed));
        var unarmed = VehicleTabs.Of(WindowScene.Snapshot(WindowScene.Unarmed));
        Assert.Equal(VehicleTab.Overview, tabs.Open(armed));

        Assert.True(tabs.Act(Choose + VehicleTab.Drive));
        // The same tab, not the same place in the row.
        Assert.Equal(VehicleTab.Drive, tabs.Open(armed));
        Assert.Equal(VehicleTab.Drive, tabs.Open(unarmed));

        Assert.True(tabs.Act(Choose + VehicleTab.Weapons));
        Assert.Equal(VehicleTab.Overview, tabs.Open(unarmed));
        Assert.Equal(VehicleTab.Weapons, tabs.Open(armed));

        Assert.False(tabs.Act("open:engine"));
        Assert.Equal(VehicleTab.Weapons, tabs.Open(armed));
    }

    [Theory]
    [InlineData(nameof(VehicleTab.Overview))]
    [InlineData(nameof(VehicleTab.Weapons))]
    [InlineData(nameof(VehicleTab.Inventory))]
    [InlineData(nameof(VehicleTab.Fuel))]
    [InlineData(nameof(VehicleTab.Drive))]
    public void APagesWidgetsStayInItAndClearOfEachOther(string name)
    {
        var tab = Enum.Parse<VehicleTab>(name);
        string[] many = [.. Enumerable.Range(0, 9).Select(i => "Gun of a rather long name " + i)];
        VehicleDefinition[] vehicles = [WindowScene.Armed, WindowScene.TwoArmed, WindowScene.BuiltIn(WindowScene.Unarmed, many)];
        foreach (var vehicle in vehicles)
        {
            var v = WindowScene.Snapshot(vehicle, WindowScene.Weapon(WeaponStatus.OperatorDown, stored: 1200, carried: 120)) with
            {
                Stores = [.. Enumerable.Range(0, 9).Select(i => new StoreView("s" + i, i == 8, 20, 20, 380, 1234))],
            };
            var bindings = WindowScene.Draw(v, tab).Bindings;
            string page = tab switch { VehicleTab.Weapons => WeaponsTab.Page, VehicleTab.Inventory => InventoryTab.Page, _ => VehicleWindowLayout.FiguresPage };
            StaysInItsPageAndApart(bindings, page);
        }
    }

    internal static void StaysInItsPageAndApart(Meitou.Data.Ui.UiBindings bindings, string page)
    {
        Assert.DoesNotContain(page, bindings.Hidden);
        var shown = VehicleWindowLayout.Build().Find(page)!.Children.Where(c => !bindings.Hidden.Contains(c.Name))
            .Select(c => (c.Name, Box: bindings.LocalPositions[c.Name])).ToList();
        Assert.NotEmpty(shown);
        for (int i = 0; i < shown.Count; i++)
        {
            var (widget, box) = shown[i];
            float right = box.X + box.Width, bottom = box.Y + box.Height;
            Assert.True(box is { X: >= 0, Y: >= 0, Width: > 0, Height: > 0 } && right <= VehicleWindow.DollRoom.X && bottom <= VehicleWindow.DollRoom.Y,
                $"{widget} reaches out: {box}");
            foreach (var (other, at) in shown.Skip(i + 1))
                Assert.False(box.X < at.X + at.Width && at.X < right && box.Y < at.Y + at.Height && at.Y < bottom, $"{widget} {box} and {other} {at} meet");
        }
    }
}
