using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicle window's Fuel tab for a vehicle that burns fuel or carries a store for others (<see cref="EnergyTab"/> is that of one that runs on
/// something else).
/// </summary>
static class FuelTab
{
    /// <summary>
    /// What a tank's tick button sends, before the switch and the slot's id ("tap:Gives:rack").
    /// </summary>
    const string TapAction = "tap:";

    internal static string Action(FuelSwitch which, string slot) => TapAction + which + ":" + slot;

    /// <summary>
    /// The most rows of the fuel's page, which leave its note room.
    /// </summary>
    const int FuelRows = 12;

    /// <summary>
    /// The kinds of store a vehicle of <paramref name="d"/> has only for others: transport tanks, and water and carbon where no boiler uses them.
    /// </summary>
    internal static FuelPool[] Carried(VehicleDefinition d) =>
    [
        .. FuelTanks.Pools.Where(pool => FuelTanks.Capacity(d, pool) > 0
            && pool switch { FuelPool.Cargo => true, FuelPool.Water or FuelPool.Carbon => d.Power.Steam is null, _ => false }),
    ];

    /// <summary>
    /// A vehicle's fuel, for one that needs it, and what it carries for others (<see cref="Carried"/>). First its totals of the tanks its engine uses:
    /// what is in them of what they hold, what its engine burns and how far or how long that lasts (<see cref="Burns"/>). Then
    /// a row per tank, each with what it holds: its fuel slots' in slot order with their switches, the chassis' own (none; each of its named
    /// built-in tanks with its switches), and under a heading of
    /// their own those for others the same way. Rows past <paramref name="most"/> are counted in the last one, and a note says what the switches do.
    /// </summary>
    internal static Figures Of(VehicleSnapshot v, int most = FuelRows)
    {
        var d = v.Definition;
        var carried = Carried(d);
        var headings = new HashSet<int>();
        List<(string Name, string Value)> rows = d.Fuelled
            ? [
                (Texts.Tr("Internal tanks"), ""),
                (Texts.Tr("Fuel"), FuelLeft(v)),
                .. Burns(v),
            ]
            : [];
        if (d.Fuelled) headings.Add(0);
        var switches = new Dictionary<int, (string Slot, FuelTap Tap, bool Use)>();
        var tanks = new List<(string Name, string Value, int Slot)>();
        int transport = -1;
        void Kind(FuelPool pool)
        {
            var kind = v.Tanks.Where(t => t.Pool == pool).ToList();
            foreach (var t in kind.Where(t => t.Slot >= 0))
            {
                var slot = d.FuelSlots[t.Slot];
                string name = d.AllSlots.FirstOrDefault(s => s.Id == slot.Slot) is { } at ? VehicleTexts.SlotName(d, at) : slot.Slot;
                tanks.Add((name, VehicleTexts.Amount(t.Pool, t.Litres, t.Capacity), t.Slot));
            }

            foreach (var t in kind)
                if (TankSlots.BuiltIn(t.Slot) is { } tank) tanks.Add((d.Text(d.BuiltInTanks[tank].Name), VehicleTexts.Amount(t.Pool, t.Litres, t.Capacity), t.Slot));
            if (kind.FirstOrDefault(t => t.Slot is FuelTank.OwnFuel or FuelTank.OwnCargo) is { Capacity: > 0 } own && tanks.Count > 0)
                tanks.Add((Texts.Tr("Built-in tanks"), VehicleTexts.Amount(own.Pool, own.Litres, own.Capacity), -1));
        }

        if (d.Fuelled && (d.FuelSlots.Any(s => s.Fuel > 0) || d.BuiltInTanks.Count > 0)) Kind(FuelPool.Tanks);
        if (carried.Length > 0)
        {
            transport = tanks.Count;
            tanks.Add((Texts.Tr("Transport tanks"), "", -1));
        }

        foreach (var pool in carried)
        {
            int first = tanks.Count;
            Kind(pool);
            // One tank's row says it all; several, or the chassis' own alone, get their total first.
            if (tanks.Count == first + 1 && tanks[^1].Slot >= 0) continue;

            if (tanks.Count == first + 1) tanks.RemoveAt(first);
            float held = v.Tanks.Where(t => t.Pool == pool).Sum(t => t.Litres), holds = FuelTanks.Capacity(d, pool);
            tanks.Insert(first, (VehicleTexts.Store(pool), pool == FuelPool.Cargo && d.Power.Source == PowerSource.Engine
                ? Texts.Tr("{1} / {2} l, not for its engine", VehicleTexts.Whole(held), VehicleTexts.Whole(holds))
                : VehicleTexts.Amount(pool, held, holds), -1));
        }

        int room = most - rows.Count;
        for (int i = 0; i < tanks.Count; i++)
        {
            if (i == room - 1 && tanks.Count > room)
            {
                rows.Add(("", Texts.Tr("{1} more tanks", tanks.Count - i)));
                break;
            }

            var (name, value, slot) = tanks[i];
            if (i == transport) headings.Add(rows.Count);
            if (TankSlots.Key(d, slot) is { } key && v.Tanks.FirstOrDefault(t => t.Slot == slot) is var tank)
                switches[rows.Count] = (key, tank.Tap, !carried.Contains(tank.Pool));
            rows.Add((name, value));
        }

        string use = Texts.Tr("Use"), gives = Texts.Tr("Gives"), takes = Texts.Tr("Takes");
        return new(rows)
        {
            Headings = headings, Switches = switches,
            Note = switches.Count == 0 || rows.Count >= most ? null
                : switches.Values.Any(s => s.Use)
                ? Texts.Tr("{1}: its engine burns this tank. {2}: workers may take its fuel for other tanks. {3}: workers refuel it, with {2} on only from spare fuel.", use, gives, takes)
                : carried is [FuelPool.Cargo]
                ? Texts.Tr("{1}: workers may take its fuel for other tanks. {2}: workers refuel it, with {1} on only from spare fuel.", gives, takes)
                : Texts.Tr("{1}: workers may take from it for other stores. {2}: workers fill it, with {1} on only from what is spare.", gives, takes),
        };
    }

