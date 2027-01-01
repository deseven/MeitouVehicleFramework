using System.Globalization;
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Host.Input;
using Meitou.Game.Ui.Hud;
using Meitou.Game.Ui.Kit;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicles' dock in the Meitou UI's HUD, there while the squad has vehicles (<see cref="SquadVehicles"/>): how they are, laid out by
/// <see cref="VehicleHudLayout"/> as the player wants it (<see cref="PlayerSettings"/>), with the figures in tooltips. It works as the squad bar
/// does (decided by the user): a click on a vehicle selects its driver, one with Shift held adds that driver to the selection or takes them out, and
/// a selected driver's vehicle is framed as a selected portrait is. A right click opens the vehicle's window. A vehicle nobody is at the controls of
/// is gray and tells where its driver is. Before the vehicles stand the buttons for all of them (<see cref="SquadButtons"/>).
/// </summary>
sealed class VehicleHud(ModContext mod, VehicleDisplay display, PlayerSettings settings)
{
    internal const string Dock = "vehicles";

    const string Pictures = "ui/toolbar/", InfoPicture = Pictures + "info.png", FirstMark = Pictures + "mark_first.png";

    /// <summary>
    /// How far the dock stands from the screen's corner, as the HUD's own do, and its height with one vehicle of three bars, which its
    /// placeholder in HUD Edit Mode has (logical units).
    /// </summary>
    const float Margin = 16, OneHigh = 104 + VehicleHudLayout.ButtonSide + VehicleHudLayout.ButtonsGap;

    /// <summary>
    /// The text sizes of a vehicle's name, and of its driver's and the percentages (logical units).
    /// </summary>
    const float NameSize = 12, DriverSize = 11;

    /// <summary>
    /// The height of a line of the interface's font: over its text size, and over the width of its digit 0 (Exo 2 SemiBold's is 0.617 of the text
    /// size). The canvas measures widths only, and the text grows with the player's Font size.
    /// </summary>
    const float DigitShare = 0.617f, LineShare = 1.25f, LinePerDigit = LineShare / DigitShare;

    /// <summary>
    /// How strongly the text's colour shows as the bars' track on the plate: the HUD's own dark one is lost there, and an empty bar would look like
    /// none. With no plate it is the HUD's own.
    /// </summary>
    const float Track = 0.14f;

    /// <summary>
    /// The most of the driver's line the word for where that one is may take, and the space before it (logical units).
    /// </summary>
    const float PlaceShare = 0.6f, PlaceGap = 6;

    /// <summary>
    /// The gauges' colours, a bar's and a brighter one for text. Those a vehicle has together are apart in brightness as well as in hue (the fuel's
    /// and the water's lightest, the ammunition's and the carbon's darkest), which the green and amber of the HUD's own bars are not: with red-green
    /// colour-blindness they look alike.
    /// </summary>
    static readonly (string Icon, Vector4 Bar, Vector4 Text) s_health = (Pictures + "bar_health.png", UiTokens.Hex(0x5c9140), UiTokens.Hex(0x7fbf5c)),
        s_fuel = (Pictures + "bar_fuel.png", UiTokens.Hex(0xd9a648), UiTokens.Hex(0xf0c878)),
        s_water = (Pictures + "bar_water.png", UiTokens.Hex(0x7fcfdc), UiTokens.Hex(0xa6e6f0)),
        s_carbon = (Pictures + "bar_carbon.png", UiTokens.Hex(0x96573a), UiTokens.Hex(0xcf8c66)),
        s_charge = (Pictures + "bar_charge.png", UiTokens.Hex(0xe8dc62), UiTokens.Hex(0xf7f0a0)),
        s_ammunition = (Pictures + "bar_ammo.png", UiTokens.Hex(0x41709e), UiTokens.Hex(0x6ca3da)),
        s_boiler = (Pictures + "bar_boiler.png", UiTokens.Hex(0xe8704f), UiTokens.Hex(0xff9d80));

    static readonly Vector4 s_outline = new(0, 0, 0, 0.8f);

    /// <summary>
    /// The frame of a vehicle whose driver is selected: its rim, in the colour of a selected portrait's, how wide that is (logical units) and how
    /// strongly its colour shows inside.
    /// </summary>
    static readonly Vector4 s_selected = UiTokens.Hex(0xe8d5a8, 0.96f);
    const float SelectedRim = 1.5f, SelectedFill = 0.1f;

