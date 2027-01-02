using System.Globalization;
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Host.Input;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The dev tools' window, for whoever would rather not type: a Spawn page (every registered vehicle, by category, with a picture,
/// its figures and its templates) and a Debug page (the cheats, and what can be done to the selected vehicle). All it does goes through
/// <see cref="VehicleTools"/>, as the console's commands do. It is opened by its key, by its row under Mods in the game's debug menu or by
/// <c>vehicle-tools</c>, and stands at the screen's right: that menu, which a mod's row leaves open, is at the left, and what the window spawns
/// comes at the middle of the view. It is closed, and stays so, while the test tools are off (<see cref="VehicleDebug"/>). Its texts are English, as those of the game's own debug menu are. Host thread.
/// </summary>
sealed class VehicleToolsWindow(VehicleFrameworkMod framework, Func<WorldSnapshot?> shown, VehicleTools tools)
{
    #region Measures

    /// <summary>
    /// A page's room (no wider, or the window would cover the middle of a 4:3 screen, where vehicles are put), the status line's height under the
    /// tabs and what is left free of the screen right of the window (layout pixels).
    /// </summary>
    static readonly Vector2 s_page = new(650, 520);
    const float StatusHeight = 28, ScreenMargin = 10;

    /// <summary>
    /// The space round a page and between its columns, the height of a heading, and a cheat's row (layout pixels).
    /// </summary>
    const float Pad = WindowWidgets.Pad, Gap = 10, HeadHeight = 26, Row = WindowWidgets.RowHeight;

    /// <summary>
    /// The Spawn page's columns, the picture's panel (tall: a vehicle is seen from above with its nose up) and what is left
    /// free round the picture in it (layout pixels).
    /// </summary>
    const float CategoriesWidth = 140, KindsWidth = 150, PanelWidth = 140, PanelHeight = 236, PanelPad = 10;

    /// <summary>
    /// The Debug page's columns: the cheats' buttons and the templates' list; and that list's height (layout pixels).
    /// </summary>
    const float CheatWidth = 150, FitsWidth = 240, FitsHeight = 126;

    #endregion

    #region State

    /// <summary>
    /// The id of the category row that shows all of them.
    /// </summary>
    const string All = "";

    /// <summary>
    /// What the buttons of the Debug page send for a cheat, before its name.
    /// </summary>
    const string CheatAction = "cheat:";

    ModContext? _mod;

    /// <summary>
    /// The key that opens and closes the window.
    /// </summary>
    ModKeyAction? _key;

    /// <summary>
    /// The categories of the registered vehicles, worked out once each (<see cref="VehicleCategories.Of"/> fits a vehicle with its components).
    /// </summary>
    readonly Dictionary<string, VehicleCategory> _categories = new(StringComparer.Ordinal);

    /// <summary>
    /// The category shown (null: all), the vehicle picked and its template, and the template picked for the selected vehicle.
    /// </summary>
    VehicleCategory? _category;
    string? _kind;
    string _template = VehicleTemplate.Stock, _fit = VehicleTemplate.Stock;

    /// <summary>
    /// What the last action did, or why it did nothing.
    /// </summary>
    string _status = "";

    /// <summary>
    /// The middle of the camera's view and whether the game is paused, as of the last frame.
    /// </summary>
    Vector3 _target;
    bool _paused;

    /// <summary>
    /// The picked vehicle fitted with the picked template, kept until another is picked.
    /// </summary>
    (string Kind, string Template, VehicleDefinition Fitted)? _fitted;

    /// <summary>
    /// The keys the window is on, as the player reads them; empty when it is on none.
    /// </summary>
    internal string Keys => string.Join(" / ", _key?.Keys.Select(k => k.DisplayName()) ?? []);

    #endregion

    #region Opening

    internal void Register(ModContext mod)
    {
        _mod = mod;
        mod.AddWindow(VehicleToolsLayout.Screen, VehicleToolsLayout.Build(), Bind, e => Act(e.Widget, e.Action, e.Text));
        mod.AddDebugCommand("Vehicles: spawn, cheats", _ =>
        {
            Open();
            return "the Vehicles window is open; Esc here closes this menu";
        });
        mod.AddConsoleCommand("vehicle-tools", "vehicle-tools", "open the window of the vehicles' test tools: spawn any vehicle, switch the cheats", _ =>
        {
            Open();
            return "";
        });
        _key = mod.AddKeyAction("tools", "Vehicles window (spawn, cheats)", Toggle, Binding.Of(Key.D).With(KeyModifiers.Ctrl | KeyModifiers.Shift));
        mod.AddFrame(frame =>
        {
            (_target, _paused) = (frame.CameraTarget, frame.Paused);
            if (!VehicleDebug.On && mod.Interface.IsWindowOpen(VehicleToolsLayout.Screen)) mod.Interface.CloseWindow(VehicleToolsLayout.Screen);
        });
    }

