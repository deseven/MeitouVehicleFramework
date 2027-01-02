using System.Numerics;
using Meitou.Content;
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
    /// The map frame's padding round the picture (pixels).
    /// </summary>
    const float FramePadding = 6;
    /// <summary>
    /// The size (pixels) of the start's and the goal's marks, and the period of the reading squares' pulse (ms per radian).
    /// </summary>
    const float FromMark = 10, GoalMark = 14, PulseScale = 160;

    static readonly Vector4 Probing = new(0.85f, 0.9f, 1, 0.35f);
    static readonly Vector4 Working = new(0.72f, 0.72f, 0.72f, 1), Rough = new(0.55f, 0.55f, 0.55f, 0.45f), Reached = new(1, 0.85f, 0.15f, 1),
        Failed = new(0.95f, 0.2f, 0.15f, 1), Taken = new(0.3f, 1, 0.3f, 1);

    /// <summary>
    /// The game's map picture, the overview map's (<c>data/gui/gfx/GUI_Map.dds</c> of the install); "" when it is not there (no picture under the
    /// routes). Read in once on its first showing.
    /// </summary>
    static readonly Lazy<string> MapFile = new(() =>
        GameInstall.Locate() is { } install && Path.Combine(install.DataDirectory, "gui", "gfx", "GUI_Map.dds") is var path && File.Exists(path)
            ? path
            : "");

    string _frame = "", _mark = "", _reading = "";
    Vector2 _low, _high;
    PlanProgress? _shown;
    /// <summary>
    /// The game's interface hidden under the map. Once the player brings it back (F7, Esc) it stays, until the next plan's map.
    /// </summary>
    ModHiddenHold? _hidden;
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
    /// The newest plan when its map is to be seen: one in the works for long enough, or the one shown already until it has faded out; null for none.
    /// </summary>
    PlanProgress? Due()
    {
        var plan = PlanProgress.Latest;
        if (plan is not { Cancelled: false } || Fade(plan) <= 0) return null;
        if (ReferenceEquals(plan, _shown)) return plan;

        return !plan.Done && Environment.TickCount64 - plan.StartedAt > ShowAfter * 1000 ? plan : null;
    }

    /// <summary>
    /// How much of the map is left to see: all of it until the plan is done, then it fades out.
    /// </summary>
    static float Fade(PlanProgress plan) => plan.Done ? 1 - (Environment.TickCount64 - plan.DoneAt) / (FadeSeconds * 1000) : 1;

    /// <summary>
    /// Once a frame: the game goes on when the plan is done, and the interface comes back when its map is over. Only drawing the map hides and
    /// pauses, but letting go can't wait for it: the engine's --no-gpu loop draws nothing of a hidden interface, and a clean cinema picture neither.
    /// </summary>
    internal void Update()
    {
        var plan = Due();
        if (plan is null || plan.Done)
        {
            _pause?.Release();
            _pause = null;
        }

        if (plan is not null) return;

        _hidden?.Release();
        (_hidden, _shown) = (null, null);
    }

    /// <summary>
    /// The map with the newest plan's candidates, or an empty node; hides the game's interface and holds the game paused as it starts to show.
    /// </summary>
    UiNode Build(UiFrameContext context)
    {
        Update();
        if (Due() is not { } plan) return new UiNode("vehicle-routes") { Visible = false, Pickable = false };

        if (!ReferenceEquals(plan, _shown))
        {
            if (_hidden is not { Held: true }) _hidden = mod.Interface.HoldHidden();
            (_shown, _low, _high) = (plan, plan.From, plan.From);
        }

        if (!plan.Done) _pause ??= mod.Interface.HoldPause();

        float side = context.Viewport.Height * MapShare;
        var candidates = plan.Candidates();
        var (corner, span) = Region(plan, candidates, ref _low, ref _high);
        var root = new UiNode("vehicle-routes")
        {
            Flow = UiFlow.Absolute, Pickable = false, ShowWithHudHidden = true, Animated = true, Layer = UiOverlayLayer.Popup, Opacity = Math.Clamp(Fade(plan), 0, 1),
        };
        var map = new UiNode("vehicle-routes-map")
        {
            Flow = UiFlow.Absolute, Pickable = false, Style = _frame,
            Placement = new UiPlacement(side + 2 * FramePadding, side + 2 * FramePadding, new UiLength(-side / 2 - FramePadding, 0.5f), new UiLength(-side / 2 - FramePadding, 0.5f)),
        };
        root.Children.Add(map);
        RouteLines.Files(mod);
        float u = (corner.X + Extent) / (2 * Extent), v = (corner.Y + Extent) / (2 * Extent), share = span / (2 * Extent);
        map.Children.Add(new UiNode("vehicle-routes-picture", UiNodeKind.Image)
        {
            Image = MapFile.Value, Pickable = false, ImageCrop = UiImageCrop.Uv(u, v, u + share, v + share), Placement = new UiPlacement(side, side, FramePadding, FramePadding),
        });

        Vector2 Place(Vector2 world) => new Vector2(FramePadding) + (world - corner) / span * side;

        // The ground being read for the searches: its squares lit, pulsing, until they are in.
        float pulse = 0.5f + 0.5f * MathF.Sin(Environment.TickCount64 / PulseScale);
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

            RouteLines.Line(map, $"probe-{k}", c.Probe, Place, Probing, false);
            if (!c.Reached && !c.Failed) RouteLines.Line(map, $"rough-{k}", c.Way, Place, Rough, false);
        }

        var deadEnds = plan.DeadEnds();
        for (int k = 0; k < deadEnds.Length; k++) RouteLines.Curve(map, $"dead-{k}", deadEnds[k], Place, Failed, false);

        for (int pass = 0; pass < 3; pass++)
        {
            for (int k = 0; k < candidates.Length; k++)
            {
                var c = candidates[k];
                if (plan.Done && k == plan.Chosen || pass != (c.Failed ? 0 : c.Reached ? 2 : 1)) continue;

                RouteLines.Curve(map, $"driven-{k}", c.Driven, Place, c.Failed ? Failed : c.Reached ? Reached : Working, false);
            }
        }

        // The one taken last, over the others.
        if (plan.Done && plan.Chosen >= 0 && plan.Chosen < candidates.Length) RouteLines.Curve(map, "taken", candidates[plan.Chosen].Driven, Place, Taken, true);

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

    void Mark(UiNode map, string id, Vector2 at, float size) =>
        map.Children.Add(new UiNode("vehicle-routes-" + id) { Style = _mark, Pickable = false, Placement = new UiPlacement(size, size, at.X - size / 2, at.Y - size / 2) });
}
