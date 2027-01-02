namespace VehicleFramework.Display;

/// <summary>
/// What a <see cref="Rope"/> hangs in: gravity (units/s², down), the water's surface and the floor under a point (null: none), and how its
/// motion is damped in the air and in the water (a share of its speed lost a second), how much of its weight it keeps in the water (its
/// buoyancy taken off) and how much of its speed along the floor a node lying on it keeps each step.
/// </summary>
readonly record struct RopeMedium(float Gravity, Func<float, float, float>? Surface, Func<float, float, float>? Floor)
{
    public float AirDamping { get; init; } = 0.3f;
    public float WaterDamping { get; init; } = 2.5f;
    public float WaterWeight { get; init; } = 0.87f;
    public float FloorSlide { get; init; } = 0.6f;
    /// <summary>
    /// The solids it is kept out of this step (a hull it hangs from), where they are now.
    /// </summary>
    public IReadOnlyList<RopeObstacle>? Obstacles { get; init; }
}
