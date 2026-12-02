using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Setting a flipped vehicle back on its wheels (README.md "Recover"): a vehicle without a deck lying more than 60° off upright is put down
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
    /// <summary>
    /// How many rings round the vehicle are searched.
    /// </summary>
    const int Rings = 15;
    /// <summary>
    /// The most the ground under the footprint's corners may differ in height, as a share of the body's length (about 8°).
    /// </summary>
    const float LevelShare = 0.15f;

    /// <summary>
    /// Whether a vehicle may be recovered: it has no deck and lies flipped.
    /// </summary>
    public static bool Recoverable(VehicleDefinition d, Quaternion rotation) =>
        d.Deck is null && Vector3.Transform(Vector3.UnitY, rotation).Y < UprightLeast;

    /// <summary>
    /// The facing a flipped vehicle keeps: the yaw of its forward direction, or of its up direction when its nose points straight up or down.
    /// </summary>
    public static float Heading(Quaternion rotation)
    {
        var forward = Vector3.Transform(Vector3.UnitZ, rotation);
        if (forward.X * forward.X + forward.Z * forward.Z < 0.01f) forward = Vector3.Transform(Vector3.UnitY, rotation);

        return MathF.Atan2(forward.X, forward.Z);
    }

    /// <summary>
    /// The nearest spot round <paramref name="at"/> (X, Z) where a ground vehicle of <paramref name="d"/> facing <paramref name="yaw"/> stands level:
    /// walkable, above the water and its footprint's corners within <see cref="LevelShare"/> of its length of each other; null for none in reach.
    /// A water vehicle's spot is where it is.
    /// </summary>
    public static Vector3? Spot(IWalkability walk, VehicleDefinition d, Vector3 at, float yaw)
    {
        if (d.Medium == VehicleMedium.Water) return at;

        for (int ring = 0; ring <= Rings; ring++)
        {
            int count = ring == 0 ? 1 : Math.Min(8 * ring, 32);
            for (int k = 0; k < count; k++)
            {
                float angle = MathF.Tau * k / count;
                var p = at + new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) * (ring * RingStep);
                if (Level(walk, d, p, yaw)) return p;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether the ground at <paramref name="p"/> takes the vehicle: walkable, dry, and level enough under its footprint's corners.
    /// </summary>
    static bool Level(IWalkability walk, VehicleDefinition d, Vector3 p, float yaw)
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

        return high - low <= LevelShare * d.Size.Z;
    }
}
