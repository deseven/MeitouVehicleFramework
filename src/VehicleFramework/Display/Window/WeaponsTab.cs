using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicle window's Weapons tab: a row for each weapon on the vehicle, in its stations' order, with who works it, whether it could fire now
/// or why not, its ammunition and the player's two switches of it (<see cref="WeaponSwitch"/>), over them, with several weapons, a row that
/// switches all of them, and under them a note on what the switches do. <see cref="Rows"/> is what it says, <see cref="Bind"/> where it goes.
/// </summary>
static class WeaponsTab
{
    /// <summary>
    /// A weapon's row: the station it stands on and its number there (<see cref="SetWeaponSwitch"/>), its name, who works it (with where it is
    /// for one of several alike), whether it could fire now or why not and that text's ink, its ammunition (empty: it needs none) and its
    /// switches.
    /// </summary>
    internal sealed record Row(string Station, int Index, string Name, string Worker, string Status, string Ink, string Ammo, bool Armed, bool AtWill)
    {
        /// <summary>
        /// Whether its gunner's own ammunition counts in <see cref="Ammo"/>.
        /// </summary>
        public bool Carries { get; init; }

        internal bool Is(WeaponSwitch which) => which == WeaponSwitch.Armed ? Armed : AtWill;
    }

    internal const string Page = "WeaponsPage", Note = "WeaponsNote", All = "AllWeapons", More = "MoreWeapons";

    /// <summary>
    /// The weapons shown at most: as many as leave the note its room. With more, the last one's place says how many more there are.
    /// </summary>
    internal const int Shown = 6;

    /// <summary>
    /// What a switch's tick button sends, before the switch, the weapon's number on its station and the station's id ("weapon:Armed:0:mount"),
    /// or before the switch and <see cref="Every"/>.
    /// </summary>
    const string SwitchAction = "weapon:", Every = "all";

    /// <summary>
    /// A row's two lines (its name and switches, and what is said of it) and the gap to the next, with a line drawn in its middle (layout pixels).
    /// </summary>
    const float NameHeight = 28, DetailHeight = 22, RowGap = 9;

    /// <summary>
    /// Where the second line's status and ammunition start, as shares of the width.
    /// </summary>
    const float StatusAt = 0.423f, AmmoAt = 0.668f;

    static readonly Vector4 s_line = new(0.62f, 0.58f, 0.52f, 0.3f);

    static readonly WeaponSwitch[] s_switches = [WeaponSwitch.Armed, WeaponSwitch.AtWill];

    internal static string Name(int row) => "WeaponName" + N(row);

    internal static string Worker(int row) => "WeaponWorker" + N(row);

    internal static string Status(int row) => "WeaponStatus" + N(row);

    internal static string Ammo(int row) => "WeaponAmmo" + N(row);

    /// <summary>
    /// The tick button for switch <paramref name="which"/> of row <paramref name="row"/> (-1: all weapons').
    /// </summary>
    internal static string Switch(WeaponSwitch which, int row) => "Weapon" + which + (row < 0 ? "All" : N(row));

    /// <summary>
    /// The page's widgets.
    /// </summary>
    internal static string Layout() => $"""
        <Widget type="TabItem" skin="PanelEmpty" position_real="0 0 1 1" name="{Page}">
          {VehicleWindowLayout.Label(All, VehicleWindowLayout.LightInk)}
          {VehicleWindowLayout.Label(More, VehicleWindowLayout.DimInk)}
          {VehicleWindowLayout.Label(Note, VehicleWindowLayout.DimInk, wrap: true, align: "Left Top")}
          {string.Join('\n', s_switches.Select(s => VehicleWindowLayout.TickWidget(Switch(s, -1))))}
          {string.Join('\n', Enumerable.Range(0, Shown).Select(r => $"""
              {VehicleWindowLayout.Label(Name(r), VehicleWindowLayout.LightInk)}
              {VehicleWindowLayout.Label(Worker(r), VehicleWindowLayout.DimInk)}
              {VehicleWindowLayout.Label(Status(r), VehicleWindowLayout.LightInk)}
              {VehicleWindowLayout.Label(Ammo(r), VehicleWindowLayout.LightInk)}
              {string.Join('\n', s_switches.Select(s => VehicleWindowLayout.TickWidget(Switch(s, r))))}
              """))}
        </Widget>
        """;

