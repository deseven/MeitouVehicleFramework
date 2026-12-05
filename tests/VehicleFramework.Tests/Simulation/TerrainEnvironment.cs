using System.Numerics;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What the vehicles' physics scene is built from over <paramref name="ground"/>: its terrain (the lake's bed under the water, as the game's
/// ragdoll geometry has it), no buildings.
/// </summary>
sealed class TerrainEnvironment(FlatGround ground) : Meitou.Simulation.Ragdolls.IRagdollEnvironment
{
    public float GroundHeight(float x, float z, float nearY) => ground.Terrain(x, z);

    public bool Buildings(Vector3 min, Vector3 max, List<Vector3> triangles) => true;
}
