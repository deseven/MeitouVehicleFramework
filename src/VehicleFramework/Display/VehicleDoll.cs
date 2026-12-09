using System.Numerics;

namespace VehicleFramework.Display;

/// <summary>
/// A slot's box to lay out: its size (layout pixels), the slot's install point on the picture and where the box's middle stands
/// (both 0 to 1 from the picture's left and top, or beyond; null: not given), as the mod's definition has them
/// (<see cref="Vehicles.SlotDefinition.Point"/>, <see cref="Vehicles.SlotDefinition.Box"/>).
/// </summary>
readonly record struct DollSlot(Vector2 Size, Vector2? Point, Vector2? Box = null)
{
    /// <summary>
    /// Where the box's middle goes: its own place, else the install point (null: neither, it goes into the row).
    /// </summary>
    internal Vector2? Middle => Box ?? Point;
}

/// <summary>
/// A rectangle of the doll, in layout pixels from its top-left corner.
/// </summary>
readonly record struct DollBox(float X, float Y, float Width, float Height)
{
    internal float Right => X + Width;
    internal float Bottom => Y + Height;

    /// <summary>
    /// Whether it and <paramref name="other"/> come nearer than <paramref name="gap"/>.
    /// </summary>
    internal bool Near(DollBox other, float gap) =>
        X < other.Right + gap && other.X < Right + gap && Y < other.Bottom + gap && other.Y < Bottom + gap;

    internal bool Holds(Vector2 point) => point.X >= X && point.X <= Right && point.Y >= Y && point.Y <= Bottom;
}

/// <summary>
/// A vehicle's doll laid out: its size, the picture's place (null: none shown), each slot's box and each slot's install point
/// (null: it has none, or the picture is not shown), in the slots' order.
/// </summary>
sealed record DollLayout(Vector2 Size, DollBox? Picture, IReadOnlyList<DollBox> Slots, IReadOnlyList<Vector2?> Points);

/// <summary>
/// Where the vehicle window draws a vehicle's picture and its slots' boxes (<see cref="VehicleWindow"/>): where the definition
/// says, and nothing more clever.
/// <list type="number">
/// <item>The picture is fitted into the area asked for, no larger than the room.</item>
/// <item>A box's middle stands at its own place (<see cref="DollSlot.Box"/>), else on its install point; either may lie beside
/// the picture, and the doll grows to hold it.</item>
/// <item>A box with neither goes into rows under the picture, in the slots' order.</item>
/// <item>The safety net: no two boxes come nearer than <see cref="Gap"/> and all of it stays within the room. Boxes that meet
/// are moved apart, each pair by half of what they overlap along the direction they overlap the least (of two with the same
/// middle the earlier slot goes left or up), and a box that reaches out of the room is moved back in. Boxes that stand clear
/// inside the room are never moved.</item>
/// <item>When that can't be done (boxes too large for the room together), and for a vehicle without a picture, all the boxes
/// are set out in rows in their order, the picture left out.</item>
/// </list>
/// </summary>
static class VehicleDoll
{
    /// <summary>
    /// The least distance between two boxes, and the margin round the doll (layout pixels).
    /// </summary>
    internal const float Gap = 6, Margin = 10;

    /// <summary>
    /// How wide the rows are at least (layout pixels), how much wider each try is when they are too high, and how often the boxes
    /// are moved apart before the rows take over.
    /// </summary>
    const float RowsWidth = 300, Growth = 1.06f;
    const int Pushes = 200;

