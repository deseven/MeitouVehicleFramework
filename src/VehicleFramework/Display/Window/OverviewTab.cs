using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;
using static VehicleFramework.Display.WindowWidgets;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicle window's Overview tab: how the vehicle is now, and under the figures what it can't move without.
/// </summary>
static class OverviewTab
{
    /// <summary>
    /// The warning's height (layout pixels).
    /// </summary>
    const float WarningHeight = 52;

    /// <summary>
    /// The Overview: its figures, and under them what the vehicle can't move without.
    /// </summary>
    internal static void Bind(UiWindowBind bind, VehicleSnapshot v, EngineRevs revs, Vector2 page)
    {
        var overview = Of(v, revs, bind);
        FiguresPage.Bind(bind, overview, page);
        BindWarning(bind, v, overview.Rows.Count, page);
    }

    /// <summary>
    /// How a vehicle is now: its condition, speeds, mass and seats (at most <see cref="VehicleWindowLayout.Rows"/> rows, as every tab's figures).
    /// </summary>
    static Figures Of(VehicleSnapshot v, EngineRevs revs, UiWindowBind bind)
    {
        var d = v.Definition;
        int taken = v.Riders.Count(r => !r.IsNone);
        float chassis = d.Bare.Mass;
        return new(
        [
            (Texts.Tr("Condition"), VehicleTexts.Condition(v)),
            (Texts.Tr("Speed"), bind.SpeedText(MathF.Abs(v.Speed))),
            (Texts.Tr("RPM"), VehicleTexts.Rpm(v, revs)),
            (Texts.Tr("Mass"), Texts.Tr("{1} kg", VehicleTexts.Whole(d.Mass + v.Load))),
            .. d.Bare.Slots.Count > 0 || v.Load > 0
                ? [("", Texts.Tr("chassis {1}, parts {2}, load {3}", VehicleTexts.Whole(chassis), VehicleTexts.Whole(d.Mass - chassis), VehicleTexts.Whole(v.Load)))]
                : Array.Empty<(string, string)>(),
            (Texts.Tr("Seats"), Texts.Tr("{1} of {2} taken", taken, d.Seats.Count)),
        ]);
    }

    /// <summary>
    /// What the vehicle can't move without, under the <paramref name="rows"/> rows of the Overview.
    /// </summary>
    static void BindWarning(UiWindowBind bind, VehicleSnapshot v, int rows, Vector2 page)
    {
        var d = v.Definition;
        string? warning = !v.Operable ? VehicleSystem.LacksText(d)
            : d.Powerless ? VehicleSystem.PowerlessText(d)
            : v.Lacking is { } lacking ? VehicleSystem.DryText(d, v.Tanks.Any(t => VehicleSystem.Serves(t.Pool, lacking) && t.Litres > 0), lacking)
            : null;
        if (warning is null)
        {
            bind.Hide(VehicleWindowLayout.Warning);
            return;
        }

        bind.Bindings.Text[VehicleWindowLayout.Warning] = warning;
        bind.Place(VehicleWindowLayout.Warning, Pad, 2 * Pad + rows * RowHeight, page.X - 2 * Pad, WarningHeight);
    }
}
