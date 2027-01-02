using System.Numerics;
using Meitou.Simulation.Ragdolls;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Vehicles that stand inside a rock or a tree: loaded or put there, or its collision came back round them (the outpost that had cleared it is
/// gone). Let go there, the solver throws the body out at full speed or never lets it out, so it is put on the nearest free spot first.
/// </summary>
internal static class VehicleRoom
{
    /// <summary>
    /// How deep a body may be in a rock and count as leaning on it, and the gap left round it on a new spot (units).
    /// </summary>
    const float Lean = 1, Gap = 2;

    /// <summary>
    /// The boxes a ground vehicle's main box is cut into along its height, each as long as the sloped ends (<see cref="VehiclePhysics.Chamfer"/>)
    /// are at its bottom.
    /// </summary>
    const int Slabs = 4;

    /// <summary>
    /// How far round a body the rock it is wholly inside may reach (units), and the ways looked for its faces: up and to all sides, a little
    /// aslant so that no look goes along an edge.
    /// </summary>
    const float RockReach = 150;
    static readonly Vector3[] Ways = [new(0.03f, 1, 0.02f), new(1, 0.05f, 0.03f), new(-1, 0.05f, 0.03f), new(0.03f, 0.05f, 1), new(0.03f, 0.05f, -1)];

    /// <summary>
    /// Whether the body of <paramref name="d"/> at <paramref name="origin"/> is in the foliage's collision, deeper than leaning on it, or wholly
    /// inside a rock.
    /// </summary>
    public static bool Stuck(IRagdollEnvironment environment, VehicleDefinition d, Vector3 origin, Quaternion rotation)
    {
        var near = new List<Vector3>();
        var (min, max) = Round(d, origin);
        environment.Foliage(min, max, near, d.TreeCollisions);
        return near.Count > 0 && Solid(d).Any(b => Meets(near, b.Centre, b.Size / 2 - new Vector3(Lean), origin, rotation))
            || Inside(environment, origin, d.TreeCollisions);
    }

    /// <summary>
    /// Whether <paramref name="at"/> is inside a rock: every way from it goes out through more faces than in, or the other way round (a rock may
    /// be several blocks stuck together, and open under the ground). Without the <paramref name="trees"/> only one the game gives a collision counts.
    /// </summary>
    static bool Inside(IRagdollEnvironment environment, Vector3 at, bool trees)
    {
        var near = new List<Vector3>();
        environment.Foliage(at - new Vector3(RockReach), at + new Vector3(RockReach), near, trees);
        return near.Count > 0 && Ways.All(way => Faces(near, at, way) != 0);
    }

    /// <summary>
    /// How many more of the faces the way from <paramref name="from"/> goes through look along it than against it.
    /// </summary>
    static int Faces(List<Vector3> triangles, Vector3 from, Vector3 way)
    {
        int along = 0;
        for (int i = 0; i + 2 < triangles.Count; i += 3)
        {
            Vector3 a = triangles[i], ab = triangles[i + 1] - a, ac = triangles[i + 2] - a, across = Vector3.Cross(way, ac);
            float slant = Vector3.Dot(ab, across);
            if (slant == 0) continue;

            var to = from - a;
            var turned = Vector3.Cross(to, ab);
            float u = Vector3.Dot(to, across) / slant, v = Vector3.Dot(way, turned) / slant;
            if (u >= 0 && v >= 0 && u + v <= 1 && Vector3.Dot(ac, turned) / slant > 0) along += MathF.Sign(slant);
        }

        return along;
    }

    /// <summary>
    /// Whether the body of <paramref name="d"/> at <paramref name="origin"/>, with the room under it, is clear of everything built, grown or laid
    /// there. False too where that is not known yet.
    /// </summary>
    public static bool Free(IRagdollEnvironment environment, VehicleDefinition d, Vector3 origin, Quaternion rotation, float ground)
    {
        var near = new List<Vector3>();
        var (min, max) = Round(d, origin);
        if (!environment.Foliage(min, max, near, d.TreeCollisions) || !environment.Buildings(min, max, near) || !environment.Features(min, max, near)) return false;

        float top = d.Size.Y / 2, bottom = MathF.Min(ground + Gap - origin.Y, -top);
        var half = new Vector3(d.HalfWidth + Gap, (top - bottom) / 2, d.Size.Z / 2 + Gap);
        return !Meets(near, new Vector3(0, (top + bottom) / 2, 0), half, origin, rotation) && !Inside(environment, origin, d.TreeCollisions);
    }

    static (Vector3 Min, Vector3 Max) Round(VehicleDefinition d, Vector3 origin)
    {
        var reach = new Vector3(d.Boxes.Select(b => b.Centre.Length() + b.Size.Length() / 2).Append(d.Size.Length() / 2).Max() + Gap);
        return (origin - reach, origin + reach);
    }

    /// <summary>
    /// The boxes the body is solid in.
    /// </summary>
    static IEnumerable<BodyBox> Solid(VehicleDefinition d)
    {
        if (d.Medium != VehicleMedium.Ground) return d.Boxes.Prepend(new BodyBox(Vector3.Zero, d.Size));

        float slab = d.Size.Y / Slabs, cut = VehiclePhysics.Cut(d);
        return Enumerable.Range(0, Slabs).Select(i => new BodyBox(new Vector3(0, (i + 0.5f) * slab - d.Size.Y / 2, 0),
            d.Size with { Y = slab + 2 * Lean, Z = d.Size.Z - 2 * cut * (Slabs - i) / Slabs })).Concat(d.Boxes);
    }

    /// <summary>
    /// Whether one of the <paramref name="triangles"/> meets the box of half size <paramref name="half"/> round <paramref name="centre"/> of the
    /// body's space.
    /// </summary>
    static bool Meets(List<Vector3> triangles, Vector3 centre, Vector3 half, Vector3 origin, Quaternion rotation)
    {
        if (half.X <= 0 || half.Y <= 0 || half.Z <= 0) return false;

        var back = Quaternion.Conjugate(rotation);
        Vector3 In(Vector3 p) => Vector3.Transform(p - origin, back) - centre;
        for (int i = 0; i + 2 < triangles.Count; i += 3)
            if (WaterPaths.Grid.TriangleOverlapsBox(In(triangles[i]), In(triangles[i + 1]), In(triangles[i + 2]), half)) return true;

        return false;
    }
}
