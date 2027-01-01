using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// What a snapshot made by hand has of a vehicle that runs on steam (<see cref="TestDrives.SteamCar"/>) or on batteries (<see cref="TestDrives.ElectricCar"/>),
/// for the display's tests: it stands, its stores half full, and nothing is known yet of what it uses.
/// </summary>
static class DriveViews
{
    static readonly FuelTap s_used = new(true, false, true);

    public static readonly BoilerView Hot = new(SteamPlant.Working, true, 0, false, 0), Heating = new(100, false, 80, false, 1);

    public static readonly ChargeView Unplugged = new(false, null, "Heng") { Asked = TestDrives.Battery.ChargeRate };

    public static VehicleSnapshot Steam(float water = TestDrives.Water / 2, float carbon = TestDrives.Carbon / 2) =>
        WindowScene.Snapshot(TestDrives.SteamCar.Stocked).OnSteam(Hot, water, carbon);

    public static VehicleSnapshot Electric(ChargeView? plug = null) => WindowScene.Snapshot(TestDrives.ElectricCar.Stocked).OnBatteries(plug ?? Unplugged);

    public static VehicleSnapshot OnSteam(this VehicleSnapshot v, BoilerView boiler, float water = TestDrives.Water / 2, float carbon = TestDrives.Carbon / 2) => v with
    {
        Boiler = boiler, EngineOn = true, Feeds = [new(FuelPool.Water, water, TestDrives.Water), new(FuelPool.Carbon, carbon, TestDrives.Carbon)],
        Tanks = [new(0, FuelPool.Water, TestDrives.Water, water, s_used), new(1, FuelPool.Carbon, TestDrives.Carbon, carbon, s_used)],
    };

    public static VehicleSnapshot OnBatteries(this VehicleSnapshot v, ChargeView plug, float charge = TestDrives.Charge / 2) => v with
    {
        Charging = plug, EngineOn = true, Feeds = [new(FuelPool.Battery, charge, TestDrives.Charge)],
        Tanks = [new(0, FuelPool.Battery, TestDrives.Charge, charge, s_used)],
    };
}
