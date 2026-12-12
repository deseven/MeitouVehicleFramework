using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicle window, opened from a vehicle's context menu: one size for every vehicle, its contents under tabs. First a tab for each
/// group of what its definition gives and how it is now (condition, mass, power, speeds, seats, storage, electricity; N/A where a missing
/// component leaves a figure without meaning), what it can't move without under the first group's figures. Last, for a vehicle with slots,
/// its doll: the vehicle's picture from above with a block per slot over it (<see cref="VehicleDoll"/> places them): a button named
/// after the slot and what is installed there under it, or "Not installed", in red where the vehicle can't move without it. A slot's
/// button opens its view in the doll's place: the slot as an item slot of the vehicle's components inventory at the game's own cell
/// size (smaller only when it does not fit), so a component is dragged in and out as in any inventory, with its component's own slots
/// in a row at the bottom, and a back button. It closes when the vehicle is gone.
/// </summary>
sealed class VehicleWindow(ModContext mod, VehicleDisplay display, EngineRevs revs)
{
    /// <summary>
    /// The doll's page, the room a mod lays a vehicle's doll out in (layout pixels, <see cref="VehicleDefinition.PictureSize"/>).
    /// </summary>
    internal static readonly Vector2 DollRoom = new(460, 440);

    /// <summary>
    /// What the game's tab control template (Kenshi_TabControl) takes round its pages: the tabs' row over them, and the frame's sides
    /// left and right and its top and bottom under the row (template pixels).
    /// </summary>
    const float TabsHeader = 35, TabsSide = 5, TabsTop = 5, TabsBottom = 7;

    /// <summary>
    /// The height of a row of figures and of the warning, and the space round the window's inside and a page's (layout pixels).
    /// </summary>
    const float RowHeight = 30, WarningHeight = 52, Pad = 12;

    /// <summary>
    /// Where a row's value starts, as a share of the page's width.
    /// </summary>
    const float ValueAt = 0.35f;

    /// <summary>
    /// A slot's block: its button's height, its least width, the room round the button's text, and the height of the slot's
    /// state under the button (layout pixels).
    /// </summary>
    const float ButtonHeight = 26, BlockWidth = 140, ButtonTextPad = 24, StatusHeight = 22;

    /// <summary>
    /// An open slot's view: the height of its header (the back button and the slot's name), the back button's least width, the
    /// gap between the slot and its component's own slots and between those, and a caption's height over each of them (layout
    /// pixels).
    /// </summary>
    const float HeaderHeight = 30, BackWidth = 90, FittedGap = 16, FittingGap = 16, CaptionHeight = 20;

    /// <summary>
    /// How much smaller an open slot's cells get at each try while they don't fit its view, and the least share of the game's
    /// inventory cell they are made down to.
    /// </summary>
    const float CellStep = 0.95f, LeastCellShare = 0.25f;

    /// <summary>
    /// What is left free of the screen right of the window (layout pixels).
    /// </summary>
    const float ScreenMargin = 60;

    /// <summary>
    /// How strongly the picture shows.
    /// </summary>
    const string PictureAlpha = "0.9";

    /// <summary>
    /// A missing slot's frame and the tint over its cells, and a leader line's colour, its width and the side of the mark at
    /// its install point (layout pixels).
    /// </summary>
    static readonly Vector4 s_missingFrame = new(0.85f, 0.2f, 0.14f, 1), s_missingTint = new(0.85f, 0.2f, 0.14f, 0.3f), s_leader = new(0.894737f, 0.860072f, 0.811019f, 0.9f);
    const float LeaderWidth = 1.5f, MarkSize = 5;

    /// <summary>
    /// What a slot's button sends, before the slot's id.
    /// </summary>
    const string OpenAction = "open:";

    const string Ellipsis = "...";

    readonly MyGuiLayout _layout = VehicleWindowLayout.Build();

    /// <summary>
    /// The sizes of the pictures read so far by file (null: unreadable).
    /// </summary>
    static readonly Dictionary<string, Vector2?> s_pictures = new(StringComparer.Ordinal);

