using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How much room a hull has round it (<see cref="Vehicle.Room"/>): how far its body box moves to either side, ahead, astern and
/// down (counted <see cref="DownShare"/> times: a hull heaves far less than it rolls and pitches its ends) before it meets the ground, a
/// building or another vehicle, within <see cref="Open"/>. Looked at in the tick every <see cref="Every"/> ticks (not saved: a load looks again): a hull takes the
/// sea's waves only as far as it allows (<see cref="HullSea"/>), so it lies calm beside a pier, a shore or another hull.
/// </summary>
public static class HullRoom
{
    /// <summary>
    /// The least room a hull takes the open waves fully in (units), and its share of the hull's length for a longer one.
    /// </summary>
    const float MinOpen = 60, LengthShare = 0.25f;
    /// <summary>
    /// The ticks between two looks of a hull (staggered by its id).
    /// </summary>
    internal const int Every = 8;
    /// <summary>
    /// How many times its room under it counts.
    /// </summary>
    const float DownShare = 3;

    static readonly Vector3[] Ways = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitZ, -Vector3.UnitY];

    /// <summary>
    /// The room a hull of <paramref name="d"/> takes the open waves fully in (units).
    /// </summary>
    public static float Open(VehicleDefinition d) => MathF.Max(MinOpen, LengthShare * d.Size.Z);

    internal static float Of(VehiclePhysics physics, Vehicle v)
    {
        var d = v.Definition;
        float open = Open(d), least = float.PositiveInfinity;
        var pose = new RigidPose(v.Position, v.Rotation);
        foreach (var way in Ways)
        {
            bool down = way.Y < 0;
            float scale = down ? DownShare : 1;
            if (physics.Room(d.Size / 2, pose, down ? way : Vector3.Transform(way, v.Rotation), open / scale, v.Id.Value) is { } room)
                least = MathF.Min(least, room * scale);
        }

        return least;
    }
}
