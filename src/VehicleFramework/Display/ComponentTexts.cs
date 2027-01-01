using System.Globalization;
using Meitou.Game.Ui;
using Meitou.Localisation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// What the game shows of a component's item: its name and description in the player's language (the engine doesn't translate a
/// record a mod adds, so they go through the component's own <see cref="ComponentDefinition.Translate"/>), and in its tooltip what
/// it is (<see cref="Figures"/>), the ammunition its weapons use (<see cref="Ammo"/>, by the items' names as shown) and the vehicles whose slots take it
/// (<see cref="SlotDefinition.Takes"/>), of every mod, in the order they were registered; in the tooltip of an item that is fuel, water or carbon what
/// one holds (a tank's content is its charges, which the game shows itself). Host thread; it only reads the registered definitions.
/// </summary>
sealed class ComponentTexts(VehicleFrameworkMod framework) : IUiExtension
{
    /// <summary>
    /// About how many characters a row holds before the next vehicle goes to a row of its own, and the most rows.
    /// </summary>
    const int RowLength = 44, MostRows = 3;

    /// <summary>
    /// The names of what takes each component, by its id (<see cref="Takers"/>): the definitions don't change once the mods are loaded.
    /// </summary>
    readonly Dictionary<string, string[]> _takers = [with(StringComparer.Ordinal)];

    public string Id => "vehicle-component-texts";

    public void Register(UiRegistration registration)
    {
        registration.AddItemTooltipLines(Lines);
        registration.AddText(Shown);
    }

    string? Shown(ShownTextContext context) =>
        context.Kind != ShownTextKind.Record || !framework.Components.TryGetValue(context.Key, out var component) ? null
        : context.Field == "name" ? component.Text(component.Name)
        : context.Field == "description" ? component.Text(component.Description)
        : null;

    IEnumerable<UiItemTooltipLine> Lines(UiItemTooltipContext context)
    {
        UiItemTooltipLine[] supplies = [.. from s in Enum.GetValues<Supply>() where framework.Supplies(s).ContainsKey(context.Record) select SupplyLine(s, framework.Supplies(s)[context.Record])];
        if (supplies.Length > 0) return supplies;
        if (!framework.Components.TryGetValue(context.Record, out var component)) return [];
        if (!_takers.TryGetValue(component.Id, out var takers)) _takers[component.Id] = takers = Takers(component);
        // Marked and closed like the game's own rows ("-Weight:").
        string[] ammo = [.. Ammo(component).Select(framework.ItemName).Distinct()];
        return [.. Figures(component).Select(f => new UiItemTooltipLine($"-{f.Label}:", f.Value)),
            .. ammo.Length == 0 ? [] : Rows("-" + Texts.Tr("Ammo:"), ammo).Select(row => new UiItemTooltipLine(row)),
            .. takers.Length == 0 ? [] : Rows("-" + Texts.Tr("Fits:"), takers).Select(row => new UiItemTooltipLine(row))];
    }

    /// <summary>
    /// The items <paramref name="component"/>'s weapons use (<see cref="WeaponDefinition.Ammo"/>): its own weapon's and those built into its
    /// stations, each once, in that order. None for a part that only has mounts: what it uses is the installed weapons'.
    /// </summary>
    internal static IReadOnlyList<string> Ammo(ComponentDefinition component) =>
    [
        .. new[] { component.Weapon }.Concat(component.Weapons.SelectMany(s => s.Places).Select(p => p.Weapon)).OfType<WeaponDefinition>()
            .SelectMany(w => w.Ammo).Distinct(StringComparer.Ordinal),
    ];

    /// <summary>
    /// The row of an item that is a <paramref name="supply"/>: the <paramref name="amount"/> one holds.
    /// </summary>
    internal static UiItemTooltipLine SupplyLine(Supply supply, float amount)
    {
        string figure = amount.ToString("0.##", CultureInfo.InvariantCulture);
        string name = supply switch { Supply.Water => Texts.Tr("Water"), Supply.Carbon => Texts.Tr("Carbon"), _ => Texts.Tr("Fuel") };
        return new($"-{name}:", supply == Supply.Carbon ? Texts.Tr("{1} kg", figure) : Texts.Tr("{1} l", figure));
    }

    /// <summary>
    /// The names of the vehicles whose slots take <paramref name="component"/>; for one fitted to other components (an engine's
    /// upgrade), of the components whose own slots take it.
    /// </summary>
    string[] Takers(ComponentDefinition component)
    {
        string[] vehicles = [.. framework.Definitions.Values.Where(v => v.Slots.Any(s => s.Takes(component))).Select(v => v.Text(v.Name)).Distinct()];
        if (vehicles.Length > 0) return vehicles;

        return [.. framework.Components.Values.Where(c => c.Slots.Any(s => s.Takes(component))).Select(c => c.Text(c.Name)).Distinct()];
    }

