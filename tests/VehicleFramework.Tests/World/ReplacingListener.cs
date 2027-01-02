using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A mod's listener that takes a destroyed vehicle out of the world and puts a new one elsewhere, from inside the call.
/// </summary>
sealed class ReplacingListener : IVehicleListener
{
    public VehicleId Made { get; private set; }
    public bool FoundAtOnce { get; private set; }

    public void Destroyed(World world, VehicleSystem vehicles, VehicleId vehicle)
    {
        vehicles.Remove(world, vehicle);
        Made = vehicles.Spawn(world, TestVehicles.Car, new Vector3(-400, SimWorld.Ground, 0), 0);
        FoundAtOnce = vehicles.Find(Made) is not null;
    }
}
