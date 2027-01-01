using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A flat world for the simulation tests: the terrain at <paramref name="terrain"/> everywhere, or a basin of open water inside
/// <see cref="LakeRadius"/> of <see cref="LakeCentre"/> with its bed at <paramref name="lakeBed"/>. Over the water the walkable height is the
/// water's surface and the bed is the terrain, as the engine's walkability has it. A <paramref name="shape"/> is added to the terrain's height
/// (units by x and z): rolling ground or a slope.
/// </summary>
sealed class FlatGround(float terrain, float? lakeBed = null, Func<float, float, float>? shape = null) : IWalkability
{
    public static readonly Vector2 LakeCentre = new(5000, 0);
    public const float LakeRadius = 1500;

    public float Terrain(float x, float z) =>
        lakeBed is { } bed && Vector2.Distance(new(x, z), LakeCentre) < LakeRadius ? bed : terrain + (shape?.Invoke(x, z) ?? 0);

    /// <summary>
    /// The height of a floor over the ground (a pier's) by x and z, null where there is none: the ground of what stands no lower than it.
    /// </summary>
    public Func<float, float, float?>? Floor { get; set; }

    public float GroundHeight(float x, float z) => MathF.Max(Terrain(x, z), WorldWater.Height);

    public float GroundHeight(float x, float z, float nearY) => Floor?.Invoke(x, z) is { } floor && nearY >= floor ? floor : GroundHeight(x, z);

    public float TerrainHeight(float x, float z) => Terrain(x, z);

    public bool IsWalkable(float x, float z) => Terrain(x, z) > WorldWater.Height;

    public PathResult FindPath(Vector3 start, Vector3 end) =>
        IsWalkable(start.X, start.Z) && IsWalkable(end.X, end.Z)
            ? new PathResult([start with { Y = GroundHeight(start.X, start.Z) }, end with { Y = GroundHeight(end.X, end.Z) }])
            : PathResult.NotFound;
}
