using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicle window, opened from a vehicle's context menu. On the left its doll: the vehicle's picture from above with a block
/// per slot over it (<see cref="VehicleDoll"/> places them): a button named after the slot and what is installed there under it,
/// or "Not installed", in red where the vehicle can't move without it. A slot's button opens its view in the doll's place: the
/// slot as an item slot of the vehicle's components inventory at the game's own cell size (smaller only when it does not fit),
/// so a component is dragged in and out as in any inventory, with its component's own slots in a row at the bottom, and a back
/// button. On the right what its definition gives and how it is now (condition, mass, power, speeds, seats, storage; N/A where
/// a missing component leaves a figure without meaning) and what it can't move without. The window's size is set when it opens,
/// as its vehicle's doll and figures need (without slots and picture it is the right side alone), and a slot's view fits into
/// it. It closes when the vehicle is gone.
/// </summary>
sealed class VehicleWindow(ModContext mod, VehicleDisplay display, EngineRevs revs)
{
    /// <summary>
    /// The right side's width, the height of its rows and of the warning, and the space round both sides (layout pixels).
    /// </summary>
    const float InfoWidth = 430, RowHeight = 30, WarningHeight = 52, Pad = 12;

    /// <summary>
    /// Where a row's value starts, as a share of the right side's width.
    /// </summary>
    const float ValueAt = 0.36f;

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
    /// The doll's largest size, what is left free of the screen round the window, and the widest a picture is drawn when its
    /// vehicle gives no size (layout pixels); it is then as high as the right side times <see cref="PictureHeight"/>.
    /// </summary>
    static readonly Vector2 s_largestDoll = new(760, 860);
    const float ScreenMargin = 60, PictureWidth = 480, PictureHeight = 1.5f;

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
    /// The window's size as set when it opened: its inside and the doll's share of its width (layout pixels), for the screen
    /// size and interface scale it was set for.
    /// </summary>
    readonly record struct Sizing(Vector2 Content, float DollWidth, Vector2 Screen, float Scale);

    /// <summary>
    /// The vehicle shown (none: closed), the slot open (null: the doll) and the window's size (null: not set yet).
    /// </summary>
    VehicleId _vehicle;
    string? _open;
    Sizing? _sizing;

    internal bool Shown => mod.Interface.IsWindowOpen(VehicleWindowLayout.Screen);

    internal void Register() => mod.AddWindow(VehicleWindowLayout.Screen, _layout, Bind, e =>
    {
        if (e.Action == VehicleWindowLayout.Back) _open = null;
        else if (e.Action.StartsWith(OpenAction, StringComparison.Ordinal)) _open = e.Action[OpenAction.Length..];
    });

    /// <summary>
    /// Opens the window on vehicle <paramref name="vehicle"/>, on its doll.
    /// </summary>
    internal void Open(VehicleId vehicle)
    {
        _vehicle = vehicle;
        _open = null;
        _sizing = null;
        mod.Interface.OpenWindow(VehicleWindowLayout.Screen);
    }

    internal void Sync()
    {
        if (Shown && Snapshot() is null) mod.Interface.CloseWindow(VehicleWindowLayout.Screen);
    }

