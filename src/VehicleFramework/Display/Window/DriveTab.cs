using System.Globalization;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicle window's Drive tab: what drives the vehicle and how fast it goes.
/// </summary>
static class DriveTab
{
    /// <summary>
    /// The least change of a ground vehicle's drag from its chassis' that its top speed's row shows, as a share.
    /// </summary>
    const float DragShown = 0.01f;

    /// <summary>
    /// What drives a vehicle and how fast it goes.
    /// </summary>
    internal static Figures Of(VehicleSnapshot v, UiWindowBind bind)
    {
        var d = v.Definition;
        bool walks = d.DriverSeat >= 0 && d.Seats[d.DriverSeat].Walks;
        return new(
        [
            (Texts.Tr("Power"), d.Power.Source != PowerSource.Engine ? d.Seats.Any(s => s.Walks) ? VehicleTexts.Power(v.Watts) : Texts.Tr("Pedalled")
                : d.Power.Watts > 0 ? VehicleTexts.Power(d.Power.Watts) : Texts.Tr("N/A")),
            (Texts.Tr("Top speed (ideal)"), walks ? "-" : d.Operable ? bind.SpeedText(d.TopSpeed) : Texts.Tr("N/A")),
            .. !walks && d.Operable && TopSpeeds.Limits(d) is { } limits ? Limited(d, limits, bind) : [],
        ]);
    }

    /// <summary>
    /// What sets a ground vehicle's top speed, a row each under it: the speed its power gives and its gearbox's cap, the one that
    /// limits it marked, and its drag beside the chassis'. None when that says no more than the top speed itself (no gearbox, the
    /// chassis' drag). Rows, not one line: a line of all three does not fit the value column in every language. A steam engine and an
    /// electric drive have no gearbox: their cap is the revs'.
    /// </summary>
    static (string Name, string Value)[] Limited(VehicleDefinition d, GroundLimits limits, UiWindowBind bind)
    {
        bool direct = d.Walker is null && (d.Power.Steam is not null || d.Power.Electric is not null);
        bool dragged = MathF.Abs(limits.Drag - 1) >= DragShown;
        if (limits.Gearbox is null && !dragged) return [];

        string Speed(float speed, bool limits) => limits ? Texts.Tr("{1} (limit)", bind.SpeedText(speed)) : bind.SpeedText(speed);
        return
        [
            (Texts.Tr("By power"), Speed(limits.Power, limits.Gearbox is not null && !limits.ByGearbox)),
            .. limits.Gearbox is { } cap ? [(direct ? Texts.Tr("By revs") : Texts.Tr("By gearbox"), Speed(cap, limits.ByGearbox))] : Array.Empty<(string, string)>(),
            .. dragged ? [(Texts.Tr("Drag"), MathF.Round((limits.Drag - 1) * 100).ToString("+0;-0;0", CultureInfo.InvariantCulture) + "%")]
                : Array.Empty<(string, string)>(),
        ];
    }
}
