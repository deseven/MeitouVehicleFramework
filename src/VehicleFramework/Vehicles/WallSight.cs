using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation.Ragdolls;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Whether a wall stands at a point, for the menu that offers to dock there: the buildings' collision about it
/// (<see cref="IRagdollEnvironment.VisitBuildings"/>) rises as high over the terrain as a face the docking looks for
/// (<see cref="DockPlan.LeastRise"/>). It reads the engine's gathered collision and the terrain, never the vehicles' physics scene, so any
/// thread may ask while the simulation runs. Collision still being read counts as none.
/// </summary>
internal sealed class WallSight(IRagdollEnvironment environment, FullTerrain terrain)
{
    /// <summary>
    /// How far to each side of the point a wall is looked for, and the step between the places looked at (units). A click on a wall's face gives
    /// a point at its foot a little before it, one on its top may lie anywhere on the walkway.
    /// </summary>
    const float Reach = 12, Step = 3;

    /// <summary>
    /// Whether a wall stands within <see cref="Reach"/> of <paramref name="point"/>.
    /// </summary>
    public bool At(Vector3 point)
    {
        var heights = new Heights(point);
        environment.VisitBuildings(point - new Vector3(Reach, 0, Reach), point + new Vector3(Reach, 0, Reach), false, ref heights);
        if (heights.Highest == float.NegativeInfinity) return false;

        return heights.Highest - Lowest(point) >= DockPlan.LeastRise;
    }

    /// <summary>
    /// The lowest terrain about the point: that behind a wall may lie as high as its top.
    /// </summary>
    float Lowest(Vector3 point)
    {
        float lowest = float.PositiveInfinity;
        for (float x = -Reach; x <= Reach; x += Step)
            for (float z = -Reach; z <= Reach; z += Step)
                lowest = MathF.Min(lowest, terrain.HeightAt(point.X + x, point.Z + z));

        return lowest;
    }

    /// <summary>
    /// The highest place of the triangles handed to it straight over or under one of the places about the point.
    /// </summary>
    struct Heights(Vector3 point) : ITriangleVisitor
    {
        /// <summary>
        /// The height found (negative infinity: nothing there).
        /// </summary>
        public float Highest = float.NegativeInfinity;

        public void Visit(ReadOnlySpan<Vector3> run)
        {
            for (int i = 0; i + 2 < run.Length; i += 3) Look(run[i] - point, run[i + 1] - point, run[i + 2] - point);
        }

        /// <summary>
        /// Looks at one triangle, its corners from the point.
        /// </summary>
        void Look(Vector3 a, Vector3 b, Vector3 c)
        {
            var low = Vector3.Min(a, Vector3.Min(b, c));
            var high = Vector3.Max(a, Vector3.Max(b, c));
            if (low.X > Reach || high.X < -Reach || low.Z > Reach || high.Z < -Reach || high.Y + point.Y <= Highest) return;

            for (float x = -Reach; x <= Reach; x += Step)
                for (float z = -Reach; z <= Reach; z += Step)
                    if (HeightAt(a, b, c, x, z) is { } y) Highest = MathF.Max(Highest, y + point.Y);
        }

        /// <summary>
        /// The triangle's height at a place; null beside it, and for an upright one.
        /// </summary>
        static float? HeightAt(Vector3 a, Vector3 b, Vector3 c, float x, float z)
        {
            float area = (b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z);
            if (MathF.Abs(area) < 1e-6f) return null;

            float u = ((x - a.X) * (c.Z - a.Z) - (c.X - a.X) * (z - a.Z)) / area;
            float v = ((b.X - a.X) * (z - a.Z) - (x - a.X) * (b.Z - a.Z)) / area;
            return u >= 0 && v >= 0 && u + v <= 1 ? a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y) : null;
        }
    }
}
