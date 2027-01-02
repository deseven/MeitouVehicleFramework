using Meitou.Data.Ui;
using Meitou.Modding;

namespace VehicleFramework.Display;

/// <summary>
/// The buttons, switches and cut texts of the framework's windows: how large they are and how they are placed and filled, the same in the vehicle
/// window's tabs, the pickers and the dev tools.
/// </summary>
static class WindowWidgets
{
    /// <summary>
    /// The height of a row of figures, and the space round a window's inside and a page's (layout pixels).
    /// </summary>
    internal const float RowHeight = 30, Pad = 12;

    /// <summary>
    /// A button's height and the room round its text (layout pixels).
    /// </summary>
    internal const float ButtonHeight = 26, ButtonTextPad = 24;

    /// <summary>
    /// The room a switch's tick box and the space round its caption take beside the caption, and the gap between a name, its figure and the
    /// switches after them (layout pixels).
    /// </summary>
    internal const float TickPad = 36, FigureGap = 8;

    const string Ellipsis = "...";

    /// <summary>
    /// <paramref name="text"/> cut short with an ellipsis where it is wider than <paramref name="width"/> in <paramref name="font"/>.
    /// </summary>
    internal static string Fit(UiWindowBind bind, string text, float width, string font = UiWindowBind.StandardFont)
    {
        if (bind.TextSize(text, font).X <= width) return text;

        for (int n = text.Length - 1; n > 0; n--)
        {
            string cut = text[..n].TrimEnd() + Ellipsis;
            if (bind.TextSize(cut, font).X <= width) return cut;
        }

        return Ellipsis;
    }

    /// <summary>
    /// The width a button captioned <paramref name="caption"/> needs.
    /// </summary>
    internal static float ButtonWidth(UiWindowBind bind, string caption) => MathF.Ceiling(bind.TextSize(caption, VehicleWindowLayout.CaptionFont).X) + ButtonTextPad;

    /// <summary>
    /// Shows the button <paramref name="widget"/> at (<paramref name="x"/>, <paramref name="y"/>), sending <paramref name="action"/>.
    /// </summary>
    internal static void Button(UiWindowBind bind, string widget, string caption, string action, float x, float y, float width)
    {
        bind.Place(widget, x, y, width, ButtonHeight);
        bind.Bindings.Text[widget] = caption;
        bind.Bindings.Actions[widget] = action;
        bind.Bindings.Disabled.Remove(widget);
    }

    /// <summary>
    /// Disables the button <paramref name="widget"/>, its caption still readable (<see cref="VehicleWindowLayout.DisabledInk"/>). Comes after its
    /// other properties are set.
    /// </summary>
    internal static void Disable(UiBindings b, string widget)
    {
        b.Disabled.Add(widget);
        b.Properties[widget] = new Dictionary<string, string>(b.Properties.GetValueOrDefault(widget) ?? new Dictionary<string, string>())
        {
            ["TextColour"] = VehicleWindowLayout.DisabledInk,
        };
    }

    /// <summary>
    /// The width a tick button captioned <paramref name="caption"/> takes.
    /// </summary>
    internal static float TickWidth(UiWindowBind bind, string caption) => MathF.Ceiling(bind.TextSize(caption, VehicleWindowLayout.CaptionFont).X) + TickPad;

    /// <summary>
    /// Shows the tick button <paramref name="widget"/> in the middle of a row <paramref name="row"/> high at <paramref name="y"/>, ticked while
    /// <paramref name="on"/>, sending <paramref name="action"/>.
    /// </summary>
    internal static void Tick(UiWindowBind bind, string widget, string caption, string action, bool on, float x, float y, float width, float row)
    {
        Button(bind, widget, caption, action, x, y + (row - ButtonHeight) / 2, width);
        bind.Bindings.Properties[widget] = new Dictionary<string, string>
        {
            ["Checked"] = on ? "true" : "false",
            ["StateSelected"] = on ? "true" : "false",
        };
    }
}
