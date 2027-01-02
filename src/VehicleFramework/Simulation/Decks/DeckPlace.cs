using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where a deck passenger stands on its vehicle's deck (<see cref="CharacterCold.Aboard"/>, <see cref="VehicleDecks"/>).
/// </summary>
public sealed class DeckPlace(VehicleId vehicle, Vector3 local, float yaw) : CarrierPlace(vehicle.Carrier)
{
    public VehicleId Vehicle { get; } = vehicle;
    /// <summary>
    /// Where it stands in the vehicle's space (its feet, on the deck's height).
    /// </summary>
    public Vector3 Local { get; set; } = local;
    /// <summary>
    /// Where on the deck it walks to (the vehicle's space), or null when it stands.
    /// </summary>
    public Vector3? Goal { get; set; }
    /// <summary>
    /// The vehicle's yaw when it was last carried, so it turns with the vehicle.
    /// </summary>
    public float Yaw { get; set; } = yaw;
    /// <summary>
    /// The world goal of its own walk (a job's, a task's) it walks to over the deck (<see cref="VehicleDecks"/>), or null.
    /// </summary>
    public Vector2? PathGoal { get; set; }
    /// <summary>
    /// The cage on the deck it takes the one it carries to, or goes to lock, by the player's order (<see cref="VehicleDecks"/>), or null. Not saved, as
    /// the order's walk.
    /// </summary>
    public string? Cage { get; set; }
    /// <summary>
    /// The seconds it has worked at locking <see cref="Cage"/> (null: it puts the one it carries in).
    /// </summary>
    public float? LockWork { get; set; }
    /// <summary>
    /// Whether the tilt threw it and it is held at its place until its ragdoll starts (<see cref="VehicleDecks"/>).
    /// </summary>
    public bool Thrown { get; set; }
    /// <summary>
    /// The speed a crash flung it at (kept while it waits for its ragdoll; null: the deck's own speed there, as the tilt throws).
    /// </summary>
    public Vector3? Fling { get; set; }
    /// <summary>
    /// Whether it lies in a bed the vehicle carries: <see cref="Local"/> is where the bed has it, and it takes no step of its own.
    /// </summary>
    public bool Abed { get; set; }
    /// <summary>
    /// The ticks it has stood under the water (<see cref="VehicleRiders.Covered"/>). Not saved, as a passenger's place is not.
    /// </summary>
    public int[] Covered { get; } = [0];
}

/// <summary>
/// Where a building carried on a vehicle's deck stands there (<see cref="Construction.BuildSite.Carried"/>): its
/// place and turn in the vehicle's space.
/// </summary>
public sealed record DeckMount(VehicleId Vehicle, Vector3 Local, Quaternion Turn);
