using System.Globalization;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicle window's tab on what a vehicle runs on where that is no fuel (<see cref="FuelTab.Of"/> is the fuel's): a steam engine's boiler
/// with its water and its carbon, or an electric drive's batteries and its plug. What is used goes by the hour of the speeds shown, as fuel does, but
/// a charge is waited for by the game's clock (<see cref="Wait"/>), and steam, as in the message after an order, by minutes and seconds
/// (<see cref="VehicleBoiler.Clock"/>). The HUD and the toolbar take their texts from here.
/// </summary>
static class EnergyTab
{
    /// <summary>
    /// What the tick button "Keep steam up" sends.
    /// </summary>
    internal const string KeepAction = "keep-steam";

    /// <summary>
    /// The command widget action <paramref name="action"/> gives on vehicle <paramref name="v"/>: its steam kept up, or no longer (null: another action).
    /// </summary>
    internal static KeepSteam? Command(VehicleSnapshot v, string action, long tick) =>
        action == KeepAction && v.Boiler is { } boiler ? new(v.Id, !boiler.Keep) { Tick = tick } : null;

    /// <summary>
    /// The electricity (units) under which nothing is said to come: it would be shown as 0.
    /// </summary>
    const float Nothing = 0.5f;

    /// <summary>
    /// Whether <paramref name="v"/> runs on steam or on batteries.
    /// </summary>
    internal static bool Has(VehicleSnapshot v) => v.Boiler is not null || v.Definition.Power.Electric is not null;

    internal static string Caption(VehicleSnapshot v) => v.Boiler is not null ? Texts.Tr("Boiler") : Texts.Tr("Battery");

    internal static Figures Of(VehicleSnapshot v) => v.Boiler is { } boiler ? Steam(v, boiler) : Electric(v);

    /// <summary>
    /// The boiler and the player's switch for it with what it costs, then the water and the carbon: how much there is, how long or how far it lasts
    /// (<see cref="Reach"/>), the one that runs out first marked, and its stores with their switches.
    /// </summary>
    static Figures Steam(VehicleSnapshot v, BoilerView boiler)
    {
        string keep = Texts.Tr("Keep steam up"), use = Texts.Tr("Use"), gives = Texts.Tr("Gives"), takes = Texts.Tr("Takes");
        return Page(v,
            [.. Boiler(v, boiler)],
            [
                new(Texts.Tr("Water tanks"), [.. Rows(v, FuelPool.Water)], Stores(v, FuelPool.Water)) { Marked = First(v) == FuelPool.Water },
                new(Texts.Tr("Carbon bunkers"), [.. Rows(v, FuelPool.Carbon)], Stores(v, FuelPool.Carbon)) { Marked = First(v) == FuelPool.Carbon },
            ]) with
        {
            Ticks = new() { [1] = (KeepAction, boiler.Keep) },
            Note = Texts.Tr("{1}: the fire stays lit with no driver. {2}: the boiler uses this store. {3}: workers may take from it for other stores. {4}: workers fill it, with {3} on only from what is spare.",
                keep, use, gives, takes),
        };
    }

    /// <summary>
    /// The charge, what is used of it and how long or how far it lasts, the batteries with the most they charge with, and while it is plugged in where,
    /// what it gets there and when it is full; under them what there is to say about its plug (<see cref="PlugHint"/>).
    /// </summary>
    static Figures Electric(VehicleSnapshot v)
    {
        var groups = new List<Group>();
        if (Stores(v, FuelPool.Battery) is { Count: > 0 } batteries) groups.Add(new(Texts.Tr("Batteries"), [], batteries));
        if (v.Charging is { Plugged: true } plug) groups.Add(new(Texts.Tr("Charging"), [.. Charging(plug)], []));
        return Page(v, [Row(v, FuelPool.Battery), (Texts.Tr("In use"), InUse(v)), Reach(v, FuelPool.Battery)], groups) with
        {
            Note = PlugHint(v),
        };
    }

    /// <summary>
    /// Rows under a heading: the group's own, the last of them marked or not, then one for each of its stores.
    /// </summary>
    readonly record struct Group(string Heading, List<(string Name, string Value)> Rows, List<(string Name, TankView Tank)> Stores)
    {
        public bool Marked { get; init; }
    }

