using System.Globalization;
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Modding;

namespace VehicleFramework.Display;

/// <summary>
/// A button of a picker placed: the button, and the frame of the portrait beside it (null: the picker shows none).
/// </summary>
readonly record struct PickerPlace(DollBox Button, DollBox? Frame);

/// <summary>
/// A picker laid out in the window's inside (layout pixels from its top-left corner): its size, a heading for each group (null: it has none),
/// the buttons of all groups in order, and the note (null: none).
/// </summary>
sealed record PickerPlan(Vector2 Size, IReadOnlyList<DollBox?> Headings, IReadOnlyList<PickerPlace> Items, DollBox? Note);

/// <summary>
/// The picker window's widgets and where they go: the game's small window with a cross, in it for each group a painted heading and its buttons
/// in columns, all of one width, each with a framed portrait to its left when the picker shows them, and a note in wrapped text at the bottom.
/// The window is as large as its content, with more columns the more buttons there are, and opens where the menu was, moved onto the screen.
/// </summary>
static class PickerLayout
{
    internal const string Screen = "vehicle-picker";

    internal const string Root = "Root", Note = "Note";

    /// <summary>
    /// The groups and the buttons the layout has widgets for (of more, the first ones are shown).
    /// </summary>
    internal const int Groups = 3, Items = 48;

    /// <summary>
    /// The space round the window's inside, between a portrait's frame and its button, two columns, two rows and two groups, and over the note
    /// (layout pixels).
    /// </summary>
    const float Pad = 10, FaceGap = 4, ColumnGap = 10, RowGap = 3, GroupGap = 6, NoteGap = 10;

    /// <summary>
    /// The height of a heading and of a button, the room round a button's text, and the least and the most width of a button: a longer name is
    /// cut short (layout pixels).
    /// </summary>
    const float HeadingHeight = 26, ButtonHeight = 28, ButtonTextPad = 24, ButtonLeast = 110, ButtonMost = 240;

    /// <summary>
    /// The side of a portrait's frame, and how far inside it the portrait stands (layout pixels).
    /// </summary>
    internal const float FrameSide = 34, FaceInset = 3;

    /// <summary>
    /// The least width of the window's inside, and what the cross and the caption's margins take beside the title (layout pixels).
    /// </summary>
    const float WidthLeast = 200, TitlePad = 80;

    /// <summary>
    /// The most rows of buttons in one column and in two; more go in four: an even number keeps a vehicle's right and left seats side by side.
    /// </summary>
    const int OneColumn = 5, TwoColumns = 12;

    /// <summary>
    /// How much of the width a wrapped line of the note is counted to fill, and what a note on one line must leave free (layout pixels).
    /// </summary>
    const float WrapShare = 0.85f, LineSpare = 6;

    /// <summary>
    /// How far right of the cursor the game draws its menu (screen pixels at UI scale 1).
    /// </summary>
    const float MenuOffset = 12;

    /// <summary>
    /// How strongly the portrait of somebody who is not there shows.
    /// </summary>
    internal const string FadedAlpha = "0.35";

    internal static string Heading(int group) => "Heading" + N(group);

    /// <summary>
    /// The button of shown item number <paramref name="item"/>, the frame beside it and the portrait in that.
    /// </summary>
    internal static string Button(int item) => "Item" + N(item);

    internal static string Frame(int item) => "Frame" + N(item);

    internal static string Face(int item) => "Face" + N(item);

