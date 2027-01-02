using System.Numerics;
using System.Reflection;
using Meitou.Data.World;
using Meitou.Simulation.Navigation;
using Meitou.Simulation.Ragdolls;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

/// <summary>
/// The collision a plan's workers read (<see cref="CollisionPatches"/>) from a host that keeps only so much of it.
/// </summary>
public class CollisionPatchesTests
{
    /// <summary>
    /// What the engine keeps besides the loaded zones' (<see cref="RagdollGeometry"/>): gathers, a zone's collision of one kind each.
    /// </summary>
    static int Kept => (int)(typeof(RagdollGeometry).GetField("MaxZones", BindingFlags.NonPublic | BindingFlags.Static)?.GetRawConstantValue()
        ?? throw new InvalidOperationException("the engine keeps its gathers another way: look at what CollisionPatches asks for at once"));

    /// <summary>
    /// The host as the engine's is: a gather is not there at its first ask, and it is wanted from then until an answer that has it is whole.
    /// </summary>
    sealed class Host : IRagdollEnvironment
    {
        const float Reach = 600;
        readonly HashSet<(ZoneCoordinate Zone, string Kind)> _made = [], _wanted = [];

        public int Most { get; private set; }

        public float GroundHeight(float x, float z, float nearY) => 0;

        public bool Buildings(Vector3 min, Vector3 max, List<Vector3> triangles) => Whole(min, max, "buildings");

        public bool Foliage(Vector3 min, Vector3 max, List<Vector3> triangles) => Whole(min, max, "foliage", "cutters' posts");

        bool Whole(Vector3 min, Vector3 max, params string[] kinds)
        {
            var first = WorldLayout.ZoneOf(min.X - Reach, min.Z - Reach);
            var last = WorldLayout.ZoneOf(max.X + Reach, max.Z + Reach);
            var asked = new List<(ZoneCoordinate, string)>();
            for (int y = first.Y; y <= last.Y; y++)
                for (int x = first.X; x <= last.X; x++) asked.AddRange(kinds.Select(kind => (new ZoneCoordinate(x, y), kind)));

            _wanted.UnionWith(asked);
            Most = Math.Max(Most, _wanted.Count);
            bool whole = asked.All(_made.Contains);
            _made.UnionWith(asked);
            if (whole) _wanted.ExceptWith(asked);

            return whole;
        }
    }

    /// <summary>
    /// Wanting more at once than the host keeps, the workers had it read the same zones over and over: a plan of seconds took minutes.
    /// </summary>
    [Fact]
    public void TheWorkersNeverWantMoreAtOnceThanTheHostKeeps()
    {
        // A patch on the corner of four zones.
        const int Corner = (int)(WorldLayout.ZoneSize / (16 * GroundMap.Cell));
        var host = new Host();

        Assert.True(new CollisionPatches(host).Block(Corner, Corner, [], out _));
        Assert.InRange(host.Most * CollisionPatches.Askers, 1, Kept);
    }

    /// <summary>
    /// What stands past a block's edge costs a walker's feet in it (<see cref="WalkerFooting.Wide"/>), past the edge of a patch of them too.
    /// </summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(16, 1)]
    [InlineData(16, -1)]
    public void ABlockHasWhatStandsWithinTheRoundOfItToo(int edge, int side)
    {
        const float Edge = 16 * GroundMap.Cell;
        var stones = new Simulation.TerrainEnvironment(new Simulation.FlatGround(0));
        var at = new Vector3(edge * Edge + 15 * side, 0, Edge / 2);
        stones.Grow([at, at + new Vector3(5 * side, 5, 0), at + new Vector3(5 * side, 0, 5)]);
        var (its, beside) = side > 0 ? (edge, edge - 1) : (edge - 1, edge);
        bool Has(float round, int block)
        {
            var triangles = new List<Vector3>();
            return new CollisionPatches(stones, round).Block(block, 0, triangles, out _) && triangles.Count > 0;
        }

        Assert.True(Has(0, its));
        Assert.False(Has(0, beside));
        Assert.True(Has(20, beside));
        Assert.False(Has(10, beside));
    }
}
