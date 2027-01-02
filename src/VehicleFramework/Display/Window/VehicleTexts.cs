using System.Globalization;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A vehicle's figures and names as the player reads them, the same in its window, its menu, the HUD and the components' tooltips.
/// </summary>
static class VehicleTexts
{
    /// <summary>
    /// The name of vehicle <paramref name="id"/> of <paramref name="vehicles"/> (null: it is none of them).
    /// </summary>
    internal static string? Name(IEnumerable<VehicleSnapshot> vehicles, VehicleId? id) =>
        vehicles.FirstOrDefault(v => v.Id == id)?.Definition is { } d ? d.Text(d.Name) : null;

    /// <summary>
    /// The health <paramref name="v"/> has left of all of it, and whether it is broken.
    /// </summary>
    internal static string Condition(VehicleSnapshot v)
    {
        string health = Whole(v.Health * v.Definition.Health), most = Whole(v.Definition.Health);
        return v.Broken ? Texts.Tr("{1} of {2}, broken", health, most) : Texts.Tr("{1} of {2}", health, most);
    }

    /// <summary>
    /// What a store of <paramref name="pool"/> holds, by name.
    /// </summary>
    internal static string Store(FuelPool pool) => pool switch
    {
        FuelPool.Water => Texts.Tr("Water"),
        FuelPool.Carbon => Texts.Tr("Carbon"),
        FuelPool.Battery => Texts.Tr("Charge"),
        _ => Texts.Tr("Fuel"),
    };

    /// <summary>
    /// What a store of <paramref name="pool"/> holds now and full, in that kind's measure.
    /// </summary>
    internal static string Amount(FuelPool pool, float amount, float capacity) => pool switch
    {
        FuelPool.Carbon => Texts.Tr("{1} / {2} kg", Whole(amount), Whole(capacity)),
        FuelPool.Battery => Texts.Tr("{1} / {2} kWh", KilowattHours(amount), KilowattHours(capacity)),
        _ => Texts.Tr("{1} / {2} l", Whole(amount), Whole(capacity)),
    };

    /// <summary>
    /// To a tenth where it has one: a small battery holds only a dozen or two.
    /// </summary>
    internal static string KilowattHours(float amount) => amount.ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>
    /// <paramref name="figure"/> to a tenth, from <see cref="WholeFrom"/> up whole, so that a big one doesn't flicker.
    /// </summary>
    internal static string Tenths(float figure) => figure.ToString(figure >= WholeFrom ? "0" : "0.0", CultureInfo.InvariantCulture);

    const float WholeFrom = 10;

    /// <summary>
    /// Mechanical horsepower in watts (550 ft lbf/s).
    /// </summary>
    const float WattsPerHorsepower = 745.7f;

    internal static string Power(float watts) => Texts.Tr("{1} kW ({2} hp)", Whole(watts / 1000), Whole(watts / WattsPerHorsepower));

    /// <summary>
    /// The engine's speed, rounded to tens: off while it does not run, none for a vehicle without an engine.
    /// </summary>
    internal static string Rpm(VehicleSnapshot v, EngineRevs revs)
    {
        if (v.Definition.EngineSound is null) return v.Definition.Bare.Slots.Any(s => s.Required) && !v.Operable ? Texts.Tr("N/A") : Texts.Tr("None");
        if (revs.Of(v.Id) is not { } engine) return Texts.Tr("Off");

        return (MathF.Round(engine.Rpm / 10) * 10).ToString("0", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A storage's size: its grid's, and how many grids of that size when there are several.
    /// </summary>
    internal static string Grids(InventoryDefinition grid) =>
        grid.Count > 1 ? Texts.Tr("{1} x ({2} x {3})", grid.Count, grid.Width, grid.Height) : Texts.Tr("{1} x {2}", grid.Width, grid.Height);

    internal static string SlotName(VehicleDefinition d, SlotDefinition slot) => slot.Name.Length > 0 ? d.Text(slot.Name) : slot.Id;

    /// <summary>
    /// A component's name: through its own translations, else (a vehicle's stock one) through the vehicle's.
    /// </summary>
    internal static string Named(VehicleDefinition d, ComponentDefinition component) =>
        component.Name.Length == 0 ? component.Id : component.Translate is null ? d.Text(component.Name) : component.Text(component.Name);

    /// <summary>
    /// <paramref name="figure"/> rounded to a whole one.
    /// </summary>
    internal static string Whole(float figure) => MathF.Round(figure).ToString("0", CultureInfo.InvariantCulture);
}
