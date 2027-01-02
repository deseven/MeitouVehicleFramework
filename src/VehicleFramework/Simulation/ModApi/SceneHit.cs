using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What a ray met first in the scene the vehicles collide with (<see cref="VehicleSystem.Raycast"/>), <paramref name="Distance"/> units on: where,
/// and its surface's direction there, turned to where the ray came from. <paramref name="Vehicle"/>: the vehicle whose body it is
/// (<see cref="VehicleId.None"/>: none's); <paramref name="Building"/>: a building, a rock or a tree, and not the ground.
/// </summary>
public readonly record struct SceneHit(float Distance, Vector3 Point, Vector3 Normal, VehicleId Vehicle, bool Building);