    /// <summary>
    /// A vehicle nobody is at the controls of: its names' colour on the plate, how bright its gauges' grays are beside their colours, on the plate
    /// and with none behind them, and what its icons are drawn with.
    /// </summary>
    static readonly Vector4 s_away = UiTokens.Hex(0x7d766c), s_faded = new(1, 1, 1, 0.45f);
    const float GrayShare = 0.7f, GrayShareBare = 1;

    /// <summary>
    /// What tells of an unconscious driver with no plate behind it: the interface's own red is lost on red ground.
    /// </summary>
    static readonly Vector4 s_downBare = UiTokens.Hex(0xff9a85);

    readonly SquadVehicles _squad = new();

    /// <summary>
    /// What the dock was last drawn for, which its size is asked with: only the canvas knows the dock's scale and the text's.
    /// </summary>
    HudMetrics _metrics = new(1, NameSize * LineShare, DriverSize * LineShare, 4 * DigitShare * DriverSize);

    internal void Register(ModSettingsGroup group)
    {
        mod.MeitouUi.AddHudDock(Dock,
            new(Texts.Tr(PlayerSettings.Status), VehicleHudLayout.BlockWidth + 2 * VehicleHudLayout.Pad, OneHigh, HudAnchor.TopLeft, Margin, Margin)
            {
                Bare = () => settings.StatusFrameless,
                Measure = context => Plan(context)?.Size / _metrics.Scale,
                EditOptions = PlayerSettings.Options(group, PlayerSettings.Status),
            }, Draw);
        mod.AddKeyAction("squad-enter", SquadButtons.EnterKey, context => Pressed(context, SquadButtons.Enter));
        mod.AddKeyAction("squad-drivers", SquadButtons.DriversKey, context => Pressed(context, fleet => SquadButtons.Drivers(fleet, context.Shift)));
    }

    /// <summary>
    /// A button's key: it does what the button does, or tells why it can't.
    /// </summary>
    void Pressed(ModKeyContext context, Func<SquadFleet, ToolbarButton> button)
    {
        var fleet = _squad.Of(context.Snapshot);
        var pressed = button(fleet);
        if (fleet.Vehicles.Count == 0) context.Frame?.Notify(Texts.Tr("Nobody in this squad drives a vehicle."), error: true);
        else if (pressed.Disabled) context.Frame?.Notify(pressed.Tooltip, error: true);
        else Give(pressed.Click(false, context.Tick), context.Enqueue);
    }

    /// <summary>
    /// Sends <paramref name="commands"/>. Selecting characters ends the selection of a vehicle, as the interface's own ways to select them do.
    /// </summary>
    void Give(SimCommand[] commands, Action<SimCommand> enqueue)
    {
        foreach (var command in commands)
        {
            if (command is SelectCommand) display.Deselect();
            enqueue(command);
        }
    }

    HudPlan? Plan(MeitouHudContext context) =>
        VehicleHudLayout.Arrange(_squad.Of(context.Snapshot).Vehicles, new(settings.StatusVertical, settings.StatusCompact), _metrics);

    void Draw(MeitouHudContext context, IMeitouCanvas ui, UiRect dock)
    {
        _metrics = new(ui.Scale, Line(ui, NameSize), Line(ui, DriverSize), MathF.Ceiling(ui.MeasureText(Percentage(1), DriverSize)));
        if (Plan(context) is not { } plan) return;

        foreach (var (button, place) in SquadButtons.Of(_squad.Of(context.Snapshot), display.Shift).Zip(plan.Buttons))
            if (ui.ImageButton(button.Id, place.RelativeTo(dock, real: false), Pictures + button.Icon + ".png", button.Disabled, tooltip: button.Tooltip) == MeitouClick.Left)
                Give(button.Click(false, mod.Tick), context.Enqueue);

        foreach (var cell in plan.Cells)
        {
            // Before what lies on it: of two widgets under the pointer the one drawn last has the click, and the tooltip.
            var click = DrawFrame(ui, cell, dock);
            if (cell.Info is null) DrawLine(ui, cell, dock);
            else DrawBlock(ui, cell, dock);

            if (click == MeitouClick.Left) Give([new SelectCommand([cell.Shown.Driver.Id], display.Shift, display.Shift) { Tick = mod.Tick }], context.Enqueue);
            else if (click == MeitouClick.Right) display.Info.Open(cell.Shown.Vehicle.Id);
        }
    }

    static float Line(IMeitouCanvas ui, float size) => MathF.Ceiling(ui.MeasureText("0", size) * LinePerDigit);

