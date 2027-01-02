using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A shell in flight (<see cref="VehicleShells"/>): its number, what it is, where it is and how fast it goes, who launched it (by lasting id:
/// it outlives the tick and goes into the save) and the seconds it has flown. Saved and hashed.
/// </summary>
internal sealed class Shell(int id, ShellDefinition definition)
{
    public int Id { get; } = id;
    public ShellDefinition Definition { get; } = definition;
    public Vector3 Position, Velocity;
    public LastingId Shooter;
    public float Age;
}

/// <summary>
/// A shell as a save keeps it.
/// </summary>
internal readonly record struct SavedShell(int Id, string Definition, Vector3 Position, Vector3 Velocity, LastingId Shooter, float Age);

/// <summary>
/// A shell in flight as the display gets it (<see cref="VehicleViews.Shells"/>): its number, what it is, where it is and its velocity
/// (units a second).
/// </summary>
public sealed record ShellView(int Id, ShellDefinition Definition, Vector3 Position, Vector3 Velocity);

/// <summary>
/// A shell's burst as the display gets it (<see cref="VehicleViews.Bursts"/>, for a second after it): the shell's number, what it was, where
/// and the tick.
/// </summary>
public sealed record BurstView(int Id, ShellDefinition Definition, Vector3 Point, long Tick)
{
    /// <summary>
    /// Whether it burst on the water (at the waves' surface as the simulation read it, or the level where it read none).
    /// </summary>
    public bool Water { get; init; }
}