    /// <summary>
    /// What the engine of <paramref name="v"/> burns and what the fuel in the tanks it uses lasts for at that. While it stands with its engine
    /// on (waiting, hovering, powering its deck): litres an hour and hours, the hours of the speeds shown. Else on its way: litres on 100 km and
    /// kilometres as it last travelled, "-" until it has gone far enough to tell.
    /// </summary>
    internal static (string Name, string Value)[] Burns(VehicleSnapshot v)
    {
        if (v.FuelRate >= 0)
            return [(Texts.Tr("Consumption"), Texts.Tr("{1} l/h", VehicleTexts.Tenths(v.FuelRate))), (Texts.Tr("Lasts"), v.FuelRate > 0 ? Texts.Tr("{1} h", VehicleTexts.Tenths(v.Fuel / v.FuelRate)) : "-")];

        float way = v.FuelPer100Km;
        return
        [
            (Texts.Tr("Consumption"), way < 0 ? "-" : Texts.Tr("{1} l/100 km", VehicleTexts.Tenths(way))),
            (Texts.Tr("Range"), way > 0 ? Texts.Tr("{1} km", VehicleTexts.Tenths(v.Fuel / way * 100)) : "-"),
        ];
    }

    /// <summary>
    /// The litres in the tanks the engine of <paramref name="v"/> uses, of what those hold (<see cref="UsedCapacity"/>).
    /// </summary>
    internal static string FuelLeft(VehicleSnapshot v) => VehicleTexts.Amount(FuelPool.Tanks, v.Fuel, UsedCapacity(v));

    /// <summary>
    /// The litres the tanks the engine of <paramref name="v"/> uses hold when full.
    /// </summary>
    internal static float UsedCapacity(VehicleSnapshot v) => v.Tanks.Where(t => t.Pool == FuelPool.Tanks && t.Tap.Use).Sum(t => t.Capacity);

    /// <summary>
    /// The command widget action <paramref name="action"/> gives on vehicle <paramref name="v"/>: a tank's switch the other way than it is now (null: it is
    /// no switch's, or that tank is gone).
    /// </summary>
    internal static SetFuelTap? Command(VehicleSnapshot v, string action, long tick)
    {
        if (!action.StartsWith(TapAction, StringComparison.Ordinal)) return null;
        if (action[TapAction.Length..].Split(':', 2) is not [var named, var slot] || !Enum.TryParse<FuelSwitch>(named, out var which)) return null;

        int at = v.Definition.FuelSlots.ToList().FindIndex(s => s.Slot == slot), tank = FuelTanks.BuiltInOf(v.Definition, slot);
        if (at >= 0 && at < v.Taps.Length) return new(v.Id, slot, which, !v.Taps[at].Is(which)) { Tick = tick };

        return tank >= 0 && v.Tanks.FirstOrDefault(t => t.Slot == FuelTank.BuiltInSlot(tank)) is { Capacity: > 0 } built
            ? new(v.Id, slot, which, !built.Tap.Is(which)) { Tick = tick } : null;
    }
}