    /// <summary>
    /// The page: <paramref name="first"/>, the <paramref name="groups"/> and the transport tanks as the fuel's page has them. Stores that find no room
    /// are counted in their group's last row (<see cref="Shares"/>).
    /// </summary>
    static Figures Page(VehicleSnapshot v, List<(string Name, string Value)> first, List<Group> groups)
    {
        const float heading = FiguresPage.HeadingGap + FiguresPage.HeadingHeight, row = WindowWidgets.RowHeight;
        var page = new Figures([.. first]);
        float room = VehicleWindow.DollRoom.Y - 2 * WindowWidgets.Pad - first.Count * row - groups.Sum(g => heading + g.Rows.Count * row);
        bool transport = v.Definition.FuelCargoCapacity > 0;
        int[] shown = Shares([.. groups.Select(g => g.Stores.Count)], (int)((room - (transport ? heading + row : 0)) / row));
        foreach (var (group, most) in groups.Zip(shown))
        {
            page.Headings.Add(page.Rows.Count);
            page.Rows.Add((group.Heading, ""));
            page.Rows.AddRange(group.Rows);
            if (group.Marked) page.Marked.Add(page.Rows.Count - 1);
            int whole = most < group.Stores.Count ? Math.Max(0, most - 1) : most;
            foreach (var (name, tank) in group.Stores.Take(whole))
            {
                var slot = v.Definition.FuelSlots[tank.Slot];
                if (FuelTanks.Settable(slot, FuelSwitch.Use)) page.Switches[page.Rows.Count] = (slot.Slot, tank.Tap, true);
                string amount = VehicleTexts.Amount(tank.Pool, tank.Litres, tank.Capacity);
                page.Rows.Add((name, slot.ChargeRate > 0 ? Texts.Tr("{1}, charges with up to {2}", amount, N(slot.ChargeRate)) : amount));
            }

            if (most > whole) page.Rows.Add(("", Texts.Tr("{1} more", group.Stores.Count - whole)));
        }

        if (!transport) return page;

        var tanks = FuelTab.Of(v, 2 + (int)((room - heading - row - shown.Sum() * row) / row));
        int at = page.Rows.Count;
        page.Rows.AddRange(tanks.Rows);
        foreach (int h in tanks.Headings) page.Headings.Add(at + h);
        foreach (var (r, tap) in tanks.Switches) page.Switches[at + r] = tap;
        return page;
    }

    /// <summary>
    /// How many rows each of several groups of <paramref name="stores"/> stores gets of <paramref name="room"/> rows: all its own where there is room for
    /// everybody's, else as many as the others, so that none is without.
    /// </summary>
    internal static int[] Shares(IReadOnlyList<int> stores, int room)
    {
        int[] shares = new int[stores.Count];
        for (bool given = true; given;)
        {
            given = false;
            for (int i = 0; i < shares.Length && shares.Sum() < room; i++)
            {
                if (shares[i] >= stores[i]) continue;

                shares[i]++;
                given = true;
            }
        }

        return shares;
    }

    static List<(string Name, TankView Tank)> Stores(VehicleSnapshot v, FuelPool pool)
    {
        var d = v.Definition;
        return
        [
            .. from t in v.Tanks
               where t.Pool == pool && t.Slot >= 0
               let slot = d.FuelSlots[t.Slot].Slot
               select (d.AllSlots.FirstOrDefault(s => s.Id == slot) is { } at ? VehicleTexts.SlotName(d, at) : slot, t),
        ];
    }

    /// <summary>
    /// What there is to say of the stores of <paramref name="pool"/>: what is in them and how long or how far that lasts.
    /// </summary>
    internal static (string Name, string Value)[] Rows(VehicleSnapshot v, FuelPool pool) => [Row(v, pool), Reach(v, pool)];

    static (string Name, string Value) Row(VehicleSnapshot v, FuelPool pool) =>
        (pool switch { FuelPool.Water => Texts.Tr("Water"), FuelPool.Carbon => Texts.Tr("Carbon"), _ => Texts.Tr("Charge") }, Left(v, pool));

    /// <summary>
    /// The same in one row: what is in them, and whether they run out first.
    /// </summary>
    internal static (string Name, string Value) Brief(VehicleSnapshot v, FuelPool pool)
    {
        var (name, left) = Row(v, pool);
        return (name, First(v) == pool ? Texts.Tr("{1}, {2}", left, Texts.Tr("runs out first")) : left);
    }

