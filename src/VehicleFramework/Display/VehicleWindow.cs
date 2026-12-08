using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicle window, opened from a vehicle's context menu. On the left its doll: the vehicle's picture from above with its
/// slots over it (<see cref="VehicleDoll"/> places them), each an item slot of the vehicle's components inventory, so a
/// component is dragged in and out as in any inventory, and each in a box under its name; a required slot that is empty stands in a red frame. On the right what
/// its definition gives and how it is now (condition, mass, power, speeds, seats, storage; N/A where a missing component leaves
/// a figure without meaning), what it can't move without, and a line per slot with the component in it. The window is as large
/// as its vehicle needs: without slots and picture it is the right side alone. It closes when the vehicle is gone.
/// </summary>
sealed class VehicleWindow(ModContext mod, VehicleDisplay display, EngineRevs revs)
{
    /// <summary>
    /// A slot's cell as a share of the game's inventory cell: small, so the largest slots and a vehicle full of them fit.
    /// </summary>
    const float CellShare = 0.5f;

    /// <summary>
    /// A component's own slots' cell as a share of a slot's cell, and the space over their row in the component's box (layout pixels).
    /// </summary>
    const float FittedShare = 0.5f, FittedGap = 6;

    /// <summary>
    /// The right side's width, the height of its rows and of the warning, the gap over the slots' lines and the space round both
    /// sides (layout pixels).
    /// </summary>
    const float InfoWidth = 430, RowHeight = 30, WarningHeight = 52, LinesGap = 12, Pad = 12;

    /// <summary>
    /// Where a row's value starts, as a share of the right side's width.
    /// </summary>
    const float ValueAt = 0.36f;

    /// <summary>
    /// A slot's box: the space between its edge and what it holds, and its caption's height (layout pixels).
    /// </summary>
    const float BoxPad = 6, CaptionHeight = 20;

    /// <summary>
    /// The doll's largest size, what is left free of the screen round the window, and the widest a picture is drawn when its
    /// vehicle gives no size (it is then as high as the right side; layout pixels).
    /// </summary>
    static readonly Vector2 s_largestDoll = new(760, 860);
    const float ScreenMargin = 60, PictureWidth = 320;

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

    readonly MyGuiLayout _layout = VehicleWindowLayout.Build();

    /// <summary>
    /// The sizes of the pictures read so far by file (null: unreadable).
    /// </summary>
    static readonly Dictionary<string, Vector2?> s_pictures = new(StringComparer.Ordinal);

    /// <summary>
    /// The vehicle shown (none: closed).
    /// </summary>
    VehicleId _vehicle;

    internal bool Shown => mod.Interface.IsWindowOpen(VehicleWindowLayout.Screen);

    internal void Register() => mod.AddWindow(VehicleWindowLayout.Screen, _layout, Bind);

    /// <summary>
    /// Opens the window on vehicle <paramref name="vehicle"/>.
    /// </summary>
    internal void Open(VehicleId vehicle)
    {
        _vehicle = vehicle;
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
        var slots = v.Destroyed ? [] : v.Slots;

        var rows = Rows(v, revs, bind);
        string? warning = v.Destroyed ? null
            : !v.Operable ? Texts.Tr("{1} can't move without: {2}.", d.Text(d.Name), string.Join(", ", v.Missing.Select(s => SlotName(d, s))))
            : d.Powerless ? VehicleSystem.PowerlessText(d) : null;
        // A component's own slots are listed only when something is fitted there, but their lines' room is kept, so the window
        // does not jump when a fitting goes in or out; as is the warning's on a vehicle that may get one.
        List<SlotView> listed = [.. v.Slots.Where(s => s.Slot.Host is null || s.Component is not null)];
        int lines = Math.Min(listed.Count, VehicleWindowLayout.Lines), kept = Math.Min(v.Slots.Count, VehicleWindowLayout.Lines);
        bool warns = warning is not null || d.Bare.Slots.Any(s => s.Required);
        float infoHeight = rows.Count * RowHeight + (warns ? WarningHeight : 0) + (kept > 0 ? LinesGap + kept * RowHeight : 0);

        float cell = bind.ItemCell * CellShare;
        string[] captions = [.. slots.Where(s => s.Slot.Host is null).Select(s => SlotName(d, s.Slot).ToUpperInvariant())];
        var room = Vector2.Min(s_largestDoll, bind.ScreenSize / scale - frame - new Vector2(InfoWidth + ScreenMargin + 2 * Pad, ScreenMargin + 2 * Pad));
        var doll = Doll(d, [.. slots.Select(s => s.Slot)], [.. captions.Select(c => bind.TextSize(c, VehicleWindowLayout.CaptionFont).X)], cell, infoHeight, room);

        float dollWidth = doll is null ? 0 : doll.Size.X + Pad;
        var content = new Vector2(Pad + dollWidth + InfoWidth + Pad, MathF.Max(infoHeight, doll?.Size.Y ?? 0) + 2 * Pad);

        var size = (content + frame) * scale;
        b.TemplateScale = scale;
        // Toward the right, clear of where the game opens a character's inventory, which is what it is used with.
        b.WindowPosition = new(MathF.Floor(bind.ScreenSize.X - size.X - ScreenMargin / 2 * scale), MathF.Floor((bind.ScreenSize.Y - size.Y) / 3));
        b.Positions[VehicleWindowLayout.Root] = new(0, 0, size.X, size.Y);
        b.Text[VehicleWindowLayout.Root] = d.Text(d.Name).ToUpperInvariant();

        BindDoll(bind, v, doll, captions, cell, content.Y - 2 * Pad);
        BindInfo(bind, v, listed, rows, warning, warns, lines, Pad + dollWidth);
    }

