using Meitou.Data.Ui;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The dev tools' window's widgets (<see cref="VehicleToolsWindow"/>): the game's tab control with the Spawn and the Debug page, and under it the
/// line that says what the last action did. The window places each one by its name at every drawing, so the layout itself gives no positions.
/// </summary>
static class VehicleToolsLayout
{
    internal const string Screen = "vehicle-tools";

    internal const string Root = "Root", Tabs = "Tabs", SpawnPage = "SpawnPage", DebugPage = "DebugPage", Status = "Status";

    /// <summary>
    /// The Spawn page: the categories and the vehicles under their headings, and the picked vehicle: its name, its picture on a
    /// panel, its figures and its templates.
    /// </summary>
    internal const string CategoriesHead = "CategoriesHead", Categories = "Categories",
        KindsHead = "KindsHead", Kinds = "Kinds", Name = "Name", Panel = "Panel", Picture = "Picture", Figures = "Figures",
        TemplatesHead = "TemplatesHead", Templates = "Templates", Spawn = "Spawn";

    /// <summary>
    /// The Debug page: the cheats, and what can be done to the selected vehicle.
    /// </summary>
    internal const string CheatsHead = "CheatsHead", SelectedHead = "SelectedHead", Selected = "Selected", Clone = "Clone", Recover = "Recover",
        Despawn = "Despawn", Actions = "Actions", Fill = "Fill", Empty = "Empty", Steam = "Steam", Cool = "Cool", Stores = "Stores", FitsHead = "FitsHead", Fits = "Fits", Refit = "Refit";

    /// <summary>
    /// The tick button of the cheat <paramref name="cheat"/>, and what it does beside it.
    /// </summary>
    internal static string Cheat(VehicleCheat cheat) => "Cheat" + cheat;

    internal static string Help(VehicleCheat cheat) => "Help" + cheat;

    internal static MyGuiLayout Build() => MyGuiReader.ParseLayout($"""
        <MyGUI type="Layout">
          <Widget type="Window" skin="Kenshi_WindowCX" position_real="0 0 0.4 0.4" layer="Window" name="{Root}">
            <Property key="Caption" value="VEHICLES"/>
            <Widget type="TabControl" skin="Kenshi_TabControl" position_real="0 0 1 1" name="{Tabs}">
              {Page(SpawnPage, "Spawn", SpawnWidgets())}
              {Page(DebugPage, "Debug", DebugWidgets())}
            </Widget>
            {Label(Status, VehicleWindowLayout.LightInk)}
          </Widget>
        </MyGUI>
        """);

    static string Page(string name, string caption, string widgets) => $"""
        <Widget type="TabItem" skin="PanelEmpty" position_real="0 0 1 1" name="{name}">
          <Property key="Caption" value="{caption}"/>
          {widgets}
        </Widget>
        """;

    static string SpawnWidgets() => $"""
        {Heading(CategoriesHead)}
        {List(Categories)}
        {Heading(KindsHead)}
        {List(Kinds)}
        {Heading(Name)}
        <Widget type="Widget" skin="Kenshi_GenericTextBoxSkin" position_real="0 0 0.1 0.1" name="{Panel}"/>
        <Widget type="ImageBox" skin="ImageBox" position_real="0 0 0.1 0.1" name="{Picture}"/>
        {Label(Figures, VehicleWindowLayout.LightInk, wrap: true, align: "Left Top")}
        {Heading(TemplatesHead)}
        {List(Templates)}
        {VehicleWindowLayout.ButtonWidget(Spawn)}
        """;

    static string DebugWidgets() => $"""
        {Heading(CheatsHead)}
        {string.Join('\n', Enum.GetValues<VehicleCheat>().Select(c => VehicleWindowLayout.TickWidget(Cheat(c)) + "\n" + Label(Help(c), VehicleWindowLayout.DimInk)))}
        {Heading(SelectedHead)}
        {Label(Selected, VehicleWindowLayout.LightInk)}
        {VehicleWindowLayout.ButtonWidget(Clone)}
        {VehicleWindowLayout.ButtonWidget(Recover)}
        {VehicleWindowLayout.ButtonWidget(Despawn)}
        {Label(Actions, VehicleWindowLayout.DimInk)}
        {VehicleWindowLayout.ButtonWidget(Fill)}
        {VehicleWindowLayout.ButtonWidget(Empty)}
        {VehicleWindowLayout.ButtonWidget(Steam)}
        {VehicleWindowLayout.ButtonWidget(Cool)}
        {Label(Stores, VehicleWindowLayout.DimInk)}
        {Heading(FitsHead)}
        {List(Fits)}
        {VehicleWindowLayout.ButtonWidget(Refit)}
        """;

    static string Heading(string name) => VehicleWindowLayout.Label(name, VehicleWindowLayout.HeadingInk, font: VehicleWindowLayout.CaptionFont);

    static string Label(string name, string ink, bool wrap = false, string align = "Left VCenter") => VehicleWindowLayout.Label(name, ink, wrap, align: align);

    static string List(string name) => $"""<Widget type="ListBox" skin="Kenshi_ListBoxEmpty" position_real="0 0 0.1 0.1" name="{name}"/>""";
}
