using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Setting a flipped vehicle back on its wheels: a vehicle without a deck lying more than 60° off upright is put down
/// again, upright and facing its heading, on the nearest spot round it that is walkable, dry and level enough under its footprint.
/// </summary>
internal static class VehicleRecovery
{
    /// <summary>
    /// The least up of a vehicle's up direction that is not flipped (cos 60°).
    /// </summary>
    public const float UprightLeast = 0.5f;
    /// <summary>
    /// The rings of the search for a spot: their spacing (units) and count (to 300 units out).
    /// </summary>
    const float RingStep = 20;
    const int Rings = 15;
    const int PointsPerRing = 8, MaxRingPoints = 32;
    /// <summary>
    /// The squared horizontal length of the nose's direction under which the nose counts as pointing straight up or down.
    /// </summary>
    const float StraightUpSquared = 0.01f;
    /// <summary>
    /// The most the ground under the footprint's corners may differ in height, as a share of the body's length (about 8°).
    /// </summary>
    const float LevelShare = 0.15f;

    /// <summary>
    /// The tilt past which a vehicle may be recovered (degrees off upright; upside down counts): a ground or water vehicle's, and an air
    /// vehicle's standing on the ground, which tips over sooner.
    /// </summary>
    public const float GroundTilt = 30, AirTilt = 20;

    /// <summary>
    /// Whether <paramref name="rotation"/> leans more than <paramref name="degrees"/> off upright.
    /// </summary>
    public static bool Tilted(Quaternion rotation, float degrees) =>
        Vector3.Transform(Vector3.UnitY, rotation).Y < MathF.Cos(degrees * MathF.PI / 180);

    /// <summary>
    /// The facing a flipped vehicle keeps: the yaw of its forward direction, or of its up direction when its nose points straight up or down.
    /// </summary>
    public static float Heading(Quaternion rotation)
    {
        var forward = Vector3.Transform(Vector3.UnitZ, rotation);
        if (forward.X * forward.X + forward.Z * forward.Z < StraightUpSquared) forward = Vector3.Transform(Vector3.UnitY, rotation);

        return MathF.Atan2(forward.X, forward.Z);
    }

    /// <summary>
    /// The nearest spot round <paramref name="at"/> (X, Z) where a ground vehicle of <paramref name="d"/> facing <paramref name="yaw"/> stands level:
    /// walkable, above the water and its footprint's corners within <see cref="LevelShare"/> of its length of each other; null for none in reach.
    /// A water vehicle's spot is where it is. With <paramref name="free"/>, only a spot it takes (nothing else stands there);
    /// <paramref name="rings"/> is how far out it looks (<see cref="RingStep"/> each).
    /// </summary>
    public static Vector3? Spot(IWalkability walk, VehicleDefinition d, Vector3 at, float yaw, Func<Vector3, bool>? free = null, int rings = Rings)
    {
        if (d.Medium == VehicleMedium.Water) return at;

        for (int ring = 0; ring <= rings; ring++)
        {
            int count = ring == 0 ? 1 : Math.Min(PointsPerRing * ring, MaxRingPoints);
            for (int k = 0; k < count; k++)
            {
                float angle = MathF.Tau * k / count;
                var p = at + new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) * (ring * RingStep);
                if (Level(walk, d, p, yaw) && free?.Invoke(p) != false) return p;
            }
        }

        return null;
    }

    internal static bool Level(IWalkability walk, VehicleDefinition d, Vector3 p, float yaw)
    {
        if (!walk.IsWalkable(p.X, p.Z) || walk.TerrainHeight(p.X, p.Z) < WorldWater.Height) return false;

        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        var half = d.Size / 2;
        float low = float.MaxValue, high = float.MinValue;
        foreach (var (sx, sz) in (ReadOnlySpan<(float, float)>)[(-1, -1), (1, -1), (-1, 1), (1, 1)])
        {
            var corner = p + Vector3.Transform(new Vector3(sx * half.X, 0, sz * half.Z), turn);
            float y = walk.GroundHeight(corner.X, corner.Z);
            (low, high) = (MathF.Min(low, y), MathF.Max(high, y));
        }

        // A walker stands on a slope half as steep as its soles hold: one that fell on a hillside found no spot as level as wheels need.
        return high - low <= (d.Walker is { } walker ? MathF.Tan(walker.AnkleTilt / 2) : LevelShare) * d.Size.Z;
    }
}
