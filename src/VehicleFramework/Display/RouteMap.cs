using System.Globalization;
using System.Numerics;
using Meitou.Game.Ui;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The route plan on screen: while a vehicle's way is worked out, the game's map picture in the middle of the
/// screen over everything, the game's interface hidden, and each candidate drawn on it as it is driven ahead: grey while in the works,
/// yellow once it reaches the goal, red when it fails; at the end the one taken in bright green and thicker, and the map fades out
/// over a second (the vehicle is on its way by then). The game is held paused while the map shows a plan in the works. The map shows the part of the world the candidates cross. Host thread; it reads
/// <see cref="PlanProgress"/> only.
/// </summary>
sealed class RouteMap(ModContext mod) : IUiExtension
{
    /// <summary>
    /// The map's share of the screen's height, how long a plan must take before the map shows (s: a short move's plan is done first),
    /// and how long the map fades out (s).
    /// </summary>
    const float MapShare = 0.8f, ShowAfter = 0.6f, FadeSeconds = 1;
    /// <summary>
    /// The world's half extent (units: the map picture spans it, +X right and +Z down), the least share of the world's width the map
    /// shows, and how much wider than the candidates' box it shows.
    /// </summary>
    const float Extent = 147456, LeastShare = 0.08f, Margin = 1.8f;
    /// <summary>
    /// A line piece's box (pixels: the line pictures' size) and the length of route it covers, for the rough lines; for a curve, how
    /// far apart its pieces sit along it and how long each is (pixels: they overlap), and the most pieces one has.
    /// </summary>
    const float Piece = 32, Chord = 24, Step = 8, Dab = 11;
    const int MostDabs = 400;
    /// <summary>
    /// The map frame's padding round the picture (pixels), the most pieces of one rough line, a rough line's stretch shorter than this share of
    /// <see cref="Chord"/> is skipped, and how a curve is smoothed (points nearer than the first many pixels dropped, corners cut the second many times).
    /// </summary>
    const float FramePadding = 6, MinStretch = 0.6f, CurveApart = 12;
    const int MostPieces = 500, CurveRounds = 3;
    /// <summary>
    /// The size (pixels) of the start's and the goal's marks, and the period of the reading squares' pulse (ms per radian).
    /// </summary>
    const float FromMark = 10, GoalMark = 14, PulseScale = 160;

    static readonly Vector4 Probing = new(0.85f, 0.9f, 1, 0.35f);
    static readonly Vector4 Working = new(0.72f, 0.72f, 0.72f, 1), Rough = new(0.55f, 0.55f, 0.55f, 0.45f), Reached = new(1, 0.85f, 0.15f, 1),
        Failed = new(0.95f, 0.2f, 0.15f, 1), Taken = new(0.3f, 1, 0.3f, 1);

    string _frame = "", _mark = "", _reading = "";
    Vector2 _low, _high;
    PlanProgress? _shown;
    bool? _interfaceWas;
    /// <summary>
    /// The game held paused while the map shows a plan in the works: the world does not go on round the waiting vehicle.
    /// </summary>
    ModPauseHold? _pause;

    public string Id => "vehicle-routes";

    public void Register(UiRegistration registration)
    {
        _frame = registration.RegisterStyle("route-frame", new UiStyle { Background = new Vector4(0, 0, 0, 0.75f) });
        _mark = registration.RegisterStyle("route-mark", new UiStyle { Background = new Vector4(1, 1, 1, 1) });
        _reading = registration.RegisterStyle("route-reading", new UiStyle { Background = new Vector4(0.85f, 0.92f, 1, 0.22f) });
        registration.Contribute(UiSlots.Overlay, Build);
        registration.AddKeyInput(Key);
    }

    /// <summary>
    /// Esc while the map shows a plan in the works calls the plan off (and the vehicle's order with it).
    /// </summary>
    bool Key(UiKeyInput input)
    {
        if (!input.Cancel || _shown is not { Done: false, Cancelled: false } plan || !ReferenceEquals(plan, PlanProgress.Latest)) return false;

        plan.Cancel();
        return true;
    }

