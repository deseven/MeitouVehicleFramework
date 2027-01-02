using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A blast the display is about to show (<see cref="VehicleFrameworkMod.AddBlastEffect"/>): either a vehicle's explosion (primary or
/// secondary, <see cref="Vehicle"/> set) or a shell's burst (<see cref="Shell"/> set). Its <see cref="Point"/> is where it is drawn: a burst on
/// the water on the drawn surface. Display only, host thread.
/// </summary>
public readonly record struct BlastEffect(
    Vector3 Point,
    float Size,
    int Seed,
    BlastDefinition Blast,
    bool First,
    VehicleSnapshot? Vehicle = null,
    ShellDefinition? Shell = null)
{
    /// <summary>
    /// The height of the drawn water's surface over the blast (the water's level where it is flat).
    /// </summary>
    public float Surface { get; init; } = WorldWater.Height;

    /// <summary>
    /// Whether the blast's point lies below the water surface (the stock particles skip underwater blasts).
    /// </summary>
    public bool Underwater => Point.Y < Surface;
}
