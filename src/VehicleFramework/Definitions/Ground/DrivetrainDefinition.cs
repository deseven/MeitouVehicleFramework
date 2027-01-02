namespace VehicleFramework.Vehicles;

/// <summary>
/// A ground vehicle's drive axles, drawn only: from the centreline (x 0, <see cref="Height"/>, the wheel's z) to each
/// wheel's centre, following the wheel's drop (none to a wheel without a mesh or a track unit of its own); each is <see cref="Mesh"/> stretched between its ends. The shaft and the differentials they
/// start from are the mod's own body meshes.
/// </summary>
/// <param name="Mesh">A rod of radius 1 along z from 0 to 1.</param>
public sealed record DrivetrainDefinition(string Mesh)
{
    /// <summary>
    /// The axles' inner ends' height in the vehicle's space (null: the body box's bottom).
    /// </summary>
    public float? Height { get; init; }
    /// <summary>
    /// The rods' radius (units).
    /// </summary>
    public float Radius { get; init; } = 0.25f;
}
