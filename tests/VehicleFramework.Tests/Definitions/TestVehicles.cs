using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// Small valid definitions for the tests to start from.
/// </summary>
static class TestVehicles
{
    public static SeatDefinition Driver() => new(new Vector3(-4, 0, 6)) { Driver = true };

    public static SeatDefinition Passenger(string name = "") => new(new Vector3(4, 0, 6)) { Name = name };

    static WheelDefinition Wheel(float x, float z, bool driven) => new(new Vector3(x, -2, z), 3) { Driven = driven };

    static IReadOnlyList<WheelDefinition> Wheels() =>
        [Wheel(-9, 12, false), Wheel(9, 12, false), Wheel(-9, -12, true), Wheel(9, -12, true)];

    public static VehicleDefinition Car() => new("test-car")
    {
        Name = "Test car",
        Mass = 1200,
        Health = 1000,
        Power = VehiclePower.Engine(60000),
        Seats = [Driver(), Passenger()],
        Wheels = Wheels(),
    };

    public static VehicleDefinition Boat() => new("test-boat")
    {
        Medium = VehicleMedium.Water,
        Mass = 3000,
        Size = new Vector3(20, 8, 60),
        Power = VehiclePower.Engine(80000),
        TopSpeed = 200,
        Seats = [Driver()],
        Hull = new WaterHull(),
    };

    public static VehicleDefinition Helicopter() => new("test-heli")
    {
        Medium = VehicleMedium.Air,
        Mass = 1500,
        Power = VehiclePower.Engine(400000),
        Seats = [Driver(), Passenger()],
        Wheels = Wheels(),
        Flight = new FlightDefinition(),
    };

    /// <summary>
    /// A component of <paramref name="kind"/>, 2 by 2 cells.
    /// </summary>
    public static ComponentDefinition Component(string id, string kind, float weight = 0, Func<VehicleDefinition, VehicleDefinition>? apply = null) =>
        new(id) { Name = id, Kind = kind, Width = 2, Height = 2, Weight = weight, Apply = apply };

    /// <summary>
    /// A slot for <see cref="Component"/>s of <paramref name="kind"/>.
    /// </summary>
    public static SlotDefinition Slot(string id, string kind, ComponentDefinition? stock = null, bool required = false) =>
        new(id) { Name = id, Kind = kind, Width = 2, Height = 2, Stock = stock, Required = required };
}
