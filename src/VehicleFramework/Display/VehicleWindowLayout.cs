using System.Globalization;
using Meitou.Data.Ui;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicle window's widgets (<see cref="VehicleWindow"/>): the doll's panel with the picture and the slots' boxes, each
/// with its caption, on the left; rows of a name and a value, a warning and a line per slot on the right. All of them lie in
/// one area that fills the window, and the window places each one by its name at every drawing and hides the spare ones, so
/// the layout itself gives no positions.
/// </summary>
static class VehicleWindowLayout
{
    internal const string Screen = "vehicle-info";

    internal const string Root = "Root";

    /// <summary>
    /// The widget that fills the window's inside: the slots are placed from its corner.
    /// </summary>
    internal const string Area = "Area";

    internal const string Doll = "Doll", Picture = "Picture", Warning = "Warning";

    /// <summary>
    /// The rows of a name and a value, the lines of a slot and what is in it (the first ones of a vehicle with more), and the
    /// slots' boxes (a vehicle with more shows the rest bare).
    /// </summary>
    internal const int Rows = 9, Lines = 16, Boxes = 24;

    /// <summary>
    /// What the game's window template takes of a window round its inside, in template pixels: the borders, and the caption
    /// over it.
    /// </summary>
    internal const float FrameLeft = 3, FrameTop = 41, FrameRight = 3, FrameBottom = 4;

    internal const string LightInk = "0.894737 0.860072 0.811019", DimInk = "0.62 0.58 0.52", BadInk = "0.93 0.36 0.27";

    /// <summary>
    /// A box's caption: the font of the game's own captions over its equipment slots, in an ink a little lighter than theirs
    /// (0.33 0.28 0.24), which is hard to read at a glance.
    /// </summary>
    internal const string CaptionFont = "Kenshi_PaintedTextFont_Medium", CaptionInk = "0.52 0.46 0.39";

    /// <summary>
    /// The skin of a slot's box.
    /// </summary>
    const string BoxSkin = "Kenshi_FloatingPanelThinSkin";

    internal static string Name(int row) => "Name" + N(row);

    internal static string Value(int row) => "Value" + N(row);

    internal static string LineLabel(int line) => "LineLabel" + N(line);

    /// <summary>
    /// What is in line <paramref name="line"/>'s slot.
    /// </summary>
    internal static string LineValue(int line) => "LineValue" + N(line);

    /// <summary>
    /// The box of shown slot number <paramref name="box"/>, and the caption in it.
    /// </summary>
    internal static string Box(int box) => "Box" + N(box);

    internal static string Caption(int box) => "Caption" + N(box);

    internal static MyGuiLayout Build()
    {
        var boxes = string.Join('\n', Enumerable.Range(0, Boxes).Select(m => $"""<Widget type="Widget" skin="{BoxSkin}" position_real="0 0 0.1 0.1" name="{Box(m)}"/>"""));
        var captions = string.Join('\n', Enumerable.Range(0, Boxes).Select(m => Label(Caption(m), CaptionInk, font: CaptionFont, align: "Center")));
        var rows = string.Join('\n', Enumerable.Range(0, Rows).Select(r => Label(Name(r), DimInk) + "\n" + Label(Value(r), LightInk)));
        var lines = string.Join('\n', Enumerable.Range(0, Lines).Select(l => Label(LineLabel(l), DimInk) + "\n" + Label(LineValue(l), LightInk)));
        return MyGuiReader.ParseLayout($"""
            <MyGUI type="Layout">
              <Widget type="Window" skin="Kenshi_WindowCX" position_real="0 0 0.4 0.4" layer="Window" name="{Root}">
                <Property key="Caption" value="VEHICLE"/>
                <Widget type="Widget" skin="PanelEmpty" position_real="0 0 1 1" name="{Area}">
                  <Widget type="Widget" skin="Kenshi_GenericTextBoxSkin" position_real="0 0 0.5 1" name="{Doll}"/>
                  {Image(Picture)}
                  {boxes}
                  {captions}
                  {rows}
                  {Label(Warning, BadInk, wrap: true)}
                  {lines}
                </Widget>
              </Widget>
            </MyGUI>
            """);
    }

    static string Image(string name) => $"""<Widget type="ImageBox" skin="ImageBox" position_real="0 0 0.1 0.1" name="{name}"/>""";

    static string Label(string name, string ink, bool wrap = false, string font = "Kenshi_StandardFont_Medium", string align = "Left VCenter") => $"""
        <Widget type="TextBox" skin="Kenshi_TextBoxEmptySkin" position_real="0 0 0.4 0.1" name="{name}">
          <Property key="FontName" value="{font}"/><Property key="TextAlign" value="{align}"/>
          <Property key="TextColour" value="{ink}"/><Property key="WordWrap" value="{(wrap ? "true" : "false")}"/>
        </Widget>
        """;

    static string N(int v) => v.ToString(CultureInfo.InvariantCulture);
}
