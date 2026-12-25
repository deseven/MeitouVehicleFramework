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

    public float GroundHeight(float x, float z) => MathF.Max(Terrain(x, z), WorldWater.Height);

    /// <summary>
    /// The floors over the terrain characters walk on, by x and z (a wall's top; null: none there): those over a point's head are not its ground.
    /// </summary>
    public Func<float, float, float?>? Floors { get; set; }

    public float GroundHeight(float x, float z, float nearY) => Floors?.Invoke(x, z) is { } floor && floor <= nearY + StandRise ? floor : GroundHeight(x, z);

    /// <summary>
    /// How far over a point a floor still is its ground (units), as the engine's walkability has it.
    /// </summary>
    const float StandRise = 12;

    public float TerrainHeight(float x, float z) => Terrain(x, z);

    public bool IsWalkable(float x, float z) => Terrain(x, z) > WorldWater.Height;

    public PathResult FindPath(Vector3 start, Vector3 end) =>
        IsWalkable(start.X, start.Z) && IsWalkable(end.X, end.Z)
            ? new PathResult([start with { Y = GroundHeight(start.X, start.Z) }, end with { Y = GroundHeight(end.X, end.Z) }])
            : PathResult.NotFound;
}