    /// <summary>
    /// Lays <paramref name="content"/> out, its texts measured by <paramref name="measure"/> (a text and its font to its size on one line, layout pixels).
    /// </summary>
    internal static PickerPlan Arrange(PickerContent content, Func<string, string, Vector2> measure)
    {
        int columns = Columns(content);
        float beside = content.Portraits ? FrameSide + FaceGap : 0, row = content.Portraits ? FrameSide : ButtonHeight;
        float button = Math.Clamp(MathF.Ceiling(content.Items.Max(i => Width(i.Text, UiWindowBind.StandardFont))) + ButtonTextPad, ButtonLeast, ButtonMost);
        float least = MathF.Max(WidthLeast, content.Groups.Max(g => Width(g.Heading, VehicleWindowLayout.CaptionFont)));
        least = MathF.Max(least, Width(content.Title, VehicleWindowLayout.CaptionFont) + TitlePad);
        float width = MathF.Max(least, columns * (beside + button + ColumnGap) - ColumnGap);
        button = (width - (columns - 1) * ColumnGap) / columns - beside;

        var headings = new List<DollBox?>();
        var places = new List<PickerPlace>();
        float top = Pad;
        foreach (var group in content.Groups)
        {
            if (headings.Count > 0) top += GroupGap;
            headings.Add(group.Heading.Length > 0 ? new DollBox(Pad, top, width, HeadingHeight) : null);
            if (group.Heading.Length > 0) top += HeadingHeight;
            for (int i = 0; i < group.Items.Count; i++)
            {
                float x = Pad + i % columns * (beside + button + ColumnGap), y = top + i / columns * (row + RowGap);
                places.Add(new(new(x + beside, y + (row - ButtonHeight) / 2, button, ButtonHeight),
                    content.Portraits ? new DollBox(x, y, FrameSide, FrameSide) : null));
            }

            top += RowsOf(group, columns) * (row + RowGap) - RowGap;
        }

        DollBox? note = null;
        if (content.Note.Length > 0)
        {
            var line = measure(content.Note, UiWindowBind.StandardFont);
            float lines = line.X <= width - LineSpare ? 1 : MathF.Ceiling(line.X / (width * WrapShare));
            note = new DollBox(Pad, top + NoteGap, width, MathF.Ceiling(line.Y * lines));
            top = note.Value.Bottom;
        }

        return new PickerPlan(new(width + 2 * Pad, top + Pad), headings, places, note);

        float Width(string text, string font) => measure(text, font).X;
    }

    static int Columns(PickerContent content)
    {
        int Rows(int columns) => content.Groups.Sum(g => RowsOf(g, columns));

        return Rows(1) <= OneColumn ? 1 : Rows(2) <= TwoColumns ? 2 : 4;
    }

    static int RowsOf(PickerGroup group, int columns) => (group.Items.Count + columns - 1) / columns;

    /// <summary>
    /// The top-left corner of a window of <paramref name="size"/> opened from a menu at <paramref name="cursor"/>: where the menu was, moved as
    /// far as it takes to stand on a screen of <paramref name="screen"/> (all in screen pixels).
    /// </summary>
    internal static Vector2 At(Vector2 cursor, Vector2 size, Vector2 screen, float scale)
    {
        var most = Vector2.Max(screen - size, Vector2.Zero);
        var at = Vector2.Clamp(cursor + new Vector2(MenuOffset * scale, 0), Vector2.Zero, most);
        return new(MathF.Floor(at.X), MathF.Floor(at.Y));
    }

    /// <summary>
    /// Shows <paramref name="content"/> in the window, opened from a menu at <paramref name="cursor"/> (screen pixels).
    /// </summary>
    internal static void Bind(UiWindowBind bind, PickerContent content, Vector2 cursor)
    {
        var b = bind.Bindings;
        content = content with { Title = content.Title.ToUpperInvariant() };
        var plan = Arrange(content, (text, font) => bind.TextSize(text, font));
        var frame = new Vector2(VehicleWindowLayout.FrameLeft + VehicleWindowLayout.FrameRight, VehicleWindowLayout.FrameTop + VehicleWindowLayout.FrameBottom);
        var size = (plan.Size + frame) * bind.UiScale;
        var at = At(cursor, size, bind.ScreenSize, bind.UiScale);
        b.TemplateScale = bind.UiScale;
        b.WindowPosition = new(at.X, at.Y);
        b.Positions[Root] = new(0, 0, size.X, size.Y);
        b.Text[Root] = content.Title;

        for (int g = 0; g < Groups; g++) Place(bind, Heading(g), g < plan.Headings.Count ? plan.Headings[g] : null, g < content.Groups.Count ? content.Groups[g].Heading : "");
        Place(bind, Note, plan.Note, content.Note);

        PickerItem[] items = [.. content.Items.Take(Items)];
        for (int i = 0; i < Items; i++) BindItem(bind, i, i < items.Length ? items[i] : null, i < items.Length ? plan.Items[i] : default);
    }

