using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A mod's listener that throws whatever it is told.
/// </summary>
sealed class ThrowingListener : IVehicleListener
{
    public void Spawned(World world, VehicleSystem vehicles, VehicleId vehicle) => throw new InvalidOperationException("a broken mod");
    public void Damaged(World world, VehicleSystem vehicles, VehicleId vehicle, float damage) => throw new InvalidOperationException("a broken mod");
    public void Broke(World world, VehicleSystem vehicles, VehicleId vehicle) => throw new InvalidOperationException("a broken mod");
    public void Destroyed(World world, VehicleSystem vehicles, VehicleId vehicle) => throw new InvalidOperationException("a broken mod");
}
