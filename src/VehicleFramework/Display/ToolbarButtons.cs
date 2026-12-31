using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// An icon of a toolbar as it is now: its picture's name, what the pointer on it tells, and the commands a click gives (a right one: true) for
/// a tick.
/// </summary>
sealed record ToolbarButton(string Id, string Icon, string Tooltip, Func<bool, long, SimCommand[]> Click)
{
    /// <summary>
    /// Whether the vehicles it is for are not all as it shows.
    /// </summary>
    public bool Mixed { get; init; }
    /// <summary>
    /// Whether every vehicle a click is for would refuse it.
    /// </summary>
    public bool Disabled { get; init; }
}

/// <summary>
/// The toolbar's icons for the vehicles the player's selected characters drive, in this order: speed limit, flying height, flight mode, combat
/// stance, anchors, ramps and lights, each only while one of the vehicles has what it sets. One rule for all: an icon shows the first
/// vehicle that has it (marked where the others differ), and a click sets the state after that one's (a right click: before it) on every one
/// that has it (decided by the user).
/// </summary>
static class ToolbarButtons
{
    /// <summary>
    /// The most icons there can be.
    /// </summary>
    internal const int Most = 7;

    internal static List<ToolbarButton> Of(IReadOnlyList<VehicleSnapshot> vehicles)
    {
        if (vehicles.Count == 0) return [];

        var flying = vehicles.Where(v => v.Flight is not null).ToList();
        var moored = vehicles.Where(v => v.Anchors.Count > 0).ToList();
        var ramped = vehicles.Where(v => v.Ramps.Count > 0).ToList();
        var lit = vehicles.Where(v => v.Definition.Lights.Count > 0).ToList();
        var buttons = new List<ToolbarButton> { Speed(vehicles) };
        if (flying.Count > 0) buttons.AddRange([Height(flying), Mode(flying)]);
        buttons.Add(Combat(vehicles));
        if (moored.Count > 0) buttons.Add(Anchor(moored));
        if (ramped.Count > 0) buttons.Add(Ramp(ramped));
        if (lit.Count > 0) buttons.Add(Lights(lit));
        return buttons;
    }

    static ToolbarButton Speed(IReadOnlyList<VehicleSnapshot> having)
    {
        return Setting("speed", having, v => v.SpeedLimit, Look, Cycles(), VehicleSettings.Next,
            (id, limit, tick) => new SetSpeedLimit(id, limit) { Tick = tick });

        static (string, string) Look(SpeedLimit limit)
        {
            int percent = (int)MathF.Round(SpeedLimits.Share(limit) * 100);
            return limit == SpeedLimit.Max
                ? ("speed_max", Texts.Tr("Speed limit for move orders: none, the vehicle's full speed."))
                : ($"speed_{percent}", Texts.Tr("Speed limit for move orders: {1}% of the vehicle's full speed.", percent));
        }
    }

    static ToolbarButton Height(IReadOnlyList<VehicleSnapshot> having) => Setting("height", having, v => v.Flight!.CruiseHeight,
        cruise => ($"altitude_{VehicleSettings.NearestHeight(cruise):0}", Texts.Tr("Flying height: {1,num} m above the ground.", VehicleSettings.Metres(cruise))),
        Cycles(), VehicleSettings.NextHeight, (id, metres, tick) => new SetFlightHeight(id, metres) { Tick = tick });

    static ToolbarButton Mode(IReadOnlyList<VehicleSnapshot> having)
    {
        bool lands = having[0].Flight!.Mode == FlightMode.Land;
        return Setting("mode", having, v => v.Flight!.Mode,
            mode => mode == FlightMode.Land
                ? ("arrive_land", Texts.Tr("Flight mode: it lands where it is sent."))
                : ("arrive_hover", Texts.Tr("Flight mode: it hovers where it is sent.")),
            Click(lands ? Texts.Tr("Fly and hover") : Texts.Tr("Fly and land")), VehicleSettings.Next,
            (id, mode, tick) => new FlightModeOrder(id, mode) { Tick = tick });
    }

    static ToolbarButton Combat(IReadOnlyList<VehicleSnapshot> having) => Setting("combat", having, v => v.CombatStance,
        stance => stance switch
        {
            CombatStance.Evade => ("combat_evade", Texts.Tr("Combat AI: evade. When attacked, the vehicle only keeps out of the way. Gunners still fire.")),
            CombatStance.Off => ("combat_off", Texts.Tr("Combat AI: off. When attacked, the vehicle doesn't move by itself. Gunners still fire.")),
            _ => ("combat_auto", Texts.Tr("Combat AI: auto. When attacked, the vehicle fights or keeps out of the way, by its own choice.")),
        },
        Cycles(), VehicleSettings.Next, (id, stance, tick) => new SetCombatStance(id, stance) { Tick = tick });

    static ToolbarButton Lights(IReadOnlyList<VehicleSnapshot> having) => Setting("lights", having, v => v.LightsOff,
        off => off
            ? ("lights_off", Texts.Tr("Lights: off."))
            : ("lights_auto", Texts.Tr("Lights: auto. They are on at night while somebody drives.")),
        Click(having[0].LightsOff ? Texts.Tr("Turn lights on") : Texts.Tr("Turn lights off")), (off, _) => !off,
        (id, off, tick) => new VehicleLightsOrder(id, off) { Tick = tick });