    /// <summary>
    /// The doll of a vehicle of <paramref name="d"/> showing <paramref name="slots"/> (its own first), the captions of its own
    /// <paramref name="captions"/> wide, beside figures <paramref name="infoHeight"/> high: each of its own slots in a box that holds
    /// it under its caption, its component's own slots in a row of smaller cells under it (<see cref="Fitted"/>), as wide as the
    /// widest of them, and the picture as large as the definition asks, else as high as the figures. Its boxes are the vehicle's own
    /// slots', in their order.
    /// </summary>
    internal static DollLayout? Doll(VehicleDefinition d, IReadOnlyList<SlotDefinition> slots, IReadOnlyList<float> captions, float cell, float infoHeight, Vector2 room)
    {
        var area = d.PictureSize > 0 ? new Vector2(d.PictureSize) : new Vector2(PictureWidth, infoHeight - 2 * VehicleDoll.Margin);
        return VehicleDoll.Arrange([.. slots.Where(s => s.Host is null).Select((s, i) =>
        {
            var row = Fitted(slots, s.Id, cell).Size;
            float width = MathF.Max(MathF.Max(s.Width * cell, MathF.Ceiling(captions[i])), row.X);
            float height = s.Height * cell + CaptionHeight + (row.Y > 0 ? FittedGap + row.Y : 0);
            return new DollSlot(new(width + 2 * BoxPad, height + 2 * BoxPad), s.Point, s.Box);
        })], Shape(d), area, room);
    }

    /// <summary>
    /// The slots of <paramref name="slots"/> fitted to the component in slot <paramref name="host"/>, in a row of cells
    /// <see cref="FittedShare"/> of <paramref name="cell"/>, without boxes or captions: each with its place from the row's
    /// top-left, and the row's size (zero: none).
    /// </summary>
    internal static (List<(SlotDefinition Slot, Vector2 At)> Slots, Vector2 Size) Fitted(IReadOnlyList<SlotDefinition> slots, string host, float cell)
    {
        float small = cell * FittedShare, x = 0, height = 0;
        List<(SlotDefinition, Vector2)> row = [];
        foreach (var s in slots.Where(s => s.Host == host))
        {
            if (row.Count > 0) x += VehicleDoll.Gap;
            row.Add((s, new(x, 0)));
            (x, height) = (x + s.Width * small, MathF.Max(height, s.Height * small));
        }

        return (row, new(x, height));
    }

