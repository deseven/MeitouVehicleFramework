using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A flat world for the simulation tests: the terrain at <paramref name="terrain"/> everywhere, or a basin of open water inside
/// <see cref="LakeRadius"/> of <see cref="LakeCentre"/> with its bed at <paramref name="lakeBed"/>. Over the water the walkable height is the
/// water's surface and the bed is the terrain, as the engine's walkability has it.
/// </summary>
sealed class FlatGround(float terrain, float? lakeBed = null) : IWalkability
{
    public static readonly Vector2 LakeCentre = new(5000, 0);
    public const float LakeRadius = 1500;

    public float Terrain(float x, float z) =>
        lakeBed is { } bed && Vector2.Distance(new(x, z), LakeCentre) < LakeRadius ? bed : terrain;

    public float GroundHeight(float x, float z) => MathF.Max(Terrain(x, z), WorldWater.Height);

    /// <summary>
    /// Surfaces stacked over the ground, as the navmesh has an open deck's levels (null: the ground alone): given x, z and the height asked near,
    /// the height of the surface there nearest it, or null for none.
    /// </summary>
    public Func<float, float, float, float?>? Stacked { get; set; }

    public float GroundHeight(float x, float z, float nearY) => Stacked?.Invoke(x, z, nearY) ?? GroundHeight(x, z);

    public float TerrainHeight(float x, float z) => Terrain(x, z);

    public bool IsWalkable(float x, float z) => Terrain(x, z) > WorldWater.Height;

    public PathResult FindPath(Vector3 start, Vector3 end) =>
        IsWalkable(start.X, start.Z) && IsWalkable(end.X, end.Z)
            ? new PathResult([start with { Y = GroundHeight(start.X, start.Z) }, end with { Y = GroundHeight(end.X, end.Z) }])
            : PathResult.NotFound;
}
