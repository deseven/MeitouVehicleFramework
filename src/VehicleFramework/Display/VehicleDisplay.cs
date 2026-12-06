using Meitou.Modding;
using VehicleFramework.Audio;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicles' display and interface: drawn, heard and put in the navmesh each frame, picked, selected and
/// given their menus, their info window and their build floors, through the engine's mod hooks. Host thread.
/// </summary>
sealed class VehicleDisplay(ModContext mod)
{
    /// <summary>
    /// The snapshot of the last frame (immutable), what the menus, panels and window read between frames.
    /// </summary>
    internal WorldSnapshot? Shown { get; private set; }

    /// <summary>
    /// The vehicle selected by a left click (its panel shown), null for none or a vehicle that is gone.
    /// </summary>
    internal VehicleId? Selected => _panelFrame >= _frames - 1 ? _panelVehicle : null;

    internal VehicleInfoWindow Info => field ??= new VehicleInfoWindow(mod, this, _revs);

    /// <summary>
    /// The running engines' speed and load, which the drawing's exhaust and the engine sounds follow.
    /// </summary>
    readonly EngineRevs _revs = new();
    VehicleDrawing Drawing => field ??= new VehicleDrawing(mod, _revs);
    VehicleEngineAudio Engines => field ??= new VehicleEngineAudio(mod, _revs);
    VehicleRotorAudio Rotors => field ??= new VehicleRotorAudio(mod);
    VehicleHornAudio Horns => field ??= new VehicleHornAudio(mod);
    BlastEffects Blasts => field ??= new BlastEffects(mod);
    TyreTracks Tracks { get; } = new();
    readonly VehicleNav _nav = new(mod);
    /// <summary>
    /// The frames counted, and the vehicle whose panel the host last asked for and in which frame: the host asks for the selected object's panel
    /// every frame, so a vehicle asked for in this frame or the last is the selected one.
    /// </summary>
    long _frames, _panelFrame = -2;
    VehicleId _panelVehicle;

    internal void Register()
    {
        mod.AddFrame(Frame);
        mod.AddWorldObjects(VehiclePicks.Pick);
        mod.AddWorldPress(context => VehiclePicks.DeckPress(context, mod.Interface));
        var menus = new VehicleMenus(mod, this, _revs);
        mod.AddObjectPanels(menus.Panel);
        mod.AddUi(menus);
        UiPatches.Install(mod);
        mod.AddUi(new RouteMap(mod));
        mod.AddUi(new MapRoutes(mod));
        Info.Register();
        mod.AddPlacementRule(new PlacementRule { Refuse = Refuse });
        VehicleConsole.Register(mod, Info);
        VehicleIntro.Register(mod);
        VehicleLamps.Install(mod);
        TyreTracks.Install(mod);
        HullWakes.Install(mod);
        JobLabels.Install(mod, () => Shown);
        mod.AddKeyAction("test-break", "Break vehicle (test, Shift; +Ctrl: in 5 s)", context => Test(context, destroy: false), Meitou.Game.Host.Input.Key.Z);
        mod.AddKeyAction("test-destroy", "Destroy vehicle (test, Shift; +Ctrl: in 5 s)", context => Test(context, destroy: true), Meitou.Game.Host.Input.Key.X);
    }

    /// <summary>
    /// The test keys (Z and X by default), which act only with Shift held so that nobody presses them by accident: the selected
    /// vehicle, else each vehicle a selected character rides or stands on the deck of, is broken (damaged down to
    /// <see cref="VehicleDefinition.BrokenAt"/>; nothing for one broken already) or destroyed; with Ctrl held too, 5 s of game time
    /// later. Nothing while <see cref="VehicleDebug"/> is off.
    /// </summary>
    void Test(Meitou.Game.Host.Input.ModKeyContext context, bool destroy)
    {
        if (!VehicleDebug.On || !context.Shift) return;

        foreach (var v in context.Snapshot.Vehicles)
        {
            bool picked = Selected is { } id ? v.Id == id : context.Selected.Any(c => v.Riders.Contains(c) || v.Aboard.Contains(c));
            if (!picked || v.Destroyed) continue;

            if (context.Ctrl) _fuses[v.Id] = (FuseSeconds, destroy);
            else if (Hit(v, destroy, context.Tick) is { } hit) context.Enqueue(hit);
        }
    }

    /// <summary>
    /// The damage that breaks or destroys <paramref name="v"/>; null for none to deal; for <paramref name="tick"/>.
    /// </summary>
    internal static DamageVehicle? Hit(VehicleSnapshot v, bool destroy, long tick)
    {
        float health = v.Definition.Health, damage = destroy ? health : (v.Health - (1 - v.Definition.BrokenAt)) * health + BreakMargin * health;
        return v.Destroyed || !destroy && v.Broken || damage <= 0 ? null : new DamageVehicle(v.Id, damage) { Tick = tick };
    }

    /// <summary>
    /// The vehicles a test key lit with Ctrl and Shift: the game seconds each has left and what happens then.
    /// </summary>
    const float FuseSeconds = 5;

    /// <summary>
    /// The health, as a share of the vehicle's full health, a test break leaves above the breaking line.
    /// </summary>
    const float BreakMargin = 0.01f;

    readonly Dictionary<VehicleId, (float Left, bool Destroy)> _fuses = [];

