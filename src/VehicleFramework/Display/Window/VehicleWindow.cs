using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicle window, opened from a vehicle's context menu: one size for every vehicle, its contents under tabs (<see cref="VehicleTabs"/>).
/// Those that are only figures (<see cref="OverviewTab"/>, <see cref="FuelTab"/> or <see cref="EnergyTab"/>, <see cref="DriveTab"/>,
/// <see cref="ElectricityTab"/>; N/A where a missing component leaves a figure without meaning) share one page (<see cref="FiguresPage"/>); its
/// weapons (<see cref="WeaponsTab"/>), its inventories (<see cref="InventoryTab"/>) and, for a vehicle with slots, its doll (<see cref="DollPage"/>)
/// have one each. It closes when the vehicle is gone or destroyed.
/// </summary>
sealed class VehicleWindow(ModContext mod, VehicleDisplay display, EngineRevs revs)
{
    /// <summary>
    /// The doll's page, the room a mod lays a vehicle's doll out in (layout pixels, <see cref="VehicleDefinition.PictureSize"/>).
    /// </summary>
    internal static readonly Vector2 DollRoom = new(660, 500);

    /// <summary>
    /// What the game's tab control template (Kenshi_TabControl) takes round its pages: the tabs' row over them and its inset at either end, and
    /// the frame's sides left and right and its top and bottom under the row (template pixels).
    /// </summary>
    internal const float TabsHeader = 35, TabsInset = 10, TabsSide = 5, TabsTop = 5, TabsBottom = 7;

    /// <summary>
    /// What is left free of the screen right of the window (layout pixels).
    /// </summary>
    const float ScreenMargin = 60;

    readonly MyGuiLayout _layout = VehicleWindowLayout.Build();

    readonly VehicleTabs _tabs = new();
    readonly DollPage _doll = new();

    /// <summary>
    /// The vehicle shown (none: closed).
    /// </summary>
    VehicleId _vehicle;

    internal bool Shown => mod.Interface.IsWindowOpen(VehicleWindowLayout.Screen);

    internal void Register() => mod.AddWindow(VehicleWindowLayout.Screen, _layout, bind =>
    {
        if (Snapshot() is { } v) Draw(bind, v, display.Shown!.Vehicles);
    }, e => Act(e.Action));

    /// <summary>
    /// What a click on a widget with <paramref name="action"/> does.
    /// </summary>
    internal void Act(string action)
    {
        if (_tabs.Act(action) || _doll.Act(action) || Snapshot() is not { } v) return;

        if (InventoryTab.Opened(v, action) is { } store) mod.Interface.OpenContainer(store);
        foreach (var command in WeaponsTab.Commands(v, action, mod.Tick)) mod.Enqueue(command);
        if (FuelTab.Command(v, action, mod.Tick) is { } tap) mod.Enqueue(tap);
        if (EnergyTab.Command(v, action, mod.Tick) is { } keep) mod.Enqueue(keep);
    }

    /// <summary>
    /// Opens the window on vehicle <paramref name="vehicle"/>, on the tab it was last on (<see cref="VehicleTabs.Open"/>).
    /// </summary>
    internal void Open(VehicleId vehicle)
    {
        _vehicle = vehicle;
        _doll.Close();
        mod.Interface.OpenWindow(VehicleWindowLayout.Screen);
    }

    internal void Sync()
    {
        if (Shown && Snapshot() is null) mod.Interface.CloseWindow(VehicleWindowLayout.Screen);
    }

    /// <summary>
    /// The tab control's size: the doll's room with the template's frame round it.
    /// </summary>
    static Vector2 TabsSize => DollRoom + new Vector2(2 * TabsSide, TabsHeader + TabsTop + TabsBottom);

    /// <summary>
    /// The window's inside: the tab control.
    /// </summary>
    static Vector2 Content => TabsSize + new Vector2(2 * WindowWidgets.Pad);