    /// <summary>
    /// The map with the newest plan's candidates, or an empty node; hides the game's interface while it shows and puts it back after.
    /// </summary>
    UiNode Build(UiFrameContext context)
    {
        var plan = PlanProgress.Latest;
        long now = Environment.TickCount64;
        float fade = plan is { Done: true } ? 1 - (now - plan.DoneAt) / (FadeSeconds * 1000) : 1;
        bool show = plan is { Cancelled: false } && fade > 0 && (ReferenceEquals(plan, _shown) || !plan.Done && now - plan.StartedAt > ShowAfter * 1000);
        if (!show || plan is null || plan.Done)
        {
            _pause?.Release();
            _pause = null;
        }

        if (!show || plan is null)
        {
            if (_shown is not null && _interfaceWas is { } was) UiPatches.Hide(was);

            (_shown, _interfaceWas) = (null, null);
            return new UiNode("vehicle-routes") { Visible = false, Pickable = false };
        }

        if (!ReferenceEquals(plan, _shown)) (_shown, _interfaceWas, _low, _high) = (plan, UiPatches.Hide(true), plan.From, plan.From);
        if (!plan.Done) _pause ??= mod.Interface.HoldPause();

        float side = context.Viewport.Height * MapShare;
        var candidates = plan.Candidates();
        var (corner, span) = Region(plan, candidates, ref _low, ref _high);
        var root = new UiNode("vehicle-routes")
        {
            Flow = UiFlow.Absolute, Pickable = false, ShowWithHudHidden = true, Animated = true, Layer = UiOverlayLayer.Popup, Opacity = Math.Clamp(fade, 0, 1),
        };
        var map = new UiNode("vehicle-routes-map")
        {
            Flow = UiFlow.Absolute, Pickable = false, Style = _frame,
            Placement = new UiPlacement(side + 2 * FramePadding, side + 2 * FramePadding, new UiLength(-side / 2 - FramePadding, 0.5f), new UiLength(-side / 2 - FramePadding, 0.5f)),
        };
        root.Children.Add(map);
        Files();
        float u = (corner.X + Extent) / (2 * Extent), v = (corner.Y + Extent) / (2 * Extent), share = span / (2 * Extent);
        map.Children.Add(new UiNode("vehicle-routes-picture", UiNodeKind.Image)
        {
            Argument = UiPatches.Map, Pickable = false, ImageCrop = UiImageCrop.Uv(u, v, u + share, v + share), Placement = new UiPlacement(side, side, FramePadding, FramePadding),
        });

        Vector2 Place(Vector2 world) => new Vector2(FramePadding) + (world - corner) / span * side;

        // The ground being read for the searches: its squares lit, pulsing, until they are in.
        float pulse = 0.5f + 0.5f * MathF.Sin(now / PulseScale);
        int square = 0;
        foreach (var reading in GroundKinds.Reading())
        {
            Vector2 a = Vector2.Clamp(Place(reading), new Vector2(FramePadding), new Vector2(FramePadding + side));
            Vector2 b = Vector2.Clamp(Place(reading + new Vector2(GroundKinds.Square)), new Vector2(FramePadding), new Vector2(FramePadding + side));
            if (b.X - a.X < 1 || b.Y - a.Y < 1) continue;

            map.Children.Add(new UiNode($"vehicle-routes-reading-{square++}")
            {
                Style = _reading, Pickable = false, Opacity = 0.35f + 0.65f * pulse, Placement = new UiPlacement(b.X - a.X, b.Y - a.Y, a.X, a.Y),
            });
        }

        // The searches' rough lines under the candidates' curves, and what ended nowhere under what goes on.
        for (int k = 0; k < candidates.Length; k++)
        {
            var c = candidates[k];
            if (plan.Done && k == plan.Chosen) continue;

            Line(map, $"probe-{k}", c.Probe, Place, Probing, false);
            if (!c.Reached && !c.Failed) Line(map, $"rough-{k}", c.Way, Place, Rough, false);
        }

        var deadEnds = plan.DeadEnds();
        for (int k = 0; k < deadEnds.Length; k++) Curve(map, $"dead-{k}", deadEnds[k], Place, Failed, false);

        for (int pass = 0; pass < 3; pass++)
        {
            for (int k = 0; k < candidates.Length; k++)
            {
                var c = candidates[k];
                if (plan.Done && k == plan.Chosen || pass != (c.Failed ? 0 : c.Reached ? 2 : 1)) continue;

                Curve(map, $"driven-{k}", c.Driven, Place, c.Failed ? Failed : c.Reached ? Reached : Working, false);
            }
        }

        // The one taken last, over the others.
        if (plan.Done && plan.Chosen >= 0 && plan.Chosen < candidates.Length) Curve(map, "taken", candidates[plan.Chosen].Driven, Place, Taken, true);

        Mark(map, "from", Place(plan.From), FromMark);
        Mark(map, "goal", Place(plan.Goal), GoalMark);
        return root;
    }

