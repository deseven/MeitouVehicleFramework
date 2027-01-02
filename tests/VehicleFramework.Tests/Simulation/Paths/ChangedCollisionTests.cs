using System.Numerics;
using Meitou.Simulation.Ragdolls;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

/// <summary>
/// A building put up while a plan's worker is still working out the ground there (<see cref="GroundMap.Refresh"/> comes in the middle of its
/// work): what it makes of the ground without the building is not kept as the ground's.
/// </summary>
public class ChangedCollisionTests
{
    const int Cells = (int)(CoarsePaths.Cell / GroundMap.Cell);

    /// <summary>
    /// A host whose collision changes once, as it is asked for a <paramref name="at"/>th time: a wall over everything from then on, not in that
    /// answer yet.
    /// </summary>
    sealed class Host(int at) : IRagdollEnvironment
    {
        int _asked, _generation;

        public Action Changed { get; set; } = () => { };
        public int Generation => _generation;
        public float GroundHeight(float x, float z, float nearY) => 0;
        public bool Foliage(Vector3 min, Vector3 max, List<Vector3> triangles) => true;

        public bool Buildings(Vector3 min, Vector3 max, List<Vector3> triangles)
        {
            if (_generation > 0)
            {
                // Steep faces across every cell asked for.
                for (float x = min.X + GroundMap.Cell / 2; x < max.X; x += GroundMap.Cell)
                    triangles.AddRange([new(x, 0, min.Z), new(x, 0, max.Z), new(x, 1000, max.Z), new(x, 0, min.Z), new(x, 1000, max.Z), new(x, 1000, min.Z)]);
            }
            else if (++_asked == at)
            {
                _generation++;
                Changed();
            }

            return true;
        }
    }

    static GroundMap Map(int at)
    {
        var host = new Host(at);
        var map = new GroundMap(SyntheticWorld.Terrain((_, _) => SyntheticWorld.Land), host);
        host.Changed = map.Refresh;
        return map;
    }

    [Fact]
    public void ABlockWorkedOutFromTheOldCollisionIsNotKept()
    {
        var map = Map(1);
        Assert.NotEqual(GroundMap.Closed, map.CellAt(0, 0).Cost);

        Assert.Equal(GroundMap.Closed, map.CellAt(0, 0).Cost);
    }

    [Fact]
    public void AFarCellCheckedAgainstTheOldCollisionIsNotKept()
    {
        var terrain = SyntheticWorld.Terrain((_, _) => SyntheticWorld.Land);
        var map = Map(3);
        CoarsePaths.Find(new CoarsePaths.Map(terrain), map, new(0, SyntheticWorld.Land, 0), new(3000, SyntheticWorld.Land, 0));

        // Whatever is kept agrees with the ground as it is now.
        Assert.NotEmpty(map.Far);
        Assert.All(map.Far, cell =>
        {
            Assert.Equal(GroundMap.Closed, map.CellAt(cell.Key.X * Cells, cell.Key.Z * Cells).Cost);
            Assert.True(float.IsPositiveInfinity(cell.Value), $"{cell.Key} costs {cell.Value}");
        });
    }
}
