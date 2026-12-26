using System.Numerics;
using static VehicleFramework.Display.MarkerPlate;

namespace VehicleFramework.Display;

/// <summary>
/// The marker's arrow (<see cref="VehicleMarker"/>, <see cref="MarkerPlate"/>) with its tip at the origin, its tail pointing along +z and its
/// shaft bent by an angle, positive to the left (+x). The vertices are uploaded once and can't be bent as they are drawn, so there is one arrow
/// for every <see cref="Step"/> of the bend, to half a turn either way. They run from the tail's end to the head, so it is drawn in two parts, cut
/// between any two pieces of the shaft (<see cref="Unlit"/>).
/// </summary>
static class CourseArrow
{
    /// <summary>
    /// How many bends there are to either side, and what one is more than the last (radians: 5 degrees).
    /// </summary>
    internal const int Bends = 36;
    internal const float Step = MathF.PI / Bends;

    /// <summary>
    /// The lengths of the straight tail and of the head, and of the bent part between them: straight, and bent by half a turn (longer, or the head
    /// came down on the tail). A straight arrow is 1 long.
    /// </summary>
    const float Tail = 0.2f, Head = 0.36f, Middle = 1 - Tail - Head, MiddleTurned = 0.85f;
    /// <summary>
    /// Half the width of the shaft and of the head.
    /// </summary>
    const float ShaftHalf = 0.075f, HeadHalf = 0.21f;
    /// <summary>
    /// The pieces of one length the shaft is made of, and so the steps it is lit by (each under 2 pixels long on 1080 lines).
    /// </summary>
    const int Pieces = 48;
    /// <summary>
    /// The vertices of the tail's end and of a piece.
    /// </summary>
    const int EndVertices = 12, PieceVertices = 18;

    /// <summary>
    /// How many of an arrow's vertices, from its tail's end on, are the part left dark at <paramref name="power"/> (a share,
    /// <see cref="Vehicles.SteeredCourse.Power"/>): that share of the shaft is lit, from the head back, and the head always. None at full power.
    /// </summary>
    internal static int Unlit(float power)
    {
        int dark = (int)MathF.Round((1 - power) * Pieces);
        return dark > 0 ? EndVertices + dark * PieceVertices : 0;
    }

    /// <summary>
    /// The arrow bent by <paramref name="bend"/> radians.
    /// </summary>
    internal static float[] Make(float bend)
    {
        var data = new List<float>();
        var line = Shaft(bend);
        var (end, way) = line[^1];
        var tip = end + way * Head;
        TailEnd(data, -tip, line[0].At - tip);
        for (int i = 0; i + 1 < line.Count; i++) Piece(data, line[i], line[i + 1], tip);

        // Over the head's sloped base, onto its flat top.
        Piece(data, (end, way), (end + way * Slope, way), tip);
        HeadOf(data, end - tip, way);
        return [.. data];
    }

    /// <summary>
    /// The shaft's middle line from the top of the tail's sloped end to where the head starts, each point with the way it goes there; the tail's end
    /// is at the origin.
    /// </summary>
    static List<(Vector2 At, Vector2 Along)> Shaft(float bend)
    {
        float middle = float.Lerp(Middle, MiddleTurned, MathF.Abs(bend) / MathF.PI), piece = (Tail + middle - Slope) / Pieces;
        var at = new Vector2(0, Slope);
        var line = new List<(Vector2, Vector2)> { (at, Vector2.UnitY) };
        for (int i = 1; i <= Pieces; i++)
        {
            at += Heading(i - 0.5f) * piece;
            line.Add((at, Heading(i)));
        }

        return line;

        Vector2 Heading(float pieces) => Way(bend * MathF.Max(0, Slope + pieces * piece - Tail) / middle);
    }

    /// <summary>
    /// The tail's sloped end, from <paramref name="at"/> at its foot to <paramref name="top"/>.
    /// </summary>
    static void TailEnd(List<float> data, Vector2 at, Vector2 top)
    {
        Vector2 foot = Side(Vector2.UnitY) * ShaftHalf, edge = Side(Vector2.UnitY) * (ShaftHalf - Slope);
        Flat(data, Low(at + foot), Low(at - foot), High(top - edge), High(top + edge));
        Triangle(data, Low(at + foot), High(top + edge), Low(top + foot));
        Triangle(data, High(top - edge), Low(at - foot), Low(top - foot));
    }

    /// <summary>
    /// A piece of the shaft: its flat top and its two sloped sides.
    /// </summary>
    static void Piece(List<float> data, (Vector2 At, Vector2 Along) from, (Vector2 At, Vector2 Along) to, Vector2 tip)
    {
        Vector2 a = from.At - tip, b = to.At - tip, left = Side(from.Along), leftOn = Side(to.Along);
        const float Top = ShaftHalf - Slope;
        Flat(data, High(a + left * Top), High(a - left * Top), High(b - leftOn * Top), High(b + leftOn * Top));
        Flat(data, Low(a + left * ShaftHalf), High(a + left * Top), High(b + leftOn * Top), Low(b + leftOn * ShaftHalf));
        Flat(data, High(a - left * Top), Low(a - left * ShaftHalf), Low(b - leftOn * ShaftHalf), High(b - leftOn * Top));
    }

    /// <summary>
    /// The head from the middle of its base, <paramref name="at"/>, to the origin.
    /// </summary>
    static void HeadOf(List<float> data, Vector2 at, Vector2 way)
    {
        var side = Side(way);
        float slant = MathF.Sqrt(HeadHalf * HeadHalf + Head * Head), inside = HeadHalf * Head / (HeadHalf + slant);
        Convex(data, [at + side * HeadHalf, at - side * HeadHalf, Vector2.Zero], at + way * inside, inside);
    }

    /// <summary>
    /// The way <paramref name="angle"/> to the left of +z (X and Z), and the side to the left of a way.
    /// </summary>
    static Vector2 Way(float angle) => new(MathF.Sin(angle), MathF.Cos(angle));
    static Vector2 Side(Vector2 way) => new(way.Y, -way.X);
}
