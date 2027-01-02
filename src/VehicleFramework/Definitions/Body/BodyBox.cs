using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A solid box of the body besides its main one (<see cref="VehicleDefinition.Size"/>): a cabin, a bulkhead. Its
/// centre and full size in the vehicle's space (units).
/// </summary>
public sealed record BodyBox(Vector3 Centre, Vector3 Size)
{
    /// <summary>
    /// Whether fallen characters' bodies meet it: false for a box that is no solid thing
    /// to lie on, as the square round a rotor's blades (a thrown rider landed on it and froze there, in the air beside the wreck).
    /// </summary>
    public bool Carries { get; init; } = true;
}