    /// <summary>
    /// The weapons' rows, no two alike: of several of one name worked from one place each says where it is, and what still
    /// reads the same is numbered.
    /// </summary>
    internal static List<Row> Rows(VehicleSnapshot v)
    {
        var d = v.Definition;
        var rows = new List<(Row Row, string Place)>();
        for (int s = 0; s < Math.Min(d.Stations.Count, v.Stations.Length); s++)
            for (int k = 0; k < Math.Min(d.Stations[s].Weapons.Count, v.Stations[s].Weapons.Length); k++)
                rows.Add((RowOf(v, s, k), Place(v, d.Stations[s], d.Stations[s].Weapons[k])));

        bool Alike(Row a, Row b) => a.Name == b.Name && a.Worker == b.Worker;
        List<Row> placed = [.. rows.Select(r => r.Place.Length > 0 && rows.Count(o => Alike(o.Row, r.Row)) > 1
            ? r.Row with { Worker = r.Row.Worker.Length > 0 ? Texts.Tr("{1} ({2})", r.Row.Worker, r.Place) : r.Place } : r.Row)];
        return [.. placed.Select((r, i) => placed.Count(o => Alike(o, r)) > 1 ? r with { Name = r.Name + " " + N(placed.Take(i + 1).Count(o => Alike(o, r))) } : r)];
    }

    /// <summary>
    /// The row of weapon <paramref name="index"/> on station <paramref name="station"/>: an installed one goes by its component's name and its
    /// station's, one built in by its station's name and its operator's seat's.
    /// </summary>
    static Row RowOf(VehicleSnapshot v, int station, int index)
    {
        var d = v.Definition;
        var stands = d.Stations[station];
        var weapon = v.Stations[station].Weapons[index];
        string name = d.StationName(station), worker = name;
        if (v.Slots.FirstOrDefault(s => s.Slot.Id == stands.Weapons[index].Slot).Component is { } component) name = VehicleTexts.Named(d, component);
        else worker = Seat(d, stands) is >= 0 and var seat && d.SeatName(seat) is var sits && sits != name ? sits : "";

        return new Row(stands.Id, index, name, worker, StatusText(d, stands, weapon.Status), Ink(weapon.Status), AmmoText(weapon), weapon.Armed, weapon.AtWill)
        {
            Carries = weapon.Stored >= 0 && weapon.Carried >= 0,
        };
    }

    /// <summary>
    /// The seat <paramref name="station"/> is worked from (-1: the driver's of a vehicle with none).
    /// </summary>
    static int Seat(VehicleDefinition d, WeaponStation station) => station.Seat >= 0 ? station.Seat : d.DriverSeat;

    /// <summary>
    /// Where <paramref name="weapon"/> is on the vehicle: the slot of the component that brings its station and its own slot, by their names
    /// (empty: built into the vehicle).
    /// </summary>
    static string Place(VehicleSnapshot v, WeaponStation station, MountedWeapon weapon)
    {
        var slots = v.Slots.Select(s => s.Slot).ToList();
        var own = slots.Find(s => s.Id == weapon.Slot);
        var host = own is { Host: { } id } ? slots.Find(s => s.Id == id)
            : own is null ? slots.Find(s => station.Id.StartsWith(SlotDefinition.FittedId(s.Id, ""), StringComparison.Ordinal))
            : null;
        return string.Join(", ", new[] { host, own }.OfType<SlotDefinition>().Select(s => VehicleTexts.SlotName(v.Definition, s)));
    }

    /// <summary>
    /// A weapon's ammunition: in the ammo store, and what its gunner carries where the gunner's seat has it load by hand.
    /// </summary>
    static string AmmoText(WeaponView weapon) =>
        weapon.Stored < 0 ? ""
        : Texts.Tr("Ammo:") + " " + (weapon.Carried < 0 ? N(weapon.Stored) : Texts.Tr("{1} + {2} carried", N(weapon.Stored), N(weapon.Carried)));

    static string Ink(WeaponStatus status) => status switch
    {
        WeaponStatus.Ready => VehicleWindowLayout.LightInk,
        WeaponStatus.Reloading or WeaponStatus.Disarmed => VehicleWindowLayout.DimInk,
        _ => VehicleWindowLayout.BadInk,
    };

