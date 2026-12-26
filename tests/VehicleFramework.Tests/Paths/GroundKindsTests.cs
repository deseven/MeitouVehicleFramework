using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation.Ground;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

/// <summary>
/// The planners take the ground (<see cref="GroundKinds"/>) for what a wheel meets at the same place on the same slope: planned by the type of
/// the level ground beside it, a slope of looser ground was one the vehicle started up and couldn't climb.
/// </summary>
public class GroundKindsTests
{
    /// <summary>
    /// Land in strips along Z, each with its type on level ground, its slopes' type and the steepness (1 − the normal's up) those begin at.
    /// </summary>
    sealed class Strips((GroundType Level, GroundType Steep, float From)[] strips) : IGroundTypes
    {
        public const float Wide = 3000;

        public (GroundType Level, GroundType Steep, float From) At(float x) => strips[Math.Clamp((int)MathF.Floor(x / Wide), 0, strips.Length - 1)];

        public GroundType? Terrain(float x, float z) => At(x).Level;

        public GroundType? Terrain(float x, float z, float steepness) => steepness >= At(x).From ? At(x).Steep : At(x).Level;

        public GroundType? Building(Vector3 point, bool inside) => null;
    }

    static float Steepness(float slope) => 1 - 1 / MathF.Sqrt(1 + slope * slope);

    [Fact]
    public void APlanTakesASlopeForTheGroundAWheelMeetsOnIt()
    {
        var types = new Strips(
        [
            (GroundType.Sand, GroundType.Dirt, 0.015f), (GroundType.Dirt, GroundType.Snow, 0.2f), (GroundType.Mud, GroundType.Mud, 0.1f),
            (GroundType.Water, GroundType.Mud, -0.08f), (GroundType.Grass, GroundType.Dirt, 0.6f),
        ]);
        var kinds = new GroundKinds(types);

        for (float x = Strips.Wide / 2; x < 5 * Strips.Wide; x += Strips.Wide)
        {
            for (float slope = 0; slope < 4; slope += 0.02f)
            {
                // So near the change the planners' steps may put it on either side.
                if (MathF.Abs(Steepness(slope) - types.At(x).From) < 0.006f) continue;

                Assert.Equal(types.Terrain(x, 700, Steepness(slope)), kinds.At(x, 700, slope));
            }
        }
    }

    [Fact]
    public void AshIsOneKindAndGravelSlopesOfItsTypeAreNone()
    {
        // The Ashlands (their floor of one type, their slopes of the other), Artery (only its slopes of the floor's type), a layer of that type
        // whatever its slope.
        var ground = new AshGround(new Strips(
        [
            (GroundType.Ash, GroundType.Snow, 0.1f), (GroundType.Dirt, GroundType.Ash, 0.1f), (GroundType.Ash, GroundType.Ash, 0.1f),
        ]));
        GroundType? At(int strip, float steepness) => ground.Terrain((strip + 0.5f) * Strips.Wide, 0, steepness);

        Assert.Equal([GroundType.Snow, GroundType.Snow], [At(0, 0), At(0, 0.3f)]);
        Assert.Equal([GroundType.Dirt, GroundType.Dirt], [At(1, 0), At(1, 0.3f)]);
        Assert.Equal([GroundType.Snow, GroundType.Snow], [At(2, 0), At(2, 0.3f)]);
        Assert.Equal(GroundType.Snow, ground.Terrain(0, 0));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(0.7071f, 0.7071f)]
    [InlineData(-0.6f, 0.8f)]
    public void ACellIsOfItsSlopesTypeWhicheverWayItRises(float alongX, float alongZ)
    {
        const float From = 0.25f;
        GroundType Type(float slope)
        {
            var terrain = SyntheticWorld.Terrain((x, z) => SyntheticWorld.Land + 1000 + slope * (x * alongX + z * alongZ));
            var map = new GroundMap(terrain, null, new GroundKinds(new Strips([(GroundType.Sand, GroundType.Dirt, Steepness(From))])));
            return (GroundType)map.CellAt(0, 0).Type;
        }

        Assert.Equal(GroundType.Sand, Type(0));
        Assert.Equal(GroundType.Sand, Type(From - 0.04f));
        Assert.Equal(GroundType.Dirt, Type(From + 0.04f));
    }
}
