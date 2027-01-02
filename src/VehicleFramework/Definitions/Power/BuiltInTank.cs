using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// One of the tanks a chassis' own regular fuel is split into (<see cref="VehicleDefinition.BuiltInTanks"/>): its name (the mod's text, shown
/// through <see cref="VehicleDefinition.Text"/>), the litres it holds and where it lies in the vehicle's space.
/// </summary>
public sealed record BuiltInTank(string Name, float Capacity, Vector3 Position);
