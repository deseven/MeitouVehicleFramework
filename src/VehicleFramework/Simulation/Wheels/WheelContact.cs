using System.Numerics;
using BepuPhysics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where a wheel touches: the point, the ground's normal (facing the body's side), the spring's push, the ground's type, how fast the ground
/// moves there and the other vehicle's body it is (null: a static).
/// </summary>
internal readonly record struct WheelContact(Vector3 Point, Vector3 Normal, float Load, GroundType Ground, Vector3 Moving, BodyHandle? Under);
