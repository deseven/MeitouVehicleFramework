using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;

namespace VehicleFramework.Display;

/// <summary>
/// Lines on a map made of interface nodes: pieces of a picture of a horizontal line, each turned along its stretch
/// (<see cref="UiNode.ImageAngle"/>). For the route plan's map (<see cref="RouteMap"/>) and the routes
/// on the game's own (<see cref="MapRoutes"/>). Host thread.
/// </summary>
static class RouteLines
{
    /// <summary>
    /// A line piece's box (pixels: the line pictures' size) and the length of route it covers, for the rough lines; for a curve, how
    /// far apart its pieces sit along it and how long each is (pixels: they overlap), and the most pieces one has.
    /// </summary>
    const float Piece = 32, Chord = 24, Step = 8, Dab = 11;
    public const int MostDabs = 400;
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
    /// Whether <paramref name="at"/> lies in <paramref name="view"/> or within a piece of it.
    /// </summary>
    static bool Near(UiRect view, Vector2 at) =>
        at.X >= view.X - Piece && at.Y >= view.Y - Piece && at.X <= view.X + view.Width + Piece && at.Y <= view.Y + view.Height + Piece;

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
    /// One smooth curve along world points: the way's points on screen thinned out and rounded off, then pieces of the line picture
    /// squeezed to <see cref="Dab"/> pixels every <see cref="Step"/> along it from its start, each turned along the curve there. A
    /// curve that grows keeps the pieces it has. It shows where the way goes, not its every turn. With <paramref name="within"/> (a
    /// rectangle in the placed points' space) only what lies in it is drawn, and <paramref name="most"/> pieces go to that part.
    /// </summary>
    public static void Curve(UiNode map, string id, Vector2[] world, Func<Vector2, Vector2> place, Vector4 colour, bool thick, int most = MostDabs,
        UiRect? within = null)
    {
        if (world.Length < 2 || s_lines is not { } lines) return;

        var points = Smooth(world, place, CurveApart, CurveRounds);
        float total = 0, shown = 0;
        for (int k = 1; k < points.Count; k++)
        {
            float stretch = Vector2.Distance(points[k - 1], points[k]);
            total += stretch;
            if (within is not { } view || Near(view, points[k - 1]) || Near(view, points[k])) shown += stretch;
        }

        // Longer than the pieces allow: they sit farther apart and are longer.
        float step = MathF.Max(Step, shown / Math.Max(1, most)), dab = Dab * step / Step;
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
            if (within is { } part && !Near(part, middle)) continue;
            if (piece >= most) break;

            float angle = MathF.Atan2(points[at].Y - points[at - 1].Y, points[at].X - points[at - 1].X);
            map.Children.Add(new UiNode($"vehicle-routes-{id}-{piece++}", UiNodeKind.Image)
            {
                Image = thick ? lines.Thick : lines.Thin, Tint = colour, Pickable = false,
                ImageAngle = Turned(angle),
                Placement = new UiPlacement(dab, Piece, middle.X - dab / 2, middle.Y - Piece / 2),
            });
        }
    }

    /// <summary>
    /// A line's points on screen, rounded off: the points nearer than <paramref name="apart"/> pixels to the last dropped, then each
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
