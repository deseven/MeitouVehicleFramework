using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A hull's screw beside its main one (<see cref="WaterHull.MoreScrews"/>): where it is in the vehicle's space and its diameter (units), and
/// the speed it is pitched for (units per second; null: one matched to any speed, <see cref="WaterHull.ScrewPitch"/>).
/// </summary>
public sealed record ScrewDefinition(Vector3 Position, float Diameter)
{
    public float? Pitch { get; init; }
}