    /// <summary>
    /// Opens the window; throws while the test tools are off.
    /// </summary>
    void Open()
    {
        VehicleDebug.Allowed();
        _status = "";
        _mod!.Interface.OpenWindow(VehicleToolsLayout.Screen);
    }

    void Toggle(ModKeyContext context)
    {
        if (_mod!.Interface.IsWindowOpen(VehicleToolsLayout.Screen)) _mod.Interface.CloseWindow(VehicleToolsLayout.Screen);
        else if (VehicleDebug.On) Open();
        else context.Frame?.Notify("vehicle-debug is off", error: true);
    }

    #endregion

    #region Acting

    /// <summary>
    /// What a widget's event does: a pick, or a button (<paramref name="action"/>). A row picked twice is spawned or fitted.
    /// </summary>
    internal void Act(string widget, string action, string text)
    {
        switch (widget)
        {
            case VehicleToolsLayout.Categories:
                _category = Enum.TryParse<VehicleCategory>(text, out var category) ? category : null;
                return;
            case VehicleToolsLayout.Kinds:
                if (_kind != text) (_kind, _template) = (text, VehicleTemplate.Stock);
                break;
            case VehicleToolsLayout.Templates:
                _template = text;
                break;
            case VehicleToolsLayout.Fits:
                _fit = text;
                break;
        }

        try
        {
            if (Done(widget, action) is { } told) _status = told;
        }
        catch (ArgumentException e)
        {
            _status = e.Message;
        }
    }

    /// <summary>
    /// Carries a button or a row picked twice out, and tells what it did; null when it was no more than a pick.
    /// </summary>
    string? Done(string widget, string action)
    {
        if (action == "select") return null;

        long tick = _mod!.Tick;
        bool twice = action == "accept";
        if (action.StartsWith(CheatAction, StringComparison.Ordinal) && Enum.TryParse<VehicleCheat>(action[CheatAction.Length..], out var cheat))
            return tools.Switch(cheat, "", tick, _mod.Enqueue);
        if (action == VehicleToolsLayout.Spawn || twice && widget is (VehicleToolsLayout.Kinds or VehicleToolsLayout.Templates))
            return _kind is null ? null : Waits(tools.Spawn(_kind + ":" + _template, _target, tick, _mod.Enqueue));
        if (action == VehicleToolsLayout.Refit || twice && widget == VehicleToolsLayout.Fits) return tools.Template([_fit], tick, _mod.Enqueue);

        return action switch
        {
            VehicleToolsLayout.Clone => Waits(tools.Clone("", _target, tick, _mod.Enqueue)),
            VehicleToolsLayout.Recover => Waits(tools.Recover("", _target, tick, _mod.Enqueue)),
            VehicleToolsLayout.Despawn => Waits(tools.Despawn("", tick, _mod.Enqueue)),
            VehicleToolsLayout.Fill or VehicleToolsLayout.Empty => Waits(tools.Fill(action == VehicleToolsLayout.Fill, tick, _mod.Enqueue)),
            VehicleToolsLayout.Steam or VehicleToolsLayout.Cool => Waits(tools.Heat(action == VehicleToolsLayout.Steam, tick, _mod.Enqueue)),
            _ => null,
        };
    }

    /// <summary>
    /// <paramref name="told"/>, and while the game is paused that it is yet to come: the world takes such a command at its next tick.
    /// </summary>
    string Waits(string told) => _paused ? told + ", once the game goes on" : told;

    #endregion

    #region Drawing

