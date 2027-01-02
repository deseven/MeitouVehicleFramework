using System.Globalization;
using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// What the console's <c>vehicles</c> says of a vehicle: all its state on one line.
/// </summary>
static class VehicleListing
{
    internal const float UnitsPerMetre = 10;

    /// <summary>
    /// A vehicle's line in the listing. Not plain from the words: wheels on the ground of all of them; riders by seat, ~ after one who does nothing
    /// from it (an animal, one who is down); aboard, how many stand on its closed deck; mass and load in kg; the fuel in litres, its burn in litres an
    /// hour, dry when its engine's tanks are empty; horn, the tick it last sounded. Of a steam engine and an electric drive in the same way what they
    /// run on, "water 180/200 burn 12.3 per-100-km 31" (litres, kilograms, kilowatt hours, and of each what those it uses hold), dry and what of it is
    /// out. A setting of the player's is there only when it is not as it comes.
    /// </summary>
    internal static string Line(VehicleSnapshot v)
    {
        string goal = v.Goal is { } g ? string.Create(CultureInfo.InvariantCulture, $"{g.X:0},{g.Z:0}") : "none";
        if (v.Column is not null) goal += " column " + v.Column;
        if (v.SpeedCap < 1e6f) goal += string.Create(CultureInfo.InvariantCulture, $" cap {v.SpeedCap:0}");
        string riders = v.Riders.Length == 0 ? "none" : string.Join(' ', v.Riders.Select((r, s) => r.IsNone ? "-" : $"c:{r.Slot}.{r.Generation}{(s < v.Passive.Length && v.Passive[s] ? "~" : "")}"));
        int grounded = v.Wheels.Count(w => w.Grounded);
        int spinning = v.Wheels.Count(w => w.Spinning);
        string ramp = Ramps(v) + Anchors(v) + Coupled(v) + Set(v);
        string health = string.Create(CultureInfo.InvariantCulture, $" health {v.Health:0.00}{(v.Destroyed ? " destroyed" : v.Broken ? " broken" : "")}{(v.Down ? " down" : "")}{(v.Recoverable ? " recoverable" : "")}");
        if (v.Stranded) health += " stranded";
        if (v.Definition.EngineSound is not null) health += " engine " + (!v.EngineOn ? "off" : v.EngineAge < VehicleEngines.StartFor(v.Definition) ? "starting" : "on");
        var up = Vector3.Transform(Vector3.UnitY, v.Rotation);
        health += string.Create(CultureInfo.InvariantCulture, $" up {up.X:0.00},{up.Y:0.00},{up.Z:0.00}");
        health += string.Create(CultureInfo.InvariantCulture, $" mass {v.Definition.Mass + v.Load:0} load {v.Load:0}");
        if (v.Slots.Count > 0) health += " components " + string.Join(',', v.Slots.Select(s => s.Slot.Id + "=" + (s.Component?.Id ?? "-")));
        if (!v.Operable) health += " inoperable";
        if (v.Definition.Powerless) health += " powerless";
        if (v.Definition.Fuelled) health += string.Create(CultureInfo.InvariantCulture, $" fuel {v.Fuel:0.#} burn {v.FuelBurn:0.##}{(v.Dry ? " dry" : "")}");
        if (v.Definition.Fuelled && v.FuelPer100Km >= 0) health += string.Create(CultureInfo.InvariantCulture, $" per-100-km {v.FuelPer100Km:0.#}");
        if (!v.Definition.Fuelled) health += string.Concat(v.Feeds.Select(Feed)) + (v.Lacking is { } lacking ? " dry " + CommandWords.Of(lacking) : "");
        if (v.Boiler is { } boiler) health += Boiler(v, boiler);
        if (v.Tanks.Length > 0) health += " tanks " + string.Join(',', v.Tanks.Select(t => Tank(v.Definition, t)));
        if (v.DrawsWater) health += " draws-water";
        if (v.Definition.Power.Generates > 0 || v.ElectricAsked > 0 || v.DeckMakes > 0)
            health += string.Create(CultureInfo.InvariantCulture, $" electricity {v.ElectricLoad:0.#}/{v.Definition.Power.Generates + v.DeckMakes:0.#} asked {v.ElectricAsked:0.#} batteries {v.DeckFlow:+0.#;-0.#;0}");
        if (v.Charging is { } charging) health += Plug(charging, v.BatteryFlow);
        if (v.FedLoad > 0) health += string.Create(CultureInfo.InvariantCulture, $" charges others {v.FedLoad:0.#}");
        if (v.Definition.Lights.Count > 0) health += " lights " + (v.LightsOff ? "off" : v.LightsLit ? "lit" : "auto");
        if (v.Definition.Inventory is { } grid) health += $" items {v.Items} in {(grid.Count > 1 ? $"{grid.Count}x" : "")}{grid.Width}x{grid.Height}";
        if (Ammo(v) is { } ammo) health += " " + ammo;
        if (v.HornTick >= 0) health += $" horn {v.HornTick}";
        if (v.Flight is { } flight)
            health += string.Create(CultureInfo.InvariantCulture, $" flight {flight.Phase} mode {flight.Mode} rotor {flight.Rotor:0.00} lift {flight.Lift:0.00} above {flight.Above:0}");
        var p = v.Position;
        return string.Create(CultureInfo.InvariantCulture, $"{v.Id.Value} {v.Definition.Id} at {p.X:0.0},{p.Y:0.0},{p.Z:0.0} "
            + $"speed {v.Speed:0.0} held {v.Held} goal {goal} path {v.PathLeft} wheels {grounded}/{v.Wheels.Length} spinning {spinning} riders {riders} "
            + $"aboard {v.Aboard.Length}{ramp}{health}");
    }