    static string StatusText(VehicleDefinition d, WeaponStation station, WeaponStatus status) => status switch
    {
        WeaponStatus.Ready => Texts.Tr("Ready"),
        WeaponStatus.Reloading => Texts.Tr("Reloading"),
        WeaponStatus.Disarmed => Texts.Tr("Disarmed"),
        WeaponStatus.NoPower => Texts.Tr("No power"),
        WeaponStatus.NoAmmo => Texts.Tr("No ammo"),
        _ => OperatorText(d, station, down: status == WeaponStatus.OperatorDown),
    };

    /// <summary>
    /// That nobody works <paramref name="station"/>, or who does is <paramref name="down"/>: its gunner, or for one worked from the driver's seat
    /// whoever steers such a vehicle.
    /// </summary>
    static string OperatorText(VehicleDefinition d, WeaponStation station, bool down)
    {
        if (Seat(d, station) != d.DriverSeat) return down ? Texts.Tr("Gunner down") : Texts.Tr("No gunner");
        if (d.Flight is not null || d.Walker is not null) return down ? Texts.Tr("Pilot down") : Texts.Tr("No pilot");
        if (d.Hull is not null) return down ? Texts.Tr("Helmsman down") : Texts.Tr("No helmsman");

        return down ? Texts.Tr("Driver down") : Texts.Tr("No driver");
    }

    /// <summary>
    /// The commands widget action <paramref name="action"/> gives on vehicle <paramref name="v"/> as it is now: a weapon's switch the other way;
    /// all weapons' off when every one has it on, else on (none for another action).
    /// </summary>
    internal static IReadOnlyList<SetWeaponSwitch> Commands(VehicleSnapshot v, string action, long tick)
    {
        if (!action.StartsWith(SwitchAction, StringComparison.Ordinal)) return [];

        string[] parts = action[SwitchAction.Length..].Split(':', 3);
        if (parts.Length < 2 || !Enum.TryParse<WeaponSwitch>(parts[0], out var which)) return [];

        var rows = Rows(v);
        bool every = parts.Length == 2 && parts[1] == Every, on = every && !rows.All(r => r.Is(which));
        return
        [
            .. rows.Where(r => every ? r.Is(which) != on : parts.Length == 3 && r.Station == parts[2] && N(r.Index) == parts[1])
                .Select(r => new SetWeaponSwitch(v.Id, r.Station, r.Index, which, !r.Is(which)) { Tick = tick }),
        ];
    }

    /// <summary>
    /// Lays the page out in <paramref name="page"/> (layout pixels): all weapons' row, each weapon's name with its switches at the right, under it
    /// who works it, its status and its ammunition, then how many more there are and the note.
    /// </summary>
    internal static void Bind(UiWindowBind bind, VehicleSnapshot v, Vector2 page)
    {
        var rows = Rows(v);
        float width = page.X - 2 * WindowWidgets.Pad, y = WindowWidgets.Pad;
        string[] captions = [.. s_switches.Select(Caption)];
        float[] ticks = [.. captions.Select(c => WindowWidgets.TickWidth(bind, c))];
        float named = width - ticks.Sum() - WindowWidgets.FigureGap;
        if (rows.Count > 1)
        {
            Text(bind, All, Texts.Tr("All weapons"), WindowWidgets.Pad, y, named, NameHeight);
            BindSwitches(bind, -1, Every, captions, ticks, y, page.X, rows.All(r => r.Armed), rows.All(r => r.AtWill), rows.Any(r => r.Armed));
            y += NameHeight;
            Divide(bind, ref y, page.X);
        }
        else
            Hide(bind, [All, .. s_switches.Select(s => Switch(s, -1))]);

        int shown = rows.Count > Shown ? Shown - 1 : rows.Count;
        for (int i = 0; i < shown; i++)
        {
            if (i > 0) Divide(bind, ref y, page.X);
            Text(bind, Name(i), rows[i].Name, WindowWidgets.Pad, y, named, NameHeight);
            BindSwitches(bind, i, N(rows[i].Index) + ":" + rows[i].Station, captions, ticks, y, page.X, rows[i].Armed, rows[i].AtWill, rows[i].Armed);
            BindDetails(bind, i, rows[i], y + NameHeight, width);
            y += NameHeight + DetailHeight;
        }

        for (int i = shown; i < Shown; i++) Hide(bind, [Name(i), Worker(i), Status(i), Ammo(i), .. s_switches.Select(s => Switch(s, i))]);
        BindFoot(bind, rows.Count - shown, captions, y, page);
    }