    /// <summary>
    /// A vehicle's frame: a button with nothing to see but its backing under the pointer, and over that the mark of a selected driver's.
    /// </summary>
    static MeitouClick DrawFrame(IMeitouCanvas ui, HudCell cell, UiRect dock)
    {
        var (v, driver, place) = cell.Shown;
        var frame = cell.Frame.RelativeTo(dock, real: false);
        string[] figures = cell.Info is null ? [.. cell.Bars.Select(b => Figure(v, b.Gauge))] : [];
        var click = ui.ImageButton($"{v.Id.Value}", frame, InfoPicture, tint: Vector4.Zero, tooltip: string.Join('\n',
        [
            v.Definition.Text(v.Definition.Name), place == DriverPlace.AtControls ? driver.Name : driver.Name + "\t" + Word(place), .. figures,
            Texts.Tr("Click: select the driver"), Texts.Tr("Shift-click: add to or remove from the selection"), Texts.Tr("Right click: vehicle info"),
        ]));
        if (driver.Selected) ui.Fill(frame, s_selected with { W = SelectedFill }, ui.Tokens.RadiusButton, s_selected, SelectedRim);

        return click;
    }

    void DrawBlock(IMeitouCanvas ui, HudCell cell, UiRect dock)
    {
        var (v, driver, place) = cell.Shown;
        bool away = place != DriverPlace.AtControls;
        if (cell.Name is { } name) Write(ui, v.Definition.Text(v.Definition.Name), name.RelativeTo(dock, real: false), NameSize, away ? Away(ui) : ui.Tokens.BrassLight);
        var line = cell.Driver.RelativeTo(dock, real: false);
        if (away) line = line with { Width = line.Width - WritePlace(ui, place, line) };
        Write(ui, driver.Name, line, DriverSize, away ? Away(ui) : ui.Tokens.GreyedBright);
        foreach (var bar in cell.Bars)
        {
            var (icon, colour, _) = Looks(bar.Gauge);
            if (bar.Icon is { } beside)
            {
                ui.Image(icon, beside.RelativeTo(dock, real: false), away ? s_faded : null);
                // Of a boiler's water and carbon the one that runs out first counts, and that is not the emptier bar.
                if (VehicleHudLayout.Store(bar.Gauge) is { } store && EnergyTab.First(v) == store) ui.Image(FirstMark, beside.RelativeTo(dock, real: false), away ? s_faded : null);
            }

            ui.Bar($"{v.Id.Value} {bar.Gauge}", bar.Bar.RelativeTo(dock, real: false), bar.Fill, away ? Gray(colour) : colour,
                settings.StatusFrameless ? null : ui.Tokens.Main with { W = Track });
            if (bar.Mark is { } mark) ui.Fill(mark.RelativeTo(dock, real: false), away ? Away(ui) : ui.Tokens.PaperLight);
            if (bar.Figure is { } figure) WriteFigure(ui, v, bar, figure.RelativeTo(dock, real: false), away);
            ui.Tooltip(bar.Row.RelativeTo(dock, real: false), Figures(v, bar.Gauge));
        }

        if (cell.Info is { } info && ui.ImageButton($"{v.Id.Value} info", info.RelativeTo(dock, real: false), InfoPicture, tooltip: Texts.Tr("Vehicle info")) == MeitouClick.Left)
            display.Info.Open(v.Id);
    }

    void DrawLine(IMeitouCanvas ui, HudCell cell, UiRect dock)
    {
        var (_, driver, place) = cell.Shown;
        bool away = place != DriverPlace.AtControls;
        // A line has no room for the word.
        Write(ui, driver.Name, cell.Driver.RelativeTo(dock, real: false), DriverSize,
            place == DriverPlace.Down ? Down(ui) : away ? Away(ui) : ui.Tokens.BrassLight);
        foreach (var bar in cell.Bars) WriteFigure(ui, cell.Shown.Vehicle, bar, bar.Bar.RelativeTo(dock, real: false), away);
    }

    /// <summary>
    /// Writes a gauge's figure at the right end of <paramref name="at"/>: how full it is, or a boiler's degrees.
    /// </summary>
    void WriteFigure(IMeitouCanvas ui, VehicleSnapshot v, HudBar bar, UiRect at, bool away)
    {
        string figure = bar.Gauge == HudGauge.Boiler && v.Boiler is { } boiler ? EnergyTab.Degrees(boiler) : Percentage(bar.Fill);
        var ink = Looks(bar.Gauge).Text;
        Ink(ui, figure, at.X + at.Width - ui.MeasureText(figure, DriverSize), at.Y, DriverSize, away ? Gray(ink) : ink);
    }