    /// <summary>
    /// The player's settings of it that are not as they come, " limit half height 10 stance evade" (metres; empty: none).
    /// </summary>
    static string Set(VehicleSnapshot v) => (v.SpeedLimit == SpeedLimit.Max ? "" : " limit " + CommandWords.Of(v.SpeedLimit))
        + (v.Flight is { } flight && flight.CruiseHeight != v.Definition.Flight?.CruiseHeight ? " height " + Metres(flight.CruiseHeight) : "")
        + (v.CombatStance == CombatStance.Auto ? "" : " stance " + CommandWords.Of(v.CombatStance));

    /// <summary>
    /// One thing a steam engine or an electric drive runs on in the listing (<see cref="Line"/>).
    /// </summary>
    static string Feed(FeedView feed) => string.Create(CultureInfo.InvariantCulture,
        $" {CommandWords.Of(feed.Pool)} {feed.Amount:0.#}/{feed.Capacity:0.#} burn {feed.Burn:0.##}{(feed.Per100Km >= 0 ? $" per-100-km {feed.Per100Km.ToString("0.#", CultureInfo.InvariantCulture)}" : "")}");

    /// <summary>
    /// A steam vehicle's boiler in the listing, " boiler 93 lit ready-in 80 keeps-steam awaits-steam": its degrees C, its fire lit or out, the seconds
    /// until its engine works (0: it does; -: its fire is out), whether the player has steam kept up, and whether its order waits for steam, its
    /// own or that of another one sent with it.
    /// </summary>
    static string Boiler(VehicleSnapshot v, BoilerView boiler) => string.Create(CultureInfo.InvariantCulture,
        $" boiler {boiler.Temperature:0} {(v.EngineOn ? "lit" : "out")} ready-in {(boiler.Ready ? "0" : v.EngineOn ? boiler.SecondsLeft.ToString("0", CultureInfo.InvariantCulture) : "-")}{(boiler.Keep ? " keeps-steam" : "")}{(v.Awaits ? " awaits-steam" : "")}");

    /// <summary>
    /// A tank in the listing: its slot (chassis, chassis-cargo: the chassis' own), its litres of what it holds and its switches (u used, g gives,
    /// t takes, - none): "rack=62/100:ut".
    /// </summary>
    static string Tank(VehicleDefinition d, TankView t)
    {
        string name = TankSlots.Key(d, t.Slot) ?? (t.Transport ? "chassis-cargo" : "chassis");
        string taps = (t.Tap.Use ? "u" : "") + (t.Tap.Gives ? "g" : "") + (t.Tap.Takes ? "t" : "");
        return string.Create(CultureInfo.InvariantCulture, $"{name}={t.Litres:0.#}/{t.Capacity:0.#}:{(taps.Length > 0 ? taps : "-")}");
    }