    /// <summary>
    /// The doll: its panel as high as the window's inside with the picture in its middle, and every slot of the vehicle's own in a
    /// box of its own under its name (<see cref="VehicleDoll"/> places them) with its component's own slots in a row under it, a leader line to each box that does not stand over its slot's
    /// install point. A required slot that is empty has its name and its frame in the warning's colour.
    /// </summary>
    void BindDoll(UiWindowBind bind, VehicleSnapshot v, DollLayout? doll, string[] captions, float cell, float height)
    {
        var b = bind.Bindings;
        float scale = bind.UiScale;
        // Whole screen pixels, so the cells and the boxes' edges are not blurred.
        float Snap(float at) => MathF.Round(at * scale) / scale;

        int boxes = 0;
        if (doll is null)
        {
            bind.Hide(VehicleWindowLayout.Doll);
            bind.Hide(VehicleWindowLayout.Picture);
        }
        else
        {
            var origin = new Vector2(Pad, Pad + MathF.Floor((height - doll.Size.Y) / 2));
            bind.Place(VehicleWindowLayout.Doll, Pad, Pad, doll.Size.X, height);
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

            IReadOnlyList<SlotDefinition> all = [.. v.Slots.Select(s => s.Slot)];
            // The vehicle's own slots come first, in the doll's order.
            for (int i = 0; i < doll.Slots.Count; i++)
            {
                var (slot, component) = v.Slots[i];
                var box = doll.Slots[i] with { X = Snap(origin.X + doll.Slots[i].X), Y = Snap(origin.Y + doll.Slots[i].Y) };
                bool missing = component is null && slot.Required;
                bind.ItemSlot(new UiItemSlot(v.ComponentsKey, slot.Id, Snap(box.X + (box.Width - slot.Width * cell) / 2), box.Y + BoxPad + CaptionHeight)
                {
                    Anchor = VehicleWindowLayout.Area,
                    Cell = cell,
                    Tint = missing ? s_missingTint : null,
                    Frame = missing ? s_missingFrame : null,
                });

                var (fitted, row) = Fitted(all, slot.Id, cell);
                var start = new Vector2(box.X + (box.Width - row.X) / 2, box.Y + BoxPad + CaptionHeight + slot.Height * cell + FittedGap);
                foreach (var (f, at) in fitted)
                    bind.ItemSlot(new UiItemSlot(v.ComponentsKey, f.Id, Snap(start.X + at.X), Snap(start.Y + at.Y))
                    {
                        Anchor = VehicleWindowLayout.Area,
                        Cell = cell * FittedShare,
                    });

                if (doll.Points[i] is { } point && VehicleDoll.Leader(origin + point, box) is var (from, to))
                {
                    bind.Line(new UiWindowLine(from, to, s_leader) { Width = LeaderWidth, Anchor = VehicleWindowLayout.Area });
                    // The install point's mark: a square, as a line as long as it is wide.
                    bind.Line(new UiWindowLine(from - new Vector2(MarkSize / 2, 0), from + new Vector2(MarkSize / 2, 0), s_leader) { Width = MarkSize, Anchor = VehicleWindowLayout.Area });
                }

                if (boxes >= VehicleWindowLayout.Boxes) continue;

                string panel = VehicleWindowLayout.Box(boxes), caption = VehicleWindowLayout.Caption(boxes++);
                bind.Place(panel, box.X, box.Y, box.Width, box.Height);
                bind.Place(caption, box.X, box.Y + BoxPad, box.Width, CaptionHeight);
                b.Text[caption] = captions[i];
                b.Properties[caption] = new Dictionary<string, string> { ["TextColour"] = missing ? VehicleWindowLayout.BadInk : VehicleWindowLayout.CaptionInk };
            }
        }

        for (; boxes < VehicleWindowLayout.Boxes; boxes++)
        {
            bind.Hide(VehicleWindowLayout.Box(boxes));
            bind.Hide(VehicleWindowLayout.Caption(boxes));
        }
    }