    static (string Icon, Vector4 Bar, Vector4 Text) Looks(HudGauge gauge) => gauge switch
    {
        HudGauge.Health => s_health,
        HudGauge.Fuel => s_fuel,
        HudGauge.Water => s_water,
        HudGauge.Carbon => s_carbon,
        HudGauge.Charge => s_charge,
        HudGauge.Boiler => s_boiler,
        _ => s_ammunition,
    };

    Vector4 Away(IMeitouCanvas ui) => settings.StatusFrameless ? ui.Tokens.GreyedBright : s_away;

    Vector4 Down(IMeitouCanvas ui) => settings.StatusFrameless ? s_downBare : ui.Tokens.BadBright;

    /// <summary>
    /// The gray for <paramref name="colour"/>: a brighter one's is the brighter.
    /// </summary>
    Vector4 Gray(Vector4 colour)
    {
        float bright = (settings.StatusFrameless ? GrayShareBare : GrayShare) * (0.2126f * colour.X + 0.7152f * colour.Y + 0.0722f * colour.Z);
        return new(bright, bright, bright, colour.W);
    }

    /// <summary>
    /// Writes where the driver is at the right end of <paramref name="line"/>; the width that takes with the space before it.
    /// </summary>
    float WritePlace(IMeitouCanvas ui, DriverPlace place, UiRect line)
    {
        string word = ui.FitText(Word(place), line.Width * PlaceShare, DriverSize);
        float width = ui.MeasureText(word, DriverSize);
        Ink(ui, word, line.X + line.Width - width, line.Y, DriverSize, place == DriverPlace.Down ? Down(ui) : ui.Tokens.GreyedBright);
        return width + PlaceGap * ui.Scale;
    }

    /// <summary>
    /// Where a driver who isn't at the controls is.
    /// </summary>
    static string Word(DriverPlace place) => place switch
    {
        DriverPlace.Down => Texts.Tr("Unconscious"),
        DriverPlace.Aboard => Texts.Tr("Aboard"),
        DriverPlace.Elsewhere => Texts.Tr("Other vehicle"),
        _ => Texts.Tr("On foot"),
    };

    /// <summary>
    /// Writes <paramref name="text"/> cut to <paramref name="line"/>: whole it is in the vehicle's tooltip.
    /// </summary>
    void Write(IMeitouCanvas ui, string text, UiRect line, float size, Vector4 ink) => Ink(ui, ui.FitText(text, line.Width, size), line.X, line.Y, size, ink);

    /// <summary>
    /// Writes <paramref name="text"/>, outlined in black as the icons are where it stands on the world with no plate behind it.
    /// </summary>
    void Ink(IMeitouCanvas ui, string text, float x, float y, float size, Vector4 ink)
    {
        if (settings.StatusFrameless)
        {
            float off = MathF.Max(1, MathF.Round(ui.Scale));
            foreach (var (dx, dy) in new[] { (-off, -off), (off, -off), (-off, off), (off, off) }) ui.Text(text, x + dx, y + dy, size, s_outline);
        }

        ui.Text(text, x, y, size, ink);
    }

    static string Percentage(float share) => Texts.Tr("{1}%", MathF.Round(share * 100).ToString("0", CultureInfo.InvariantCulture));

    /// <summary>
    /// A gauge's name and figure, in the window's words, as a row of a tooltip (a tab parts its two columns).
    /// </summary>
    static string Figure(VehicleSnapshot v, HudGauge gauge) => gauge switch
    {
        HudGauge.Health => Texts.Tr("Condition") + "\t" + VehicleWindow.Condition(v),
        HudGauge.Fuel => Texts.Tr("Fuel") + "\t" + VehicleWindow.FuelLeft(v),
        HudGauge.Ammunition => Texts.Tr("Ammunition") + "\t" + Percentage(v.AmmoFill ?? 0),
        HudGauge.Boiler => Texts.Tr("Boiler") + "\t" + (v.Boiler is { } boiler ? EnergyTab.BoilerText(v, boiler) : "-"),
        _ => Row(EnergyTab.Brief(v, VehicleHudLayout.Store(gauge) ?? default)),
    };

    /// <summary>
    /// The tooltip of a gauge that has one of its own: of a store of water, carbon or charge also how long or how far it lasts, and what a plug gives.
    /// </summary>
    static string Figures(VehicleSnapshot v, HudGauge gauge) => VehicleHudLayout.Store(gauge) is not { } store ? Figure(v, gauge)
        : string.Join('\n', EnergyTab.Rows(v, store).Concat(gauge == HudGauge.Charge && v.Charging is { Plugged: true } plug ? EnergyTab.Charging(plug) : []).Select(Row));

    static string Row((string Name, string Value) row) => row.Name + "\t" + row.Value;
}