    /// <summary>
    /// Fills the window with vehicle <paramref name="v"/> of <paramref name="all"/>: its frame, its tabs and the page of the one open.
    /// </summary>
    internal void Draw(UiWindowBind bind, VehicleSnapshot v, IReadOnlyList<VehicleSnapshot> all)
    {
        var b = bind.Bindings;
        var d = v.Definition;
        float scale = bind.UiScale;
        var frame = new Vector2(VehicleWindowLayout.FrameLeft + VehicleWindowLayout.FrameRight, VehicleWindowLayout.FrameTop + VehicleWindowLayout.FrameBottom);
        var size = (Content + frame) * scale;
        b.TemplateScale = scale;
        // Toward the right, clear of where the game opens a character's inventory, which is what it is used with.
        b.WindowPosition = new(MathF.Floor(bind.ScreenSize.X - size.X - ScreenMargin / 2 * scale), MathF.Floor((bind.ScreenSize.Y - size.Y) / 3));
        b.Positions[VehicleWindowLayout.Root] = new(0, 0, size.X, size.Y);
        b.Text[VehicleWindowLayout.Root] = d.Text(d.Name).ToUpperInvariant();
        bind.Place(VehicleWindowLayout.Tabs, WindowWidgets.Pad, WindowWidgets.Pad, TabsSize.X, TabsSize.Y);
        // The tab control is the pages' frame only: with no captions of its own it makes no buttons and shows the one page not hidden.
        b.TabCaptions[VehicleWindowLayout.Tabs] = [];
        BindPage(bind, v, all, _tabs.Bind(bind, v, VehicleTabs.Of(v), WindowWidgets.Pad + TabsInset, WindowWidgets.Pad, TabsSize.X - 2 * TabsInset, TabsHeader));
    }

    /// <summary>
    /// The page of the tab <paramref name="open"/>, the other pages hidden.
    /// </summary>
    void BindPage(UiWindowBind bind, VehicleSnapshot v, IReadOnlyList<VehicleSnapshot> all, VehicleTab open)
    {
        string shown = open switch
        {
            VehicleTab.Weapons => WeaponsTab.Page,
            VehicleTab.Inventory => InventoryTab.Page,
            VehicleTab.Parts => VehicleWindowLayout.DollPage,
            _ => VehicleWindowLayout.FiguresPage,
        };
        foreach (string page in (string[])[VehicleWindowLayout.FiguresPage, WeaponsTab.Page, InventoryTab.Page, VehicleWindowLayout.DollPage]) bind.Hide(page);
        bind.Place(shown, TabsSide, TabsHeader + TabsTop, DollRoom.X, DollRoom.Y);
        switch (open)
        {
            case VehicleTab.Weapons: WeaponsTab.Bind(bind, v, DollRoom); break;
            case VehicleTab.Inventory: InventoryTab.Bind(bind, v, DollRoom); break;
            case VehicleTab.Parts: _doll.Bind(bind, v, DollRoom); break;
            case VehicleTab.Fuel: FiguresPage.Bind(bind, EnergyTab.Has(v) ? EnergyTab.Of(v) : FuelTab.Of(v), DollRoom); break;
            case VehicleTab.Drive: FiguresPage.Bind(bind, DriveTab.Of(v, bind), DollRoom); break;
            case VehicleTab.Electricity: FiguresPage.Bind(bind, new([.. ElectricityTab.Rows(v, VehicleTexts.Name(all, v.Coupling?.Head))]), DollRoom); break;
            default: OverviewTab.Bind(bind, v, all, revs, DollRoom); break;
        }
    }

    VehicleSnapshot? Snapshot() => _vehicle.IsNone || display.Shown is not { } shown ? null : Find(shown.Vehicles, _vehicle);

    /// <summary>
    /// The vehicle the window shows for <paramref name="vehicle"/>: null, which closes it, once it is gone or a wreck.
    /// </summary>
    internal static VehicleSnapshot? Find(IEnumerable<VehicleSnapshot> vehicles, VehicleId vehicle) => vehicles.FirstOrDefault(v => v.Id == vehicle && !v.Destroyed);
}