    internal void Bind(UiWindowBind bind)
    {
        var b = bind.Bindings;
        float scale = bind.UiScale;
        var tabs = s_page + new Vector2(2 * VehicleWindow.TabsSide, VehicleWindow.TabsHeader + VehicleWindow.TabsTop + VehicleWindow.TabsBottom);
        var size = tabs + new Vector2(2 * Pad + VehicleWindowLayout.FrameLeft + VehicleWindowLayout.FrameRight,
            2 * Pad + StatusHeight + VehicleWindowLayout.FrameTop + VehicleWindowLayout.FrameBottom);
        size *= scale;
        b.TemplateScale = scale;
        b.WindowPosition = new(MathF.Floor(bind.ScreenSize.X - size.X - ScreenMargin * scale), MathF.Floor((bind.ScreenSize.Y - size.Y) / 3));
        b.Positions[VehicleToolsLayout.Root] = new(0, 0, size.X, size.Y);
        b.Text[VehicleToolsLayout.Root] = "VEHICLES";
        bind.Place(VehicleToolsLayout.Tabs, Pad, Pad, tabs.X, tabs.Y);
        foreach (string page in (string[])[VehicleToolsLayout.SpawnPage, VehicleToolsLayout.DebugPage])
            bind.Place(page, VehicleWindow.TabsSide, VehicleWindow.TabsHeader + VehicleWindow.TabsTop, s_page.X, s_page.Y);
        Text(bind, VehicleToolsLayout.Status, _status, 2 * Pad, Pad + tabs.Y + Pad / 2, tabs.X - 2 * Pad, StatusHeight);
        BindSpawn(bind);
        BindDebug(bind);
    }

