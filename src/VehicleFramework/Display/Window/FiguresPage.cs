using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;
using static VehicleFramework.Display.WindowWidgets;

namespace VehicleFramework.Display;

/// <summary>
/// A tab's figures: its rows, the rows that are a heading over the ones after them (their name), the rows with a fuel
/// slot's switches (its id, its switches and whether it has Use: any but a transport tank), the rows whose name is a switch of the
/// vehicle's own (what its tick button sends and whether it is on), those whose value is to catch the eye, and a note under the rows (null: none).
/// </summary>
sealed record Figures(List<(string Name, string Value)> Rows)
{
    public HashSet<int> Headings { get; init; } = [];
    public Dictionary<int, (string Slot, FuelTap Tap, bool Use)> Switches { get; init; } = [];
    public Dictionary<int, (string Action, bool On)> Ticks { get; init; } = [];
    public HashSet<int> Marked { get; init; } = [];
    public string? Note { get; init; }
}

/// <summary>
/// The vehicle window's page of figures, the one page of every tab that is only figures: rows of a name and a value, some of them headings or with
/// switches (<see cref="Figures"/>), and a note under them.
/// </summary>
static class FiguresPage
{
    /// <summary>
    /// Where a row's value starts, as a share of the page's width.
    /// </summary>
    const float ValueAt = 0.35f;

    /// <summary>
    /// A heading row's height and the gap over one that is not the page's first (layout pixels).
    /// </summary>
    internal const float HeadingHeight = 34, HeadingGap = 8;

    /// <summary>
    /// The rows of <paramref name="group"/> on the page (<paramref name="page"/> large, layout pixels), spare ones hidden,
    /// and the note under them where it finds room. A row with
    /// switches has their tick buttons in columns at its right, Use, Gives and Takes, each as wide as its caption in this language (Use's column
    /// left empty on a row without it), its figure just before them and its name in what is left (cut short where it must be). One that is a
    /// switch itself has its tick button in its name's place.
    /// </summary>
    internal static void Bind(UiWindowBind bind, Figures group, Vector2 page)
    {
        var b = bind.Bindings;
        var rows = group.Rows;
        float width = page.X - 2 * Pad, value = Pad + width * ValueAt, top = Pad;
        string use = Texts.Tr("Use"), gives = Texts.Tr("Gives"), takes = Texts.Tr("Takes");
        bool used = group.Switches.Values.Any(s => s.Use);
        float takesWidth = TickWidth(bind, takes), givesWidth = TickWidth(bind, gives), useWidth = used ? TickWidth(bind, use) : 0;
        float takesAt = Pad + width - takesWidth, givesAt = takesAt - givesWidth, useAt = givesAt - useWidth;
        float figure = group.Switches.Keys.Select(r => MathF.Ceiling(bind.TextSize(rows[r].Value).X)).DefaultIfEmpty(0).Max();
        float figureAt = MathF.Min(value, useAt - FigureGap - figure);
        for (int row = 0; row < VehicleWindowLayout.Rows; row++)
        {
            string name = VehicleWindowLayout.Name(row), text = VehicleWindowLayout.Value(row);
            string using_ = VehicleWindowLayout.Switch(row, FuelSwitch.Use), giving = VehicleWindowLayout.Switch(row, FuelSwitch.Gives),
                taking = VehicleWindowLayout.Switch(row, FuelSwitch.Takes);
            string heading = VehicleWindowLayout.Heading(row);
            if (row >= rows.Count || group.Headings.Contains(row))
            {
                bind.Hide(name);
                bind.Hide(text);
                bind.Hide(using_);
                bind.Hide(giving);
                bind.Hide(taking);
                if (row >= rows.Count)
                {
                    bind.Hide(heading);
                    continue;
                }

                if (row > 0) top += HeadingGap;
                b.Text[heading] = rows[row].Name.ToUpperInvariant();
                bind.Place(heading, Pad, top, width, HeadingHeight);
                top += HeadingHeight;
                continue;
            }

            bind.Hide(heading);
            (b.Text[name], b.Text[text]) = rows[row];
            if (group.Marked.Contains(row)) b.Properties[text] = new Dictionary<string, string> { ["TextColour"] = VehicleWindowLayout.MarkInk };
            float y = top;
            top += RowHeight;
            if (group.Switches.TryGetValue(row, out var tap))
            {
                float named = figureAt - FigureGap - Pad;
                b.Text[name] = Fit(bind, rows[row].Name, named);
                bind.Place(name, Pad, y, named, RowHeight);
                bind.Place(text, figureAt, y, useAt - figureAt, RowHeight);
                if (tap.Use) Tick(bind, using_, use, FuelTab.Action(FuelSwitch.Use, tap.Slot), tap.Tap.Use, useAt, y, useWidth, RowHeight);
                else bind.Hide(using_);
                Tick(bind, giving, gives, FuelTab.Action(FuelSwitch.Gives, tap.Slot), tap.Tap.Gives, givesAt, y, givesWidth, RowHeight);
                Tick(bind, taking, takes, FuelTab.Action(FuelSwitch.Takes, tap.Slot), tap.Tap.Takes, takesAt, y, takesWidth, RowHeight);
                continue;
            }

            bind.Hide(giving);
            bind.Hide(taking);
            float valueAt = value;
            if (group.Ticks.TryGetValue(row, out var tick))
            {
                bind.Hide(name);
                float ticked = TickWidth(bind, rows[row].Name);
                Tick(bind, using_, rows[row].Name, tick.Action, tick.On, Pad, y, ticked, RowHeight);
                valueAt = MathF.Max(value, Pad + ticked + FigureGap);
            }
            else
            {
                bind.Hide(using_);
                b.Text[name] = Fit(bind, rows[row].Name, width * ValueAt);
                bind.Place(name, Pad, y, width * ValueAt, RowHeight);
            }

            bind.Place(text, valueAt, y, Pad + width - valueAt, RowHeight);
        }

        bind.Hide(VehicleWindowLayout.Warning);
        top += Pad / 2;
        float left = page.Y - Pad - top;
        if (group.Note is not { } note || Lines(bind, note, width) * bind.TextSize(note).Y > left) bind.Hide(VehicleWindowLayout.Note);
        else
        {
            b.Text[VehicleWindowLayout.Note] = note;
            bind.Place(VehicleWindowLayout.Note, Pad, top, width, left);
        }
    }

    /// <summary>
    /// How many lines <paramref name="text"/> takes wrapped at <paramref name="width"/>, at the most: a line is taken to stay a tenth short of it.
    /// </summary>
    static int Lines(UiWindowBind bind, string text, float width) => (int)MathF.Ceiling(bind.TextSize(text).X / (width * 0.9f));
}
