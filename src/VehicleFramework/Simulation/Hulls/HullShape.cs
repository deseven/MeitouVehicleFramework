using System.Numerics;
using System.Runtime.CompilerServices;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A hull's closed low-poly mesh as the water sees it (Kerner's hull proxy), in the vehicle's space: made from its <see cref="HullForm"/> over
/// the body box, or the mod's own mesh, with what it is at its design draft on calm water (the water's density that floats the design mass
/// there, its wetted area and waterline length). Made once a definition (<see cref="Of"/>). Its triangles are about as large as the lattice
/// the drawn waves are sampled on (<see cref="Spacing"/>): smaller ones read nothing more of the water, much larger ones let a crest through
/// between their corners. A made hull is moved along its length so that it floats level as designed (its centre of buoyancy under its
/// centre of mass); a mod's own mesh is taken as it is.
/// </summary>
internal sealed class HullShape
{
    /// <summary>
    /// The vertices (vehicle space) and the triangles (three indices each, counter-clockwise seen from outside).
    /// </summary>
    public readonly Vector3[] Vertices;
    public readonly int[] Triangles;
    /// <summary>
    /// The water's density (kg a unit³) that floats the design mass at the design draft: the displacement fit.
    /// </summary>
    public readonly float Density;
    /// <summary>
    /// Its wetted area (units²) and its waterline's length (units) at its design draft on calm water, level, and its whole surface's area.
    /// </summary>
    public readonly float WetArea, Length, Surface;
    /// <summary>
    /// How far a made hull was moved along its length from its body box to float level (a mod's own mesh: 0).
    /// </summary>
    public float Shift { get; private init; }

    /// <summary>
    /// The stern's width at the bow's stem as a share of the beam (a stem of no width makes triangles of none).
    /// </summary>
    const float Stem = 0.05f;
    /// <summary>
    /// The share of the length over which a narrower transom widens to the full beam.
    /// </summary>
    const float Run = 0.2f;
    /// <summary>
    /// The rows of the sides between the chine and the sheer.
    /// </summary>
    const int SideRows = 3;
    /// <summary>
    /// The least area of a wet piece reckoned with (units²).
    /// </summary>
    public const float LeastArea = 1e-6f;
    /// <summary>
    /// The halvings that find where it floats (<see cref="Afloat"/>): to a thousandth of a unit on a hull a thousand units deep.
    /// </summary>
    const int FloatSteps = 20;

    static readonly ConditionalWeakTable<VehicleDefinition, HullShape> s_shapes = new();

    /// <summary>
    /// The hull of <paramref name="d"/> (a water vehicle).
    /// </summary>
    public static HullShape Of(VehicleDefinition d) => s_shapes.GetValue(d, Make);

    HullShape(Vector3[] vertices, int[] triangles, float density, float wetArea, float length)
    {
        Vertices = vertices;
        Triangles = triangles;
        Density = density;
        WetArea = wetArea;
        Length = length;
        for (int i = 0; i < triangles.Length; i += 3)
            Surface += Vector3.Cross(vertices[triangles[i + 1]] - vertices[triangles[i]], vertices[triangles[i + 2]] - vertices[triangles[i]]).Length() / 2;
    }

    static HullShape Make(VehicleDefinition d)
    {
        var hull = d.Hull ?? new WaterHull();
        // A wrong form is refused by the definition's validation, which works the top speed out first: it gets the default one meanwhile.
        var form = hull.Form?.Problem() is null ? hull.Form ?? new HullForm() : new HullForm();
        float level = -d.Size.Y / 2 + hull.Draft;
        if (form.Vertices is { } own)
        {
            Vector3[] vertices = [.. own];
            return Made(d, vertices, [.. form.Triangles!], Design(vertices, [.. form.Triangles!], level));
        }

        // A made hull is built to float level: moved along its length until it buoys its centre of mass, as its designer would. Its sheer is
        // where the vehicle has it: built again where the move puts each section (the sheer lies over the water, so the move stays).
        var (made, triangles) = Build(d.Size, form, 0);
        float shift = d.CentreOfMass.Z - Design(made, triangles, level).Buoyancy;
        (made, triangles) = Build(d.Size, form, shift);
        for (int i = 0; i < made.Length; i++) made[i].Z += shift;
        return Made(d, made, triangles, Design(made, triangles, level), shift);
    }

    static HullShape Made(VehicleDefinition d, Vector3[] vertices, int[] triangles, (float Volume, float Area, float Length, float Buoyancy) design, float shift = 0) =>
        new(vertices, triangles, design.Volume > 0 ? d.DesignMass / design.Volume : 0, design.Area, design.Length > 0 ? design.Length : d.Size.Z) { Shift = shift };

