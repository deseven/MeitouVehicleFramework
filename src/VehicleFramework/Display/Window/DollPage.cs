using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;
using static VehicleFramework.Display.WindowWidgets;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicle window's Parts tab: the vehicle's picture from above with a block per slot of its own over it (<see cref="VehicleDoll"/> places
/// them): a button named after the slot and what is installed there under it, or "Not installed", in red where the vehicle can't move without it.
/// A slot's button opens its view in the doll's place: the slot as an item slot of the vehicle's components inventory at the game's own cell size
/// (smaller only when it does not fit), so a component is dragged in and out as in any inventory, with its component's own slots in a row at the
/// bottom, and a back button.
/// </summary>
sealed class DollPage
{
    /// <summary>
    /// A slot's block: its least width and the height of the slot's state under its button (layout pixels).
    /// </summary>
    const float BlockWidth = 140, StatusHeight = 22;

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
    /// A missing slot's frame and the tint over its cells, and a leader line's colour, its width and the side of the mark at
    /// its install point (layout pixels).
    /// </summary>
    static readonly Vector4 s_missingFrame = new(0.85f, 0.2f, 0.14f, 1), s_missingTint = new(0.85f, 0.2f, 0.14f, 0.3f), s_leader = new(0.894737f, 0.860072f, 0.811019f, 0.9f);
    const float LeaderWidth = 1.5f, MarkSize = 5;

    /// <summary>
    /// What a slot's button sends, before the slot's id.
    /// </summary>
    const string OpenAction = "open:";

    /// <summary>
    /// The id of the slot open (null: the doll).
    /// </summary>
    string? _open;

    /// <summary>
    /// Shows the doll again, whatever slot was open.
    /// </summary>
    internal void Close() => _open = null;

    /// <summary>
    /// Takes a widget's action; false when it is none of this page's.
    /// </summary>
    internal bool Act(string action)
    {
        if (action == VehicleWindowLayout.Back) _open = null;
        else if (action.StartsWith(OpenAction, StringComparison.Ordinal)) _open = action[OpenAction.Length..];
        else return false;

        return true;
    }

    /// <summary>
    /// The doll in <paramref name="room"/> (layout pixels), or the view of the slot open.
    /// </summary>
    internal void Bind(UiWindowBind bind, VehicleSnapshot v, Vector2 room)
    {
        var d = v.Definition;
        List<SlotView> own = [.. v.Slots.Where(s => s.Slot.Host is null)];
        string[] captions = [.. own.Select(s => VehicleTexts.SlotName(d, s.Slot).ToUpperInvariant())];
        // In the font they are drawn in. The other vehicles' names are still measured in the standard one, narrower in some languages: with blocks as
        // wide as these need, a few hulls with long ones would have their picture covered.
        string font = EnergyTab.Has(v) ? VehicleWindowLayout.CaptionFont : UiWindowBind.StandardFont;
        var doll = Doll(d, [.. own.Select(s => s.Slot)], Block(captions.Select(c => bind.TextSize(c, font).X)), room);
        bind.Place(VehicleWindowLayout.Doll, 0, 0, room.X, room.Y);
        int open = _open is null ? -1 : own.FindIndex(s => s.Slot.Id == _open);
        if (open < 0) _open = null;

        if (open >= 0) BindSlot(bind, v, own[open], room);
        else BindDoll(bind, v, own, doll, captions, room);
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
        return VehicleDoll.Arrange([.. slots.Select(s => new DollSlot(block, s.Point, s.Box))], VehiclePicture.Shape(d), area, room);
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
                    ["Alpha"] = VehiclePicture.Alpha,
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
                Button(bind, button, captions[i], OpenAction + slot.Id, box.X, box.Y, box.Width);
                bind.Place(status, box.X, box.Y + ButtonHeight, box.Width, StatusHeight);
                b.Text[status] = Fit(bind, component is not null ? VehicleTexts.Named(v.Definition, component) : Texts.Tr("Not installed"), box.Width);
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
        float backWidth = MathF.Max(BackWidth, ButtonWidth(bind, back));
        float header = VehicleDoll.Margin;
        Button(bind, VehicleWindowLayout.Back, back, VehicleWindowLayout.Back, VehicleDoll.Margin, header + (HeaderHeight - ButtonHeight) / 2, backWidth);
        // The name between the back button and as much room on the other side, so it stands in the middle.
        float side = VehicleDoll.Margin + backWidth + VehicleDoll.Gap, titleWidth = panel.X - 2 * side;
        if (titleWidth > 0)
        {
            bind.Place(VehicleWindowLayout.Title, side, header, titleWidth, HeaderHeight);
            b.Text[VehicleWindowLayout.Title] = Fit(bind, VehicleTexts.SlotName(d, slot).ToUpperInvariant(), titleWidth, VehicleWindowLayout.CaptionFont);
        }
        else
            bind.Hide(VehicleWindowLayout.Title);

        List<SlotDefinition> fittings = component is null ? [] : [.. v.Slots.Select(s => s.Slot).Where(s => s.Host == slot.Id).Take(VehicleWindowLayout.Fittings)];
        string[] names = [.. fittings.Select(f => VehicleTexts.SlotName(d, f).ToUpperInvariant())];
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
}
