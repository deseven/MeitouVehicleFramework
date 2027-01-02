namespace VehicleFramework.Vehicles;

/// <summary>
/// An electric drive (<see cref="VehiclePower.Electric"/>). Its batteries are components (<see cref="ComponentDefinition.Battery"/>).
/// </summary>
public sealed record ElectricDrive
{
    /// <summary>
    /// The share of the battery's energy that reaches the wheels, the screw or the rotors (over 0 and at most 1).
    /// </summary>
    public float Efficiency { get; init; } = 0.87f;

    internal string? Problem() => Efficiency is > 0 and <= 1 ? null : "An electric drive's efficiency must be over 0 and at most 1.";
}