    /// <summary>
    /// The right side from <paramref name="left"/>: the rows, the warning (its room kept with <paramref name="warns"/>), and a line per
    /// slot of <paramref name="listed"/> with its component's name, or that it is empty, or missing when the vehicle does not work without it.
    /// </summary>
    static void BindInfo(UiWindowBind bind, VehicleSnapshot v, List<SlotView> listed, List<(string Name, string Value)> rows, string? warning, bool warns,
        int lines, float left)
    {
        var b = bind.Bindings;
        float y = Pad, value = left + InfoWidth * ValueAt, valueWidth = InfoWidth * (1 - ValueAt);
        for (int r = 0; r < VehicleWindowLayout.Rows; r++)
        {
            if (r >= rows.Count)
            {
                bind.Hide(VehicleWindowLayout.Name(r));
                bind.Hide(VehicleWindowLayout.Value(r));
                continue;
            }

            (b.Text[VehicleWindowLayout.Name(r)], b.Text[VehicleWindowLayout.Value(r)]) = rows[r];
            bind.Place(VehicleWindowLayout.Name(r), left, y, InfoWidth * ValueAt, RowHeight);
            bind.Place(VehicleWindowLayout.Value(r), value, y, valueWidth, RowHeight);
            y += RowHeight;
        }

        if (warning is null) bind.Hide(VehicleWindowLayout.Warning);
        else
        {
            b.Text[VehicleWindowLayout.Warning] = warning;
            bind.Place(VehicleWindowLayout.Warning, left, y, InfoWidth, WarningHeight);
        }

        if (warns) y += WarningHeight;

        y += LinesGap;
        for (int l = 0; l < VehicleWindowLayout.Lines; l++)
        {
            string label = VehicleWindowLayout.LineLabel(l), text = VehicleWindowLayout.LineValue(l);
            if (l >= lines)
            {
                bind.Hide(label);
                bind.Hide(text);
                continue;
            }

            var (slot, component) = listed[l];
            bool missing = component is null && slot.Required;
            b.Text[label] = SlotName(v.Definition, slot);
            b.Text[text] = component is not null ? Named(v.Definition, component) : missing ? Texts.Tr("Missing") : Texts.Tr("Empty");
            b.Properties[text] = new Dictionary<string, string>
            {
                ["TextColour"] = missing ? VehicleWindowLayout.BadInk : component is null ? VehicleWindowLayout.DimInk : VehicleWindowLayout.LightInk,
            };
            bind.Place(label, left, y, InfoWidth * ValueAt, RowHeight);
            bind.Place(text, value, y, valueWidth, RowHeight);
            y += RowHeight;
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

    static List<(string Name, string Value)> Rows(VehicleSnapshot v, EngineRevs revs, UiWindowBind bind)
    {
        var d = v.Definition;
        string health = N(v.Health * d.Health), most = N(d.Health);
        int taken = v.Riders.Count(r => !r.IsNone);
        float chassis = d.Bare.Mass;
        return
        [
            (Texts.Tr("Condition"), v.Destroyed ? Texts.Tr("Destroyed") : v.Broken ? Texts.Tr("{1} of {2}, broken", health, most) : Texts.Tr("{1} of {2}", health, most)),
            (Texts.Tr("Mass"), Texts.Tr("{1} kg", N(d.Mass + v.Load))),
            .. d.Bare.Slots.Count > 0 || v.Load > 0
                ? [("", Texts.Tr("chassis {1}, parts {2}, load {3}", N(chassis), N(d.Mass - chassis), N(v.Load)))]
                : Array.Empty<(string, string)>(),
            (Texts.Tr("Power"), d.Power.Source != PowerSource.Engine ? d.Seats.Any(s => s.Walks) ? Power(v.Watts) : Texts.Tr("Pedalled")
                : d.Power.Watts > 0 ? Power(d.Power.Watts) : Texts.Tr("N/A")),
            (Texts.Tr("Top speed"), d.DriverSeat >= 0 && d.Seats[d.DriverSeat].Walks ? "-" : d.Operable ? bind.SpeedText(d.TopSpeed) : Texts.Tr("N/A")),
            (Texts.Tr("Speed"), bind.SpeedText(MathF.Abs(v.Speed))),
            (Texts.Tr("RPM"), Rpm(v, revs)),
            (Texts.Tr("Seats"), Texts.Tr("{1} of {2} taken", taken, d.Seats.Count)),
            (Texts.Tr("Storage"), Storage(v)),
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

        return Texts.Tr("{1} x {2}, {3} items", grid.Width, grid.Height, v.Items);
    }

    static string SlotName(VehicleDefinition d, SlotDefinition slot) => slot.Name.Length > 0 ? d.Text(slot.Name) : slot.Id;

    /// <summary>
    /// A component's name: through its own translations, else (a vehicle's stock one) through the vehicle's.
    /// </summary>
    static string Named(VehicleDefinition d, ComponentDefinition component) =>
        component.Name.Length == 0 ? component.Id : component.Translate is null ? d.Text(component.Name) : component.Text(component.Name);

    VehicleSnapshot? Snapshot() => _vehicle.IsNone ? null : display.Shown?.Vehicles.FirstOrDefault(v => v.Id == _vehicle);

    static string N(float v) => MathF.Round(v).ToString("0", CultureInfo.InvariantCulture);
}