    /// <summary>
    /// An electric vehicle's plug in the listing, " plug in 150.2/186 full 870 flow +147.2 at Heng": whether it is plugged in, what it gets of what it
    /// asks for (-: not known yet), what the place's own batteries take before it (+99.5, where they do), the seconds until it is full (-: never),
    /// what goes into its batteries (kW) and where it is, or would be, plugged in (nowhere: it can't be).
    /// </summary>
    static string Plug(ChargeView plug, float flow) => string.Create(CultureInfo.InvariantCulture,
        $" plug {(plug.Plugged ? "in" : "out")} {plug.Got?.ToString("0.#", CultureInfo.InvariantCulture) ?? "-"}/{plug.Asked:0.#}{(plug.OwnBatteries > 0 ? $"+{plug.OwnBatteries.ToString("0.#", CultureInfo.InvariantCulture)}" : "")} full {plug.SecondsLeft?.ToString("0", CultureInfo.InvariantCulture) ?? "-"} flow {flow:+0.#;-0.#;0} at {(plug.Refusal is null ? plug.Place : null) ?? "nowhere"}");

    /// <summary>
    /// The ramps of a vehicle's line in the listing: one ramp as down or up, how far lowered and its stretch; several each by its id, up, down or
    /// lowering (on its way either way) and how far.
    /// </summary>
    static string Ramps(VehicleSnapshot v)
    {
        var ramps = v.Definition.Ramps;
        if (ramps.Count == 0) return "";
        if (ramps.Count == 1) return string.Create(CultureInfo.InvariantCulture, $" ramp {(v.RampDown ? "down" : "up")} {v.RampLowered:0.00} x{v.RampFit:0.00}");

        var parts = ramps.Select((r, i) => i < v.Ramps.Count ? v.Ramps[i] : default).Select((s, i) =>
            string.Create(CultureInfo.InvariantCulture, $"{ramps[i].Id}:{(s.Open ? "down" : s.Lowered <= 0 && !s.Down ? "up" : "lowering")} {s.Lowered:0.00}"));
        return " ramps " + string.Join(' ', parts);
    }

    /// <summary>
    /// A hull's anchors in the listing: each stowed, waiting, falling, down or hauling, the chain paid out (metres) and how taut it is.
    /// </summary>
    static string Anchors(VehicleSnapshot v) => v.Anchors.Count == 0 ? ""
        : " anchors " + string.Join(' ', v.Anchors.Select(a => string.Create(CultureInfo.InvariantCulture, $"{a.Phase.ToString().ToLowerInvariant()}:{a.Chain / UnitsPerMetre:0.0}m/{a.Tension:0.00}")));

    /// <summary>
    /// What a vehicle that can tow or be towed is coupled to in the listing, " offered 7 tows 5 towed-by 3 head 1 drawbar 0.12/-0.03": the one <c>vehicle
    /// attach</c> would take now, the others and the one that pulls them all by their numbers, and where its drawbar points and how far it is raised (radians).
    /// </summary>
    static string Coupled(VehicleSnapshot v)
    {
        if (v.Coupling is not { } coupling) return "";

        static string Other(string word, VehicleId id) => id.IsNone ? "" : $" {word} {id.Value}";
        return Other("offered", coupling.Offer) + Other("tows", coupling.Tows) + Other("towed-by", coupling.TowedBy) + (coupling.TowedBy.IsNone ? "" : Other("head", coupling.Head))
            + (v.Definition.Drawbar is null ? "" : string.Create(CultureInfo.InvariantCulture, $" drawbar {coupling.Turn:0.00}/{coupling.Tilt:0.00}"));
    }

    /// <summary>
    /// Its ammo store, "ammo 2 items 1100 rounds in 8x8" (null: none).
    /// </summary>
    internal static string? Ammo(VehicleSnapshot v) =>
        v.Definition.AmmoGrid is { } grid && !v.Destroyed ? $"ammo {v.AmmoItems} items {v.AmmoRounds} rounds in {grid.Width}x{grid.Height}" : null;

    internal static string Metres(float units) => (units / UnitsPerMetre).ToString("0.#", CultureInfo.InvariantCulture);
}
