using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;

namespace VehicleFramework.Display;

/// <summary>
/// Lines on a map. On the route plan's (<see cref="RouteMap"/>), which is made of interface nodes, they are pieces of a picture of a
/// horizontal line, each turned along its stretch (<see cref="UiNode.ImageAngle"/>); the game's own (<see cref="MapRoutes"/>) draws lines
/// itself and gets their points (<see cref="Rounded"/>). Host thread.
/// </summary>
static class RouteLines
{
    /// <summary>
    /// A line piece's box (pixels: the line pictures' size) and the length of route it covers, for the rough lines; for a curve, how
    /// far apart its pieces sit along it and how long each is (pixels: they overlap), and the most pieces one has.
    /// </summary>
    const float Piece = 32, Chord = 24, Step = 8, Dab = 11;
    const int MostDabs = 400;
    /// <summary>
    /// The most pieces of one rough line, a rough line's stretch shorter than this share of <see cref="Chord"/> is skipped, and how a curve
    /// is smoothed (points nearer than the first many pixels dropped, corners cut the second many times).
    /// </summary>
    const float MinStretch = 0.6f, CurveApart = 12;
    const int MostPieces = 500, CurveRounds = 3;

    static (string Thin, string Thick)? s_lines;

    /// <summary>
    /// Finds the line pictures in the mod's folder (once).
    /// </summary>
    public static void Files(ModContext mod) => s_lines ??= (Path.Combine(mod.Folder, "ui", "line3.png"), Path.Combine(mod.Folder, "ui", "line5.png"));

    /// <summary>
    /// A piece's <see cref="UiNode.ImageAngle"/> for a stretch at <paramref name="angle"/>: never exactly 0, which sets no angle on the control
    /// at all, so every piece's control is given its angle.
    /// </summary>
    static float Turned(float angle) => angle == 0 ? 1e-4f : angle;

    /// <summary>
    /// A line along world points: picture pieces of <see cref="Piece"/> pixels, each turned along its stretch.
    /// </summary>
    public static void Line(UiNode map, string id, Vector2[] world, Func<Vector2, Vector2> place, Vector4 colour, bool thick)
    {
        if (world.Length < 2 || s_lines is not { } lines) return;

        var points = Smooth(world, place);
        var from = points[0];
        int piece = 0;
        for (int k = 1; k < points.Count && piece < MostPieces; k++)
        {
            var to = points[k];
            float length = Vector2.Distance(from, to);
            if (length < Chord * MinStretch && k < points.Count - 1) continue;

            // A long stretch takes several pieces.
            float angle = MathF.Atan2(to.Y - from.Y, to.X - from.X);
            int count = Math.Max(1, (int)MathF.Ceiling(length / Chord));
            for (int i = 0; i < count; i++)
            {
                var middle = Vector2.Lerp(from, to, (i + 0.5f) / count);
                map.Children.Add(new UiNode($"vehicle-routes-{id}-{piece++}", UiNodeKind.Image)
                {
                    Image = thick ? lines.Thick : lines.Thin, Tint = colour, Pickable = false,
                    ImageAngle = Turned(angle),
                    Placement = new UiPlacement(Piece, Piece, middle.X - Piece / 2, middle.Y - Piece / 2),
                });
            }

            from = to;
        }
    }

    /// <summary>
    /// One smooth curve along world points (<see cref="Dabs"/>). A curve that grows keeps the pieces it has.
    /// </summary>
    public static void Curve(UiNode map, string id, Vector2[] world, Func<Vector2, Vector2> place, Vector4 colour, bool thick)
    {
        if (s_lines is not { } lines) return;

        int piece = 0;
        foreach (var dab in Dabs(world, place, MostDabs))
        {
            map.Children.Add(new UiNode($"vehicle-routes-{id}-{piece++}", UiNodeKind.Image)
            {
                Image = thick ? lines.Thick : lines.Thin, Tint = colour, Pickable = false,
                ImageAngle = Turned(dab.Angle),
                Placement = new UiPlacement(dab.Box.Width, dab.Box.Height, dab.Box.X, dab.Box.Y),
            });
        }
    }

    /// <summary>
    /// The points of the same curve in the world, for a map that draws it at any zoom: those nearer than <paramref name="apart"/> (units) to the
    /// last dropped.
    /// </summary>
    public static Vector2[] Rounded(Vector2[] world, float apart) => [.. Smooth(world, p => p, apart, CurveRounds)];

    /// <summary>
    /// The pieces of a smooth curve along world points: the way's points on screen thinned out and rounded off, then pieces of the line picture
    /// squeezed to <see cref="Dab"/> pixels every <see cref="Step"/> along it from its start, each turned along the curve there (radians about
    /// its box's middle). It shows where the way goes, not its every turn.
    /// </summary>
    internal static IEnumerable<(UiRect Box, float Angle)> Dabs(Vector2[] world, Func<Vector2, Vector2> place, int most)
    {
        if (world.Length < 2) yield break;

        var points = Smooth(world, place, CurveApart, CurveRounds);
        float total = 0;
        for (int k = 1; k < points.Count; k++) total += Vector2.Distance(points[k - 1], points[k]);

        // Longer than the pieces allow: they sit farther apart and are longer.
        float step = MathF.Max(Step, total / most), dab = Dab * step / Step;
        int piece = 0, at = 1;
        float before = 0;
        for (float along = step / 2; along < total && at < points.Count; along += step)
        {
            float length = Vector2.Distance(points[at - 1], points[at]);
            while (before + length < along && at < points.Count - 1)
            {
                before += length;
                at++;
                length = Vector2.Distance(points[at - 1], points[at]);
            }

            if (length <= 0) continue;

            var middle = Vector2.Lerp(points[at - 1], points[at], Math.Clamp((along - before) / length, 0, 1));
            if (piece++ >= most) break;

            float angle = MathF.Atan2(points[at].Y - points[at - 1].Y, points[at].X - points[at - 1].X);
            yield return (new UiRect(middle.X - dab / 2, middle.Y - Piece / 2, dab, Piece), angle);
        }
    }

    /// <summary>
    /// A line's points as placed, rounded off: the points nearer than <paramref name="apart"/> to the last dropped, then each
    /// corner cut <paramref name="rounds"/> times (a quarter in from either end of every stretch), so the grid's steps and the
    /// stitches of a planned way read as a curve.
    /// </summary>
    static List<Vector2> Smooth(Vector2[] world, Func<Vector2, Vector2> place, float apart = 5, int rounds = 2)
    {
        var points = new List<Vector2> { place(world[0]) };
        for (int k = 1; k < world.Length; k++)
        {
            var p = place(world[k]);
            if (Vector2.Distance(points[^1], p) >= apart || k == world.Length - 1) points.Add(p);
        }

        for (int round = 0; round < rounds && points.Count > 2; round++)
        {
            var cut = new List<Vector2>(points.Count * 2) { points[0] };
            for (int k = 0; k + 1 < points.Count; k++)
            {
                cut.Add(Vector2.Lerp(points[k], points[k + 1], 0.25f));
                cut.Add(Vector2.Lerp(points[k], points[k + 1], 0.75f));
            }

            cut.Add(points[^1]);
            points = cut;
        }

        return points;
    }
}