    /// <summary>
    /// What a mesh is level on calm water at <paramref name="level"/> (vehicle space): the volume it displaces, its wetted area, its waterline's
    /// length and where along it its buoyancy acts (its centre of buoyancy's z).
    /// </summary>
    static (float Volume, float Area, float Length, float Buoyancy) Design(Vector3[] vertices, int[] triangles, float level)
    {
        float volume = 0, area = 0, front = float.MaxValue, back = float.MinValue, moment = 0;
        foreach (var f in Level(vertices, triangles, level))
        {
            // The pressure per unit of ρg on it, at its centre of pressure: the buoyancy's moment about x gives where it acts along the hull.
            var force = -f.Depth * f.Area;
            var arm = f.Pressure;
            volume += force.Y;
            moment += arm.Y * force.Z - arm.Z * force.Y;
            area += f.Area.Length();
            front = MathF.Min(front, MathF.Min(f.A.Z, MathF.Min(f.B.Z, f.C.Z)));
            back = MathF.Max(back, MathF.Max(f.A.Z, MathF.Max(f.B.Z, f.C.Z)));
        }

        return (volume, area, back - front, volume > 0 ? -moment / volume : 0);
    }

    /// <summary>
    /// The wet pieces of a mesh level on calm water at <paramref name="level"/> (vehicle space).
    /// </summary>
    static List<WetFace> Level(Vector3[] vertices, int[] triangles, float level)
    {
        var depths = new float[vertices.Length];
        for (int i = 0; i < vertices.Length; i++) depths[i] = level - vertices[i].Y;
        var wet = new List<WetFace>();
        Clip(vertices, triangles, depths, new float[vertices.Length], wet);
        return wet;
    }

    /// <summary>
    /// What of a hull is in the water: the length and beam its wet pieces' middles span, how deep its lowest point is (units) and its wetted
    /// area (units²).
    /// </summary>
    internal readonly record struct Submerged(float Length, float Beam, float Depth, float Area);

    /// <summary>
    /// What of a hull standing at <paramref name="origin"/> turned by <paramref name="orientation"/> its <paramref name="wet"/> pieces make.
    /// </summary>
    public static Submerged Under(List<WetFace> wet, Vector3 origin, Quaternion orientation)
    {
        float area = 0, depth = 0;
        var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        var back = Quaternion.Conjugate(orientation);
        foreach (var f in wet)
        {
            float size = f.Area.Length();
            area += size;
            if (size < LeastArea) continue;

            var local = Vector3.Transform(f.Middle - origin, back);
            (low, high) = (Vector3.Min(low, local), Vector3.Max(high, local));
            depth = MathF.Max(depth, MathF.Max(f.DepthA, MathF.Max(f.DepthB, f.DepthC)));
        }

        var span = Vector3.Max(high - low, Vector3.Zero);
        return new Submerged(span.Z, span.X, depth, area);
    }

    /// <summary>
    /// What of it is in the water weighing <paramref name="mass"/> kilograms, level at rest on calm water (where it displaces that mass, found by
    /// halving): what the live step finds of such a hull, for a plan without one. A plan asks here, with <see cref="Added"/> and
    /// <see cref="WetShare"/>, and never works it out in a way of its own, or a hull is planned to come round otherwise than it does.
    /// </summary>
    public Submerged Afloat(float mass)
    {
        float low = Vertices.Min(p => p.Y), high = Vertices.Max(p => p.Y);
        for (int i = 0; i < FloatSteps; i++)
        {
            float middle = (low + high) / 2;
            if (Density * Design(Vertices, Triangles, middle).Volume < mass) low = middle;
            else high = middle;
        }

        return Under(Level(Vertices, Triangles, high), Vector3.Zero, Quaternion.Identity);
    }

    /// <summary>
    /// The water moving with it (<see cref="HullInertia.Added"/>), <paramref name="under"/> of it in the water displacing
    /// <paramref name="displaced"/> kilograms, with a roll inertia of its own of <paramref name="roll"/>: the live step's and a planned turn's
    /// alike, or a hull would be planned to come round with another inertia than it has.
    /// </summary>
    public (Vector3 Linear, Vector3 Angular) Added(in Submerged under, float displaced, float roll) =>
        HullInertia.Added(under.Length, under.Beam, under.Depth, displaced, Density, roll);

    /// <summary>
    /// How much of the water's hold on its sway and turn it has with <paramref name="under"/> of it in the water: its wetted area as a share of the
    /// one at its design draft, no more than all.
    /// </summary>
    public float WetShare(in Submerged under) => MathF.Min(1, under.Area / MathF.Max(WetArea, LeastArea));

