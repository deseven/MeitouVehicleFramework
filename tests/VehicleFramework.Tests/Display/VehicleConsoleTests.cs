using VehicleFramework.Display;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// Which of a vehicle's stores the console's <c>vehicle fuel</c> sets (<see cref="VehicleConsole.Store"/>).
/// </summary>
public class VehicleConsoleTests
{
    static string Refusal(VehicleSnapshot v, string? named) => Assert.Throws<ArgumentException>(() => VehicleConsole.Store(v, named)).Message;

    [Fact]
    public void AStoreIsNamedByItsKindOrByItsSlot()
    {
        var steam = DriveViews.Steam();
        Assert.Equal((FuelPool.Water, null), VehicleConsole.Store(steam, "water"));
        Assert.Equal((FuelPool.Carbon, null), VehicleConsole.Store(steam, "carbon"));
        // It has two kinds: none is the one meant.
        Assert.Contains("water, carbon", Refusal(steam, null));
        Assert.Contains("battery", Refusal(steam, "battery"));

        var electric = DriveViews.Electric() with
        {
            Definition = (TestDrives.ElectricCar with { Slots = [.. TestDrives.ElectricCar.Slots.Select(s => s.Id == TestDrives.BatterySlot ? s with { Id = "rear" } : s)] }).Stocked,
        };
        Assert.Equal((FuelPool.Battery, null), VehicleConsole.Store(electric, null));
        Assert.Equal("rear", VehicleConsole.Store(electric, "rear").Slot);
    }

    /// <summary>
    /// What it did before there were other stores.
    /// </summary>
    [Fact]
    public void WithoutANameItIsTheFuel()
    {
        var tap = new FuelTap(true, false, true);
        var car = WindowScene.Snapshot(WindowScene.Unarmed) with { Tanks = [new(FuelTank.OwnFuel, FuelPool.Tanks, 60, 30, tap), new(FuelTank.OwnCargo, FuelPool.Cargo, 500, 100, tap)] };
        Assert.Equal((FuelPool.Tanks, null), VehicleConsole.Store(car, null));
        Assert.Equal((FuelPool.Cargo, null), VehicleConsole.Store(car, "transport"));
        Assert.Throws<ArgumentException>(() => VehicleConsole.Store(car with { Tanks = [] }, null));
    }
}
