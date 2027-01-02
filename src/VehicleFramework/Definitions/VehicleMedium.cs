namespace VehicleFramework.Vehicles;

/// <summary>
/// Where a vehicle moves: on the ground, on water or through the air.
/// </summary>
public enum VehicleMedium : byte
{
    /// <summary>
    /// On wheels over the ground and the buildings' floors.
    /// </summary>
    Ground,

    /// <summary>
    /// Afloat on its <see cref="VehicleDefinition.Hull"/>, never on land.
    /// </summary>
    Water,

    /// <summary>
    /// Through the air on its <see cref="VehicleDefinition.Flight"/>'s rotor, standing on its wheels when it is down.
    /// </summary>
    Air,
}
