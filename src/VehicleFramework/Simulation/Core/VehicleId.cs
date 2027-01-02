namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle in the world: a running number of the world, 0 for none. Saved with it and never given again, so what a mod saves about a
/// vehicle goes by it.
/// </summary>
public readonly record struct VehicleId(int Value)
{
    /// <summary>
    /// No vehicle.
    /// </summary>
    public static readonly VehicleId None = default;

    /// <summary>
    /// Whether this is no vehicle.
    /// </summary>
    public bool IsNone => Value == 0;
}
