using System.Globalization;
using System.Numerics;
using Meitou.Game.Ui;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A vehicle's right-click rows, on the vehicle's menu and on a rider's (for its vehicle), and its selection panel. The rows are
/// <see cref="VehicleMenuRows"/>'s; on a wall's menu there is Dock at wall. The panel: its name, its speed over the ground, its engine's speed
/// (one with an engine) and its status (Broken, else Normal), and its Condition bar.
/// </summary>
sealed class VehicleMenus(ModContext mod, VehicleDisplay display, EngineRevs revs) : IUiExtension
{
    const string Prefix = "vehicle ";

    public string Id => "vehicles";

    public void Register(UiRegistration registration)
    {
        registration.AddMenuVerbs(ObjectVerbs);
        registration.AddMenuVerbs(DockVerbs);
        registration.AddCharacterMenuVerbs(RiderVerbs);
    }

    internal static string ObjectId(VehicleId id) => Prefix + id.Value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The vehicle a world-object id names, in the snapshot shown; null when it is gone or the id is not a vehicle's.
    /// </summary>
    internal static VehicleSnapshot? Find(WorldSnapshot? snapshot, string id)
    {
        if (snapshot is null || !id.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        if (!int.TryParse(id.AsSpan(Prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)) return null;

        return snapshot.Vehicles.FirstOrDefault(v => v.Id.Value == value);
    }

    /// <summary>
    /// A selected vehicle's panel, null once it is gone or a wreck.
    /// </summary>
    internal UiObjectPanel? Panel(string id)
    {
        if (Find(display.Shown, id) is not { Destroyed: false } v) return null;

        display.PanelAsked(v.Id);
        string value = ((int)MathF.Ceiling(v.Health * v.Definition.Health)).ToString(CultureInfo.InvariantCulture);
        string tip = v.Destroyed ? Texts.Tr("The vehicle is destroyed and can't be repaired.")
            : v.Broken ? Texts.Tr("The vehicle is broken and needs repair.")
            : v.Health >= 1 && v.Plates.All(p => p >= 1) ? Texts.Tr("The vehicle is in good condition.") : Texts.Tr("The vehicle is damaged.");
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

    List<UiMenuVerb> ObjectVerbs(UiMenuTargetContext context)
    {
        if (context.Target is not { Kind: UiMenuTargetKind.ModObject, Record: VehicleFrameworkMod.Id, Id: { } id }) return [];

        return Find(display.Shown, id) is { Destroyed: false } v ? Rows(v, context.Selected, context.Tick, context.Enqueue, () => context.Shift, context.Cursor) : [];
    }

    List<UiMenuVerb> RiderVerbs(UiMenuContext context)
    {
        var target = context.Target.Id;
        if (display.Shown?.Vehicles.FirstOrDefault(v => v.Riders.Contains(target)) is not { } vehicle) return [];

        return Rows(vehicle, context.Selected, context.Tick, context.Enqueue, () => context.Shift, context.Cursor);
    }

    /// <summary>
    /// Dock at wall, on the menu of a wall's face, foot or top (<see cref="WallSight"/>): offered when a selected character drives a vehicle with a
    /// ramp that reaches a wall's top (<see cref="DockPlan.RampOf"/>). Whether the ramp comes to lie there is the simulation's to find.
    /// </summary>
    List<UiMenuVerb> DockVerbs(UiMenuTargetContext context)
    {
        if (context.Target.Kind is not (UiMenuTargetKind.WorldPoint or UiMenuTargetKind.Building)) return [];

        var vehicle = display.Shown?.Vehicles.FirstOrDefault(v =>
            v is { Destroyed: false, Broken: false } && VehicleMenuRows.Drives(v, context.Selected) && DockPlan.RampOf(v.Definition) >= 0);
        if (vehicle is null || display.Walls?.At(context.Target.Position) != true) return [];

        return [new(Texts.Tr("Dock at wall"), () => context.Enqueue(new DockOrder(vehicle.Id, context.Target.Position) { Tick = context.Tick }))];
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
