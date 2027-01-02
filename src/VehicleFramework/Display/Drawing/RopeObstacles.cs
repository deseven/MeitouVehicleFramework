using System.Numerics;

namespace VehicleFramework.Display;

/// <summary>
/// A solid a <see cref="Rope"/> is kept out of, in its own space (display only): it pushes a point inside it, or nearer its surface than a
/// margin, out to that margin over its nearest face.
/// </summary>
abstract class RopeShape
{
    /// <summary>
    /// The box round it in its own space, for a quick miss.
    /// </summary>
    public abstract Vector3 Min { get; }
    public abstract Vector3 Max { get; }

    /// <summary>
    /// <paramref name="point"/> (its own space) moved out to <paramref name="margin"/> over its nearest face; false when it is already out.
    /// </summary>
    public abstract bool Out(ref Vector3 point, float margin);
}

/// <summary>
/// A <see cref="RopeShape"/> where it is this step: its space's origin at <paramref name="Position"/>, turned by <paramref name="Rotation"/>
/// (a hull's drawn pose).
/// </summary>
readonly record struct RopeObstacle(RopeShape Shape, Vector3 Position, Quaternion Rotation)
{
    /// <summary>
    /// <paramref name="point"/> (the world) moved out of it to <paramref name="margin"/>; false when it is already out.
    /// </summary>
    public bool Out(ref Vector3 point, float margin)
    {
        var local = Vector3.Transform(point - Position, Quaternion.Conjugate(Rotation));
        var (min, max) = (Shape.Min - new Vector3(margin), Shape.Max + new Vector3(margin));
        if (local.X < min.X || local.Y < min.Y || local.Z < min.Z || local.X > max.X || local.Y > max.Y || local.Z > max.Z) return false;
        if (!Shape.Out(ref local, margin)) return false;

        point = Position + Vector3.Transform(local, Rotation);
        return true;
    }
}

/// <summary>
/// A box (a body box, a crane's jib): out over its nearest face.
/// </summary>
sealed class RopeBox(Vector3 centre, Vector3 size) : RopeShape
{
    readonly Vector3 _half = size / 2;

    public override Vector3 Min => centre - _half;
    public override Vector3 Max => centre + _half;

    public override bool Out(ref Vector3 point, float margin)
    {
        var d = point - centre;
        var room = _half + new Vector3(margin) - Vector3.Abs(d);
        if (room.X <= 0 || room.Y <= 0 || room.Z <= 0) return false;

        if (room.X <= room.Y && room.X <= room.Z) point.X += MathF.CopySign(room.X, d.X);
        else if (room.Y <= room.Z) point.Y += MathF.CopySign(room.Y, d.Y);
        else point.Z += MathF.CopySign(room.Z, d.Z);
        return true;
    }
}

/// <summary>
/// A long body by its cross-sections along its z (a hull's shape: <see cref="Of"/> cuts a closed mesh): each section a centre and its reach from
/// it at even angles round it, the body between two sections their blend. A point is pushed out over the nearest of its side at its section
/// (straight out from the centre) and its ends (along z to where the sections no longer hold it). Fair for any body whose sections are seen
/// whole from their middles (a hull's U and V sections, a raked bow, a transom); a deep notch in a section is filled.
/// </summary>
sealed class RopeLoft : RopeShape
{
    /// <summary>
    /// The sections along the length and the angles each is read at.
    /// </summary>
    internal const int Sections = 48, Angles = 64;
    /// <summary>
    /// How far inside the ends the first and the last section is cut, as a share of the length (a cut through the very tip finds nothing).
    /// </summary>
    const float EndInset = 0.002f;

    readonly float _z0, _step;
    readonly Vector2[] _centres;
    /// <summary>
    /// The reach of each section at each angle, section by section.
    /// </summary>
    readonly float[] _reach;
    readonly Vector3 _min, _max;

    public override Vector3 Min => _min;
    public override Vector3 Max => _max;

    RopeLoft(float z0, float step, Vector2[] centres, float[] reach, Vector3 min, Vector3 max) =>
        (_z0, _step, _centres, _reach, _min, _max) = (z0, step, centres, reach, min, max);

    /// <summary>
    /// The loft of the closed mesh of <paramref name="vertices"/> and <paramref name="triangles"/> (three indices each), cut across its z.
    /// </summary>
    public static RopeLoft Of(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles)
    {
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var v in vertices) (min, max) = (Vector3.Min(min, v), Vector3.Max(max, v));

        float span = max.Z - min.Z, z0 = min.Z + EndInset * span, step = span * (1 - 2 * EndInset) / (Sections - 1);
        var centres = new Vector2[Sections];
        var reach = new float[Sections * Angles];
        var cuts = new List<(Vector2 A, Vector2 B)>();
        for (int s = 0; s < Sections; s++)
        {
            Cut(vertices, triangles, z0 + s * step, cuts);
            centres[s] = Section(cuts, reach.AsSpan(s * Angles, Angles));
        }