    /// <summary>
    /// The Spawn page's left: the categories and the vehicles of the one shown.
    /// </summary>
    void BindSpawn(UiWindowBind bind)
    {
        const float kindsAt = Pad + CategoriesWidth + Gap, right = kindsAt + KindsWidth, listAt = Pad + HeadHeight;
        float listHeight = s_page.Y - listAt - Pad;
        Text(bind, VehicleToolsLayout.CategoriesHead, "CATEGORY", Pad, Pad, CategoriesWidth, HeadHeight);
        Text(bind, VehicleToolsLayout.KindsHead, "VEHICLE", kindsAt, Pad, KindsWidth, HeadHeight);
        var all = framework.Definitions.Values;
        List(bind, VehicleToolsLayout.Categories,
            [
                new(All, Counted("All", all.Count())),
                .. all.GroupBy(Category).OrderBy(g => g.Key).Select(g => new UiListItem(g.Key.ToString(), Counted(VehicleCategories.Caption(g.Key), g.Count()))),
            ], _category?.ToString() ?? All, Pad, listAt, CategoriesWidth, listHeight);
        List(bind, VehicleToolsLayout.Kinds,
            [
                .. all.Where(d => _category is not { } only || Category(d) == only)
                    .Select(d => new UiListItem(d.Id, d.Text(d.Name)))
                    .OrderBy(i => i.Caption, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(i => i.Id, StringComparer.Ordinal),
            ], _kind, kindsAt, listAt, KindsWidth, listHeight);
        BindPicked(bind, right + Gap);
    }

    /// <summary>
    /// The Spawn page's right, from <paramref name="left"/> on: the picked vehicle, its templates and the button that spawns it.
    /// </summary>
    void BindPicked(UiWindowBind bind, float left)
    {
        const float panelAt = Pad + HeadHeight + Gap, templatesAt = panelAt + PanelHeight + Gap;
        float width = s_page.X - left - Pad, buttonAt = s_page.Y - Pad - WindowWidgets.ButtonHeight, listAt = templatesAt + HeadHeight;
        var d = _kind is null ? null : framework.Definitions.GetValueOrDefault(_kind);
        Text(bind, VehicleToolsLayout.Name, d is null ? "PICK A VEHICLE" : d.Text(d.Name).ToUpperInvariant(), left, Pad, width, HeadHeight);
        bind.Place(VehicleToolsLayout.Panel, left, panelAt, PanelWidth, PanelHeight);
        BindPicture(bind, d, new(left + PanelPad, panelAt + PanelPad), new(PanelWidth - 2 * PanelPad, PanelHeight - 2 * PanelPad));
        Text(bind, VehicleToolsLayout.Figures, d is null ? "" : string.Join('\n', Figures(Fitted(d), bind)), left + PanelWidth + Gap, panelAt, width - PanelWidth - Gap, PanelHeight);
        Text(bind, VehicleToolsLayout.TemplatesHead, "TEMPLATE", left, templatesAt, width, HeadHeight);
        List(bind, VehicleToolsLayout.Templates, Templates(d), _template, left, listAt, width, buttonAt - Gap - listAt);
        WindowWidgets.Button(bind, VehicleToolsLayout.Spawn, "SPAWN", VehicleToolsLayout.Spawn, left, buttonAt, width);
        if (d is null) WindowWidgets.Disable(bind.Bindings, VehicleToolsLayout.Spawn);
    }

    /// <summary>
    /// The picture of <paramref name="d"/> as large as <paramref name="room"/> takes, in its middle; hidden for a vehicle without one.
    /// </summary>
    static void BindPicture(UiWindowBind bind, VehicleDefinition? d, Vector2 at, Vector2 room)
    {
        if (d is not { Picture: { Length: > 0 } file } || VehiclePicture.Shape(d) is not { } shape)
        {
            bind.Hide(VehicleToolsLayout.Picture);
            return;
        }

        var size = shape * MathF.Min(room.X / shape.X, room.Y / shape.Y);
        at += (room - size) / 2;
        bind.Place(VehicleToolsLayout.Picture, at.X, at.Y, size.X, size.Y);
        bind.Bindings.Properties[VehicleToolsLayout.Picture] = new Dictionary<string, string>
        {
            ["ImageTexture"] = Meitou.Game.Rendering.Ui.UiPainter.IconTexture(file),
            ["Alpha"] = VehiclePicture.Alpha,
        };
    }

    /// <summary>
    /// The Debug page: the cheats, each ticked while it is on, and the selected vehicle.
    /// </summary>
    void BindDebug(UiWindowBind bind)
    {
        float y = Pad, wide = s_page.X - 2 * Pad;
        Text(bind, VehicleToolsLayout.CheatsHead, "CHEATS", Pad, y, wide, HeadHeight);
        y += HeadHeight;
        foreach (var (cheat, _, label, help) in VehicleTools.Cheats)
        {
            bool on = shown()?.VehicleCheatOn(cheat) ?? false;
            WindowWidgets.Tick(bind, VehicleToolsLayout.Cheat(cheat), label, CheatAction + cheat, on, Pad, y, CheatWidth, Row);
            Text(bind, VehicleToolsLayout.Help(cheat), help, Pad + CheatWidth + Gap, y, wide - CheatWidth - Gap, Row);
            y += Row;
        }

        BindSelected(bind, y + Gap, wide);
    }

    /// <summary>
    /// The selected vehicle, from <paramref name="y"/> down: its name and number, what can be done to it, and the templates it can be fitted with.
    /// </summary>
    void BindSelected(UiWindowBind bind, float y, float wide)
    {
        var selected = framework.SelectedVehicle is { } id ? shown()?.Vehicles.FirstOrDefault(v => v.Id == id) : null;
        Text(bind, VehicleToolsLayout.SelectedHead, "SELECTED VEHICLE", Pad, y, wide, HeadHeight);
        y += HeadHeight;
        Text(bind, VehicleToolsLayout.Selected, selected is null ? "None: click a vehicle to select it."
            : string.Create(CultureInfo.InvariantCulture, $"{selected.Definition.Text(selected.Definition.Name)}, number {selected.Id.Value}"), Pad, y, wide, Row);
        y += Row;

        bool stands = selected is { Destroyed: false }, stores = stands && selected!.Tanks.Any(t => !t.Transport), boiler = stands && selected!.Boiler is not null;
        y = Buttons(bind, y, wide, VehicleToolsLayout.Actions, "Clone and Recover: to the middle of the view",
            (VehicleToolsLayout.Clone, "CLONE", stands), (VehicleToolsLayout.Recover, "RECOVER", selected is not null), (VehicleToolsLayout.Despawn, "DESPAWN", selected is not null));
        y = Buttons(bind, y, wide, VehicleToolsLayout.Stores, "Tanks, bunkers, batteries; boiler",
            (VehicleToolsLayout.Fill, "FILL", stores), (VehicleToolsLayout.Empty, "EMPTY", stores), (VehicleToolsLayout.Steam, "HEAT UP", boiler), (VehicleToolsLayout.Cool, "COOL DOWN", boiler));
        Text(bind, VehicleToolsLayout.FitsHead, "FIT WITH TEMPLATE", Pad, y, wide, HeadHeight);
        y += HeadHeight;
        List(bind, VehicleToolsLayout.Fits, Templates(selected?.Definition), _fit, Pad, y, FitsWidth, FitsHeight);
        WindowWidgets.Button(bind, VehicleToolsLayout.Refit, "FIT", VehicleToolsLayout.Refit, Pad + FitsWidth + Gap, y, WindowWidgets.ButtonWidth(bind, "FIT"));
        if (selected is null or { Destroyed: true }) WindowWidgets.Disable(bind.Bindings, VehicleToolsLayout.Refit);
    }

    /// <summary>
    /// A row of buttons at <paramref name="y"/>, those that would do nothing disabled, and <paramref name="told"/> after them; gives where the next row is.
    /// </summary>
    static float Buttons(UiWindowBind bind, float y, float wide, string note, string told, params ReadOnlySpan<(string Widget, string Caption, bool Works)> buttons)
    {
        float x = Pad;
        foreach (var (widget, caption, works) in buttons)
        {
            float width = WindowWidgets.ButtonWidth(bind, caption);
            WindowWidgets.Button(bind, widget, caption, widget, x, y, width);
            if (!works) WindowWidgets.Disable(bind.Bindings, widget);
            x += width + Gap;
        }

        Text(bind, note, told, x, y, Pad + wide - x, WindowWidgets.ButtonHeight);
        return y + WindowWidgets.ButtonHeight + Gap;
    }

    static void Text(UiWindowBind bind, string widget, string text, float x, float y, float width, float height)
    {
        bind.Place(widget, x, y, width, height);
        bind.Bindings.Text[widget] = text;
    }

    static void List(UiWindowBind bind, string widget, List<UiListItem> rows, string? picked, float x, float y, float width, float height)
    {
        bind.Place(widget, x, y, width, height);
        bind.Bindings.Lists[widget] = rows;
        bind.SelectItem(widget, rows.FindIndex(r => r.Id == picked));
    }

    #endregion

    #region Vehicles

    VehicleCategory Category(VehicleDefinition d) =>
        _categories.TryGetValue(d.Id, out var category) ? category : _categories[d.Id] = VehicleCategories.Of(d);

    static string Counted(string name, int count) => string.Create(CultureInfo.InvariantCulture, $"{name} ({count})");

    static List<UiListItem> Templates(VehicleDefinition? d) => [.. d?.TemplateNames.Select(t => new UiListItem(t, t)) ?? []];

    /// <summary>
    /// <paramref name="d"/> as it would be spawned, with the picked template's components.
    /// </summary>
    VehicleDefinition Fitted(VehicleDefinition d)
    {
        if (_fitted is { } last && last.Kind == d.Id && last.Template == _template) return last.Fitted;

        var fitted = d.Template(_template) is { } components ? d.WithInstalled(components) : d.Stocked;
        _fitted = (d.Id, _template, fitted);
        return fitted;
    }

    /// <summary>
    /// What <paramref name="d"/> is as fitted, a line each.
    /// </summary>
    static IEnumerable<string> Figures(VehicleDefinition d, UiWindowBind bind)
    {
        bool walked = d.DriverSeat >= 0 && d.Seats[d.DriverSeat].Walks;
        int weapons = d.Stations.Sum(s => s.Weapons.Count);
        yield return string.Create(CultureInfo.InvariantCulture, $"Mass: {d.Mass:0} kg");
        yield return "Power: " + (d.Power.Source == PowerSource.Manual ? "by hand" : d.Power.Watts > 0 ? VehicleTexts.Power(d.Power.Watts) : "none");
        if (d.Power.Source != PowerSource.None && !walked && d.Operable) yield return "Top speed: " + bind.SpeedText(d.TopSpeed);
        yield return string.Create(CultureInfo.InvariantCulture, $"Seats: {d.Seats.Count}");
        if (d.FuelCapacity > 0) yield return string.Create(CultureInfo.InvariantCulture, $"Fuel: {d.FuelCapacity:0} l");
        if (d.WaterCapacity > 0) yield return string.Create(CultureInfo.InvariantCulture, $"Water: {d.WaterCapacity:0} l");
        if (d.CarbonCapacity > 0) yield return string.Create(CultureInfo.InvariantCulture, $"Carbon: {d.CarbonCapacity:0} kg");
        if (d.BatteryCapacity > 0) yield return string.Create(CultureInfo.InvariantCulture, $"Batteries: {d.BatteryCapacity:0.#} kWh");
        if (weapons > 0) yield return string.Create(CultureInfo.InvariantCulture, $"Weapons: {weapons}");
        if (d.Hitch is { } hitch) yield return "Hitch: " + CommandWords.Of(hitch.Size);
        if (d.Drawbar is { } drawbar) yield return "Drawbar: " + CommandWords.Of(drawbar.Size);
        if (d.Missing.Count > 0) yield return "Can't move without: " + string.Join(", ", VehicleSystem.Lacks(d));
    }

    #endregion
}
