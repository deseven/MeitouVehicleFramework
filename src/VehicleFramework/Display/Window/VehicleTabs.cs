using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicle window's tabs, in the order they stand in. Fuel is the one on whatever the vehicle runs on (<see cref="EnergyTab"/>), so that it stays
/// open from one vehicle to another.
/// </summary>
enum VehicleTab
{
    Overview,
    Weapons,
    Inventory,
    Fuel,
    Drive,
    Electricity,
    Parts,
}

/// <summary>
/// The vehicle window's row of tabs (<see cref="VehicleWindow"/>): which a vehicle has, the one open, kept for the session by what it is
/// (vehicles have different ones), and their buttons. The buttons are the layout's own in the game's tab skin: the tab control's are all of one
/// width, and seven of that width cut the longer captions short in most languages, English too.
/// </summary>
sealed class VehicleTabs
{
    /// <summary>
    /// What a tab's button sends, before the tab.
    /// </summary>
    const string TabAction = "tab:";

    /// <summary>
    /// What the game's tab skin takes of a button beside its caption, left and right together (template pixels).
    /// </summary>
    internal const float CaptionPad = 10;

    static readonly VehicleTab[] s_all = Enum.GetValues<VehicleTab>();

    VehicleTab _last;

    /// <summary>
    /// The tabs a vehicle has: Overview always, Drive unless it has no drive at all (a trailer), the others with something to show on them.
    /// </summary>
    internal static IReadOnlyList<VehicleTab> Of(VehicleSnapshot v) => [.. s_all.Where(tab => Has(v, tab))];

    static bool Has(VehicleSnapshot v, VehicleTab tab) => tab switch
    {
        VehicleTab.Weapons => WeaponsTab.Rows(v).Count > 0,
        VehicleTab.Inventory => v.Stores.Length > 0,
        VehicleTab.Fuel => v.Definition.Fuelled || FuelTab.Carried(v.Definition).Length > 0 || EnergyTab.Has(v),
        VehicleTab.Drive => v.Definition.Power.Source != PowerSource.None,
        VehicleTab.Electricity => ElectricityTab.Rows(v).Any(),
        VehicleTab.Parts => v.Slots.Any(s => s.Slot.Host is null),
        _ => true,
    };

    internal static string Caption(VehicleSnapshot v, VehicleTab tab) => tab switch
    {
        VehicleTab.Weapons => Texts.Tr("Weapons"),
        VehicleTab.Inventory => Texts.Tr("Inventory"),
        VehicleTab.Fuel => EnergyTab.Has(v) ? EnergyTab.Caption(v) : Texts.Tr("Fuel"),
        VehicleTab.Drive => Texts.Tr("Drive"),
        VehicleTab.Electricity => Texts.Tr("Electricity"),
        VehicleTab.Parts => Texts.Tr("Parts"),
        _ => Texts.Tr("Overview"),
    };

    /// <summary>
    /// The tab open among <paramref name="tabs"/>: the one last chosen, else (this vehicle has none such) the first.
    /// </summary>
    internal VehicleTab Open(IReadOnlyList<VehicleTab> tabs) => tabs.Contains(_last) ? _last : tabs[0];

    /// <summary>
    /// Takes a widget's action; false when it is no tab's.
    /// </summary>
    internal bool Act(string action)
    {
        if (!action.StartsWith(TabAction, StringComparison.Ordinal) || !Enum.TryParse<VehicleTab>(action[TabAction.Length..], out var tab)) return false;

        _last = tab;
        return true;
    }

    /// <summary>
    /// The tabs' widths over <paramref name="width"/>: each its caption's (<paramref name="captions"/> wide) and an equal share of the rest;
    /// captions too wide for it all are cut in proportion.
    /// </summary>
    internal static float[] Widths(IReadOnlyList<float> captions, float width)
    {
        float taken = captions.Sum(c => c + CaptionPad), spare = MathF.Max(0, width - taken) / captions.Count, cut = MathF.Min(1, width / taken);
        return [.. captions.Select(c => (c + CaptionPad) * cut + spare)];
    }

    /// <summary>
    /// The buttons of <paramref name="v"/>'s <paramref name="tabs"/> in a row <paramref name="width"/> by <paramref name="height"/> at
    /// (<paramref name="x"/>, <paramref name="y"/>), the spare ones hidden; the tab open.
    /// </summary>
    internal VehicleTab Bind(UiWindowBind bind, VehicleSnapshot v, IReadOnlyList<VehicleTab> tabs, float x, float y, float width, float height)
    {
        var b = bind.Bindings;
        var open = Open(tabs);
        string[] captions = [.. tabs.Select(t => Caption(v, t).ToUpperInvariant())];
        float[] widths = Widths([.. captions.Select(c => bind.TextSize(c, VehicleWindowLayout.CaptionFont).X)], width);
        for (int i = 0; i < s_all.Length; i++)
        {
            string button = VehicleWindowLayout.Tab(i);
            if (i >= tabs.Count)
            {
                bind.Hide(button);
                continue;
            }

            bind.Place(button, x, y, widths[i], height);
            x += widths[i];
            b.Text[button] = captions[i];
            b.Actions[button] = TabAction + tabs[i];
            b.Disabled.Remove(button);
            b.Properties[button] = new Dictionary<string, string> { ["Checked"] = tabs[i] == open ? "true" : "false" };
        }

        return open;
    }
}
