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

    public static AttachmentDefinition Attachment(string id, float mass, params SeatDefinition[] seats) =>
        new(id) { Name = id, Mass = mass, Seats = seats };

    public static VehicleOption Option(string id, Func<VehicleDefinition, VehicleDefinition>? apply = null) =>
        new(id) { Name = id, Apply = apply };

    public static OptionSlot Slot(string id, params VehicleOption[] choices) => new(id) { Name = id, Choices = choices };
}
