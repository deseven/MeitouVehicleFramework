using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where in the world a vehicle can be put, one on the ground or afloat.
/// </summary>
internal sealed class VehicleSpots(VehicleSystem vehicles)
{
    /// <summary>
    /// How far round the asked point a water vehicle looks for water deep enough to float in (units).
    /// </summary>
    const float WaterSearch = 2000;

    /// <summary>
    /// The deepest water a ground vehicle is put in (units).
    /// </summary>
    const float SpawnDepth = 10;
    /// <summary>
    /// How far over the water level the walkable height still counts as the water's surface (units).
    /// </summary>
    const float WaterSurfaceSlack = 1;

    /// <summary>
    /// How many rings out a <see cref="SpawnVehicle"/>'s vehicle looks for its spot (<see cref="VehicleRecovery.Spot"/>; 120 m: past the longest
    /// vehicles).
    /// </summary>
    const int SpawnRings = 60;

    /// <summary>
    /// Where a new vehicle's origin goes for <paramref name="at"/>, or null when a water vehicle finds no water (none deep enough for its hull
    /// with its footprint's radius of open water round it and no building over it) or a ground vehicle's ground is the terrain more than
    /// <see cref="SpawnDepth"/> under the water.
    /// </summary>
    internal Vector3? Origin(World world, VehicleDefinition d, Vector3 at)
    {
        if (d.Medium == VehicleMedium.Water)
        {
            float below = d.Size.Y / 2 - (d.Hull ?? new WaterHull()).Draft;
            var environment = vehicles.Environment(world);
            var water = WaterPaths.NearestWater(world.Walkability, environment, at, HullPassage.HoldOf(d, d.Radius), WaterSearch);
            return water is { } w ? w + new Vector3(0, below, 0) : null;
        }

        float ground = world.Walkability.GroundHeight(at.X, at.Z, at.Y);
        // The navmesh's swimmers stand on the water's surface: the vehicle goes on the bed under it, unless something stands over the water.
        float terrain = world.Walkability.TerrainHeight(at.X, at.Z);
        if (ground <= WorldWater.Height + WaterSurfaceSlack && terrain < ground)
        {
            if (WorldWater.Height - terrain > SpawnDepth) return null;

            ground = terrain;
        }

        // One without wheels (a required component missing) lies on its body; a walker stands on its feet.
        return at with { Y = ground + (d.Walker is not null || d.Wheels.Count == 0 ? VehicleFitting.Stance(d) : Rests(d.Wheels[0])) };
    }

    /// <summary>
    /// How a vehicle of <paramref name="d"/> headed <paramref name="yaw"/> is put down with its origin at <paramref name="at"/> (<see cref="Origin"/>): level,
    /// to settle by itself. A trailer is put as the ground lies under its wheels: level on a slope, one lay on its nose with its jack buried, and a light
    /// one with springs for its load jumped and turned over.
    /// </summary>
    internal static (Vector3 Origin, Quaternion Turn) Put(World world, VehicleDefinition d, Vector3 at, float yaw)
    {
        var level = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        if (d.Drawbar is null) return (at, level);

        var ground = new GroundPlane();
        foreach (var wheel in d.Wheels)
        {
            var mount = at + Vector3.Transform(wheel.Mount, level);
            ground.Add(new Vector2(wheel.Mount.X, wheel.Mount.Z), world.Walkability.GroundHeight(mount.X, mount.Z, at.Y) + Rests(wheel) - at.Y);
        }

        var (grade, height, _) = ground.Fit(Vector2.Zero, 0);
        return (at + new Vector3(0, height, 0), BodySpace.Turned(yaw, MathF.Atan(grade.Y), MathF.Atan(grade.X)));
    }

    /// <summary>
    /// How high the origin is over the ground under <paramref name="wheel"/>, which rests at the middle of its travel (units).
    /// </summary>
    static float Rests(WheelDefinition wheel) => wheel.Radius + wheel.Travel * 0.5f - wheel.Mount.Y;

    /// <summary>
    /// Where <paramref name="v"/>'s origin goes on the nearest spot round it that it can stand or float on, clear of every collision and of the
    /// other vehicles; null for none near.
    /// </summary>
    internal Vector3? Free(World world, Vehicle v, float yaw, Quaternion turn)
    {
        var d = v.Definition;
        foreach (var p in VehicleRecovery.Round(v.Position))
        {
            bool water = d.Medium == VehicleMedium.Water;
            if (!water && !VehicleRecovery.Level(world.Walkability, d, p, yaw) || !Apart(d, p, v) || Origin(world, d, p) is not { } origin) continue;

            float ground = water ? origin.Y - d.Size.Y / 2 : world.Walkability.GroundHeight(p.X, p.Z, p.Y);
            if (VehicleRoom.Free(vehicles.Environment(world), d, origin, turn, ground)) return origin;
        }

        return null;
    }

    /// <summary>
    /// Where a <see cref="SpawnVehicle"/>'s vehicle goes: the nearest spot round the asked one where it stands level, on dry walkable ground
    /// and clear of every other vehicle by both bodies' radii (<see cref="VehicleRecovery.Spot"/>); the asked one when none is in reach, or
    /// for a water vehicle, which finds its own water.
    /// </summary>
    internal Vector3 For(World world, SpawnVehicle spawn)
    {
        if (!vehicles.Definitions.TryGetValue(spawn.Definition, out var registered)) return spawn.Position;

        var d = vehicles.Fitted(registered, spawn.Components);
        return VehicleRecovery.Spot(world.Walkability, d, spawn.Position, spawn.Yaw, p => Apart(d, p), SpawnRings) ?? spawn.Position;
    }

    /// <summary>
    /// Whether a vehicle of <paramref name="d"/> at <paramref name="p"/> is clear of every other but <paramref name="self"/>, by both bodies' radii.
    /// </summary>
    bool Apart(VehicleDefinition d, Vector3 p, Vehicle? self = null)
    {
        foreach (var other in vehicles.All)
        {
            float apart = d.Radius + other.Definition.Radius;
            if (other != self && Vector2.DistanceSquared(new(p.X, p.Z), new(other.Position.X, other.Position.Z)) < apart * apart) return false;
        }

        return true;
    }
}
