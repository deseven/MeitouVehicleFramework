using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A snap node on a vehicle's deck: a building whose snap node type it is snaps there in build mode, at its place
/// facing its yaw, and is carried with the deck (a turret: <c>Node Turret</c>, and only there on a vehicle with turret nodes).
/// </summary>
/// <param name="Position">Its place in the vehicle's space, on the deck (units).</param>
/// <param name="Yaw">The way a building on it faces, about the vehicle's up from its forward (radians; positive toward +x).</param>
public sealed record VehicleMount(Vector3 Position, float Yaw)
{
    /// <summary>
    /// The game's snap <c>node type</c> it is (3: <c>Node Turret</c>, what a building with a <c>gun turret</c> snaps to; 5: <c>Node Light Mount</c>).
    /// </summary>
    public int NodeType { get; init; } = 3;
}
