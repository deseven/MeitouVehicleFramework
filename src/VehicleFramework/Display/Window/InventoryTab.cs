using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicle window's Inventory tab: a row for each of the vehicle's inventories (<see cref="VehicleSnapshot.Stores"/>) with its name, how many
/// of its cells are taken, what it holds weighs, and a button that opens it as the vehicle's menu does.
/// </summary>
static class InventoryTab
{
    /// <summary>
    /// An inventory's row: its container's key, its name, its cells and its weight.
    /// </summary>
    internal readonly record struct Row(string Key, string Name, string Cells, string Weight);

    internal const string Page = "InventoryPage";

    /// <summary>
    /// The inventories shown at most.
    /// </summary>
    internal const int Shown = 12;

    /// <summary>
    /// What an Open button sends, before the inventory's key.
    /// </summary>
    const string OpenAction = "store:";

    const float RowHeight = 34, OpenWidth = 90;

    /// <summary>
    /// Where a row's cells and its weight start, as shares of the width.
    /// </summary>
    const float CellsAt = 0.35f, WeightAt = 0.62f;

    /// <summary>
    /// The weight (kg) from which whole kilograms are shown.
    /// </summary>
    const float WholeKilograms = 100;

    internal static string Name(int row) => "StoreName" + N(row);

    internal static string Cells(int row) => "StoreCells" + N(row);

    internal static string Weight(int row) => "StoreWeight" + N(row);

    internal static string Open(int row) => "StoreOpen" + N(row);

    /// <summary>
    /// The page's widgets.
    /// </summary>
    internal static string Layout() => $"""
        <Widget type="TabItem" skin="PanelEmpty" position_real="0 0 1 1" name="{Page}">
          {string.Join('\n', Enumerable.Range(0, Shown).Select(r => $"""
              {VehicleWindowLayout.Label(Name(r), VehicleWindowLayout.DimInk)}
              {VehicleWindowLayout.Label(Cells(r), VehicleWindowLayout.LightInk)}
              {VehicleWindowLayout.Label(Weight(r), VehicleWindowLayout.LightInk)}
              {VehicleWindowLayout.ButtonWidget(Open(r))}
              """))}
        </Widget>
        """;

    /// <summary>
    /// The inventories' rows, in their order.
    /// </summary>
    internal static List<Row> Rows(VehicleSnapshot v) =>
        [.. v.Stores.Zip(Names(v.Stores), (s, name) => new Row(s.Key, name, Texts.Tr("{1} / {2} cells", s.Taken, s.Cells), Texts.Tr("{1} kg", Kilograms(s))))];

    /// <summary>
    /// The names of <paramref name="stores"/>, here and in the inventory picker: the storage's grids, numbered when there are several, and the
    /// ammo store.
    /// </summary>
    internal static List<string> Names(IReadOnlyList<StoreView> stores)
    {
        int grids = stores.Count(s => !s.Ammo), grid = 0;
        return [.. stores.Select(s => s.Ammo ? Texts.Tr("Ammunition") : grids > 1 ? Texts.Tr("Storage {1}", ++grid) : Texts.Tr("Storage"))];
    }

    internal static string Kilograms(StoreView store) => store.Weight.ToString(store.Weight < WholeKilograms ? "0.#" : "0", CultureInfo.InvariantCulture);

    /// <summary>
    /// The key of the inventory widget action <paramref name="action"/> opens (null: it is no Open button's, or that inventory is gone).
    /// </summary>
    internal static string? Opened(VehicleSnapshot v, string action) =>
        action.StartsWith(OpenAction, StringComparison.Ordinal) && action[OpenAction.Length..] is var key && v.Stores.Any(s => s.Key == key) ? key : null;

    /// <summary>
    /// Lays the page out in <paramref name="page"/> (layout pixels).
    /// </summary>
    internal static void Bind(UiWindowBind bind, VehicleSnapshot v, Vector2 page)
    {
        var rows = Rows(v);
        string open = Texts.Tr("Open").ToUpperInvariant();
        float openWidth = MathF.Max(OpenWidth, WindowWidgets.ButtonWidth(bind, open));
        float left = WindowWidgets.Pad, width = page.X - 2 * left, cells = left + width * CellsAt, weight = left + width * WeightAt, right = left + width - openWidth;
        for (int i = 0; i < Shown; i++)
        {
            if (i >= rows.Count)
            {
                foreach (string widget in (string[])[Name(i), Cells(i), Weight(i), Open(i)]) bind.Hide(widget);
                continue;
            }

            float y = left + i * RowHeight;
            Text(bind, Name(i), rows[i].Name, left, y, cells - left - WindowWidgets.FigureGap);
            Text(bind, Cells(i), rows[i].Cells, cells, y, weight - cells - WindowWidgets.FigureGap);
            Text(bind, Weight(i), rows[i].Weight, weight, y, right - weight - WindowWidgets.FigureGap);
            WindowWidgets.Button(bind, Open(i), open, OpenAction + rows[i].Key, right, y + (RowHeight - WindowWidgets.ButtonHeight) / 2, openWidth);
        }
    }

    static void Text(UiWindowBind bind, string widget, string text, float x, float y, float width)
    {
        bind.Place(widget, x, y, width, RowHeight);
        bind.Bindings.Text[widget] = WindowWidgets.Fit(bind, text, width);
    }

    static string N(int v) => v.ToString(CultureInfo.InvariantCulture);
}
