using System.Globalization;
using Meitou.Data.Ui;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicle window's widgets (<see cref="VehicleWindow"/>): on the left the doll's panel with the picture and the slots'
/// blocks (a button named after its slot and the slot's state under it, right on the parchment), or an open slot's view (a back button, the
/// slot's name and the captions of its component's own slots); rows of a name and a value and a warning on the right. All of
/// them lie in one area that fills the window, and the window places each one by its name at every drawing and hides the spare
/// ones, so the layout itself gives no positions.
/// </summary>
static class VehicleWindowLayout
{
    internal const string Screen = "vehicle-info";

    internal const string Root = "Root";

    /// <summary>
    /// The widget that fills the window's inside: the slots are placed from its corner.
    /// </summary>
    internal const string Area = "Area";

    internal const string Doll = "Doll", Picture = "Picture", Warning = "Warning", Back = "Back", Title = "Title";

    /// <summary>
    /// The rows of a name and a value, the headings over their groups, the slots' blocks and the captions of an open slot's component's own slots (a vehicle
    /// with more shows the first ones).
    /// </summary>
    internal const int Rows = 16, Headings = 4, Blocks = 24, Fittings = 8;

    /// <summary>
    /// What the game's window template takes of a window round its inside, in template pixels: the borders, and the caption
    /// over it.
    /// </summary>
    internal const float FrameLeft = 3, FrameTop = 41, FrameRight = 3, FrameBottom = 4;

    internal const string LightInk = "0.894737 0.860072 0.811019", DimInk = "0.62 0.58 0.52", BadInk = "0.93 0.36 0.27";

    /// <summary>
    /// The inks of a slot's state on the doll's parchment: what is installed, an empty slot, and an empty slot the vehicle can't
    /// move without.
    /// </summary>
    internal const string ParchmentInk = "0.13 0.1 0.08", ParchmentDimInk = "0.27 0.24 0.21", ParchmentBadInk = "0.7 0.16 0.1";

    /// <summary>
    /// A caption on the doll's parchment: the font of the game's own captions over its equipment slots, in an ink a little darker
    /// than theirs (0.33 0.28 0.24), which is hard to read at a glance.
    /// </summary>
    internal const string CaptionFont = "Kenshi_PaintedTextFont_Medium", CaptionInk = "0.24 0.2 0.17";

    /// <summary>
    /// The buttons' skin: the game's plain one.
    /// </summary>
    const string ButtonSkin = "Kenshi_Button1";

    internal static string Name(int row) => "Name" + N(row);

    internal static string Value(int row) => "Value" + N(row);

    /// <summary>
    /// The heading over the rows' group number <paramref name="group"/>: painted, in the rust of the game's own headings.
    /// </summary>
    internal static string Heading(int group) => "Heading" + N(group);

    internal const string HeadingInk = "0.8 0.47 0.27";

    /// <summary>
    /// The button of shown slot number <paramref name="block"/>, and the slot's state under it.
    /// </summary>
    internal static string Button(int block) => "Button" + N(block);

    internal static string Status(int block) => "Status" + N(block);

    /// <summary>
    /// The caption over the open slot's component's own slot number <paramref name="fitting"/>.
    /// </summary>
    internal static string Fitting(int fitting) => "Fitting" + N(fitting);

    internal static MyGuiLayout Build()
    {
        var blocks = string.Join('\n', Enumerable.Range(0, Blocks).Select(m => $"""
            {ButtonWidget(Button(m))}
            {Label(Status(m), LightInk, align: "Center")}
            """));
        var fittings = string.Join('\n', Enumerable.Range(0, Fittings).Select(f => Label(Fitting(f), CaptionInk, font: CaptionFont, align: "Center")));
        var rows = string.Join('\n', Enumerable.Range(0, Rows).Select(r => Label(Name(r), DimInk) + "\n" + Label(Value(r), LightInk)));
        return MyGuiReader.ParseLayout($"""
            <MyGUI type="Layout">
              <Widget type="Window" skin="Kenshi_WindowCX" position_real="0 0 0.4 0.4" layer="Window" name="{Root}">
                <Property key="Caption" value="VEHICLE"/>
                <Widget type="Widget" skin="PanelEmpty" position_real="0 0 1 1" name="{Area}">
                  <Widget type="Widget" skin="Kenshi_GenericTextBoxSkin" position_real="0 0 0.5 1" name="{Doll}"/>
                  {Image(Picture)}
                  {blocks}
                  {ButtonWidget(Back)}
                  {Label(Title, CaptionInk, font: CaptionFont, align: "Center")}
                  {fittings}
                  {rows}
                  {string.Join('\n', Enumerable.Range(0, Headings).Select(h => Label(Heading(h), HeadingInk, font: CaptionFont)))}
                  {Label(Warning, BadInk, wrap: true)}
                </Widget>
              </Widget>
            </MyGUI>
            """);
    }

    static string ButtonWidget(string name) => $"""<Widget type="Button" skin="{ButtonSkin}" position_real="0 0 0.1 0.1" name="{name}"/>""";

    static string Image(string name) => $"""<Widget type="ImageBox" skin="ImageBox" position_real="0 0 0.1 0.1" name="{name}"/>""";

    static string Label(string name, string ink, bool wrap = false, string font = "Kenshi_StandardFont_Medium", string align = "Left VCenter") => $"""
        <Widget type="TextBox" skin="Kenshi_TextBoxEmptySkin" position_real="0 0 0.4 0.1" name="{name}">
          <Property key="FontName" value="{font}"/><Property key="TextAlign" value="{align}"/>
          <Property key="TextColour" value="{ink}"/><Property key="WordWrap" value="{(wrap ? "true" : "false")}"/>
        </Widget>
        """;

    static string N(int v) => v.ToString(CultureInfo.InvariantCulture);
}
