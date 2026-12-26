using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation.Ground;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The ground types the vehicles read: the engine's, with its two kinds of ash as one. In the game's data the Ashlands' slopes are
/// <see cref="GroundType.Snow"/> and their floor is <see cref="GroundType.Ash"/>; every table here that has a value for each type, a mod's
/// <see cref="GroundResponse"/> too, has one for both. The data gives the second type to a few layers of other biomes as well, which count as ash
/// too, except where only the slopes have it: those are Artery's, river gravel by their picture, which another biome types as dirt. Taken for ash
/// they stopped rear-driven trucks that climb them.
/// </summary>
internal sealed class AshGround(IGroundTypes engine) : IGroundTypes
{
    public GroundType? Terrain(float x, float z) => AsOne(engine.Terrain(x, z));

    public GroundType? Terrain(float x, float z, float steepness)
    {
        var type = engine.Terrain(x, z, steepness);
        return type is GroundType.Ash && engine.Terrain(x, z) is not GroundType.Ash ? GroundType.Dirt : AsOne(type);
    }

    public GroundType? Building(Vector3 point, bool inside) => engine.Building(point, inside);

    static GroundType? AsOne(GroundType? type) => type is GroundType.Ash ? GroundType.Snow : type;
}