    /// <summary>
    /// The triangles' size for a hull <paramref name="beam"/> units wide: the drawn waves' lattice's (<c>Display/WaveSampler</c>).
    /// </summary>
    static float Spacing(float beam) => Math.Clamp(0.34f * beam, 6, 40);

    /// <summary>
    /// The mesh made over a body box of <paramref name="size"/>, to be moved <paramref name="shift"/> along its length: sections across it from
    /// the stern to the bow, each the keel, the bottom out to the chines, the sides up to the sheer (the form's, else the box's top) and the
    /// deck across, joined section to section and closed at both ends.
    /// </summary>
    static (Vector3[], int[]) Build(Vector3 size, HullForm form, float shift)
    {
        float spacing = Spacing(size.X), half = size.X / 2, bottom = -size.Y / 2;
        int stations = Math.Clamp((int)MathF.Ceiling(size.Z / spacing), 6, 24);
        int across = Math.Clamp((int)MathF.Ceiling(half / spacing), 1, 3);
        var vertices = new List<Vector3>();
        int ring = 0;
        for (int s = 0; s <= stations; s++)
        {
            float t = s / (float)stations, z = -size.Z / 2 + t * size.Z;
            float width = 1, rise = 0;
            if (form.Entrance > 0 && t > 1 - form.Entrance)
            {
                float u = (t - (1 - form.Entrance)) / form.Entrance;
                width = Stem + (1 - Stem) * (1 - u * u);
                rise = form.BowRise * size.Y * u * u;
            }

            if (form.Transom < 1 && t < Run) width *= form.Transom + (1 - form.Transom) * t / Run;
            float beam = half * width, keel = bottom + rise;
            // The chine as under the box's top whatever the sheer: the sheer changes nothing under the water.
            float chine = MathF.Min(keel + beam * MathF.Tan(form.Deadrise), size.Y / 2 - (size.Y / 2 - keel) / (SideRows + 1));
            float top = form.Sheer is { } sheer ? MathF.Max(HullForm.Along(sheer, z + shift), chine + 1) : size.Y / 2;

            // Round the section: up the right side from the keel, over the deck and down the left back to the keel.
            var section = new List<Vector3>();
            for (int i = 0; i < across; i++) section.Add(new Vector3(beam * i / across, keel + (chine - keel) * i / across, z));
            for (int i = 0; i < SideRows; i++) section.Add(new Vector3(beam, chine + (top - chine) * i / SideRows, z));
            for (int i = 0; i < 2 * across; i++) section.Add(new Vector3(beam * (1 - i / (float)across), top, z));
            for (int i = 0; i < SideRows; i++) section.Add(new Vector3(-beam, top - (top - chine) * i / SideRows, z));
            for (int i = across; i > 0; i--) section.Add(new Vector3(-beam * i / across, keel + (chine - keel) * i / across, z));
            ring = section.Count;
            vertices.AddRange(section);
        }

        var triangles = new List<int>();
        for (int s = 0; s < stations; s++)
            for (int i = 0; i < ring; i++)
            {
                int a = s * ring + i, b = s * ring + (i + 1) % ring, c = a + ring, e = b + ring;
                triangles.AddRange([a, c, b, b, c, e]);
            }

        // The ends: a fan from each end section's middle.
        foreach (var (station, flip) in new[] { (0, false), (stations, true) })
        {
            var middle = Vector3.Zero;
            for (int i = 0; i < ring; i++) middle += vertices[station * ring + i];
            int centre = vertices.Count;
            vertices.Add(middle / ring);
            for (int i = 0; i < ring; i++)
            {
                int a = station * ring + i, b = station * ring + (i + 1) % ring;
                triangles.AddRange(flip ? [centre, b, a] : [centre, a, b]);
            }
        }

        var made = (vertices.ToArray(), triangles.ToArray());
        return Volume(made.Item1, made.Item2) < 0 ? (made.Item1, Flipped(made.Item2)) : made;
    }

    static int[] Flipped(int[] triangles)
    {
        var flipped = (int[])triangles.Clone();
        for (int i = 0; i < flipped.Length; i += 3) (flipped[i + 1], flipped[i + 2]) = (flipped[i + 2], flipped[i + 1]);
        return flipped;
    }

    /// <summary>
    /// The signed volume a mesh encloses (positive: wound counter-clockwise seen from outside).
    /// </summary>
    internal static float Volume(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles)
    {
        double volume = 0;
        for (int i = 0; i + 2 < triangles.Count; i += 3)
            volume += Vector3.Dot(vertices[triangles[i]], Vector3.Cross(vertices[triangles[i + 1]], vertices[triangles[i + 2]])) / 6.0;
        return (float)volume;
    }