    /// <summary>
    /// A setting's icon: the states follow each other by <paramref name="next"/> (true: back), and every vehicle is set to the one after the
    /// first's.
    /// </summary>
    static ToolbarButton Setting<T, TSet>(string id, IReadOnlyList<VehicleSnapshot> having, Func<VehicleSnapshot, T> value,
        Func<T, (string Icon, string Text)> look, string hint, Func<T, bool, TSet> next, Func<VehicleId, TSet, long, SimCommand> set) where T : struct
    {
        var shown = value(having[0]);
        var (icon, text) = look(shown);
        bool mixed = having.Any(v => !value(v).Equals(shown));
        return new(id, icon, Tip(text, mixed, hint), Give) { Mixed = mixed };

        SimCommand[] Give(bool back, long tick)
        {
            var to = next(shown, back);
            return [.. having.Select(v => set(v.Id, to, tick))];
        }
    }

    #region Anchors and ramps

    /// <summary>
    /// Where a vehicle's anchors or its ramps are, all of them together.
    /// </summary>
    enum Gear
    {
        Up,
        Moving,
        Down,
        /// <summary>
        /// Some down and the others up, none moving.
        /// </summary>
        Some,
    }

    static Gear Together(IEnumerable<Gear> each)
    {
        var states = each.Distinct().ToList();
        return states.Count == 1 ? states[0] : states.Contains(Gear.Moving) ? Gear.Moving : Gear.Some;
    }

    static ToolbarButton Anchor(IReadOnlyList<VehicleSnapshot> having)
    {
        bool drop = VehicleSettings.DropsAnchor(having[0]);
        // One whose next order is the other one has its anchors where the click brings them, and what it would refuse is that other order.
        var told = having.Where(v => VehicleSettings.DropsAnchor(v) == drop).ToList();
        string? refusal = told.TrueForAll(v => v.AnchorRefusal is not null) ? told[0].AnchorRefusal : null;
        return Hung("anchor", having, State, Text, drop ? Texts.Tr("Drop anchor") : Texts.Tr("Weigh anchor"), refusal,
            tick => [.. told.Select(v => new AnchorOrder(v.Id, drop) { Tick = tick })]);

        static Gear State(VehicleSnapshot v) => Together(v.Anchors.Select(a => a.Phase switch
        {
            AnchorPhase.Stowed => Gear.Up,
            AnchorPhase.Down => Gear.Down,
            _ => Gear.Moving,
        }));

        static string Text(Gear gear) => gear switch
        {
            Gear.Up => Texts.Tr("Anchor: up."),
            Gear.Moving => Texts.Tr("Anchor: moving."),
            Gear.Down => Texts.Tr("Anchor: down."),
            _ => Texts.Tr("Anchors: only some are down."),
        };
    }

    /// <summary>
    /// All ramps of a vehicle move together: up with any of the first vehicle's down or on its way there (decided with the user: a second one is
    /// lowered by its own menu row), else down. A vehicle whose ramps are so already is told nothing.
    /// </summary>
    static ToolbarButton Ramp(IReadOnlyList<VehicleSnapshot> having)
    {
        var first = having[0];
        bool lower = !first.Ramps.Any(r => r.Down), several = first.Ramps.Count > 1;
        var told = having.Where(v => v.Ramps.Any(r => r.Down) != lower).ToList();
        string? refusal = lower && told.TrueForAll(v => v.RampRefusal is not null) ? told[0].RampRefusal : null;
        string act = several
            ? lower ? Texts.Tr("Lower all ramps") : Texts.Tr("Raise all ramps")
            : lower ? Texts.Tr("Lower ramp") : Texts.Tr("Raise ramp");
        return Hung("ramp", having, State, Text, act, refusal,
            tick => [.. told.Select(v => new RampOrder(v.Id, lower) { Ramp = RampOrder.All, Tick = tick })]);

        static Gear State(VehicleSnapshot v) => Together(v.Ramps.Select(r => r.Open ? Gear.Down : r.Down || r.Lowered > 0 ? Gear.Moving : Gear.Up));

        static string Text(Gear gear) => gear switch
        {
            Gear.Up => Texts.Tr("Ramp: up."),
            Gear.Moving => Texts.Tr("Ramp: moving."),
            Gear.Down => Texts.Tr("Ramp: down."),
            _ => Texts.Tr("Ramps: only some are down."),
        };
    }

    /// <summary>
    /// The icon of what is let down and hauled up: a click does <paramref name="act"/>, a right one too, there being but two orders; with a
    /// <paramref name="refusal"/> it is disabled and tells that instead.
    /// </summary>
    static ToolbarButton Hung(string id, IReadOnlyList<VehicleSnapshot> having, Func<VehicleSnapshot, Gear> state, Func<Gear, string> text, string act,
        string? refusal, Func<long, SimCommand[]> give)
    {
        var shown = state(having[0]);
        bool mixed = having.Any(v => state(v) != shown);
        // With some down it is as much as down: a ramp down keeps the vehicle where it is, and an anchor holds it.
        string icon = shown switch { Gear.Up => "up", Gear.Moving => "moving", _ => "down" };
        return new(id, $"{id}_{icon}", Tip(text(shown), mixed, refusal ?? Click(act)), (_, tick) => give(tick)) { Mixed = mixed, Disabled = refusal is not null };
    }

    #endregion

    static string Cycles() => Texts.Tr("Click: next. Right click: previous.");

    static string Click(string act) => Texts.Tr("Click: {1}", act);

    /// <summary>
    /// A tooltip: the state, whether it is only the first vehicle's, and what a click does or why it can't.
    /// </summary>
    static string Tip(string state, bool mixed, string click) =>
        mixed ? $"{state}\n{Texts.Tr("The vehicles differ: this is the first one's. A click sets them all.")}\n{click}" : $"{state}\n{click}";
}