    /// <summary>
    /// Where a vehicle is plugged in, what it gets there and when its batteries are full.
    /// </summary>
    internal static (string Name, string Value)[] Charging(ChargeView plug) =>
    [
        (Texts.Tr("Plugged in"), plug.Place ?? "-"),
        (Texts.Tr("Electricity"), Gets(plug)),
        (Texts.Tr("Full in"), Fills(plug) ? Wait(plug.SecondsLeft ?? 0) : "-"),
    ];

    static FeedView? Feed(VehicleSnapshot v, FuelPool pool)
    {
        foreach (var feed in v.Feeds)
            if (feed.Pool == pool) return feed;

        return null;
    }

    /// <summary>
    /// What is in the stores of <paramref name="pool"/> that <paramref name="v"/>'s engine uses, of what those hold; a charge with its share of full.
    /// </summary>
    internal static string Left(VehicleSnapshot v, FuelPool pool)
    {
        var feed = Feed(v, pool) ?? new FeedView(pool, 0, 0);
        string amount = VehicleTexts.Amount(pool, feed.Amount, feed.Capacity);
        return pool == FuelPool.Battery ? Texts.Tr("{1} ({2})", amount, Texts.Tr("{1}%", N(100 * Share(v, pool)))) : amount;
    }

    /// <summary>
    /// The share of full (0 to 1) of the stores of <paramref name="pool"/> that <paramref name="v"/>'s engine uses.
    /// </summary>
    internal static float Share(VehicleSnapshot v, FuelPool pool) =>
        Feed(v, pool) is { Capacity: > 0 } feed ? Math.Clamp(feed.Amount / feed.Capacity, 0, 1) : 0;

    /// <summary>
    /// How long what is left of <paramref name="pool"/> lasts, as the fuel's page has it in two rows (<see cref="FuelTab.Burns"/>): while it
    /// stands and uses some, the hours and what goes in one; else the way and what 100 km of it take, as it last travelled ("-" until that can be told).
    /// Plugged in it stands for as long as the player likes, so there it is always the way. Of a boiler's two the one that runs out first says so.
    /// </summary>
    internal static (string Name, string Value) Reach(VehicleSnapshot v, FuelPool pool)
    {
        bool hours = ByHours(v, pool);
        string name = hours ? Texts.Tr("Lasts") : Texts.Tr("Range");
        if (Feed(v, pool) is not { } feed || Lasts(v, pool) is not { } lasts) return (name, "-");

        string time = Tenths(lasts), used = Tenths(hours ? feed.Rate : feed.Per100Km);
        string text = Texts.Tr("{1} ({2})", hours ? Texts.Tr("{1} h", time) : Texts.Tr("{1} km", time), pool switch
        {
            FuelPool.Water => hours ? Texts.Tr("{1} l/h", used) : Texts.Tr("{1} l/100 km", used),
            FuelPool.Carbon => hours ? Texts.Tr("{1} kg/h", used) : Texts.Tr("{1} kg/100 km", used),
            _ => hours ? Texts.Tr("{1} kW", used) : Texts.Tr("{1} kWh/100 km", used),
        });
        return (name, First(v) == pool ? Texts.Tr("{1}, {2}", text, Texts.Tr("runs out first")) : text);
    }

    static bool ByHours(VehicleSnapshot v, FuelPool pool) => Feed(v, pool) is { Rate: >= 0 } && v.Charging is not { Plugged: true };

    /// <summary>
    /// How many hours or kilometres (<see cref="ByHours"/>) what is left of <paramref name="pool"/> lasts (null: none is used, or it can't be told yet).
    /// </summary>
    static float? Lasts(VehicleSnapshot v, FuelPool pool)
    {
        if (Feed(v, pool) is not { } feed) return null;

        bool hours = ByHours(v, pool);
        float used = hours ? feed.Rate : feed.Per100Km;
        return used > 0 ? feed.Amount / used * (hours ? 1 : 100) : null;
    }

    /// <summary>
    /// Which of the stores <paramref name="v"/> can't do without one of runs out first at what it uses of them (null: it uses one kind only, or that
    /// can't be told).
    /// </summary>
    internal static FuelPool? First(VehicleSnapshot v)
    {
        if (v.Feeds.Length < 2 || v.Feeds.Any(f => Lasts(v, f.Pool) is null)) return null;

        return v.Feeds.MinBy(f => Lasts(v, f.Pool)).Pool;
    }