    /// <summary>
    /// What stands under the weapons' rows, from <paramref name="y"/> on: how many <paramref name="more"/> there are and the note on the switches.
    /// </summary>
    static void BindFoot(UiWindowBind bind, int more, string[] captions, float y, Vector2 page)
    {
        float width = page.X - 2 * WindowWidgets.Pad;
        if (more > 0)
        {
            Divide(bind, ref y, page.X);
            Text(bind, More, Texts.Tr("{1} more weapons", more), WindowWidgets.Pad, y, width, DetailHeight);
            y += DetailHeight;
        }
        else
            bind.Hide(More);

        bind.Bindings.Text[Note] = Texts.Tr("{1}: switched off, a weapon neither aims nor fires and draws no electricity, and its gunner's seat is an ordinary one. {2}: its gunner picks the targets; switched off, it fires only at the one you order.", captions[0], captions[1]);
        bind.Place(Note, WindowWidgets.Pad, y + RowGap, width, page.Y - WindowWidgets.Pad - y - RowGap);
    }

    static string Caption(WeaponSwitch which) => which == WeaponSwitch.Armed ? Texts.Tr("Armed") : Texts.Tr("Fire at will");

    /// <summary>
    /// A row's second line: who works the weapon, its status and its ammunition, one with its gunner's share explained by a tooltip.
    /// </summary>
    static void BindDetails(UiWindowBind bind, int row, Row weapon, float y, float width)
    {
        float left = WindowWidgets.Pad, status = left + width * StatusAt, ammo = left + width * AmmoAt;
        Text(bind, Worker(row), weapon.Worker, left, y, status - left - WindowWidgets.FigureGap, DetailHeight);
        Text(bind, Status(row), weapon.Status, status, y, ammo - status - WindowWidgets.FigureGap, DetailHeight);
        bind.Bindings.Properties[Status(row)] = new Dictionary<string, string> { ["TextColour"] = weapon.Ink };
        Text(bind, Ammo(row), weapon.Ammo, ammo, y, left + width - ammo, DetailHeight);
        if (weapon.Carries)
        {
            bind.Bindings.Properties[Ammo(row)] = new Dictionary<string, string>
            {
                ["tooltip_type"] = "0",
                ["tooltip_text"] = Texts.Tr("Shots in the vehicle's ammo store, for every weapon that takes them, and what the gunner carries"),
            };
        }
    }

    /// <summary>
    /// Row <paramref name="row"/>'s tick buttons (<paramref name="ticks"/> wide), the last one ending at the page's right edge: Fire at will is
    /// disabled where nothing is armed.
    /// </summary>
    static void BindSwitches(UiWindowBind bind, int row, string target, string[] captions, float[] ticks, float y, float right, bool armed, bool atWill, bool usable)
    {
        float x = right - WindowWidgets.Pad - ticks.Sum();
        for (int i = 0; i < s_switches.Length; i++)
        {
            var which = s_switches[i];
            string widget = Switch(which, row);
            WindowWidgets.Tick(bind, widget, captions[i], SwitchAction + which + ":" + target, which == WeaponSwitch.Armed ? armed : atWill, x, y, ticks[i], NameHeight);
            if (which == WeaponSwitch.AtWill && !usable) WindowWidgets.Disable(bind.Bindings, widget);
            x += ticks[i];
        }
    }

    static void Text(UiWindowBind bind, string widget, string text, float x, float y, float width, float height)
    {
        bind.Place(widget, x, y, width, height);
        bind.Bindings.Text[widget] = WindowWidgets.Fit(bind, text, width);
    }

    /// <summary>
    /// The gap between two rows at <paramref name="y"/>, a line in its middle.
    /// </summary>
    static void Divide(UiWindowBind bind, ref float y, float right)
    {
        float middle = y + RowGap / 2;
        bind.Line(new UiWindowLine(new(WindowWidgets.Pad, middle), new(right - WindowWidgets.Pad, middle), s_line) { Anchor = Page });
        y += RowGap;
    }

    static void Hide(UiWindowBind bind, IEnumerable<string> widgets)
    {
        foreach (string widget in widgets) bind.Hide(widget);
    }

    static string N(int v) => v.ToString(CultureInfo.InvariantCulture);
}