    /// <summary>
    /// The vehicle shown (none: closed) and the slot open (null: the doll).
    /// </summary>
    VehicleId _vehicle;
    string? _open;

    internal bool Shown => mod.Interface.IsWindowOpen(VehicleWindowLayout.Screen);

    internal void Register() => mod.AddWindow(VehicleWindowLayout.Screen, _layout, Bind, e =>
    {
        if (e.Action == VehicleWindowLayout.Back) _open = null;
        else if (e.Action.StartsWith(OpenAction, StringComparison.Ordinal)) _open = e.Action[OpenAction.Length..];
    });

    /// <summary>
    /// Opens the window on vehicle <paramref name="vehicle"/>, on its first tab.
    /// </summary>
    internal void Open(VehicleId vehicle)
    {
        _vehicle = vehicle;
        _open = null;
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
    static Vector2 Content => TabsSize + new Vector2(2 * Pad);

    void Bind(UiWindowBind bind)
    {
        if (Snapshot() is not { } v) return;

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
        bind.Place(VehicleWindowLayout.Tabs, Pad, Pad, TabsSize.X, TabsSize.Y);

        List<SlotView> own = v.Destroyed ? [] : [.. v.Slots.Where(s => s.Slot.Host is null)];
        string[] captions = [.. own.Select(s => SlotName(d, s.Slot).ToUpperInvariant())];
        float blockWidth = Block(captions.Select(c => bind.TextSize(c).X));
        var doll = own.Count == 0 ? null : Doll(d, [.. own.Select(s => s.Slot)], blockWidth, DollRoom);
        var groups = Groups(v, revs, bind);
        int tab = BindTabs(bind, doll is not null, groups);

        if (doll is not null && tab == groups.Count) BindDollPage(bind, v, own, doll, captions);
        BindWarning(bind, v, groups.Count > 0 ? groups[0].Rows.Count : 0);
    }

    /// <summary>
    /// The tabs: a page for each group of figures (spare pages hidden), then the doll's page when there is a doll, each placed in the tab
    /// control's frame and captioned; the index among them of the tab open.
    /// </summary>
    static int BindTabs(UiWindowBind bind, bool hasDoll, List<(string Heading, List<(string Name, string Value)> Rows)> groups)
    {
        var b = bind.Bindings;
        int shown = 0;
        for (int p = 0; p < VehicleWindowLayout.Pages; p++)
        {
            if (p >= groups.Count)
            {
                bind.Hide(VehicleWindowLayout.Page(p));
                continue;
            }

            PlacePage(bind, VehicleWindowLayout.Page(p));
            b.Text[VehicleWindowLayout.TabCaption(shown++)] = groups[p].Heading.ToUpperInvariant();
            BindFigures(bind, p, groups[p].Rows);
        }

        if (hasDoll)
        {
            PlacePage(bind, VehicleWindowLayout.DollPage);
            b.Text[VehicleWindowLayout.TabCaption(shown++)] = Texts.Tr("Parts").ToUpperInvariant();
        }
        else
            bind.Hide(VehicleWindowLayout.DollPage);

        return Math.Clamp(bind.Tab(VehicleWindowLayout.Tabs), 0, Math.Max(0, shown - 1));
    }

    static void PlacePage(UiWindowBind bind, string page) => bind.Place(page, TabsSide, TabsHeader + TabsTop, DollRoom.X, DollRoom.Y);

    /// <summary>
    /// The doll's page: the doll, or the view of the slot open.
    /// </summary>
    void BindDollPage(UiWindowBind bind, VehicleSnapshot v, List<SlotView> own, DollLayout doll, string[] captions)
    {
        bind.Place(VehicleWindowLayout.Doll, 0, 0, DollRoom.X, DollRoom.Y);
        int open = _open is null ? -1 : own.FindIndex(s => s.Slot.Id == _open);
        if (open < 0) _open = null;

        if (open >= 0) BindSlot(bind, v, own[open], DollRoom);
        else BindDoll(bind, v, own, doll, captions, DollRoom);
    }

    /// <summary>
    /// What the vehicle can't move without, under the <paramref name="rows"/> rows of the first page of figures.
    /// </summary>
    static void BindWarning(UiWindowBind bind, VehicleSnapshot v, int rows)
    {
        var d = v.Definition;
        string? warning = v.Destroyed ? null
            : !v.Operable ? Texts.Tr("{1} can't move without: {2}.", d.Text(d.Name), string.Join(", ", v.Missing.Select(s => SlotName(d, s))))
            : d.Powerless ? VehicleSystem.PowerlessText(d)
            : null;
        if (warning is null)
        {
            bind.Hide(VehicleWindowLayout.Warning);
            return;
        }

        bind.Bindings.Text[VehicleWindowLayout.Warning] = warning;
        bind.Place(VehicleWindowLayout.Warning, Pad, 2 * Pad + rows * RowHeight, DollRoom.X - 2 * Pad, WarningHeight);
    }

    /// <summary>
    /// A slot's block's width: as wide as the widest of the slots' names (<paramref name="captions"/> wide) needs, and no
    /// narrower than <see cref="BlockWidth"/>, so all of a vehicle's blocks are alike.
    /// </summary>
    internal static float Block(IEnumerable<float> captions) =>
        MathF.Max(BlockWidth, MathF.Ceiling(captions.DefaultIfEmpty(0).Max()) + ButtonTextPad);

    /// <summary>
    /// The doll of a vehicle of <paramref name="d"/> showing its own <paramref name="slots"/> in <paramref name="room"/>: a block of
    /// <paramref name="blockWidth"/> per slot, in their order, and the picture as large as the definition asks, else as large as leaves
    /// room for a column of blocks either side.
    /// </summary>
    internal static DollLayout? Doll(VehicleDefinition d, IReadOnlyList<SlotDefinition> slots, float blockWidth, Vector2 room)
    {
        var area = d.PictureSize > 0 ? new Vector2(d.PictureSize) : room - new Vector2(2 * (VehicleDoll.Margin + blockWidth + 2 * VehicleDoll.Gap), 2 * VehicleDoll.Margin);
        var block = new Vector2(blockWidth, ButtonHeight + StatusHeight);
        return VehicleDoll.Arrange([.. slots.Select(s => new DollSlot(block, s.Point, s.Box))], Shape(d), area, room);
    }

    /// <summary>
    /// An open slot's view laid out: the cells' size, the top-left of the slot's cells and the box of each of its component's own
    /// slots (its caption over its cells), in layout pixels from the view's top-left.
    /// </summary>
    internal sealed record SlotLayout(float Cell, Vector2 Cells, IReadOnlyList<DollBox> Fittings);

    /// <summary>
    /// Lays out <paramref name="slot"/> and its component's own slots <paramref name="fittings"/> (with captions
    /// <paramref name="captions"/> wide) in a view of <paramref name="view"/> under its header: all at the game's cell
    /// <paramref name="cell"/>, or as much smaller as it takes to fit (down to <see cref="LeastCellShare"/> of it); the slot in
    /// the middle of what the row at the bottom leaves, the row in the middle of the width.
    /// </summary>
    internal static SlotLayout OpenView(SlotDefinition slot, IReadOnlyList<SlotDefinition> fittings, IReadOnlyList<float> captions, float cell, Vector2 view)
    {
        float margin = VehicleDoll.Margin, top = margin + HeaderHeight + margin, bottom = view.Y - margin, least = cell * LeastCellShare;
        float Column(int i, float c) => MathF.Max(fittings[i].Width * c, MathF.Ceiling(captions[i]));
        Vector2 Row(float c)
        {
            float width = 0, height = 0;
            for (int i = 0; i < fittings.Count; i++)
                (width, height) = (width + (i > 0 ? FittingGap : 0) + Column(i, c), MathF.Max(height, CaptionHeight + fittings[i].Height * c));

            return new(width, height);
        }

        bool Fits(float c)
        {
            var row = Row(c);
            float height = slot.Height * c + (fittings.Count > 0 ? FittedGap + row.Y : 0);
            return MathF.Max(slot.Width * c, row.X) <= view.X - 2 * margin && height <= bottom - top;
        }

        while (cell > least && !Fits(cell)) cell = MathF.Max(cell * CellStep, least);

        var size = Row(cell);
        float rowTop = bottom - size.Y, x = (view.X - size.X) / 2;
        var boxes = new DollBox[fittings.Count];
        for (int i = 0; i < fittings.Count; i++)
        {
            boxes[i] = new(x, rowTop, Column(i, cell), CaptionHeight + fittings[i].Height * cell);
            x += boxes[i].Width + FittingGap;
        }

        float under = fittings.Count > 0 ? rowTop - FittedGap : bottom;
        var cells = new Vector2((view.X - slot.Width * cell) / 2, top + MathF.Max(0, (under - top - slot.Height * cell) / 2));
        return new(cell, cells, boxes);
    }

    /// <summary>
    /// The doll in a panel of <paramref name="panel"/>: the picture in its middle and a block per slot of the vehicle's own
    /// (<paramref name="own"/>, named <paramref name="captions"/>) where <see cref="VehicleDoll"/> places them, a leader line to
    /// each block that does not stand over its slot's install point. A block's state is what is installed in white, else "Not
    /// installed", in red where the vehicle can't move without it.
    /// </summary>
    void BindDoll(UiWindowBind bind, VehicleSnapshot v, List<SlotView> own, DollLayout? doll, string[] captions, Vector2 panel)
    {
        var b = bind.Bindings;
        float scale = bind.UiScale;
        float Snap(float at) => MathF.Round(at * scale) / scale;
        HideSlot(bind);

        int blocks = 0;
        if (doll is null) bind.Hide(VehicleWindowLayout.Picture);
        else
        {
            var origin = new Vector2(MathF.Floor((panel.X - doll.Size.X) / 2), MathF.Floor((panel.Y - doll.Size.Y) / 2));
            if (doll.Picture is { } picture && v.Definition.Picture is { } file)
            {
                bind.Place(VehicleWindowLayout.Picture, origin.X + picture.X, origin.Y + picture.Y, picture.Width, picture.Height);
                b.Properties[VehicleWindowLayout.Picture] = new Dictionary<string, string>
                {
                    ["ImageTexture"] = Meitou.Game.Rendering.Ui.UiPainter.IconTexture(file),
                    ["Alpha"] = PictureAlpha,
                };
            }
            else
                bind.Hide(VehicleWindowLayout.Picture);

            for (int i = 0; i < doll.Slots.Count; i++)
            {
                var (slot, component) = own[i];
                var box = doll.Slots[i] with { X = Snap(origin.X + doll.Slots[i].X), Y = Snap(origin.Y + doll.Slots[i].Y) };
                if (doll.Points[i] is { } point && VehicleDoll.Leader(origin + point, box, new(box.X + box.Width / 2, box.Y + box.Height / 2)) is var (from, to))
                {
                    bind.Line(new UiWindowLine(from, to, s_leader) { Width = LeaderWidth, Anchor = VehicleWindowLayout.Doll });
                    // The install point's mark: a square, as a line as long as it is wide.
                    bind.Line(new UiWindowLine(from - new Vector2(MarkSize / 2, 0), from + new Vector2(MarkSize / 2, 0), s_leader) { Width = MarkSize, Anchor = VehicleWindowLayout.Doll });
                }

                if (blocks >= VehicleWindowLayout.Blocks) continue;

                string button = VehicleWindowLayout.Button(blocks), status = VehicleWindowLayout.Status(blocks);
                blocks++;
                bind.Place(button, box.X, box.Y, box.Width, ButtonHeight);
                b.Text[button] = captions[i];
                b.Actions[button] = OpenAction + slot.Id;
                b.Disabled.Remove(button);
                bind.Place(status, box.X, box.Y + ButtonHeight, box.Width, StatusHeight);
                b.Text[status] = Fit(bind, component is not null ? Named(v.Definition, component) : Texts.Tr("Not installed"), box.Width);
                b.Properties[status] = new Dictionary<string, string>
                {
                    ["TextColour"] = component is not null ? VehicleWindowLayout.ParchmentInk
                        : slot.Required ? VehicleWindowLayout.ParchmentBadInk
                        : VehicleWindowLayout.ParchmentDimInk,
                };
            }
        }

        for (; blocks < VehicleWindowLayout.Blocks; blocks++)
        {
            bind.Hide(VehicleWindowLayout.Button(blocks));
            bind.Hide(VehicleWindowLayout.Status(blocks));
        }
    }

    /// <summary>
    /// The view of slot <paramref name="open"/> in a panel of <paramref name="panel"/> (<see cref="OpenView"/> lays it out): a back
    /// button and the slot's name over it, the slot's cells (in a red frame when the vehicle can't move without it and it is
    /// empty), and its component's own slots under their names, none while nothing is installed.
    /// </summary>
    void BindSlot(UiWindowBind bind, VehicleSnapshot v, SlotView open, Vector2 panel)
    {
        var b = bind.Bindings;
        var d = v.Definition;
        float scale = bind.UiScale;
        // Whole screen pixels, so the cells are not blurred.
        float Snap(float at) => MathF.Round(at * scale) / scale;
        bind.Hide(VehicleWindowLayout.Picture);
        for (int i = 0; i < VehicleWindowLayout.Blocks; i++)
        {
            bind.Hide(VehicleWindowLayout.Button(i));
            bind.Hide(VehicleWindowLayout.Status(i));
        }

        var (slot, component) = open;
        string back = Texts.Tr("Back").ToUpperInvariant();
        float backWidth = MathF.Max(BackWidth, MathF.Ceiling(bind.TextSize(back).X) + ButtonTextPad);
        float header = VehicleDoll.Margin;
        bind.Place(VehicleWindowLayout.Back, VehicleDoll.Margin, header + (HeaderHeight - ButtonHeight) / 2, backWidth, ButtonHeight);
        b.Text[VehicleWindowLayout.Back] = back;
        b.Actions[VehicleWindowLayout.Back] = VehicleWindowLayout.Back;
        b.Disabled.Remove(VehicleWindowLayout.Back);
        // The name between the back button and as much room on the other side, so it stands in the middle.
        float side = VehicleDoll.Margin + backWidth + VehicleDoll.Gap, titleWidth = panel.X - 2 * side;
        if (titleWidth > 0)
        {
            bind.Place(VehicleWindowLayout.Title, side, header, titleWidth, HeaderHeight);
            b.Text[VehicleWindowLayout.Title] = Fit(bind, SlotName(d, slot).ToUpperInvariant(), titleWidth, VehicleWindowLayout.CaptionFont);
        }
        else
            bind.Hide(VehicleWindowLayout.Title);

        List<SlotDefinition> fittings = component is null ? [] : [.. v.Slots.Select(s => s.Slot).Where(s => s.Host == slot.Id).Take(VehicleWindowLayout.Fittings)];
        string[] names = [.. fittings.Select(f => SlotName(d, f).ToUpperInvariant())];
        var layout = OpenView(slot, fittings, [.. names.Select(n => bind.TextSize(n, VehicleWindowLayout.CaptionFont).X)], bind.ItemCell, panel);

        bool missing = component is null && slot.Required;
        bind.ItemSlot(new UiItemSlot(v.ComponentsKey, slot.Id, Snap(layout.Cells.X), Snap(layout.Cells.Y))
        {
            Anchor = VehicleWindowLayout.Doll,
            Cell = layout.Cell,
            Tint = missing ? s_missingTint : null,
            Frame = missing ? s_missingFrame : null,
        });

        for (int f = 0; f < VehicleWindowLayout.Fittings; f++)
        {
            string caption = VehicleWindowLayout.Fitting(f);
            if (f >= fittings.Count)
            {
                bind.Hide(caption);
                continue;
            }

            var box = layout.Fittings[f];
            bind.Place(caption, box.X, box.Y, box.Width, CaptionHeight);
            b.Text[caption] = names[f];
            bind.ItemSlot(new UiItemSlot(v.ComponentsKey, fittings[f].Id, Snap(box.X + (box.Width - fittings[f].Width * layout.Cell) / 2), Snap(box.Y + CaptionHeight))
            {
                Anchor = VehicleWindowLayout.Doll,
                Cell = layout.Cell,
            });
        }
    }

    static void HideSlot(UiWindowBind bind)
    {
        bind.Hide(VehicleWindowLayout.Back);
        bind.Hide(VehicleWindowLayout.Title);
        for (int f = 0; f < VehicleWindowLayout.Fittings; f++) bind.Hide(VehicleWindowLayout.Fitting(f));
    }

    /// <summary>
    /// <paramref name="text"/> cut short with an ellipsis where it is wider than <paramref name="width"/> in <paramref name="font"/>.
    /// </summary>
    static string Fit(UiWindowBind bind, string text, float width, string font = UiWindowBind.StandardFont)
    {
        if (bind.TextSize(text, font).X <= width) return text;

        for (int n = text.Length - 1; n > 0; n--)
        {
            string cut = text[..n].TrimEnd() + Ellipsis;
            if (bind.TextSize(cut, font).X <= width) return cut;
        }

        return Ellipsis;
    }

    /// <summary>
    /// The rows of page of figures <paramref name="page"/> (spare ones hidden).
    /// </summary>
    static void BindFigures(UiWindowBind bind, int page, List<(string Name, string Value)> rows)
    {
        var b = bind.Bindings;
        float width = DollRoom.X - 2 * Pad, value = Pad + width * ValueAt;
        for (int row = 0; row < VehicleWindowLayout.Rows; row++)
        {
            string name = VehicleWindowLayout.Name(page, row), text = VehicleWindowLayout.Value(page, row);
            if (row >= rows.Count)
            {
                bind.Hide(name);
                bind.Hide(text);
                continue;
            }

            (b.Text[name], b.Text[text]) = rows[row];
            bind.Place(name, Pad, Pad + row * RowHeight, width * ValueAt, RowHeight);
            bind.Place(text, value, Pad + row * RowHeight, width * (1 - ValueAt), RowHeight);
        }
    }

    /// <summary>
    /// The proportion the vehicle's picture is drawn in, the image file's own (null: it has none that can be read).
    /// </summary>
    static Vector2? Shape(VehicleDefinition d)
    {
        if (d.Picture is not { Length: > 0 } file) return null;
        if (!s_pictures.TryGetValue(file, out var size)) s_pictures[file] = size = PngSize(file);

        return size;
    }

    /// <summary>
    /// A PNG file's width and height from its header; null when it is none.
    /// </summary>
    static Vector2? PngSize(string file)
    {
        // The signature (8 bytes), the first chunk's length and type (8), then the width and the height, big-endian.
        const int Header = 24, WidthAt = 16, HeightAt = 20;
        try
        {
            using var stream = File.OpenRead(file);
            Span<byte> head = stackalloc byte[Header];
            if (stream.ReadAtLeast(head, Header, throwOnEndOfStream: false) < Header || head[1] != 'P' || head[2] != 'N' || head[3] != 'G') return null;

            int width = BinaryPrimitives.ReadInt32BigEndian(head[WidthAt..]), height = BinaryPrimitives.ReadInt32BigEndian(head[HeightAt..]);
            return width > 0 && height > 0 ? new Vector2(width, height) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The vehicle's figures in groups, each under its heading: how it is now, what it carries, what drives it and, for one that
    /// makes or draws any, its electricity.
    /// </summary>
    static List<(string Heading, List<(string Name, string Value)> Rows)> Groups(VehicleSnapshot v, EngineRevs revs, UiWindowBind bind)
    {
        var d = v.Definition;
        string health = N(v.Health * d.Health), most = N(d.Health);
        int taken = v.Riders.Count(r => !r.IsNone);
        float chassis = d.Bare.Mass;
        bool walks = d.DriverSeat >= 0 && d.Seats[d.DriverSeat].Walks;
        List<(string Name, string Value)> electricity = [.. Electricity(v)];
        List<(string Heading, List<(string Name, string Value)> Rows)> groups =
        [
            (Texts.Tr("Overview"),
            [
                (Texts.Tr("Condition"), v.Destroyed ? Texts.Tr("Destroyed") : v.Broken ? Texts.Tr("{1} of {2}, broken", health, most) : Texts.Tr("{1} of {2}", health, most)),
                (Texts.Tr("Speed"), bind.SpeedText(MathF.Abs(v.Speed))),
                (Texts.Tr("RPM"), Rpm(v, revs)),
            ]),
            (Texts.Tr("Capacity"),
            [
                (Texts.Tr("Mass"), Texts.Tr("{1} kg", N(d.Mass + v.Load))),
                .. d.Bare.Slots.Count > 0 || v.Load > 0
                    ? [("", Texts.Tr("chassis {1}, parts {2}, load {3}", N(chassis), N(d.Mass - chassis), N(v.Load)))]
                    : Array.Empty<(string, string)>(),
                (Texts.Tr("Seats"), Texts.Tr("{1} of {2} taken", taken, d.Seats.Count)),
                (Texts.Tr("Storage"), Storage(v)),
            ]),
            (Texts.Tr("Drive"),
            [
                (Texts.Tr("Power"), d.Power.Source != PowerSource.Engine ? d.Seats.Any(s => s.Walks) ? Power(v.Watts) : Texts.Tr("Pedalled")
                    : d.Power.Watts > 0 ? Power(d.Power.Watts) : Texts.Tr("N/A")),
                (Texts.Tr("Top speed"), walks ? "-" : d.Operable ? bind.SpeedText(d.TopSpeed) : Texts.Tr("N/A")),
                .. !walks && d.Operable && TopSpeeds.Limits(d) is { } limits ? Limited(limits, bind) : [],
            ]),
        ];
        if (electricity.Count > 0) groups.Add((Texts.Tr("Electricity"), electricity));

        return groups;
    }

    /// <summary>
    /// A vehicle's electricity, for one that makes or draws any: what its generator makes now of the most it can, the drive power
    /// that takes, and what goes without (<see cref="VehicleElectrics"/>).
    /// </summary>
    static IEnumerable<(string Name, string Value)> Electricity(VehicleSnapshot v)
    {
        var d = v.Definition;
        float most = (d.Power.Source == PowerSource.Engine ? d.Power.Generates : 0) + v.DeckMakes;
        if (!(most > 0) && !(VehicleElectrics.LampDraw(d) > 0) && !d.Seats.Any(s => s.Turret is { Draw: > 0 }) && v.DeckDead == 0) yield break;

        yield return (Texts.Tr("In use"), Texts.Tr("{1} of {2}", N(v.ElectricLoad), N(most)));
        if (most > 0) yield return (Texts.Tr("Generator load"), Power(v.EngineLoad * d.Power.UnitWatts));
        if (v.DeckFlow != 0) yield return (Texts.Tr("Batteries"), (v.DeckFlow > 0 ? "+" : "-") + N(MathF.Abs(v.DeckFlow)));
        int turrets = v.Dead.Count(dead => dead);
        string[] without =
        [
            .. v.LampsDead ? [Texts.Tr("lights")] : Array.Empty<string>(),
            .. turrets > 0 ? [Texts.Tr("turrets: {1}", turrets)] : Array.Empty<string>(),
            .. v.DeckDead > 0 ? [Texts.Tr("buildings: {1}", v.DeckDead)] : Array.Empty<string>(),
        ];
        if (without.Length > 0) yield return (Texts.Tr("Without power"), string.Join(", ", without));
    }

    /// <summary>
    /// The least change of a ground vehicle's drag from its chassis' that its top speed's row shows, as a share.
    /// </summary>
    const float DragShown = 0.01f;

    /// <summary>
    /// What sets a ground vehicle's top speed, a row each under it: the speed its power gives and its gearbox's cap, the one that
    /// limits it marked, and its drag beside the chassis'. None when that says no more than the top speed itself (no gearbox, the
    /// chassis' drag). Rows, not one line: a line of all three does not fit the value column in every language.
    /// </summary>
    static (string Name, string Value)[] Limited(GroundLimits limits, UiWindowBind bind)
    {
        bool dragged = MathF.Abs(limits.Drag - 1) >= DragShown;
        if (limits.Gearbox is null && !dragged) return [];

        string Speed(float speed, bool limits) => limits ? Texts.Tr("{1} (limit)", bind.SpeedText(speed)) : bind.SpeedText(speed);
        return
        [
            (Texts.Tr("By power"), Speed(limits.Power, limits.Gearbox is not null && !limits.ByGearbox)),
            .. limits.Gearbox is { } cap ? [(Texts.Tr("By gearbox"), Speed(cap, limits.ByGearbox))] : Array.Empty<(string, string)>(),
            .. dragged ? [(Texts.Tr("Drag"), MathF.Round((limits.Drag - 1) * 100).ToString("+0;-0;0", CultureInfo.InvariantCulture) + "%")]
                : Array.Empty<(string, string)>(),
        ];
    }

    /// <summary>
    /// Mechanical horsepower in watts (550 ft lbf/s).
    /// </summary>
    const float WattsPerHorsepower = 745.7f;

    internal static string Power(float watts) => Texts.Tr("{1} kW ({2} hp)", N(watts / 1000), N(watts / WattsPerHorsepower));

    /// <summary>
    /// The engine's speed, rounded to tens: off while it does not run, none for a vehicle without an engine.
    /// </summary>
    internal static string Rpm(VehicleSnapshot v, EngineRevs revs)
    {
        if (v.Definition.EngineSound is null) return v.Definition.Bare.Slots.Any(s => s.Required) && !v.Operable ? Texts.Tr("N/A") : Texts.Tr("None");
        if (revs.Of(v.Id) is not { } engine) return Texts.Tr("Off");

        return (MathF.Round(engine.Rpm / 10) * 10).ToString("0", CultureInfo.InvariantCulture);
    }

    static string Storage(VehicleSnapshot v)
    {
        if (v.Definition.Inventory is not { } grid || v.Destroyed) return Texts.Tr("None");

        return grid.Count > 1 ? Texts.Tr("{1} x ({2} x {3}), {4} items", grid.Count, grid.Width, grid.Height, v.Items)
            : Texts.Tr("{1} x {2}, {3} items", grid.Width, grid.Height, v.Items);
    }

    /// <summary>
    /// A storage's size: its grid's, and how many grids of that size when there are several.
    /// </summary>
    internal static string Grids(InventoryDefinition grid) =>
        grid.Count > 1 ? Texts.Tr("{1} x ({2} x {3})", grid.Count, grid.Width, grid.Height) : Texts.Tr("{1} x {2}", grid.Width, grid.Height);

    static string SlotName(VehicleDefinition d, SlotDefinition slot) => slot.Name.Length > 0 ? d.Text(slot.Name) : slot.Id;

    /// <summary>
    /// A component's name: through its own translations, else (a vehicle's stock one) through the vehicle's.
    /// </summary>
    static string Named(VehicleDefinition d, ComponentDefinition component) =>
        component.Name.Length == 0 ? component.Id : component.Translate is null ? d.Text(component.Name) : component.Text(component.Name);

    VehicleSnapshot? Snapshot() => _vehicle.IsNone ? null : display.Shown?.Vehicles.FirstOrDefault(v => v.Id == _vehicle);

    static string N(float v) => MathF.Round(v).ToString("0", CultureInfo.InvariantCulture);
}
