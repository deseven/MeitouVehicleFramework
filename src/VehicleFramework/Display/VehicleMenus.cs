using System.Globalization;
using System.Numerics;
using Meitou.Game.Ui;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A vehicle's right-click rows, on the vehicle's menu and on a rider's (for its vehicle), and its selection panel. The rows are
/// <see cref="VehicleMenuRows"/>'s. The panel: its name, its speed over the ground, its engine's speed (one with an engine) and its status
/// (Broken, else Normal), and its Condition bar.
/// </summary>
sealed class VehicleMenus(ModContext mod, VehicleDisplay display, EngineRevs revs) : IUiExtension
{
    const string Prefix = "vehicle ";

    public string Id => "vehicles";

    public void Register(UiRegistration registration)
    {
        registration.AddMenuVerbs(ObjectVerbs);
        registration.AddCharacterMenuVerbs(RiderVerbs);
    }

    internal static string ObjectId(VehicleId id) => Prefix + id.Value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The vehicle a world-object id names, in the snapshot shown; null when it is gone or the id is not a vehicle's.
    /// </summary>
    internal static VehicleSnapshot? Find(WorldSnapshot? snapshot, string id) =>
        Named(id) is { } named ? snapshot?.Vehicles.FirstOrDefault(v => v.Id == named) : null;

    /// <summary>
    /// The vehicle a menu is for; null when it is another object's.
    /// </summary>
    internal static VehicleId? Target(UiMenuTarget target) =>
        target is { Kind: UiMenuTargetKind.ModObject, Record: VehicleFrameworkMod.Id, Id: { } id } ? Named(id) : null;

    static VehicleId? Named(string id) =>
        id.StartsWith(Prefix, StringComparison.Ordinal) && int.TryParse(id.AsSpan(Prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? new VehicleId(value)
            : null;

    /// <summary>
    /// A selected vehicle's panel, null once it is gone, a wreck or selected no more: the engine then ends its selection.
    /// </summary>
    internal UiObjectPanel? Panel(string id)
    {
        if (Find(display.Shown, id) is not { Destroyed: false } v || !display.PanelAsked(v.Id)) return null;

        string value = ((int)MathF.Ceiling(v.Health * v.Definition.Health)).ToString(CultureInfo.InvariantCulture);
        string tip = v.Destroyed ? Texts.Tr("The vehicle is destroyed and can't be repaired.")
            : v.Broken ? Texts.Tr("The vehicle is broken and needs repair.")
            : v.Health >= 1 ? Texts.Tr("The vehicle is in good condition.") : Texts.Tr("The vehicle is damaged.");
        return new UiObjectPanel(v.Definition.Text(v.Definition.Name))
        {
            Lines = PanelLines(v),
            Status = v.Destroyed ? "Destroyed" : v.Broken ? "Broken" : "Normal",
            Bad = v.Broken,
            Condition = new UiConditionRow(Texts.Tr("Condition"), Math.Clamp(v.Health, 0, 1), value, tip),
        };
    }

    List<(string, string)> PanelLines(VehicleSnapshot v)
    {
        var lines = new List<(string, string)> { (Texts.Tr("Speed:"), Texts.Speed(MathF.Abs(v.Speed))) };
        if (v.Definition.EngineSound is not null) lines.Add((Texts.Tr("RPM:"), VehicleWindow.Rpm(v, revs)));
        if (v.Flight is { } flight)
        {
            lines.Add((Texts.Tr("Mode:"), flight.Mode == FlightMode.Hover ? Texts.Tr("Fly and hover") : Texts.Tr("Fly and land")));
            lines.Add((Texts.Tr("Altitude:"), Texts.Tr("{1,num} m", (int)MathF.Round(MathF.Max(0, flight.Above) / 10))));
        }

        return lines;
    }

    List<UiMenuVerb> ObjectVerbs(UiMenuTargetContext context) =>
        Target(context.Target) is { } id && display.Shown is { } shown && VehicleWindow.Find(shown.Vehicles, id) is { } v
            ? Rows(v, context.Selected, context.Tick, context.Enqueue, () => context.Shift, context.Cursor)
            : [];

    List<UiMenuVerb> RiderVerbs(UiMenuContext context)
    {
        var target = context.Target.Id;
        if (display.Shown?.Vehicles.FirstOrDefault(v => v.Riders.Contains(target)) is not { } vehicle) return [];

        return Rows(vehicle, context.Selected, context.Tick, context.Enqueue, () => context.Shift, context.Cursor);
    }

    /// <summary>
    /// The vehicle's rows for <paramref name="selected"/>, their pickers opening at the menu's <paramref name="cursor"/>;
    /// <paramref name="shift"/> is asked when a row is chosen.
    /// </summary>
    List<UiMenuVerb> Rows(VehicleSnapshot vehicle, IReadOnlyList<CharacterId> selected, long tick, Action<SimCommand> enqueue, Func<bool> shift, Vector2 cursor) =>
        display.Shown is not { } shown ? [] : VehicleMenuRows.Of(vehicle, new MenuAsk(shown, selected, tick, enqueue, shift, new Windows(mod, display, cursor))
        {
            OnToolbar = display.Toolbar.Sets(vehicle.Id, shown),
        });

    /// <summary>
    /// The windows of the display, for a menu opened at <paramref name="cursor"/> (screen pixels).
    /// </summary>
    sealed class Windows(ModContext mod, VehicleDisplay display, Vector2 cursor) : IMenuWindows
    {
        public void Pick(IPicker picker) => display.Picker.Open(picker, cursor);

        public void OpenContainer(string key) => mod.Interface.OpenContainer(key);

        public void ShowInfo(VehicleId vehicle) => display.Info.Open(vehicle);
    }
}