    void Fuses(ModFrame frame)
    {
        foreach (var (id, (left, destroy)) in _fuses.ToArray())
        {
            float now = left - (float)(frame.Seconds * frame.Speed);
            if (now > 0)
            {
                _fuses[id] = (now, destroy);
                continue;
            }

            _fuses.Remove(id);
            if (frame.Snapshot.Vehicles.FirstOrDefault(v => v.Id == id) is { } v && Hit(v, destroy, mod.Tick) is { } hit) mod.Enqueue(hit);
        }
    }

    void Frame(ModFrame frame)
    {
        Shown = frame.Snapshot;
        _frames++;
        _revs.Update(frame);
        Drawing.Draw(frame);
        Engines.Update(frame);
        Rotors.Update(frame);
        Horns.Update(frame);
        if (_fuses.Count > 0) Fuses(frame);
        Blasts.Update(frame);
        Tracks.Update(frame);
        _nav.Update(frame.Snapshot);
        Info.Sync();
    }

    internal void PanelAsked(VehicleId id) => (_panelVehicle, _panelFrame) = (id, _frames);

    /// <summary>
    /// The text refusing a building on a vehicle's deck that the deck does not carry (furniture and turrets only, on any of its levels, off its
    /// stairs: what the framework moves with a deck); null for anything else.
    /// </summary>
    string? Refuse(PlacementAsk ask)
    {
        if (ask.Carrier is not { } carrier || VehicleState.Vehicle(carrier) is not { } id) return null;
        if (Shown?.Vehicles.FirstOrDefault(v => v.Id == id) is { } vehicle && OnStairs(vehicle, ask.Position, VehicleState.Level(carrier), ask.Hull))
            return Texts.Tr("Nothing can be built on stairs or in a stairwell.");

        var b = ask.Building;
        if (b.IsInteriorFurniture || b.IsExteriorFurniture || b.HasGunTurret) return null;

        return Texts.Tr("Only furniture and turrets can be built on a vehicle.");
    }

    /// <summary>
    /// Whether a building at <paramref name="at"/> (the world) with the footprint <paramref name="hull"/> (the world's x and z; null: its centre
    /// alone) takes any place on deck level <paramref name="level"/> of <paramref name="v"/> where stairs take its floor or its way: in a stairwell
    /// coming up to it or under stairs going up from it where they are too low to walk under (<see cref="DeckCut"/>), or on the landing at the
    /// stairs' end on it.
    /// </summary>
    internal static bool OnStairs(VehicleSnapshot v, System.Numerics.Vector3 at, int level, IReadOnlyList<System.Numerics.Vector2>? hull = null)
    {
        if (v.Definition.Deck is not { Levels.Count: > 0 } deck) return false;

        var back = System.Numerics.Quaternion.Conjugate(v.Rotation);
        var local = System.Numerics.Vector3.Transform(at - v.Position, back);
        var outline = hull is { Count: >= 3 } ? Outline(v, hull, back) : null;
        foreach (var taken in DeckCut.On(deck, level).Select(c => c.Box).Concat(DeckCut.Landings(deck, level)))
            if (taken.Inside(local.X, local.Z) || outline is not null && Meets(taken, outline)) return true;

        return false;
    }

    /// <summary>
    /// <paramref name="hull"/> (the world's x and z) in the vehicle's space (x and z).
    /// </summary>
    static System.Numerics.Vector2[] Outline(VehicleSnapshot v, IReadOnlyList<System.Numerics.Vector2> hull, System.Numerics.Quaternion back)
    {
        var outline = new System.Numerics.Vector2[hull.Count];
        for (int i = 0; i < hull.Count; i++)
        {
            var p = System.Numerics.Vector3.Transform(new System.Numerics.Vector3(hull[i].X, v.Position.Y, hull[i].Y) - v.Position, back);
            outline[i] = new(p.X, p.Z);
        }

        return outline;
    }

    /// <summary>
    /// Whether the convex outline <paramref name="outline"/> overlaps <paramref name="rect"/> (more than touching it): no axis of the rectangle or
    /// of an edge of the outline parts them.
    /// </summary>
    static bool Meets(Rect rect, System.Numerics.Vector2[] outline)
    {
        System.Numerics.Vector2[] corners = [new(rect.X0, rect.Z0), new(rect.X1, rect.Z0), new(rect.X1, rect.Z1), new(rect.X0, rect.Z1)];
        if (Parted(System.Numerics.Vector2.UnitX, corners, outline) || Parted(System.Numerics.Vector2.UnitY, corners, outline)) return false;

        for (int i = 0; i < outline.Length; i++)
        {
            var edge = outline[(i + 1) % outline.Length] - outline[i];
            if (edge != System.Numerics.Vector2.Zero && Parted(new(-edge.Y, edge.X), corners, outline)) return false;
        }

        return true;
    }

    /// <summary>
    /// Whether the two point sets' spans along <paramref name="axis"/> meet at most at an end.
    /// </summary>
    static bool Parted(System.Numerics.Vector2 axis, System.Numerics.Vector2[] a, System.Numerics.Vector2[] b)
    {
        var (a0, a1) = Span(axis, a);
        var (b0, b1) = Span(axis, b);
        return a1 <= b0 || b1 <= a0;
    }

    static (float Min, float Max) Span(System.Numerics.Vector2 axis, System.Numerics.Vector2[] points)
    {
        float min = float.MaxValue, max = float.MinValue;
        foreach (var p in points)
        {
            float d = System.Numerics.Vector2.Dot(axis, p);
            (min, max) = (MathF.Min(min, d), MathF.Max(max, d));
        }

        return (min, max);
    }
}