    /// <summary>
    /// Lays out <paramref name="slots"/> over a picture of the proportion <paramref name="picture"/> gives (its width and height in
    /// any unit; null: no picture), fitted into <paramref name="area"/>, within <paramref name="room"/>. Null with neither slots nor
    /// a picture.
    /// </summary>
    internal static DollLayout? Arrange(IReadOnlyList<DollSlot> slots, Vector2? picture, Vector2 area, Vector2 room)
    {
        if (picture is not { X: > 0, Y: > 0 } shape) return slots.Count == 0 ? null : Rows(slots, room);

        var inner = room - new Vector2(2 * Margin);
        static bool Placed(DollSlot s) => s.Middle is not null;
        DollSlot[] loose = [.. slots.Where(s => !Placed(s))];
        var image = Image(shape, Vector2.Min(area, inner));
        var rows = loose.Length == 0 ? default : Shelves(loose, MathF.Min(MathF.Max(image.Width, RowsWidth), inner.X));
        float under = loose.Length == 0 ? 0 : 2 * Gap + rows.Size.Y;
        // What the rows under the picture leave of the room.
        var free = inner - new Vector2(0, under);
        if (rows.Size.X > inner.X || free.Y <= 0) return Rows(slots, room);
        if (image.Height > free.Y) image = Image(shape, Vector2.Min(area, free));

        DollBox[] placed = [.. slots.Where(Placed).Select(s => Centred(s.Size, s.Middle!.Value * new Vector2(image.Width, image.Height)))];
        if (!Part(placed, Within(Bounds(placed, image), image, free))) return Rows(slots, room);

        var bounds = Bounds(placed, image);
        var size = new Vector2(MathF.Max(bounds.Width, rows.Size.X), bounds.Height + under);

        // The picture's block and the rows under it, each in the middle of the doll's width.
        var shift = new Vector2(Margin - bounds.X + (size.X - bounds.Width) / 2, Margin - bounds.Y);
        var row = new Vector2(Margin + (size.X - rows.Size.X) / 2, Margin + bounds.Height + 2 * Gap);
        var boxes = new DollBox[slots.Count];
        var points = new Vector2?[slots.Count];
        for (int i = 0, p = 0, l = 0; i < slots.Count; i++)
        {
            boxes[i] = Placed(slots[i]) ? Moved(placed[p++], shift) : Moved(rows.Boxes[l++], row);
            if (slots[i].Point is { } point) points[i] = point * new Vector2(image.Width, image.Height) + shift;
        }

        return new(size + new Vector2(2 * Margin), Moved(image, shift), boxes, points);
    }

    /// <summary>
    /// The leader line of a box that does not stand over its slot's install point <paramref name="point"/>: from the point toward
    /// <paramref name="aim"/>, a place inside the box, up to where it meets the box's edge, so it looks drawn from there. Null when
    /// the box covers the point.
    /// </summary>
    internal static (Vector2 From, Vector2 To)? Leader(Vector2 point, DollBox box, Vector2 aim)
    {
        if (box.Holds(point)) return null;

        // Where the way to the aim enters the box: the latest of its entries across each pair of edges.
        var way = aim - point;
        float enter = 0;
        if (way.X != 0) enter = MathF.Max(enter, ((way.X > 0 ? box.X : box.Right) - point.X) / way.X);
        if (way.Y != 0) enter = MathF.Max(enter, ((way.Y > 0 ? box.Y : box.Bottom) - point.Y) / way.Y);

        return (point, point + way * Math.Clamp(enter, 0, 1));
    }

    static DollBox Moved(DollBox b, Vector2 by) => b with { X = b.X + by.X, Y = b.Y + by.Y };

    /// <summary>
    /// The picture's rectangle as large as fits <paramref name="area"/>, at the origin.
    /// </summary>
    static DollBox Image(Vector2 shape, Vector2 area)
    {
        float scale = MathF.Max(MathF.Min(area.X / shape.X, area.Y / shape.Y), 0);
        return new(0, 0, shape.X * scale, shape.Y * scale);
    }

    static DollBox Centred(Vector2 size, Vector2 middle) => new(middle.X - size.X / 2, middle.Y - size.Y / 2, size.X, size.Y);

    static bool Meet(DollBox[] boxes)
    {
        for (int a = 0; a < boxes.Length; a++)
            for (int b = a + 1; b < boxes.Length; b++)
                if (boxes[a].Near(boxes[b], Gap)) return true;

        return false;
    }

