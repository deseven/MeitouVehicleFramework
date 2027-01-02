using System.Numerics;
using Meitou.Simulation.Ragdolls;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The foliage's collision in two parts: what the game itself gives a collision, which stops every vehicle, and the trees, boulders and ruins it gives none
/// (<see cref="FoliageCollision"/>), which a vehicle may go through (<see cref="VehicleDefinition.TreeCollisions"/>). The engine hands both as one, and the
/// first alone to its bolts.
/// </summary>
internal static class FoliageFaces
{
    struct Taker(List<Vector3> into) : ITriangleVisitor
    {
        public readonly void Visit(ReadOnlySpan<Vector3> run) => into.AddRange(run);
    }

    /// <summary>
    /// <see cref="IRagdollEnvironment.Foliage"/>, with its trees or without.
    /// </summary>
    public static bool Foliage(this IRagdollEnvironment world, Vector3 min, Vector3 max, List<Vector3> triangles, bool trees)
    {
        if (trees) return world.Foliage(min, max, triangles);

        var taker = new Taker(triangles);
        return world.VisitFoliage(min, max, ref taker);
    }

    /// <summary>
    /// What <see cref="Foliage"/> leaves out without the trees.
    /// </summary>
    public static bool Trees(this IRagdollEnvironment world, Vector3 min, Vector3 max, List<Vector3> triangles)
    {
        List<Vector3> all = [], rest = [];
        if (!world.Foliage(min, max, rest, trees: false) || !world.Foliage(min, max, all)) return false;

        var others = new HashSet<(Vector3, Vector3, Vector3)>();
        for (int i = 0; i + 2 < rest.Count; i += 3) others.Add((rest[i], rest[i + 1], rest[i + 2]));
        for (int i = 0; i + 2 < all.Count; i += 3)
            if (!others.Contains((all[i], all[i + 1], all[i + 2]))) triangles.AddRange([all[i], all[i + 1], all[i + 2]]);

        return true;
    }
}
