using System.Numerics;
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
        Assert.All(VehicleWindow.Burns(v), row => Assert.Equal("-", row.Value));
        Assert.Equal(["8.0 l/100 km", "625 km"], VehicleWindow.Burns(v with { FuelPer100Km = 8 }).Select(row => row.Value));
        Assert.Equal(["3.0 l/h", "17 h"], VehicleWindow.Burns(v with { FuelPer100Km = 8, FuelRate = 3 }).Select(row => row.Value));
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

    [Fact]
    public void TheTabsFillTheirRowEachWideEnoughForItsCaption()
    {
        const float row = 650;
        float[] captions = [70, 100, 40, 95], widths = VehicleTabs.Widths(captions, row);
        Assert.Equal(row, widths.Sum(), 0.01f);
        Assert.All(captions.Zip(widths), t => Assert.True(t.Second >= t.First + VehicleTabs.CaptionPad));

        // Too many for the row: cut, but still in it.
        Assert.Equal(row, VehicleTabs.Widths([.. captions, .. captions, .. captions], row).Sum(), 0.01f);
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

    [Fact]
    public void OnlyTheOpenTabsPageAndTheVehiclesTabsAreShown()
    {
        var bindings = WindowScene.Draw(WindowScene.Snapshot(WindowScene.Unarmed), VehicleTab.Inventory).Bindings;
        Assert.DoesNotContain(InventoryTab.Page, bindings.Hidden);
        Assert.Superset(new HashSet<string> { WeaponsTab.Page, VehicleWindowLayout.FiguresPage, VehicleWindowLayout.DollPage }, bindings.Hidden);

        Assert.Equal("INVENTORY", bindings.Text[VehicleWindowLayout.Tab(1)]);
        Assert.Equal("true", bindings.Properties[VehicleWindowLayout.Tab(1)]["Checked"]);
        Assert.Equal("false", bindings.Properties[VehicleWindowLayout.Tab(0)]["Checked"]);
        Assert.DoesNotContain(VehicleWindowLayout.Tab(1), bindings.Disabled);
        Assert.Contains(VehicleWindowLayout.Tab(5), bindings.Hidden);
    }
}