        return new RopeLoft(z0, step, centres, reach, min, max);
    }

    /// <summary>
    /// Where the mesh's triangles cross the plane at <paramref name="z"/>: a piece (x, y) for each.
    /// </summary>
    static void Cut(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles, float z, List<(Vector2 A, Vector2 B)> cuts)
    {
        cuts.Clear();
        Span<Vector2> crossed = stackalloc Vector2[3];
        for (int t = 0; t + 2 < triangles.Count; t += 3)
        {
            int n = 0;
            for (int e = 0; e < 3; e++)
            {
                var a = vertices[triangles[t + e]];
                var b = vertices[triangles[t + (e + 1) % 3]];
                if (a.Z > z == b.Z > z) continue;

                var p = Vector3.Lerp(a, b, (z - a.Z) / (b.Z - a.Z));
                crossed[n++] = new Vector2(p.X, p.Y);
            }

            if (n == 2) cuts.Add((crossed[0], crossed[1]));
        }
    }

    /// <summary>
    /// A section's centre (the middle of its box) and its reach at each angle: the furthest its outline lies along that ray.
    /// </summary>
    static Vector2 Section(List<(Vector2 A, Vector2 B)> cuts, Span<float> reach)
    {
        reach.Clear();
        if (cuts.Count == 0) return default;

        var (low, high) = (new Vector2(float.MaxValue), new Vector2(float.MinValue));
        foreach (var (a, b) in cuts) (low, high) = (Vector2.Min(low, Vector2.Min(a, b)), Vector2.Max(high, Vector2.Max(a, b)));

        var centre = (low + high) / 2;
        for (int j = 0; j < reach.Length; j++)
        {
            float angle = j * MathF.Tau / reach.Length;
            var ray = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            foreach (var (a, b) in cuts) reach[j] = MathF.Max(reach[j], Hit(centre, ray, a, b));
        }

        return centre;
    }

    /// <summary>
    /// How far along <paramref name="ray"/> from <paramref name="from"/> it meets the piece from <paramref name="a"/> to <paramref name="b"/> (0: not).
    /// </summary>
    static float Hit(Vector2 from, Vector2 ray, Vector2 a, Vector2 b)
    {
        var piece = b - a;
        float across = ray.X * piece.Y - ray.Y * piece.X;
        if (MathF.Abs(across) < 1e-9f) return 0;

        var to = a - from;
        float t = (to.X * piece.Y - to.Y * piece.X) / across, u = (to.X * ray.Y - to.Y * ray.X) / across;
        return t > 0 && u >= 0 && u <= 1 ? t : 0;
    }

    public override bool Out(ref Vector3 point, float margin)
    {
        float at = (point.Z - _z0) / _step;
        if (at < -0.5f - margin / _step || at > Sections - 0.5f + margin / _step) return false;

        var (centre, reach) = Blend(at, new Vector2(point.X, point.Y));
        var off = new Vector2(point.X, point.Y) - centre;
        float distance = off.Length();
        if (distance >= reach + margin) return false;

        // Out over the side, or along the length past the last section (either way) that still holds it.
        float side = reach + margin - distance;
        float ahead = End(point, +1, margin) - point.Z, astern = point.Z - End(point, -1, margin);
        if (ahead <= side && ahead <= astern) point.Z += ahead;
        else if (astern <= side) point.Z -= astern;
        else
        {
            var way = distance > 1e-5f ? off / distance : new Vector2(0, -1);
            (point.X, point.Y) = (centre.X + way.X * (reach + margin), centre.Y + way.Y * (reach + margin));
        }

        return true;
    }

    /// <summary>
    /// The centre and the reach toward <paramref name="xy"/> at section <paramref name="at"/> (a fraction between two, clamped to the ends).
    /// </summary>
    (Vector2 Centre, float Reach) Blend(float at, Vector2 xy)
    {
        int s = Math.Clamp((int)MathF.Floor(at), 0, Sections - 2);
        float t = Math.Clamp(at - s, 0, 1);
        var centre = Vector2.Lerp(_centres[s], _centres[s + 1], t);
        var off = xy - centre;
        float angle = MathF.Atan2(off.Y, off.X);
        return (centre, float.Lerp(Reach(s, angle), Reach(s + 1, angle), t));
    }

    /// <summary>
    /// Section <paramref name="s"/>'s reach at <paramref name="angle"/>: to the straight line between its outline's points at the two angles
    /// read on either side (exact along a flat side; a corner between them is cut by that line).
    /// </summary>
    float Reach(int s, float angle)
    {
        float at = (angle < 0 ? angle + MathF.Tau : angle) / MathF.Tau * Angles;
        int j = (int)MathF.Floor(at) % Angles, k = (j + 1) % Angles;
        var (a, b) = (Ray(j) * _reach[s * Angles + j], Ray(k) * _reach[s * Angles + k]);
        var chord = b - a;
        var ray = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        float across = ray.X * chord.Y - ray.Y * chord.X;
        if (MathF.Abs(across) < 1e-9f) return MathF.Max(a.Length(), b.Length());

        return (a.X * chord.Y - a.Y * chord.X) / across;
    }

    static Vector2 Ray(int j) => new(MathF.Cos(j * MathF.Tau / Angles), MathF.Sin(j * MathF.Tau / Angles));

    /// <summary>
    /// The z beyond which, going <paramref name="way"/> (+1 ahead, -1 astern) from <paramref name="point"/>, no section holds it, plus the
    /// margin.
    /// </summary>
    float End(Vector3 point, int way, float margin)
    {
        var xy = new Vector2(point.X, point.Y);
        int from = Math.Clamp((int)MathF.Floor((point.Z - _z0) / _step) + (way > 0 ? 1 : 0), 0, Sections - 1);
        for (int s = from; s >= 0 && s < Sections; s += way)
        {
            var off = xy - _centres[s];
            if (off.Length() >= Reach(s, MathF.Atan2(off.Y, off.X)) + margin) return _z0 + s * _step;
        }

        return way > 0 ? _max.Z + margin : _min.Z - margin;
    }
}