    /// <summary>
    /// What is wrong with a mod's own hull mesh, or null: triangles of three indices into the vertices, closed (every edge shared by two
    /// triangles going opposite ways) and wound counter-clockwise from outside.
    /// </summary>
    internal static string? MeshProblem(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles)
    {
        if (triangles.Count == 0 || triangles.Count % 3 != 0 || triangles.Any(i => i < 0 || i >= vertices.Count))
            return "A hull form's triangles must be three indices each into its vertices.";
        if (vertices.Any(v => !(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)))) return "A hull form's vertices must be finite.";

        var edges = new Dictionary<(int, int), int>();
        for (int i = 0; i < triangles.Count; i += 3)
            for (int k = 0; k < 3; k++)
            {
                var edge = (triangles[i + k], triangles[i + (k + 1) % 3]);
                edges[edge] = edges.GetValueOrDefault(edge) + 1;
            }
        if (edges.Any(e => e.Value != 1 || edges.GetValueOrDefault((e.Key.Item2, e.Key.Item1)) != 1))
            return "A hull form's mesh must be closed: every edge shared by two triangles going opposite ways.";
        if (!(Volume(vertices, triangles) > 0)) return "A hull form's triangles must wind counter-clockwise seen from outside.";

        return null;
    }

    /// <summary>
    /// A wet piece of a triangle: its corners (any space) with their depths under the water's surface there and how fast the water rises
    /// there; its area vector (outward, its length the area), its middle's depth and its centre of pressure; whether its triangle crossed the
    /// waterline (only its wet part is here: it is going into or out of the water).
    /// </summary>
    internal readonly record struct WetFace(Vector3 A, Vector3 B, Vector3 C, float DepthA, float DepthB, float DepthC, float Rate, bool Crossing)
    {
        public Vector3 Area => Vector3.Cross(B - A, C - A) / 2;
        public Vector3 Middle => (A + B + C) / 3;
        public float Depth => (DepthA + DepthB + DepthC) / 3;

        /// <summary>
        /// Where the pressure on it acts, the pressure growing evenly with the depth over it: Σ rᵢ (pᵢ + P) / 4P, P = Σ pᵢ (exact for a
        /// pressure linear over the triangle; its middle when it has none).
        /// </summary>
        public Vector3 Pressure
        {
            get
            {
                float sum = DepthA + DepthB + DepthC;
                return sum > 0 ? (A * (DepthA + sum) + B * (DepthB + sum) + C * (DepthC + sum)) / (4 * sum) : Middle;
            }
        }
    }

    /// <summary>
    /// The wet pieces of the mesh's triangles at <paramref name="points"/> with <paramref name="depths"/> under the water's surface (positive:
    /// under it) and its <paramref name="rates"/> of rising, into <paramref name="wet"/>: a triangle under the water whole, the wet corner of
    /// one with one corner under it, and the two triangles of the wet side of one with two (Kerner's: the waterline taken to cross each edge
    /// once, where the depths interpolated along it give none).
    /// </summary>
    public static void Clip(Vector3[] points, int[] triangles, float[] depths, float[] rates, List<WetFace> wet)
    {
        wet.Clear();
        for (int i = 0; i < triangles.Length; i += 3)
        {
            int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
            int under = (depths[a] > 0 ? 1 : 0) + (depths[b] > 0 ? 1 : 0) + (depths[c] > 0 ? 1 : 0);
            if (under == 0) continue;

            float rate = (rates[a] + rates[b] + rates[c]) / 3;
            if (under == 3)
            {
                wet.Add(new WetFace(points[a], points[b], points[c], depths[a], depths[b], depths[c], rate, false));
                continue;
            }

            // Turned so that the odd corner (the one wet, or the one dry) is first, keeping the winding.
            bool oneWet = under == 1;
            while ((depths[a] > 0) != oneWet) (a, b, c) = (b, c, a);
            var (pa, pb, pc) = (points[a], points[b], points[c]);
            var ab = pa + (pb - pa) * (depths[a] / (depths[a] - depths[b]));
            var ac = pa + (pc - pa) * (depths[a] / (depths[a] - depths[c]));
            if (oneWet) wet.Add(new WetFace(pa, ab, ac, depths[a], 0, 0, rate, true));
            else
            {
                wet.Add(new WetFace(ab, pb, pc, 0, depths[b], depths[c], rate, true));
                wet.Add(new WetFace(ab, pc, ac, 0, depths[c], 0, rate, true));
            }
        }
    }
}
