using System.Numerics;
using Meitou.Modding;

namespace VehicleFramework.Display;

/// <summary>
/// The small window beside a vehicle's menu that a seat or an inventory is picked in: a button for each, in groups under headings (what an
/// <see cref="IPicker"/> gives, placed by <see cref="PickerLayout"/>). There is one: opened for something else, it shows that instead. It closes
/// by its cross, when something is picked, and when what it was opened for makes no sense any more. Host thread.
/// </summary>
sealed class VehiclePicker(ModContext mod)
{
    /// <summary>
    /// What is picked from (null: closed), the menu's cursor it opened at (screen pixels), and the world it opened in.
    /// </summary>
    IPicker? _picker;
    Vector2 _cursor;
    int _world;
    /// <summary>
    /// The last frame's view, kept while closed too: what a menu row opens the window over.
    /// </summary>
    PickerView? _view;

    internal void Register() => mod.AddWindow(PickerLayout.Screen, PickerLayout.Build(), Bind, e => Choose(e.Action));

    /// <summary>
    /// Opens the window on <paramref name="picker"/>, in place of what it showed; nothing when there is nothing to pick.
    /// </summary>
    internal void Open(IPicker picker, Vector2 cursor)
    {
        if (_view is null || picker.Content(_view) is null) return;

        (_picker, _cursor) = (picker, cursor);
        mod.Interface.OpenWindow(PickerLayout.Screen);
    }

    /// <summary>
    /// Brings the window to <paramref name="frame"/>, or closes it. Ids start over in another world: what it was opened for is not there.
    /// </summary>
    internal void Sync(ModFrame frame)
    {
        bool moved = _world != frame.WorldNumber;
        _world = frame.WorldNumber;
        _view = new PickerView(frame.Snapshot, frame.Selected, frame.Shift, mod.Tick);
        if (_picker is null) return;

        if (!mod.Interface.IsWindowOpen(PickerLayout.Screen)) _picker = null;
        else if (moved || _picker.Content(_view) is null) Close();
    }

    void Bind(UiWindowBind bind)
    {
        if (_view is { } view && _picker?.Content(view) is { } content) PickerLayout.Bind(bind, content, _cursor);
    }

    void Choose(string id)
    {
        if (_view is not { } view || _picker?.Content(view with { Tick = mod.Tick })?.Items.FirstOrDefault(i => i.Id == id) is not { Enabled: true } item) return;

        Close();
        if (item.Order is { } order) mod.Enqueue(order);
        if (item.Container is { } key) mod.Interface.OpenContainer(key);
    }

    void Close()
    {
        _picker = null;
        mod.Interface.CloseWindow(PickerLayout.Screen);
    }
}
