using Meitou.Simulation;
using VehicleFramework.Display;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Display.DriveViews;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The vehicle window's tab on steam and on batteries (<see cref="EnergyTab"/>): the store that runs out first, the boiler's and the plug's states in
/// words, the two clocks its figures go by, and its rows where there are more stores than room.
/// </summary>
public class EnergyTabTests
{
    static (string Name, string Value)[] Marked(VehicleSnapshot v)
    {
        var page = EnergyTab.Of(v);
        return [.. page.Marked.Select(row => page.Rows[row])];
    }

    /// <summary>
    /// The emptier store is not always the one that counts.
    /// </summary>
    [Fact]
    public void OfWaterAndCarbonTheOneThatRunsOutFirstIsMarked()
    {
        var v = Steam(water: 30, carbon: 10);
        Assert.Empty(Marked(v));

        v = v with { Feeds = [v.Feeds[0] with { Per100Km = 10 }, v.Feeds[1] with { Per100Km = 2 }] };
        Assert.Equal([("Range", "300 km (10 l/100 km), runs out first")], Marked(v));
        Assert.Contains(("Range", "500 km (2.0 kg/100 km)"), EnergyTab.Of(v).Rows);

        // While it stands it goes by the hour, and there it may be the other.
        v = v with { Feeds = [v.Feeds[0] with { Rate = 1 }, v.Feeds[1] with { Rate = 2 }] };
        Assert.Equal([("Lasts", "5.0 h (2.0 kg/h), runs out first")], Marked(v));
        Assert.Contains(("Lasts", "30 h (1.0 l/h)"), EnergyTab.Of(v).Rows);
    }

    [Theory]
    [InlineData(false, SteamPlant.Ambient, false, 0, "Cold (20 °C)")]
    [InlineData(true, 93, false, 80, "Heating up, 1:20 left (93 °C)")]
    [InlineData(true, SteamPlant.Working, true, 0, "Ready (200 °C)")]
    [InlineData(false, 190, true, 0, "Cooling (190 °C)")]
    public void TheBoilerTellsWhatItDoesAndItsHeat(bool lit, float heat, bool ready, float left, string told)
    {
        var v = Steam() with { EngineOn = lit, Boiler = new BoilerView(heat, ready, left, false, 0) };
        Assert.Contains(("Boiler", told), EnergyTab.Of(v).Rows);
    }

    /// <summary>
    /// What the player waits for goes by the clock they see, and so does what a vehicle left standing costs; every other use by the hour of the speeds.
    /// </summary>
    [Fact]
    public void WaitsAndTheKeptSteamGoByTheGamesClock()
    {
        float hour = (float)World.SecondsPerGameHour;
        Assert.Equal("1:20", EnergyTab.Wait(80));
        Assert.Equal("5.0 in-game hours", EnergyTab.Wait(5 * hour));
        Assert.StartsWith("2.0 kg", EnergyTab.Keeping(Hot with { Keeping = 2 * VehicleFuel.SecondsPerHour / hour }), StringComparison.Ordinal);
    }

    [Fact]
    public void PluggedInItTellsWhereWhatItGetsAndWhenItIsFull()
    {
        var page = EnergyTab.Of(Electric(new ChargeView(true, null, "Heng") { Asked = 60, Got = 45, SecondsLeft = 80 }));
        Assert.Equal([("Plugged in", "Heng"), ("Electricity", "45 of 60"), ("Full in", "1:20")], page.Rows.TakeLast(3));
        Assert.Null(page.Note);
    }

    [Fact]
    public void WhyNothingGoesIntoItsBatteriesIsTold()
    {
        static string? Note(ChargeView plug) => EnergyTab.Of(Electric(plug)).Note;
        Assert.Equal("It moves.", Note(new(false, "It moves.", "Heng")));
        Assert.Contains("Heng", Note(Unplugged));

        var plugged = new ChargeView(true, null, "Heng") { Asked = 60 };
        Assert.Null(Note(plugged));
        string?[] reasons =
        [
            Note(plugged with { Asked = 0, Got = 0, SecondsLeft = 0 }), Note(plugged with { Got = 0 }), Note(plugged with { Got = 0, OwnBatteries = 50 }), Note(plugged with { Got = 5 }),
        ];
        Assert.All(reasons, Assert.NotNull);
        Assert.Equal(reasons.Length, reasons.Distinct().Count());
        Assert.Contains(("Full in", "-"), EnergyTab.Of(Electric(plugged with { Got = 0 })).Rows);
    }

    /// <summary>
    /// The steam car with so many water tanks and bunkers and with a transport tank of fuel, or not.
    /// </summary>
    static VehicleSnapshot Stocked(int tanks, int bunkers, bool transport)
    {
        static SlotDefinition Store(string id, ComponentDefinition stock) => new(id) { Name = id, Kind = stock.Kind, Width = 2, Height = 2, Stock = stock };
        var d = (TestDrives.SteamCar with
        {
            Slots = [.. Enumerable.Range(0, tanks).Select(i => Store("w" + i, TestDrives.WaterTank)), .. Enumerable.Range(0, bunkers).Select(i => Store("c" + i, TestDrives.Bunker))],
            FuelCargoCapacity = transport ? 500 : 0,
        }).Stocked;
        var tap = new FuelTap(true, false, true);
        List<TankView> views = [.. d.FuelSlots.Select((s, i) => new TankView(i, FuelTanks.PoolOf(s), s.Capacity, s.Capacity / 2, tap))];
        if (transport) views.Add(new(FuelTank.OwnCargo, FuelPool.Cargo, 500, 100, tap));
        return Steam() with { Definition = d, Tanks = [.. views] };
    }

    [Theory, InlineData(1, 1), InlineData(4, 1), InlineData(1, 9), InlineData(20, 20)]
    public void ThePageHoldsItsRowsAndCountsTheStoresItHasNoRoomFor(int tanks, int bunkers)
    {
        foreach (bool transport in new[] { false, true })
        {
            var v = Stocked(tanks, bunkers, transport);
            var page = EnergyTab.Of(v);
            string[] shown = [.. page.Switches.Values.Select(s => s.Slot)];
            int more = page.Rows.Where(row => row.Name.Length == 0 && row.Value.EndsWith(" more", StringComparison.Ordinal)).Sum(row => int.Parse(row.Value.Split(' ')[0]));
            Assert.Equal(tanks + bunkers, shown.Length + more);
            Assert.Contains("w0", shown);
            Assert.Contains("c0", shown);
            Assert.True(page.Rows.Count <= VehicleWindowLayout.Rows);

            VehicleTabsTests.StaysInItsPageAndApart(WindowScene.Draw(v, VehicleTab.Fuel).Bindings, VehicleWindowLayout.FiguresPage);
        }
    }

    [Fact]
    public void AnElectricVehiclesPageHoldsItsRows()
    {
        foreach (var plug in new[] { Unplugged, new ChargeView(true, null, "Heng") { Asked = 60, Got = 0, OwnBatteries = 40 } })
            VehicleTabsTests.StaysInItsPageAndApart(WindowScene.Draw(Electric(plug), VehicleTab.Fuel).Bindings, VehicleWindowLayout.FiguresPage);
    }
}
