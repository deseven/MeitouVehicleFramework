using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How a wheel fares on one ground type: the share of its load that rolling costs, and the share of its load its tyre can push or hold with.
/// </summary>
public readonly record struct GroundGrip(float Rolling, float Grip);

/// <summary>
/// How each ground type slows and holds a vehicle's wheels (README.md "Ground"). The original has no vehicles and its ground types only pick the
/// footstep sounds, so these numbers are Meitou's (engine choice): rolling resistance and tyre grip of road tyres on each surface.
/// </summary>
public sealed class GroundResponse
{
    /// <summary>
    /// The values by ground type (index = <see cref="GroundType"/>).
    /// </summary>
    readonly GroundGrip[] _byType;

    /// <summary>
    /// A table from one value per ground type, in <see cref="GroundType"/> order (Sand .. Dirt).
    /// </summary>
    public GroundResponse(IReadOnlyList<GroundGrip> byType)
    {
        ArgumentNullException.ThrowIfNull(byType);
        if (byType.Count != Count) throw new ArgumentException($"A ground response needs {Count} values, one per ground type.", nameof(byType));
        _byType = [.. byType];
    }

    /// <summary>
    /// The number of ground types.
    /// </summary>
    public const int Count = 9;

    /// <summary>
    /// Road tyres: soft sand costs the most, concrete and metal floors roll freely. The original's Mud and Snow are mostly dry ground: its biomes
    /// type cracked mud flats, tar flats and gritty mud rock as Mud and ash as Snow (README.md "Ground"), so they hold as hard earth and ash.
    /// </summary>
    public static GroundResponse Default { get; } = new(
    [
        new(0.16f, 0.58f),   // Sand (a little firmer than soft sand's 0.20 and 0.55: a stock car climbs about 22 degrees of dune, not 19)
        new(0.06f, 0.75f),   // Grass
        new(0.015f, 1.0f),   // Concrete
        new(0.02f, 0.85f),   // Wood
        new(0.015f, 0.8f),   // Metal
        new(0.15f, 0.4f),    // Water (shallow: deeper stops the vehicle)
        new(0.08f, 0.65f),   // Mud (dried, cracked)
        new(0.08f, 0.5f),    // Snow (ash)
        new(0.04f, 0.8f),    // Dirt
    ]);

    /// <summary>
    /// The values for <paramref name="type"/> (an unknown type counts as dirt).
    /// </summary>
    public GroundGrip this[GroundType type] => (int)type < Count ? _byType[(int)type] : _byType[(int)GroundType.Dirt];
}
