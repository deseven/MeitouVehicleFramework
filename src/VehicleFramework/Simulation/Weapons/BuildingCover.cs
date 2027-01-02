using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation.Ragdolls;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What a shell sees of the buildings (<see cref="VehicleShells"/>): their collision as the engine keeps it for its bolts and lines of fire
/// (<see cref="IRagdollEnvironment.VisitBuildings"/>), read where it lies, not the vehicles' physics scene, whose tiles are built only round the
/// vehicles. Only the loaded zones' buildings count (<see cref="World.LoadedZones"/>; all before the population's first look): a zone loads only
/// once its collision is read, so what a shell meets is the world's state there, never what happens to be read already elsewhere. Collision still
/// being read counts as none, as for the engine's flying bolts, for the flight and the shelter alike. A shell meets buildings, never harms them.
/// The simulation's thread only.
/// </summary>
internal sealed class BuildingCover(IRagdollEnvironment environment)
{
    /// <summary>
    /// The length of the pieces a segment is looked at in (units: the engine's 32-unit collision cells).
    /// </summary>
    const float Chunk = 32;
    /// <summary>
    /// How far short of a building a shell bursts (on the side it came from), how high over its point a burst is looked from, and the height of
    /// a character's chest over its feet that it looks at (units).
    /// </summary>
    const float Standoff = 1, Lift = 5;
    public const float Chest = 10;
    /// <summary>
    /// How far back along its last descent a shell's landing is looked at for a building it would meet first (units: over any roof).
    /// </summary>
    const float Overhead = 400;

    /// <summary>
    /// The fraction of <paramref name="seg"/> from <paramref name="from"/> where it first crosses a building, -1 for none.
    /// </summary>
    public float Hit(World world, Vector3 from, Vector3 seg)
    {
        int pieces = Math.Max(1, (int)MathF.Ceiling(seg.Length() / Chunk));
        for (int k = 0; k < pieces; k++)
        {
            float t0 = k / (float)pieces, t1 = (k + 1) / (float)pieces;
            Vector3 a = from + seg * t0, b = from + seg * t1;
            if (!Loaded(world, a) || !Loaded(world, b)) continue;

            var scan = new Scan(from, seg, t0, t1);
            bool ready = environment.VisitBuildings(Vector3.Min(a, b) - Vector3.One, Vector3.Max(a, b) + Vector3.One, false, ref scan);
            if (ready && scan.Best <= t1) return scan.Best;
        }

        return -1;
    }

    /// <summary>
    /// Where a shell flying from <paramref name="from"/> along <paramref name="seg"/> bursts on a building: a little short of the first it
    /// meets; null for none.
    /// </summary>
    public Vector3? Struck(World world, Vector3 from, Vector3 seg)
    {
        float at = Hit(world, from, seg);
        if (at < 0) return null;

        float length = seg.Length();
        return from + seg * (MathF.Max(0, at * length - Standoff) / length);
    }

    /// <summary>
    /// Whether a building stands between a burst at <paramref name="burst"/> and <paramref name="at"/> (a character's chest, a vehicle's nearest
    /// side): what shelters it from the burst.
    /// </summary>
    public bool Shelters(World world, Vector3 burst, Vector3 at)
    {
        var from = burst + new Vector3(0, Lift, 0);
        return Hit(world, from, at - from) >= 0;
    }

    /// <summary>
    /// Where <paramref name="shell"/> launched from <paramref name="from"/> at <paramref name="point"/> would burst: on the building it would
    /// meet first over its last descent, else at the point. A straight look back along the way it comes down, for a launching weapon's choice.
    /// </summary>
    public Vector3 Landing(World world, ShellDefinition shell, Vector3 from, Vector3 point)
    {
        if (shell.Velocity(from, point) is not { } velocity || shell.FlightSeconds(from, point) is not { } seconds) return point;

        var down = velocity - new Vector3(0, shell.Gravity * seconds, 0);
        if (down.LengthSquared() < 1e-6f) return point;

        var top = point - Vector3.Normalize(down) * Overhead;
        return Struck(world, top, point - top) ?? point;
    }

    /// <summary>
    /// Whether <paramref name="p"/> lies in a loaded zone (all are before the population's first look).
    /// </summary>
    static bool Loaded(World world, Vector3 p) => world.LoadedZones is not { } loaded || loaded.Contains(WorldLayout.ZoneOf(p.X, p.Z));

    /// <summary>
    /// One piece's look: the nearest crossing of the whole segment within the piece's span of it, over the runs of triangles the environment
    /// hands it. The crossing is the engine's own test for its lines of fire (<c>SolidHits</c>), which it keeps internal.
    /// </summary>
    struct Scan(Vector3 from, Vector3 seg, float t0, float t1) : ITriangleVisitor
    {
        /// <summary>
        /// The nearest crossing found within the piece (a fraction of the segment); infinity for none yet.
        /// </summary>
        public float Best = float.PositiveInfinity;

        public void Visit(ReadOnlySpan<Vector3> run)
        {
            for (int i = 0; i + 2 < run.Length; i += 3)
                if (Crosses(from, seg, run[i], run[i + 1], run[i + 2], out float t) && t >= t0 && t <= t1 && t < Best) Best = t;
        }
    }

    /// <summary>
    /// Whether the segment crosses the triangle (either side), at fraction <paramref name="t"/> of it (Möller–Trumbore).
    /// </summary>
    static bool Crosses(Vector3 from, Vector3 seg, Vector3 a, Vector3 b, Vector3 c, out float t)
    {
        t = 0;
        var e1 = b - a;
        var e2 = c - a;
        var p = Vector3.Cross(seg, e2);
        float det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-9f) return false;

        float inv = 1 / det;
        var s = from - a;
        float u = Vector3.Dot(s, p) * inv;
        if (u < 0 || u > 1) return false;

        var q = Vector3.Cross(s, e1);
        float v = Vector3.Dot(seg, q) * inv;
        if (v < 0 || u + v > 1) return false;

        t = Vector3.Dot(e2, q) * inv;
        return t is >= 0 and <= 1;
    }
}