    /// <summary>
    /// The square of the world the map shows (its corner of least X and Z, and its side): round the candidates, the start and the goal,
    /// <see cref="Margin"/> times wider, at least <see cref="LeastShare"/> of the world and within it.
    /// </summary>
    static (Vector2 Corner, float Span) Region(PlanProgress plan, PlanProgress.Candidate[] candidates, ref Vector2 low, ref Vector2 high)
    {
        // The box only grows while a plan shows: the map does not zoom in and out as the searches' reach comes and goes.
        (low, high) = (Vector2.Min(low, Vector2.Min(plan.From, plan.Goal)), Vector2.Max(high, Vector2.Max(plan.From, plan.Goal)));
        foreach (var c in candidates)
        {
            foreach (var p in c.Way) (low, high) = (Vector2.Min(low, p), Vector2.Max(high, p));
            foreach (var p in c.Driven) (low, high) = (Vector2.Min(low, p), Vector2.Max(high, p));
            foreach (var p in c.Probe) (low, high) = (Vector2.Min(low, p), Vector2.Max(high, p));
        }

        float span = Math.Clamp(MathF.Max(high.X - low.X, high.Y - low.Y) * Margin, 2 * Extent * LeastShare, 2 * Extent);
        var corner = (low + high) / 2 - new Vector2(span / 2);
        corner = Vector2.Clamp(corner, new Vector2(-Extent), new Vector2(Extent - span));
        return (corner, span);
    }

    /// <summary>
    /// A line along world points: picture pieces of <see cref="Piece"/> pixels, each turned along its stretch (<see cref="UiPatches"/>).
    /// </summary>
    static void Line(UiNode map, string id, Vector2[] world, Func<Vector2, Vector2> place, Vector4 colour, bool thick)
    {
        if (world.Length < 2 || !UiPatches.Turns || s_lines is not { } lines) return;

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
                    Argument = UiPatches.Turn + (angle == 0 ? 1e-4f : angle).ToString("0.####", CultureInfo.InvariantCulture),
                    Placement = new UiPlacement(Piece, Piece, middle.X - Piece / 2, middle.Y - Piece / 2),
                });
            }

            from = to;
        }
    }

    /// <summary>
    /// One smooth curve along world points: the way's points on screen thinned out and rounded off, then pieces of the line picture
    /// squeezed to <see cref="Dab"/> pixels every <see cref="Step"/> along it from its start, each turned along the curve there. A
    /// curve that grows keeps the pieces it has. It shows where the way goes, not its every turn.
    /// </summary>
    static void Curve(UiNode map, string id, Vector2[] world, Func<Vector2, Vector2> place, Vector4 colour, bool thick)
    {
        if (world.Length < 2 || !UiPatches.Turns || s_lines is not { } lines) return;

        var points = Smooth(world, place, CurveApart, CurveRounds);
        float total = 0;
        for (int k = 1; k < points.Count; k++) total += Vector2.Distance(points[k - 1], points[k]);

        // Longer than the pieces allow: they sit farther apart and are longer.
        float step = MathF.Max(Step, total / MostDabs), dab = Dab * step / Step;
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
            float angle = MathF.Atan2(points[at].Y - points[at - 1].Y, points[at].X - points[at - 1].X);
            map.Children.Add(new UiNode($"vehicle-routes-{id}-{piece++}", UiNodeKind.Image)
            {
                Image = thick ? lines.Thick : lines.Thin, Tint = colour, Pickable = false,
                Argument = UiPatches.Turn + (angle == 0 ? 1e-4f : angle).ToString("0.####", CultureInfo.InvariantCulture),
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

    void Mark(UiNode map, string id, Vector2 at, float size) =>
        map.Children.Add(new UiNode("vehicle-routes-" + id) { Style = _mark, Pickable = false, Placement = new UiPlacement(size, size, at.X - size / 2, at.Y - size / 2) });

    static (string Thin, string Thick)? s_lines;
    static bool s_looked;

    void Files()
    {
        if (s_looked) return;

        s_looked = true;
        s_lines = (Path.Combine(mod.Folder, "ui", "line3.png"), Path.Combine(mod.Folder, "ui", "line5.png"));
    }
}
