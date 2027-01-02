using System.Numerics;

namespace VehicleFramework.Display;

/// <summary>
/// One link as drawn: its middle, its turn (its mesh's z along the line) and its stretch on its own axes (x and y: thickened to stay visible
/// far off; z: how many links it stands for).
/// </summary>
readonly record struct LinkPose(Vector3 At, Quaternion Turn, Vector3 Stretch)
{
    /// <summary>
    /// How many links it stands for.
    /// </summary>
    public int Stands => (int)MathF.Round(Stretch.Z);
}

/// <summary>
/// How a chain is seen: from <paramref name="Eye"/>, with <paramref name="Focal"/> pixels on the screen for a unit across the view at a unit's
/// distance (a unit at distance d spans Focal / d pixels).
/// </summary>
readonly record struct ChainSight(Vector3 Eye, float Focal)
{
    /// <summary>
    /// The pixels a unit spans at <paramref name="point"/>.
    /// </summary>
    public float PixelsAt(Vector3 point) => Focal / MathF.Max(1, Vector3.Distance(point, Eye));
}

/// <summary>
/// The links of a chain laid along a line (a <see cref="Rope"/>'s smoothed nodes; display only) from its first point, the end it is fixed to (an
/// anchor's shackle): one every pitch along it, counted from there, so that a line paid out or hauled in runs out of or into its other end (a
/// hawse, a winch) link by link, the last one reaching on past that end (along the line's last way) by less than a pitch, as out of a hole,
/// rather than growing at its fixed end; its middle on the line and its mesh's z along it, every other one turned a quarter about the line, as a chain's links lie, their roll carried along the line
/// and from frame to frame (no link spins where the chain hangs straight). By what a link spans on the screen (<see cref="ChainSight"/>): one
/// drawn link stands for several, stretched over them, where a link would be shorter than <see cref="LinkPixels"/>, and a link is thickened
/// across where its bar would be thinner than <see cref="BarPixels"/> (a link's mesh is a thin loop: edge on, or seen far off, its bar fell
/// under a pixel and the chain went out), up to <see cref="MostThicken"/>, past which none is drawn. A bar is taken by the pitch
/// (<see cref="BarShare"/>). A chain given fewer links than that takes fewer still (every stride doubled until it fits).
/// </summary>
static class ChainLinks
{
    /// <summary>
    /// The shortest a drawn link is on the screen (pixels) and the thinnest its bar (pixels).
    /// </summary>
    public const float LinkPixels = 4, BarPixels = 1.5f;
    /// <summary>
    /// A link's bar as a share of its pitch, taken a little under a common link's quarter (a bar of d, an inner length of 4d) so that a
    /// slimmer link's still makes its pixels, and the most a link is thickened across.
    /// </summary>
    public const float BarShare = 0.2f, MostThicken = 6;
    /// <summary>
    /// The longest a drawn link stands for, in links.
    /// </summary>
    const int MostStride = 64;
    /// <summary>
    /// The most times the strides are doubled to fit the links given; what still does not fit is left out from the far end.
    /// </summary>
    const int MostDoublings = 6;
    /// <summary>
    /// A quarter turn about the line: every other link.
    /// </summary>
    static readonly Quaternion Quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);

    /// <summary>
    /// How many links one drawn link stands for where a unit spans <paramref name="pixels"/> (a power of two, so that strides line up), and how
    /// much it is thickened across; a stride of 0 where it is not drawn at all.
    /// </summary>
    public static (int Stride, float Thicken) Look(float pitch, float pixels)
    {
        float thicken = MathF.Max(1, BarPixels / (BarShare * pitch * pixels));
        if (!(thicken <= MostThicken)) return (0, thicken);

        int stride = 1;
        while (stride < MostStride && stride * pitch * pixels < LinkPixels) stride *= 2;

        return (stride, thicken);
    }

    /// <summary>
    /// The links along <paramref name="line"/> at <paramref name="pitch"/> (units) into <paramref name="into"/>, seen by
    /// <paramref name="sight"/> (null: all, one each, as modelled), no more than <paramref name="most"/>; the first link's x lies along
    /// <paramref name="across"/> as far as it can (null: level), each next one's carried on from it. Answers the first link's x, to carry the
    /// roll on to the next frame.
    /// </summary>
    public static Vector3? Lay(IReadOnlyList<Vector3> line, float pitch, ChainSight? sight, int most, List<LinkPose> into, Vector3? across = null)
    {
        into.Clear();
        if (line.Count < 2 || !(pitch > 0) || most <= 0) return across;

        float total = Total(line);
        Vector3? first = across;
        for (int doubling = 0; doubling <= MostDoublings; doubling++)
        {
            into.Clear();
            if (Walk(line, total, pitch, sight, 1 << doubling, most, across, into, out first)) break;
        }

        return first;
    }

    /// <summary>
    /// The links with every stride times <paramref name="scale"/>; false when there are more than <paramref name="most"/> (the list then holds
    /// the first <paramref name="most"/>). A link standing for several starts on a multiple of their count from the fixed end, so the links
    /// keep their places whatever the others do and however long the line is; single links are turned by their place counted from the fixed
    /// end, a stretched one the other way from the one before.
    /// </summary>
    static bool Walk(IReadOnlyList<Vector3> line, float total, float pitch, ChainSight? sight, int scale, int most, Vector3? across,
        List<LinkPose> into, out Vector3? first)
    {
        // Every link that has begun to come out of the line's far end.
        int count = (int)MathF.Ceiling(total / pitch - 1e-4f);
        int seg = 0;
        float segStart = 0;
        var right = across;
        first = null;
        bool turned = true;
        for (int index = 0; index < count;)
        {
            float along = index * pitch;
            var middle = At(line, along + pitch / 2, ref seg, ref segStart);
            var (stride, thicken) = sight is { } s ? Look(pitch, s.PixelsAt(middle.At)) : (1, 1f);
            if (stride == 0)
            {
                index++;
                continue;
            }

            stride = Math.Min(stride * scale, MostStride);
            // On a multiple of its count from the fixed end, so that links stay put as the line runs out: the last may reach past the far end.
            while (stride > 1 && index % stride != 0) stride /= 2;
            if (into.Count == most) return false;

            var (at, way) = At(line, along + stride * pitch / 2, ref seg, ref segStart);
            // Thickened for where it is drawn: its middle lies further on than the first link's it was looked at by.
            if (sight is { } seen) thicken = MathF.Max(thicken, Look(pitch, seen.PixelsAt(at)).Thicken);
            var turn = Along(way, ref right);
            first ??= right;
            turned = stride == 1 ? (index & 1) == 1 : !turned;
            if (turned) turn *= Quarter;
            into.Add(new LinkPose(at, turn, new Vector3(thicken, thicken, stride)));
            index += stride;
        }

        return true;
    }

    static float Total(IReadOnlyList<Vector3> line)
    {
        float total = 0;
        for (int i = 1; i < line.Count; i++) total += Vector3.Distance(line[i - 1], line[i]);

        return total;
    }

    /// <summary>
    /// The point <paramref name="s"/> along the line and its direction there, walking on from piece <paramref name="seg"/> (which starts
    /// <paramref name="segStart"/> along it): the links are asked for in order. Past the line's end it goes on along its last way.
    /// </summary>
    static (Vector3 At, Vector3 Way) At(IReadOnlyList<Vector3> line, float s, ref int seg, ref float segStart)
    {
        while (true)
        {
            var d = line[seg + 1] - line[seg];
            float length = d.Length();
            if (s <= segStart + length || seg == line.Count - 2)
            {
                var way = length > 1e-6f ? d / length : Vector3.UnitZ;
                float into = MathF.Max(0, s - segStart);
                return (line[seg] + way * (seg == line.Count - 2 ? into : MathF.Min(into, length)), way);
            }

            segStart += length;
            seg++;
        }
    }

    /// <summary>
    /// The turn that lays z along <paramref name="way"/> with x along <paramref name="right"/> carried on from the link before (kept square to
    /// the line), so the links keep their roll along the chain, also where it hangs straight down; with none given, level.
    /// </summary>
    internal static Quaternion Along(Vector3 way, ref Vector3? right)
    {
        var forward = Vector3.Normalize(way);
        var carried = right ?? Vector3.Cross(Vector3.UnitY, forward);
        carried -= forward * Vector3.Dot(carried, forward);
        if (carried.LengthSquared() < 1e-6f) carried = Vector3.Cross(MathF.Abs(forward.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ, forward);
        var x = Vector3.Normalize(carried);
        right = x;
        var up = Vector3.Cross(forward, x);
        var m = new Matrix4x4(x.X, x.Y, x.Z, 0, up.X, up.Y, up.Z, 0, forward.X, forward.Y, forward.Z, 0, 0, 0, 0, 1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }
}