    /// <summary>
    /// What the component is, as rows of a label and a value: an engine's or a motor's power, what its generator makes and what it burns at full power, a
    /// tank's litres or a bunker's kilograms (and its switches as it starts where they differ from the usual, used by the engine, taking and giving none,
    /// and whether several workers may work at it), what a battery holds, the most it charges with and how long that takes, what its own weapon and those
    /// built into its stations draw, the seats, turrets, storage and ammo store it brings, a gearbox's top speed, then the mod's own
    /// <see cref="ComponentDefinition.Details"/>.
    /// </summary>
    internal static IEnumerable<(string Label, string Value)> Figures(ComponentDefinition component)
    {
        if (component.Watts > 0) yield return (Texts.Tr("Power"), VehicleWindow.Power(component.Watts));
        if (component.Generates > 0) yield return (Texts.Tr("Generates"), component.Generates.ToString("0.#", CultureInfo.InvariantCulture));
        if (component.Burn > 0) yield return (Texts.Tr("Consumption"), Texts.Tr("{1} l/h", component.Burn.ToString("0.#", CultureInfo.InvariantCulture)));
        if (component.Fuel > 0) yield return (Texts.Tr("Tank"), Texts.Tr("{1} l", component.Fuel.ToString("0.#", CultureInfo.InvariantCulture)));
        if (component.FuelCargo > 0)
            yield return (Texts.Tr("Transport tank"), Texts.Tr("{1} l", component.FuelCargo.ToString("0.#", CultureInfo.InvariantCulture)));
        if (component.Fuel + component.FuelCargo > 0)
        {
            if (component.Fuel > 0 && !component.FuelUsed) yield return (Texts.Tr("Not used by the engine when fitted"), "");
            if (component.FuelGives) yield return (Texts.Tr("Gives fuel when fitted"), "");
            if (!component.FuelTakes) yield return (Texts.Tr("Takes no fuel when fitted"), "");
            if (component.FuelShared) yield return (Texts.Tr("Several workers at once"), "");
        }

        if (component.Water > 0) yield return (Texts.Tr("Water tank"), Texts.Tr("{1} l", component.Water.ToString("0.#", CultureInfo.InvariantCulture)));
        if (component.Carbon > 0) yield return (Texts.Tr("Carbon bunker"), Texts.Tr("{1} kg", component.Carbon.ToString("0.#", CultureInfo.InvariantCulture)));
        if (component.Water + component.Carbon > 0)
        {
            if (!component.FuelUsed) yield return (Texts.Tr("Not used by the engine when fitted"), "");
            if (component.FuelGives) yield return (Texts.Tr("Gives what it holds when fitted"), "");
            if (!component.FuelTakes) yield return (Texts.Tr("Takes nothing when fitted"), "");
            if (component.FuelShared) yield return (Texts.Tr("Several workers at once"), "");
        }

        if (component.Battery > 0)
        {
            string holds = Texts.Tr("{1} kWh", VehicleWindow.KilowattHours(component.Battery));
            yield return (Texts.Tr("Battery"), component.ChargeRate > 0
                ? Texts.Tr("{1}, charges with up to {2}", holds, component.ChargeRate.ToString("0", CultureInfo.InvariantCulture)) : holds);
            if (component.ChargeRate > 0)
                yield return (Texts.Tr("Full charge"), Texts.Tr("{1} at best", EnergyTab.Wait(component.Battery / component.ChargeRate * VehicleFuel.SecondsPerHour)));
        }

        float draw = (component.Weapon?.Draw ?? 0) + component.Weapons.SelectMany(s => s.Places).Sum(p => p.Weapon?.Draw ?? 0);
        if (draw > 0) yield return (Texts.Tr("Electricity"), draw.ToString("0.#", CultureInfo.InvariantCulture));
        // A gunner's seat is counted with its mount, not as a seat.
        int gunners = component.Weapons.Where(w => !w.Operator.IsDriver).Select(w => w.Operator.SeatIndex).Distinct().Count();
        int turrets = component.Weapons.Sum(w => w.Places.Count);
        if (component.Seats.Count > gunners) yield return (Texts.Tr("Seats"), (component.Seats.Count - gunners).ToString(CultureInfo.InvariantCulture));
        if (turrets > 0) yield return (Texts.Tr("Turrets"), turrets.ToString(CultureInfo.InvariantCulture));
        if (component.Inventory is { } grid) yield return (Texts.Tr("Storage"), VehicleWindow.Grids(grid));
        if (component.AmmoRoom is { } ammo) yield return (Texts.Tr("Ammo store"), Texts.Tr("{1} x {2}", ammo.Width, ammo.Height));
        if (component.Gearing is { TopSpeed: var top } && float.IsFinite(top)) yield return (Texts.Tr("Max speed"), Texts.Speed(top));
        foreach (var detail in component.Details) yield return (component.Text(detail.Label), detail.Watts > 0 ? VehicleWindow.Power(detail.Watts) : detail.Value);
    }

    /// <summary>
    /// <paramref name="names"/> after <paramref name="label"/>, in rows of about <see cref="RowLength"/> characters, at most
    /// <see cref="MostRows"/> of them (the last ending in an ellipsis when more are left).
    /// </summary>
    internal static List<string> Rows(string label, IReadOnlyList<string> names)
    {
        var rows = new List<string>();
        string row = label;
        for (int i = 0; i < names.Count; i++)
        {
            string name = names[i] + (i < names.Count - 1 ? "," : "");
            if (row != label && row.Length + 1 + name.Length > RowLength)
            {
                if (rows.Count == MostRows - 1) return [.. rows, row.TrimEnd(',') + " …"];
                rows.Add(row);
                row = name;
            }
            else row += " " + name;
        }

        rows.Add(row);
        return rows;
    }
}