    /// <summary>
    /// What the batteries give now: for the drive and for what is used on board, apart when both take some.
    /// </summary>
    static string InUse(VehicleSnapshot v)
    {
        float aboard = v.EngineLoad, drive = MathF.Max(0, (Feed(v, FuelPool.Battery)?.Burn ?? 0) - aboard);
        return drive > 0 && aboard > 0
            ? Texts.Tr("drive {1} kW, on board {2} kW", Tenths(drive), Tenths(aboard))
            : Texts.Tr("{1} kW", Tenths(drive + aboard));
    }

    /// <summary>
    /// <paramref name="v"/>'s boiler, and what keeping its steam up costs.
    /// </summary>
    internal static (string Name, string Value)[] Boiler(VehicleSnapshot v, BoilerView boiler) =>
        [(Texts.Tr("Boiler"), BoilerText(v, boiler)), (Texts.Tr("Keep steam up"), Keeping(boiler))];

    /// <summary>
    /// How <paramref name="v"/>'s boiler is and how hot.
    /// </summary>
    internal static string BoilerText(VehicleSnapshot v, BoilerView boiler)
    {
        string heat = N(boiler.Temperature);
        string state = v.EngineOn ? boiler.Ready ? Texts.Tr("Ready") : Texts.Tr("Heating up, {1} left", VehicleBoiler.Clock(boiler.SecondsLeft))
            : heat == N(SteamPlant.Ambient) ? Texts.Tr("Cold")
            : Texts.Tr("Cooling");
        return Texts.Tr("{1} ({2})", state, Texts.Tr("{1} °C", heat));
    }

    /// <summary>
    /// A boiler's heat where there is no room for more.
    /// </summary>
    internal static string Degrees(BoilerView boiler) => N(boiler.Temperature) + "°";

    /// <summary>
    /// What keeping steam up costs. By the game's hour, unlike the other uses: it is for as long as the vehicle is left standing.
    /// </summary>
    internal static string Keeping(BoilerView boiler)
    {
        float hour = boiler.Keeping * (float)World.SecondsPerGameHour / VehicleFuel.SecondsPerHour;
        return Texts.Tr("{1} kg of carbon an in-game hour", hour.ToString(hour < 1 ? "0.00" : "0.0", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// What a plugged-in vehicle gets of the electricity it asks for ("-": not known yet, or it asks for none).
    /// </summary>
    internal static string Gets(ChargeView plug) => plug is { Got: { } got, Asked: > 0 } ? Texts.Tr("{1} of {2}", N(got), N(plug.Asked)) : "-";

    /// <summary>
    /// Whether its batteries fill.
    /// </summary>
    internal static bool Fills(ChargeView plug) => plug is { Got: >= Nothing, SecondsLeft: > 0 };

    /// <summary>
    /// What is to be said about <paramref name="v"/>'s plug: why its batteries don't fill while it is plugged in (null: they do), else where it can be
    /// or why it can't.
    /// </summary>
    internal static string? PlugHint(VehicleSnapshot v)
    {
        if (v.Charging is not { } plug) return null;
        if (!plug.Plugged) return plug.Refusal ?? Texts.Tr("It can be plugged in here: {1}.", plug.Place);
        if (plug.SecondsLeft == 0) return Texts.Tr("Its batteries are full.");
        if (plug.Got is not { } got || Fills(plug)) return null;
        if (got >= Nothing) return Texts.Tr("All it gets is used on board.");

        return plug.OwnBatteries > 0
            ? Texts.Tr("It gets nothing yet: {1} charges its own batteries first.", plug.Place)
            : Texts.Tr("It gets nothing: {1} has no electricity to spare.", plug.Place);
    }

    /// <summary>
    /// A wait of <paramref name="seconds"/> of game time as the player counts it: minutes and seconds under an hour of the game's clock, else such hours.
    /// </summary>
    internal static string Wait(float seconds) => seconds < World.SecondsPerGameHour
        ? VehicleBoiler.Clock(seconds)
        : Texts.Tr("{1} in-game hours", Tenths(seconds / (float)World.SecondsPerGameHour));

    /// <summary>
    /// As the fuel's figures are (<see cref="VehicleTexts.Tenths"/>), but nothing is a plain 0.
    /// </summary>
    internal static string Tenths(float figure) => figure > 0 ? VehicleTexts.Tenths(figure) : "0";

    static string N(float figure) => MathF.Round(figure).ToString("0", CultureInfo.InvariantCulture);
}
