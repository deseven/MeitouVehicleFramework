using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A mod's listener that writes down what it is told, one line an event ("Damaged 1", "Boarded 1 seat 0").
/// </summary>
sealed class RecordingListener : IVehicleListener
{
    public List<string> Events { get; } = [];

    public void Spawned(World world, VehicleSystem vehicles, VehicleId vehicle) => Events.Add($"Spawned {vehicle.Value}");
    public void Removed(World world, VehicleSystem vehicles, VehicleId vehicle) => Events.Add($"Removed {vehicle.Value}");
    public void Boarded(World world, VehicleSystem vehicles, VehicleId vehicle, CharacterId character, int seat) => Events.Add($"Boarded {vehicle.Value} seat {seat}");
    public void Left(World world, VehicleSystem vehicles, VehicleId vehicle, CharacterId character, int seat) => Events.Add($"Left {vehicle.Value} seat {seat}");
    public void Damaged(World world, VehicleSystem vehicles, VehicleId vehicle, float damage) => Events.Add($"Damaged {vehicle.Value}");
    public void Broke(World world, VehicleSystem vehicles, VehicleId vehicle) => Events.Add($"Broke {vehicle.Value}");
    public void Repaired(World world, VehicleSystem vehicles, VehicleId vehicle) => Events.Add($"Repaired {vehicle.Value}");
    public void Destroyed(World world, VehicleSystem vehicles, VehicleId vehicle) => Events.Add($"Destroyed {vehicle.Value}");
    public void Coupled(World world, VehicleSystem vehicles, VehicleId towing, VehicleId towed) => Events.Add($"Coupled {towing.Value} to {towed.Value}");
    public void Uncoupled(World world, VehicleSystem vehicles, VehicleId towing, VehicleId towed) => Events.Add($"Uncoupled {towing.Value} from {towed.Value}");

    public int Count(string kind) => Events.Count(e => e.StartsWith(kind + " ", StringComparison.Ordinal));
}