    static DollBox Bounds(DollBox[] boxes, DollBox image)
    {
        float left = image.X, top = image.Y, right = image.Right, bottom = image.Bottom;
        foreach (var b in boxes)
            (left, top, right, bottom) = (MathF.Min(left, b.X), MathF.Min(top, b.Y), MathF.Max(right, b.Right), MathF.Max(bottom, b.Bottom));

        return new(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// The room the boxes are held in: <paramref name="room"/> large, round the middle of what is laid out
    /// (<paramref name="bounds"/>), moved as far as it takes to hold the whole picture.
    /// </summary>
    static DollBox Within(DollBox bounds, DollBox image, Vector2 room)
    {
        // The picture fits the room, but for rounding.
        float x = Math.Clamp(bounds.X + bounds.Width / 2 - room.X / 2, MathF.Min(image.Right - room.X, image.X), image.X);
        float y = Math.Clamp(bounds.Y + bounds.Height / 2 - room.Y / 2, MathF.Min(image.Bottom - room.Y, image.Y), image.Y);
        return new(x, y, room.X, room.Y);
    }

    /// <summary>
    /// The safety net: moves the boxes that meet apart and those that reach out into <paramref name="within"/>, leaving the
    /// others where they are; false when they still meet or reach out after <see cref="Pushes"/> rounds.
    /// </summary>
    static bool Part(DollBox[] boxes, DollBox within)
    {
        for (int round = 0; round < Pushes; round++)
        {
            for (int a = 0; a < boxes.Length; a++)
                for (int b = a + 1; b < boxes.Length; b++)
                    if (boxes[a].Near(boxes[b], Gap)) Part(ref boxes[a], ref boxes[b]);

            bool inside = true;
            for (int i = 0; i < boxes.Length; i++)
            {
                var b = boxes[i];
                if (b.Width > within.Width || b.Height > within.Height) return false;

                var held = b with { X = Math.Clamp(b.X, within.X, within.Right - b.Width), Y = Math.Clamp(b.Y, within.Y, within.Bottom - b.Height) };
                inside &= held == b;
                boxes[i] = held;
            }

            if (inside && !Meet(boxes)) return true;
        }

        return false;
    }

    /// <summary>
    /// Moves two boxes that meet apart by half of what they overlap each, along the direction they overlap the least; with the
    /// same middle, the first goes left or up.
    /// </summary>
    static void Part(ref DollBox a, ref DollBox b)
    {
        float across = MathF.Min(a.Right, b.Right) - MathF.Max(a.X, b.X) + Gap, down = MathF.Min(a.Bottom, b.Bottom) - MathF.Max(a.Y, b.Y) + Gap;
        // A hair more than the overlap, so rounding leaves them apart.
        const float Clear = 0.01f;
        if (across <= down)
        {
            float half = (across + Clear) / 2 * (a.X + a.Width / 2 <= b.X + b.Width / 2 ? 1 : -1);
            (a, b) = (a with { X = a.X - half }, b with { X = b.X + half });
        }
        else
        {
            float half = (down + Clear) / 2 * (a.Y + a.Height / 2 <= b.Y + b.Height / 2 ? 1 : -1);
            (a, b) = (a with { Y = a.Y - half }, b with { Y = b.Y + half });
        }
    }

    /// <summary>
    /// The boxes in rows, in their order, without the picture: each row as wide as the room allows at most and as high as its
    /// tallest box. Boxes too many for the room make the doll larger than it.
    /// </summary>
    static DollLayout Rows(IReadOnlyList<DollSlot> slots, Vector2 room)
    {
        var inner = room - new Vector2(2 * Margin);
        float widest = slots.Max(s => s.Size.X);
        for (float width = MathF.Max(widest, MathF.Min(RowsWidth, inner.X)); ; width = MathF.Min(width * Growth, inner.X))
        {
            var (boxes, size) = Shelves(slots, width);
            if (size.Y <= inner.Y || width >= inner.X)
                return new(size + new Vector2(2 * Margin), null, [.. boxes.Select(b => Moved(b, new(Margin)))], new Vector2?[slots.Count]);
        }
    }

    /// <summary>
    /// The boxes set out left to right in rows no wider than <paramref name="width"/>, from the origin, and the size they take.
    /// </summary>
    static (DollBox[] Boxes, Vector2 Size) Shelves(IReadOnlyList<DollSlot> slots, float width)
    {
        var boxes = new DollBox[slots.Count];
        float x = 0, y = 0, row = 0, right = 0;
        for (int i = 0; i < slots.Count; i++)
        {
            var (w, h) = (slots[i].Size.X, slots[i].Size.Y);
            if (x > 0 && x + w > width) (x, y, row) = (0, y + row + Gap, 0);
            boxes[i] = new(x, y, w, h);
            (x, row, right) = (x + w + Gap, MathF.Max(row, h), MathF.Max(right, x + w));
        }

        return (boxes, new(right, y + row));
    }
}
