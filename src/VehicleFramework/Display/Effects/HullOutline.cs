using System.Numerics;
using System.Runtime.CompilerServices;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A hull's water line, in its frame (x across, z forward): its shape as the water sees it (<see cref="HullShape"/>: its form's, or the
/// mod's own mesh) cut at its design draft, where the body box has it (a made shape's move along its length taken back), as its widest on
/// each side along its length. The surf on it (<see cref="HullSurf"/>) and its bow spray (<see cref="BowSpray"/>) go by it: by the body
/// box with a short bow, a fine bow's splashes started metres out in the open water.
/// </summary>
static class HullOutline
{
    /// <summary>
    /// The sections along the length the water line is read at.
    /// </summary>
    const int Sections = 32;
    /// <summary>
    /// The probes' spacing in beams, the least (units), and the fewest and most probes a hull has.
    /// </summary>
    const float Spacing = 0.35f, MinSpacing = 8;
    const int MinProbes = 8, MaxProbes = 32;

    static readonly ConditionalWeakTable<VehicleDefinition, Vector2[]> s_lines = new();

    /// <summary>
    /// A point of the water line: where it lies and the way out from the hull there (both in the hull's frame, y 0), and the length of water
    /// line it stands for (units).
    /// </summary>
    internal readonly record struct Probe(Vector2 At, Vector2 Out, float Length);

    /// <summary>
    /// The water line of <paramref name="d"/>: from the stern up the port side to the stem and down the starboard side.
    /// </summary>
    internal static Vector2[] Line(VehicleDefinition d) => s_lines.GetValue(d, Cut);

    /// <summary>
    /// The point of the water line on <paramref name="side"/> (1 starboard, -1 port) <paramref name="distance"/> aft of the stem along it (units),
    /// and the way out from the hull there.
    /// </summary>
    internal static (Vector2 At, Vector2 Out) FromStem(VehicleDefinition d, int side, float distance)
    {
        var line = Line(d);
        // The starboard half runs from the stem aft; the port side is its mirror.
        var probe = Along(line.AsSpan(line.Length / 2), distance, 0);
        return side > 0 ? (probe.At, probe.Out) : (probe.At with { X = -probe.At.X }, probe.Out with { X = -probe.Out.X });
    }

    /// <summary>
    /// The water line's half width at <paramref name="z"/> along the hull (units; 0 past its ends).
    /// </summary>
    internal static float HalfWidth(VehicleDefinition d, float z)
    {
        var line = Line(d);
        // The port half runs from the stern to the stem.
        for (int i = 1; i <= line.Length / 2 - 1; i++)
        {
            var (a, b) = (line[i - 1], line[i]);
            if (z < a.Y || z > b.Y || b.Y <= a.Y) continue;

            return -float.Lerp(a.X, b.X, (z - a.Y) / (b.Y - a.Y));
        }

        return 0;
    }

    /// <summary>
    /// Points spread evenly along the water line of <paramref name="d"/>, from the stern up one side, round the stem and down the other; the
    /// stern's own edge has none.
    /// </summary>
    internal static Probe[] Probes(VehicleDefinition d)
    {
        var line = Line(d);
        float total = 0;
        for (int i = 1; i < line.Length; i++) total += Vector2.Distance(line[i - 1], line[i]);

        int count = Math.Clamp((int)MathF.Round(total / MathF.Max(Spacing * d.Size.X, MinSpacing)), MinProbes, MaxProbes);
        float step = total / count;
        var probes = new Probe[count];
        for (int p = 0; p < count; p++) probes[p] = Along(line, (p + 0.5f) * step, step);

        return probes;
    }

    static Vector2[] Cut(VehicleDefinition d)
    {
        var shape = HullShape.Of(d);
        float level = -d.Size.Y / 2 + (d.Hull ?? new WaterHull()).Draft;
        // Where each triangle crosses the water's level.
        var cuts = new List<(Vector2 A, Vector2 B)>();
        Span<Vector2> crossed = stackalloc Vector2[3];
        for (int t = 0; t < shape.Triangles.Length; t += 3)
        {
            int n = 0;
            for (int e = 0; e < 3; e++)
            {
                var a = shape.Vertices[shape.Triangles[t + e]];
                var b = shape.Vertices[shape.Triangles[t + (e + 1) % 3]];
                if (a.Y > level == b.Y > level) continue;

                var p = Vector3.Lerp(a, b, (level - a.Y) / (b.Y - a.Y));
                crossed[n++] = new Vector2(p.X, p.Z - shape.Shift);
            }

            if (n == 2) cuts.Add((crossed[0], crossed[1]));
        }

        float back = -d.Size.Z / 2, front = d.Size.Z / 2;
        if (cuts.Count > 0) (back, front) = (cuts.Min(c => MathF.Min(c.A.Y, c.B.Y)), cuts.Max(c => MathF.Max(c.A.Y, c.B.Y)));

        var line = new Vector2[2 * (Sections + 1)];
        for (int s = 0; s <= Sections; s++)
        {
            float z = back + (front - back) * s / Sections, half = cuts.Count > 0 ? 0 : d.Size.X / 2;
            foreach (var (a, b) in cuts)
            {
                float low = MathF.Min(a.Y, b.Y), high = MathF.Max(a.Y, b.Y), slack = 1e-3f * (front - back);
                if (z < low - slack || z > high + slack) continue;

                float share = high - low > slack ? Math.Clamp((z - a.Y) / (b.Y - a.Y), 0, 1) : 0.5f;
                half = MathF.Max(half, high - low > slack ? MathF.Abs(a.X + (b.X - a.X) * share) : MathF.Max(MathF.Abs(a.X), MathF.Abs(b.X)));
            }

            line[s] = new Vector2(-half, z);
            line[^(s + 1)] = new Vector2(half, z);
        }

        return line;
    }

    /// <summary>
    /// The probe <paramref name="distance"/> along <paramref name="line"/>: its point and the outward normal of its piece.
    /// </summary>
    static Probe Along(ReadOnlySpan<Vector2> line, float distance, float step)
    {
        for (int i = 1; i < line.Length; i++)
        {
            var piece = line[i] - line[i - 1];
            float length = piece.Length();
            if (distance > length && i < line.Length - 1)
            {
                distance -= length;
                continue;
            }

            if (length <= 0) continue;

            var along = piece / length;
            // The line runs clockwise seen from above (port, stem, starboard), so out is to its left.
            return new Probe(line[i - 1] + along * MathF.Min(distance, length), new Vector2(-along.Y, along.X), step);
        }

        return new Probe(line[^1], Vector2.UnitY, step);
    }
}