    /// <summary>
    /// Button number <paramref name="i"/> and its portrait, as <paramref name="item"/> (null: a spare one, hidden).
    /// </summary>
    static void BindItem(UiWindowBind bind, int i, PickerItem? item, PickerPlace place)
    {
        var b = bind.Bindings;
        Place(bind, Button(i), item is null ? null : place.Button, item?.Text ?? "");
        Place(bind, Frame(i), place.Frame, "");
        Place(bind, Face(i), item?.Face is not null && place.Frame is { } f
            ? new DollBox(f.X + FaceInset, f.Y + FaceInset, f.Width - 2 * FaceInset, f.Height - 2 * FaceInset)
            : null, "");
        if (item is null) return;

        b.Actions[Button(i)] = item.Id;
        b.Disabled.Remove(Button(i));
        b.Properties[Button(i)] = Tip(item);
        if (!item.Enabled) WindowWidgets.Disable(b, Button(i));
        if (item.Face is not { } face) return;

        var portrait = Tip(item);
        portrait["PortraitOf"] = face.Who.ToString();
        if (face.Faded) portrait["Alpha"] = FadedAlpha;
        b.Properties[Face(i)] = portrait;
    }

    static Dictionary<string, string> Tip(PickerItem item) => item.Tip.Length == 0 ? [] : new() { ["tooltip_type"] = "0", ["tooltip_text"] = item.Tip };

    static void Place(UiWindowBind bind, string widget, DollBox? box, string text)
    {
        if (box is not { } at)
        {
            bind.Hide(widget);
            return;
        }

        bind.Place(widget, at.X, at.Y, at.Width, at.Height);
        if (text.Length > 0) bind.Bindings.Text[widget] = text;
    }

    internal static MyGuiLayout Build() => MyGuiReader.ParseLayout($"""
        <MyGUI type="Layout">
          <Widget type="Window" skin="Kenshi_WindowCX" position_real="0 0 0.2 0.2" layer="Window" name="{Root}">
            {string.Join('\n', Enumerable.Range(0, Groups).Select(g => Label(Heading(g), VehicleWindowLayout.HeadingInk, VehicleWindowLayout.CaptionFont, "Left VCenter")))}
            {string.Join('\n', Enumerable.Range(0, Items).Select(Item))}
            {Label(Note, VehicleWindowLayout.DimInk, UiWindowBind.StandardFont, "Left Top")}
          </Widget>
        </MyGUI>
        """);

    /// <summary>
    /// The widgets of item number <paramref name="i"/>: its portrait in a thin frame of the game's, which stays empty for a free seat, and its button.
    /// </summary>
    static string Item(int i) => $"""
        <Widget type="Widget" skin="Kenshi_SelectionPanel" position_real="0 0 0.1 0.1" name="{Frame(i)}"/>
        <Widget type="ImageBox" skin="ImageBox" position_real="0 0 0.1 0.1" name="{Face(i)}"/>
        <Widget type="Button" skin="Kenshi_Button1" position_real="0 0 0.1 0.1" name="{Button(i)}"><Property key="Ellipsize" value="true"/></Widget>
        """;

    static string Label(string name, string ink, string font, string align) => $"""
        <Widget type="TextBox" skin="Kenshi_TextBoxEmptySkin" position_real="0 0 0.4 0.1" name="{name}">
          <Property key="FontName" value="{font}"/><Property key="TextAlign" value="{align}"/>
          <Property key="TextColour" value="{ink}"/><Property key="WordWrap" value="true"/>
        </Widget>
        """;

    static string N(int v) => v.ToString(CultureInfo.InvariantCulture);
}
