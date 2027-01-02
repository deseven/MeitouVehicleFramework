using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui.Hud;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The toolbar's dock in the Meitou UI's HUD, there while a selected character drives: a row or a column (<see cref="PlayerSettings"/>) of
/// <see cref="ToolbarButtons"/>' icons with no background. It also has the vehicles go by the characters' speeds wherever it isn't shown (<see cref="SpeedControl"/>).
/// </summary>
sealed class VehicleToolbar(ModContext mod, DrivenVehicles driven, PlayerSettings settings)
{
    internal const string Dock = "toolbar";

    /// <summary>
    /// An icon's side, the gap between two and how far over the screen's bottom edge the row stands, just above the HUD's bottom docks (logical
    /// units).
    /// </summary>
    const float Side = 27, Gap = 4.5f, Raised = 280;

    const string Folder = "ui/toolbar/", MixedMark = Folder + "mark_mixed.png";

    readonly SpeedControl _speeds = new();
    /// <summary>
    /// The icons of this frame: the dock is measured right before it is drawn.
    /// </summary>
    List<ToolbarButton> _buttons = [];

    /// <summary>
    /// Whether the player has the toolbar: in the Meitou UI and not hidden there, with something on it now or not.
    /// </summary>
    bool Shown => mod.MeitouUi.IsHudDockShown(Dock);

    /// <summary>
    /// Whether the toolbar sets <paramref name="vehicle"/> now, so its menu need not.
    /// </summary>
    internal bool Sets(VehicleId vehicle, WorldSnapshot shown) => Shown && driven.Of(shown).Any(d => d.Vehicle.Id == vehicle);

    internal void Register(ModSettingsGroup group) => mod.MeitouUi.AddHudDock(Dock,
        new(Texts.Tr(PlayerSettings.Toolbar), Anchor: HudAnchor.BottomCenter, OffsetX: 0, OffsetY: -Raised)
        {
            Bare = () => true,
            Measure = Measure,
            Placeholder = () => Size(ToolbarButtons.Most),
            EditOptions = PlayerSettings.Options(group, PlayerSettings.Toolbar),
        },
        Draw);

    /// <summary>
    /// Each frame of the world: tells the simulation whose speeds count. The engine's frames come only once its interface is made, so what
    /// <see cref="Shown"/> says here is never the "no" of an interface not there yet.
    /// </summary>
    internal void Update(ModFrame frame)
    {
        if (_speeds.Ask(frame.WorldNumber, frame.Snapshot, Shown) is { } characters) mod.Enqueue(new SetSpeedControl(characters) { Tick = mod.Tick });
    }

    /// <summary>
    /// The size of <paramref name="icons"/> of them.
    /// </summary>
    Vector2 Size(int icons)
    {
        float along = icons * Side + (icons - 1) * Gap;
        return settings.ToolbarVertical ? new(Side, along) : new(along, Side);
    }

    Vector2? Measure(MeitouHudContext context)
    {
        _buttons = ToolbarButtons.Of([.. driven.Of(context.Snapshot).Select(d => d.Vehicle)]);
        return _buttons.Count == 0 ? null : Size(_buttons.Count);
    }

    void Draw(MeitouHudContext context, IMeitouCanvas ui, UiRect rect)
    {
        float side = Side * ui.Scale, step = (Side + Gap) * ui.Scale;
        var (across, down) = settings.ToolbarVertical ? (0f, step) : (step, 0f);
        for (int i = 0; i < _buttons.Count; i++)
        {
            var button = _buttons[i];
            var place = new UiRect(rect.X + i * across, rect.Y + i * down, side, side);
            var click = ui.ImageButton(button.Id, place, Folder + button.Icon + ".png", button.Disabled, tooltip: button.Tooltip);
            if (button.Mixed) ui.Image(MixedMark, place);
            if (click == MeitouClick.None) continue;

            foreach (var command in button.Click(click == MeitouClick.Right, mod.Tick)) context.Enqueue(command);
        }
    }
}