    void Bind(UiWindowBind bind)
    {
        if (Snapshot() is not { } v) return;

        var b = bind.Bindings;
        var d = v.Definition;
        float scale = bind.UiScale;
        var frame = new Vector2(VehicleWindowLayout.FrameLeft + VehicleWindowLayout.FrameRight, VehicleWindowLayout.FrameTop + VehicleWindowLayout.FrameBottom);
        List<SlotView> own = v.Destroyed ? [] : [.. v.Slots.Where(s => s.Slot.Host is null)];

        var rows = Rows(v, revs, bind);
        string? warning = v.Destroyed ? null
            : !v.Operable ? Texts.Tr("{1} can't move without: {2}.", d.Text(d.Name), string.Join(", ", v.Missing.Select(s => SlotName(d, s))))
            : d.Powerless ? VehicleSystem.PowerlessText(d) : null;
        // The warning's room is kept on a vehicle that may get one, so the right side does not jump when it comes and goes.
        bool warns = warning is not null || d.Bare.Slots.Any(s => s.Required);
        float infoHeight = RowsHeight(rows) + (warns ? WarningHeight : 0);

        string[] captions = [.. own.Select(s => SlotName(d, s.Slot).ToUpperInvariant())];
        float blockWidth = Block(captions.Select(c => bind.TextSize(c).X));
        var room = Vector2.Min(s_largestDoll, bind.ScreenSize / scale - frame - new Vector2(InfoWidth + ScreenMargin + 2 * Pad, ScreenMargin + 2 * Pad));
        var doll = Doll(d, [.. own.Select(s => s.Slot)], blockWidth, infoHeight, room);

        if (_sizing is not { } sizing || sizing.Screen != bind.ScreenSize || sizing.Scale != scale)
        {
            float dollWidth = doll is null ? 0 : doll.Size.X + Pad;
            _sizing = sizing = new(new(Pad + dollWidth + InfoWidth + Pad, MathF.Max(infoHeight, doll?.Size.Y ?? 0) + 2 * Pad), dollWidth, bind.ScreenSize, scale);
        }

        var content = sizing.Content;
        var size = (content + frame) * scale;
        b.TemplateScale = scale;
        // Toward the right, clear of where the game opens a character's inventory, which is what it is used with.
        b.WindowPosition = new(MathF.Floor(bind.ScreenSize.X - size.X - ScreenMargin / 2 * scale), MathF.Floor((bind.ScreenSize.Y - size.Y) / 3));
        b.Positions[VehicleWindowLayout.Root] = new(0, 0, size.X, size.Y);
        b.Text[VehicleWindowLayout.Root] = d.Text(d.Name).ToUpperInvariant();

        var panel = new Vector2(sizing.DollWidth - Pad, content.Y - 2 * Pad);
        int open = _open is null ? -1 : own.FindIndex(s => s.Slot.Id == _open);
        if (open < 0) _open = null;

        if (sizing.DollWidth <= 0) bind.Hide(VehicleWindowLayout.Doll);
        else bind.Place(VehicleWindowLayout.Doll, Pad, Pad, panel.X, panel.Y);

        if (open >= 0 && sizing.DollWidth > 0) BindSlot(bind, v, own[open], panel);
        else BindDoll(bind, v, own, doll, captions, panel);

        BindInfo(bind, rows, warning, warns, Pad + sizing.DollWidth);
    }

    /// <summary>
    /// A slot's block's width: as wide as the widest of the slots' names (<paramref name="captions"/> wide) needs, and no
    /// narrower than <see cref="BlockWidth"/>, so all of a vehicle's blocks are alike.
    /// </summary>
    internal static float Block(IEnumerable<float> captions) =>
        MathF.Max(BlockWidth, MathF.Ceiling(captions.DefaultIfEmpty(0).Max()) + ButtonTextPad);

