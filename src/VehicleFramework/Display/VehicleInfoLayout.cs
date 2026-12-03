using System.Globalization;
using Meitou.Data.Ui;

namespace VehicleFramework.Display;

/// <summary>
/// The Vehicle info window's layout (README.md "Vehicle info"): rows of a name and a value, and under them a label and a dropdown for each option
/// slot (with a text in its place for a slot of one choice) and for the attachment (<see cref="VehicleInfoWindow"/>). The rows are bound; a
/// line the vehicle has no use for is hidden.
/// </summary>
static class VehicleInfoLayout
{
    /// <summary>
    /// The screen's id.
    /// </summary>
    internal const string Screen = "vehicle-info";

    /// <summary>
    /// The window's root widget (its caption).
    /// </summary>
    internal const string Root = "Root";

    /// <summary>
    /// The attachment's label and its dropdown.
    /// </summary>
    internal const string AttachLabel = "AttachLabel", AttachCombo = "AttachCombo";

    /// <summary>
    /// The label and the dropdown of attachment point <paramref name="point"/> (the first: <see cref="AttachLabel"/>, <see cref="AttachCombo"/>).
    /// </summary>
    internal static string PointLabel(int point) => point == 0 ? AttachLabel : AttachLabel + point.ToString(CultureInfo.InvariantCulture);
    internal static string PointCombo(int point) => point == 0 ? AttachCombo : AttachCombo + point.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The label widget of option slot <paramref name="slot"/>'s dropdown.
    /// </summary>
    internal static string SlotLabel(int slot) => "SlotLabel" + slot.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The dropdown widget of option slot <paramref name="slot"/>.
    /// </summary>
    internal static string SlotCombo(int slot) => "SlotCombo" + slot.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The text shown in place of option slot <paramref name="slot"/>'s dropdown when it has a single choice.
    /// </summary>
    internal static string SlotValue(int slot) => "SlotValue" + slot.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// How many name and value rows the window has.
    /// </summary>
    internal const int Rows = 8;

    /// <summary>
    /// The window's size in layout pixels (at a 1080 line screen).
    /// </summary>
    internal const float WindowWidth = 460, WindowHeight = 625.5f;

    /// <summary>
    /// The light ink of text on the window's dark surface.
    /// </summary>
    const string LightInk = "0.894737 0.860072 0.811019";

    /// <summary>
    /// Where the rows start and the height of a row, in layout pixels.
    /// </summary>
    const float RowTop = 17.5f, RowHeight = 38;

    /// <summary>
    /// Where the dropdowns start under the rows, the height of a dropdown's line, of its label and of the dropdown, in layout pixels.
    /// </summary>
    const float DropTop = 330.5f, DropHeight = 42.5f, LabelHeight = 35, ComboHeight = 32.5f;

    /// <summary>
    /// The name widget of row <paramref name="row"/>.
    /// </summary>
    internal static string Name(int row) => "Name" + row.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The value widget of row <paramref name="row"/>.
    /// </summary>
    internal static string Value(int row) => "Value" + row.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The window's layout.
    /// </summary>
    internal static MyGuiLayout Build()
    {
        var rows = string.Join('\n', Enumerable.Range(0, Rows).Select(Row));
        var slots = string.Join('\n', Enumerable.Range(0, Vehicles.VehicleDefinition.MaxOptionSlots).Select(s => Drop(SlotLabel(s), SlotCombo(s), s) + "\n"
            + Label(SlotValue(s), "0.46 " + F((DropTop + s * DropHeight) / WindowHeight) + " 0.5 " + F(LabelHeight / WindowHeight), "Left VCenter")));
        string attach = string.Join('\n', Enumerable.Range(0, Vehicles.VehicleDefinition.MaxPoints)
            .Select(p => Drop(PointLabel(p), PointCombo(p), Vehicles.VehicleDefinition.MaxOptionSlots + p)));
        return MyGuiReader.ParseLayout($"""
            <MyGUI type="Layout">
              <Widget type="Window" skin="Kenshi_WindowCX" position_real="0 0 0.24 0.35" layer="Window" name="{Root}">
                <Property key="Caption" value="VEHICLE"/>
                {rows}
                {slots}
                {attach}
              </Widget>
            </MyGUI>
            """);
    }

    /// <summary>
    /// Dropdown line <paramref name="line"/> under the rows: its label on the left, the dropdown right of it.
    /// </summary>
    static string Drop(string label, string combo, int line)
    {
        string y = F((DropTop + line * DropHeight) / WindowHeight);
        return Label(label, "0.04 " + y + " 0.4 " + F(LabelHeight / WindowHeight), "Left VCenter") + "\n"
            + $"""<Widget type="ComboBox" skin="Kenshi_ComboBox" position_real="0.46 {y} 0.5 {F(ComboHeight / WindowHeight)}" name="{combo}"/>""";
    }

    /// <summary>
    /// Row <paramref name="row"/>: its name on the left, its value right of it.
    /// </summary>
    static string Row(int row)
    {
        string y = F((RowTop + row * RowHeight) / WindowHeight), h = F(LabelHeight / WindowHeight);
        return Label(Name(row), "0.04 " + y + " 0.4 " + h, "Left VCenter") + "\n" + Label(Value(row), "0.46 " + y + " 0.5 " + h, "Left VCenter");
    }

    /// <summary>
    /// A line of text in the window's light ink, aligned as <paramref name="align"/>.
    /// </summary>
    static string Label(string name, string position, string align) => $"""
        <Widget type="TextBox" skin="Kenshi_TextboxStandardText" position_real="{position}" name="{name}">
          <Property key="TextAlign" value="{align}"/><Property key="TextColour" value="{LightInk}"/>
        </Widget>
        """;

    /// <summary>
    /// An invariant float.
    /// </summary>
    static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}
