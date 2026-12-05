using System.Globalization;
using Meitou.Data.Ui;

namespace VehicleFramework.Display;

/// <summary>
/// The Vehicle info window's layout: rows of a name and a value, and under them lines of a label and a dropdown (with a text in the
/// dropdown's place), one for each option slot and attachment point the vehicle has (<see cref="VehicleInfoWindow"/>). The rows are bound; a
/// line the vehicle has no use for is hidden.
/// </summary>
static class VehicleInfoLayout
{
    internal const string Screen = "vehicle-info";

    internal const string Root = "Root";

    /// <summary>
    /// The lines under the rows: the vehicle's option slots, then its attachment points, the rest hidden.
    /// </summary>
    internal const int Lines = Vehicles.VehicleDefinition.MaxOptionSlots + Vehicles.VehicleDefinition.MaxPoints;

    internal static string LineLabel(int line) => "LineLabel" + line.ToString(CultureInfo.InvariantCulture);

    internal static string LineCombo(int line) => "LineCombo" + line.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The text shown in place of line <paramref name="line"/>'s dropdown for an option slot with a single choice.
    /// </summary>
    internal static string LineValue(int line) => "LineValue" + line.ToString(CultureInfo.InvariantCulture);

    internal const int Rows = 8;

    /// <summary>
    /// The window's size in layout pixels (at a 1080 line screen) with every line used.
    /// </summary>
    internal const float WindowWidth = 460, WindowHeight = 753;

    /// <summary>
    /// The window's height with <paramref name="lines"/> of its lines used, in layout pixels.
    /// </summary>
    internal static float HeightFor(int lines) => WindowHeight - (Lines - Math.Clamp(lines, 0, Lines)) * DropHeight;

    const string LightInk = "0.894737 0.860072 0.811019";

    /// <summary>
    /// Where the rows start and the height of a row, in layout pixels.
    /// </summary>
    const float RowTop = 17.5f, RowHeight = 38;

    /// <summary>
    /// Where the dropdowns start under the rows, the height of a dropdown's line, of its label and of the dropdown, in layout pixels.
    /// </summary>
    const float DropTop = 330.5f, DropHeight = 42.5f, LabelHeight = 35, ComboHeight = 32.5f;

    internal static string Name(int row) => "Name" + row.ToString(CultureInfo.InvariantCulture);

    internal static string Value(int row) => "Value" + row.ToString(CultureInfo.InvariantCulture);

    internal static MyGuiLayout Build()
    {
        var rows = string.Join('\n', Enumerable.Range(0, Rows).Select(Row));
        var lines = string.Join('\n', Enumerable.Range(0, Lines).Select(l => Drop(LineLabel(l), LineCombo(l), l) + "\n"
            + Label(LineValue(l), "0.46 " + F((DropTop + l * DropHeight) / WindowHeight) + " 0.5 " + F(LabelHeight / WindowHeight), "Left VCenter")));
        return MyGuiReader.ParseLayout($"""
            <MyGUI type="Layout">
              <Widget type="Window" skin="Kenshi_WindowCX" position_real="0 0 0.24 0.35" layer="Window" name="{Root}">
                <Property key="Caption" value="VEHICLE"/>
                {rows}
                {lines}
              </Widget>
            </MyGUI>
            """);
    }

    static string Drop(string label, string combo, int line)
    {
        string y = F((DropTop + line * DropHeight) / WindowHeight);
        return Label(label, "0.04 " + y + " 0.4 " + F(LabelHeight / WindowHeight), "Left VCenter") + "\n"
            + $"""<Widget type="ComboBox" skin="Kenshi_ComboBox" position_real="0.46 {y} 0.5 {F(ComboHeight / WindowHeight)}" name="{combo}"/>""";
    }

    static string Row(int row)
    {
        string y = F((RowTop + row * RowHeight) / WindowHeight), h = F(LabelHeight / WindowHeight);
        return Label(Name(row), "0.04 " + y + " 0.4 " + h, "Left VCenter") + "\n" + Label(Value(row), "0.46 " + y + " 0.5 " + h, "Left VCenter");
    }

    static string Label(string name, string position, string align) => $"""
        <Widget type="TextBox" skin="Kenshi_TextboxStandardText" position_real="{position}" name="{name}">
          <Property key="TextAlign" value="{align}"/><Property key="TextColour" value="{LightInk}"/>
        </Widget>
        """;

    static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}
