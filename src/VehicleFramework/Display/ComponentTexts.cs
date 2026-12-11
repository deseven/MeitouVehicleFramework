using System.Globalization;
using Meitou.Game.Ui;
using Meitou.Localisation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// What the game shows of a component's item: its name and description in the player's language (the engine doesn't translate a
/// record a mod adds, so they go through the component's own <see cref="ComponentDefinition.Translate"/>), and in its tooltip what
/// it is (<see cref="Figures"/>) and the vehicles whose slots take it (<see cref="SlotDefinition.Takes"/>), of every mod, in the order they were registered. Host thread; it
/// only reads the registered definitions.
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
        if (!framework.Components.TryGetValue(context.Record, out var component)) return [];
        if (!_takers.TryGetValue(component.Id, out var takers)) _takers[component.Id] = takers = Takers(component);
        // Marked and closed like the game's own rows ("-Weight:").
        return [.. Figures(component).Select(f => new UiItemTooltipLine($"-{f.Label}:", f.Value)),
            .. takers.Length == 0 ? [] : Rows("-" + Texts.Tr("Fits:"), takers).Select(row => new UiItemTooltipLine(row))];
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
    /// What the component is, as rows of a label and a value: an engine's power and what its generator makes, a turret's draw, the seats, turrets and storage it brings, a gearbox's top speed, then the
    /// mod's own <see cref="ComponentDefinition.Details"/>.
    /// </summary>
    internal static IEnumerable<(string Label, string Value)> Figures(ComponentDefinition component)
    {
        if (component.Watts > 0) yield return (Texts.Tr("Power"), VehicleWindow.Power(component.Watts));
        if (component.Generates > 0) yield return (Texts.Tr("Generates"), component.Generates.ToString("0.#", CultureInfo.InvariantCulture));
        if (component.Turret is { Draw: > 0 } gun) yield return (Texts.Tr("Electricity"), gun.Draw.ToString("0.#", CultureInfo.InvariantCulture));
        int turrets = component.Seats.Count(s => s.Turret is not null);
        if (component.Seats.Count > turrets) yield return (Texts.Tr("Seats"), (component.Seats.Count - turrets).ToString(CultureInfo.InvariantCulture));
        if (turrets > 0) yield return (Texts.Tr("Turrets"), turrets.ToString(CultureInfo.InvariantCulture));
        if (component.Inventory is { } grid) yield return (Texts.Tr("Storage"), VehicleWindow.Grids(grid));
        if (component.Gearing is { TopSpeed: var top } && float.IsFinite(top))
            yield return (Texts.Tr("Max speed"), Texts.Tr("{1,num} km/h", (int)MathF.Round(top * VehicleMenus.UnitsPerSecondToKmh)));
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