    /// <summary>
    /// The doll of a vehicle of <paramref name="d"/> showing its own <paramref name="slots"/>, beside figures
    /// <paramref name="infoHeight"/> high: a block of <paramref name="blockWidth"/> per slot, in their order, and the picture as
    /// large as the definition asks, else <see cref="PictureHeight"/> times as high as the figures.
    /// </summary>
    internal static DollLayout? Doll(VehicleDefinition d, IReadOnlyList<SlotDefinition> slots, float blockWidth, float infoHeight, Vector2 room)
    {
        var area = d.PictureSize > 0 ? new Vector2(d.PictureSize) : new Vector2(PictureWidth, infoHeight * PictureHeight - 2 * VehicleDoll.Margin);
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
            var origin = new Vector2(Pad + MathF.Floor((panel.X - doll.Size.X) / 2), Pad + MathF.Floor((panel.Y - doll.Size.Y) / 2));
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
                if (doll.Points[i] is { } point && VehicleDoll.Leader(origin + point, box, new(box.X + box.Width / 2, box.Y + ButtonHeight / 2)) is var (from, to))
                {
                    bind.Line(new UiWindowLine(from, to, s_leader) { Width = LeaderWidth, Anchor = VehicleWindowLayout.Area });
                    // The install point's mark: a square, as a line as long as it is wide.
                    bind.Line(new UiWindowLine(from - new Vector2(MarkSize / 2, 0), from + new Vector2(MarkSize / 2, 0), s_leader) { Width = MarkSize, Anchor = VehicleWindowLayout.Area });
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
        float header = Pad + VehicleDoll.Margin;
        bind.Place(VehicleWindowLayout.Back, Pad + VehicleDoll.Margin, header + (HeaderHeight - ButtonHeight) / 2, backWidth, ButtonHeight);
        b.Text[VehicleWindowLayout.Back] = back;
        b.Actions[VehicleWindowLayout.Back] = VehicleWindowLayout.Back;
        b.Disabled.Remove(VehicleWindowLayout.Back);
        // The name between the back button and as much room on the other side, so it stands in the middle.
        float side = VehicleDoll.Margin + backWidth + VehicleDoll.Gap, titleWidth = panel.X - 2 * side;
        if (titleWidth > 0)
        {
            bind.Place(VehicleWindowLayout.Title, Pad + side, header, titleWidth, HeaderHeight);
            b.Text[VehicleWindowLayout.Title] = Fit(bind, SlotName(d, slot).ToUpperInvariant(), titleWidth, VehicleWindowLayout.CaptionFont);
        }
        else
            bind.Hide(VehicleWindowLayout.Title);

        List<SlotDefinition> fittings = component is null ? [] : [.. v.Slots.Select(s => s.Slot).Where(s => s.Host == slot.Id).Take(VehicleWindowLayout.Fittings)];
        string[] names = [.. fittings.Select(f => SlotName(d, f).ToUpperInvariant())];
        var layout = OpenView(slot, fittings, [.. names.Select(n => bind.TextSize(n, VehicleWindowLayout.CaptionFont).X)], bind.ItemCell, panel);

        bool missing = component is null && slot.Required;
        bind.ItemSlot(new UiItemSlot(v.ComponentsKey, slot.Id, Snap(Pad + layout.Cells.X), Snap(Pad + layout.Cells.Y))
        {
            Anchor = VehicleWindowLayout.Area,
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
            bind.Place(caption, Pad + box.X, Pad + box.Y, box.Width, CaptionHeight);
            b.Text[caption] = names[f];
            bind.ItemSlot(new UiItemSlot(v.ComponentsKey, fittings[f].Id, Snap(Pad + box.X + (box.Width - fittings[f].Width * layout.Cell) / 2), Snap(Pad + box.Y + CaptionHeight))
            {
                Anchor = VehicleWindowLayout.Area,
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
    /// The right side from <paramref name="left"/>: the rows and the warning (its room kept with <paramref name="warns"/>).
    /// </summary>
    static void BindInfo(UiWindowBind bind, List<(string Name, string? Value)> rows, string? warning, bool warns, float left)
    {
        var b = bind.Bindings;
        float y = Pad, value = left + InfoWidth * ValueAt, valueWidth = InfoWidth * (1 - ValueAt);
        int row = 0, heading = 0;
        foreach (var (name, text) in rows)
        {
            if (text is null)
            {
                if (heading >= VehicleWindowLayout.Headings) continue;

                if (heading > 0) y += GroupGap;
                b.Text[VehicleWindowLayout.Heading(heading)] = name.ToUpperInvariant();
                bind.Place(VehicleWindowLayout.Heading(heading++), left, y, InfoWidth, HeadingHeight);
                y += HeadingHeight;
                continue;
            }

            if (row >= VehicleWindowLayout.Rows) continue;

            (b.Text[VehicleWindowLayout.Name(row)], b.Text[VehicleWindowLayout.Value(row)]) = (name, text);
            bind.Place(VehicleWindowLayout.Name(row), left, y, InfoWidth * ValueAt, RowHeight);
            bind.Place(VehicleWindowLayout.Value(row++), value, y, valueWidth, RowHeight);
            y += RowHeight;
        }

        for (; row < VehicleWindowLayout.Rows; row++)
        {
            bind.Hide(VehicleWindowLayout.Name(row));
            bind.Hide(VehicleWindowLayout.Value(row));
        }

        for (; heading < VehicleWindowLayout.Headings; heading++) bind.Hide(VehicleWindowLayout.Heading(heading));

        if (warning is null) bind.Hide(VehicleWindowLayout.Warning);
        else
        {
            b.Text[VehicleWindowLayout.Warning] = warning;
            bind.Place(VehicleWindowLayout.Warning, left, y, InfoWidth, WarningHeight);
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
    /// The height the rows take with their groups' headings (a row without a value) and the gaps between the groups.
    /// </summary>
    static float RowsHeight(List<(string Name, string? Value)> rows)
    {
        int headings = rows.Count(r => r.Value is null);
        return (rows.Count - headings) * RowHeight + headings * HeadingHeight + Math.Max(0, headings - 1) * GroupGap;
    }

    /// <summary>
    /// A group's heading and the gap over every group but the first (layout pixels).
    /// </summary>
    const float HeadingHeight = 28, GroupGap = 8;

    /// <summary>
    /// The vehicle's figures in groups, each under its heading (a row without a value): how it is now, what it carries, what
    /// drives it and, for one that makes or draws any, its electricity.
    /// </summary>
    static List<(string Name, string? Value)> Rows(VehicleSnapshot v, EngineRevs revs, UiWindowBind bind)
    {
        var d = v.Definition;
        string health = N(v.Health * d.Health), most = N(d.Health);
        int taken = v.Riders.Count(r => !r.IsNone);
        float chassis = d.Bare.Mass;
        bool walks = d.DriverSeat >= 0 && d.Seats[d.DriverSeat].Walks;
        (string, string?)[] electricity = [.. Electricity(v)];
        return
        [
            (Texts.Tr("Overview"), null),
            (Texts.Tr("Condition"), v.Destroyed ? Texts.Tr("Destroyed") : v.Broken ? Texts.Tr("{1} of {2}, broken", health, most) : Texts.Tr("{1} of {2}", health, most)),
            (Texts.Tr("Speed"), bind.SpeedText(MathF.Abs(v.Speed))),
            (Texts.Tr("RPM"), Rpm(v, revs)),
            (Texts.Tr("Capacity"), null),
            (Texts.Tr("Mass"), Texts.Tr("{1} kg", N(d.Mass + v.Load))),
            .. d.Bare.Slots.Count > 0 || v.Load > 0
                ? [("", Texts.Tr("chassis {1}, parts {2}, load {3}", N(chassis), N(d.Mass - chassis), N(v.Load)))]
                : Array.Empty<(string, string?)>(),
            (Texts.Tr("Seats"), Texts.Tr("{1} of {2} taken", taken, d.Seats.Count)),
            (Texts.Tr("Storage"), Storage(v)),
            (Texts.Tr("Drive"), null),
            (Texts.Tr("Power"), d.Power.Source != PowerSource.Engine ? d.Seats.Any(s => s.Walks) ? Power(v.Watts) : Texts.Tr("Pedalled")
                : d.Power.Watts > 0 ? Power(d.Power.Watts) : Texts.Tr("N/A")),
            (Texts.Tr("Top speed"), walks ? "-" : d.Operable ? bind.SpeedText(d.TopSpeed) : Texts.Tr("N/A")),
            .. !walks && d.Operable && TopSpeeds.Limits(d) is { } limits ? Limited(limits, bind) : [],
            .. electricity.Length > 0 ? [(Texts.Tr("Electricity"), null), .. electricity] : electricity,
        ];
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
