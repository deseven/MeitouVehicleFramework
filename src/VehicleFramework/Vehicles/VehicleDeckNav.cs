using System.Numerics;
using Meitou.Simulation.Navigation;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A parked deck in the navmesh: a vehicle with a deck and a ramp whose ramp is fully lowered is a building anyone
/// walks onto, its shape the boxes of <see cref="Shape"/>: the body box and the ramp's plate walkable; the fence round the deck (but for the ramp's
/// gap) and the plate's sides, the other body boxes, the wheels and a skirt from the body down into the ground (nobody walks under it) obstacles.
/// A deck of several levels is instead a thin floor slab for each level (less its stairwells) and a tilted slab for each stairs, under the
/// navmesh's slope for building faces; fences round each level and its stairwells, rails along the stairs, and the hull solid under the lowest
/// level, so the engine's own pathing walks between the levels.
/// </summary>
public static class VehicleDeckNav
{
    /// <summary>
    /// The fence's height above the deck (units; higher than a character steps), and the plate's thickness under its surface.
    /// </summary>
    internal const float FenceHeight = 12, PlateThickness = 2;
    const float RailHalfWidth = 1;
    /// <summary>
    /// The thickness of a pocket's fence and of its floor slab (units).
    /// </summary>
    const float PocketWall = 1.5f, PocketFloor = 4;
    /// <summary>
    /// How far the skirt under the body reaches down (units; past the wheels' reach into the ground).
    /// </summary>
    const float SkirtDepth = 60;
    /// <summary>
    /// A wheel's obstacle box is this share of its radius wide on each side of its middle (engine choice: a tyre about as wide as its radius).
    /// </summary>
    const float WheelHalfWidth = 0.4f;
    /// <summary>
    /// The length of each upright step of a stairs' rail (units: the navmesh's cell).
    /// </summary>
    const float RailStep = 2;

    public static string Key(VehicleId vehicle) => $"vehicle:{vehicle.Value}";

    /// <summary>
    /// Whether <paramref name="v"/> is parked with its deck open: it has a deck and a ramp, and the ramp is fully lowered, staying down and reaching
    /// the ground (<see cref="VehicleRamps.DeckOpen(bool, float, bool)"/>). Not a wreck while it moves (thrown by its blast, sinking) or with its
    /// deck under the water.
    /// </summary>
    public static bool Open(VehicleSnapshot v) =>
        v.Definition is { Deck: { } deck, Ramp: not null } && VehicleRamps.DeckOpen(v.RampDown, v.RampLowered, v.RampShort)
        && !(v.Destroyed && (!v.Held || v.Position.Y + deck.Height < Meitou.Data.World.WorldWater.Height));

    /// <summary>
    /// The navmesh shape of <paramref name="v"/>'s open deck where it stands now, or null when the deck is not open (<see cref="Open"/>).
    /// </summary>
    public static NavRuntimeShape? Shape(VehicleSnapshot v)
    {
        if (!Open(v)) return null;

        var d = v.Definition;
        if (d.Deck is { Levels.Count: > 0 } levels) return new NavRuntimeShape(Key(v.Id), v.Position, LevelBoxes(v, levels));

        var boxes = new List<NavBox> { Box(v, Vector3.Zero, d.Size / 2, walkable: true) };
        foreach (var b in PocketFloors(d))
            boxes.Add(Box(v, b.Centre, b.Size / 2, walkable: true));
        foreach (var b in d.Boxes.Concat(Skirt(d)).Concat(Fence(d)))
            boxes.Add(Box(v, b.Centre, b.Size / 2, walkable: false));
        Wheels(v, boxes, float.MaxValue);
        Plate(v, d.Ramp!, boxes);
        return new NavRuntimeShape(Key(v.Id), v.Position, boxes);
    }

    /// <summary>
    /// The navmesh boxes of an open deck of several levels. Not the body box (a walkable box removes every floor inside it, the lower levels'
    /// too) but a floor slab per level and the stairs between them (<see cref="Floors"/>), with the hull under the lowest level (<see cref="Keel"/>),
    /// the main deck's fence, the other levels' fences and the stairwells' (<see cref="LevelFences"/>), the other body boxes, the wheels below the
    /// lowest level and the ramp's plate.
    /// </summary>
    static List<NavBox> LevelBoxes(VehicleSnapshot v, DeckDefinition deck)
    {
        var d = v.Definition;
        var boxes = new List<NavBox>();
        foreach (var (b, walkable) in Floors(d))
            boxes.Add(walkable is { } turn ? new NavBox(v.World(b.Centre), v.Rotation * turn, b.Size / 2, Walkable: true) : Box(v, b.Centre, b.Size / 2, true));
        foreach (var b in d.Boxes.Concat(Keel(d)).Concat(Fence(d)).Concat(LevelFences(deck)).Concat(Rails(deck)))
            boxes.Add(Box(v, b.Centre, b.Size / 2, walkable: false));
        Wheels(v, boxes, KeelTop(deck));
        Plate(v, d.Ramp!, boxes);
        return boxes;
    }

    /// <summary>
    /// The walkable floors of a deck of several levels (the vehicle's space): a slab <see cref="DeckDefinition.FloorThickness"/> thick under each
    /// level's areas (the main deck's rectangle and pockets, and the sill between it and the ramp's hinge) less each stairwell's opening over the
    /// stairs coming up to it, and each stairs as a slab as thick whose top runs from its foot to its head (with its turn; null for a level's). None
    /// for a deck of one level.
    /// </summary>
    internal static IEnumerable<(BodyBox Box, Quaternion? Turn)> Floors(VehicleDefinition d)
    {
        if (d.Deck is not { Levels.Count: > 0 } deck) yield break;

        const float T = DeckDefinition.FloorThickness;
        foreach (int level in deck.Levels.Select(l => l.Number).Prepend(0))
        {
            float height = deck.HeightOf(level)!.Value;
            var holes = deck.Stairs.Where(s => s.Upper == level).Select(s => StairsShape.Of(deck, s)!.Value.Hole).ToList();
            var areas = deck.AreasOf(level).Select(Rect.Of);
            if (level == 0 && Sill(d) is { } sill) areas = areas.Append(sill);
            foreach (var area in areas)
            {
                IEnumerable<Rect> pieces = [area];
                foreach (var hole in holes) pieces = pieces.SelectMany(p => p.Less(hole)).ToList();
                foreach (var p in pieces)
                    yield return (Slab(p, height - T, height), null);
            }
        }

        foreach (var stairs in deck.Stairs)
        {
            var shape = StairsShape.Of(deck, stairs)!.Value;
            var (centre, turn) = Along(shape, 0);
            yield return (new BodyBox(centre - Vector3.Transform(new Vector3(0, T / 2, 0), turn), new Vector3(2 * shape.Half, T, shape.Length)), turn);
        }
    }

    /// <summary>
    /// The rails either side of each stairs (the vehicle's space): <see cref="DeckDefinition.RailThickness"/> wide, all along the run in upright
    /// steps of <see cref="RailStep"/>, each from the slope at its lower end to <see cref="FenceHeight"/> over it at its upper end (a box tilted
    /// with the slope would reach past the stairs' ends, over the landings).
    /// </summary>
    internal static IEnumerable<BodyBox> Rails(DeckDefinition deck)
    {
        const float Rail = DeckDefinition.RailThickness;
        foreach (var stairs in deck.Stairs)
        {
            var shape = StairsShape.Of(deck, stairs)!.Value;
            int steps = (int)MathF.Ceiling(shape.Run / RailStep);
            for (int k = 0; k < steps; k++)
            {
                float from = shape.Run * k / steps, to = shape.Run * (k + 1) / steps;
                foreach (float side in new[] { -1f, 1f })
                {
                    float inner = side * shape.Half, outer = side * (shape.Half + Rail);
                    var (a, b) = (shape.At(from, inner), shape.At(to, outer));
                    yield return Slab(new Rect(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Max(a.X, b.X), MathF.Max(a.Y, b.Y)),
                        shape.SurfaceAt(from), shape.SurfaceAt(to) + FenceHeight);
                }
            }
        }
    }

    /// <summary>
    /// The middle of stairs' slope at <paramref name="side"/> off its middle line (the vehicle's space), and the turn that lays a box's z along
    /// the slope toward its head, its y square to it and its x across.
    /// </summary>
    static (Vector3 Centre, Quaternion Turn) Along(StairsShape shape, float side)
    {
        var middle = shape.At(shape.Run / 2, side);
        float yaw = MathF.Atan2(shape.Direction.X, shape.Direction.Y), pitch = MathF.Atan2(shape.Rise, shape.Run);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -pitch);
        return (new Vector3(middle.X, (shape.Lower + shape.Upper) / 2, middle.Y), turn);
    }

    /// <summary>
    /// The main deck's floor between its rectangle and the ramp's hinge, as wide as the ramp (none when the rectangle reaches the hinge).
    /// </summary>
    static Rect? Sill(VehicleDefinition d)
    {
        if (d is not { Deck: { } deck, Ramp: { } ramp }) return null;

        float x0 = ramp.Hinge.X - ramp.Width / 2, x1 = ramp.Hinge.X + ramp.Width / 2;
        var sill = ramp.AtFront ? new Rect(x0, deck.Max.Y, x1, d.Size.Z / 2) : new Rect(x0, -d.Size.Z / 2, x1, deck.Min.Y);
        return sill.Empty ? null : sill;
    }

    static BodyBox Slab(Rect r, float bottom, float top) =>
        new(new Vector3((r.X0 + r.X1) / 2, (bottom + top) / 2, (r.Z0 + r.Z1) / 2), new Vector3(r.X1 - r.X0, top - bottom, r.Z1 - r.Z0));

    /// <summary>
    /// The height of the underside of a deck's lowest floor (the vehicle's space): the hull under it is solid.
    /// </summary>
    static float KeelTop(DeckDefinition deck) => deck.Levels.Select(l => l.Height).Append(deck.Height).Min() - DeckDefinition.FloorThickness;

    /// <summary>
    /// The hull under the lowest level of a deck of several levels (none otherwise): the body's plan from the lowest floor's underside down to its
    /// bottom, and for a ground vehicle on down as the skirt (nobody walks inside it or under it).
    /// </summary>
    internal static IEnumerable<BodyBox> Keel(VehicleDefinition d)
    {
        if (d.Deck is not { Levels.Count: > 0 } deck) yield break;

        float top = KeelTop(deck), bottom = -d.Size.Y / 2 - (d.Medium == VehicleMedium.Ground ? SkirtDepth : 0);
        if (top > bottom) yield return new(new Vector3(0, (top + bottom) / 2, 0), d.Size with { Y = top - bottom });
    }

    /// <summary>
    /// The fences of a deck of several levels besides the main deck's own (<see cref="Fence"/>), <see cref="FenceHeight"/> high over their floor
    /// (the vehicle's space): round each other level, outside its areas' outline (<see cref="DeckDefinition.RailThickness"/> thick); and round each
    /// stairwell on the floor beside it, but at the stairs' head.
    /// </summary>
    internal static IEnumerable<BodyBox> LevelFences(DeckDefinition deck)
    {
        const float Rail = DeckDefinition.RailThickness;
        foreach (var level in deck.Levels)
            foreach (var r in Outline(level.Areas, Rail))
                yield return Slab(r, level.Height, level.Height + FenceHeight);

        foreach (var stairs in deck.Stairs)
        {
            var shape = StairsShape.Of(deck, stairs)!.Value;
            float y = shape.Upper, from = shape.Opening - Rail;
            // Its two sides (the railed span less the opening), then its far end.
            var sides = shape.Span(from, shape.Run, shape.Half + Rail).Less(shape.Span(from, shape.Run, shape.Half));
            foreach (var r in sides.Append(shape.Span(from, shape.Opening, shape.Half + Rail)))
                yield return Slab(r, y, y + FenceHeight);
        }
    }

    /// <summary>
    /// Strips <paramref name="thickness"/> wide just outside the outline of <paramref name="areas"/>: along every side of each area but where
    /// another area lies on (or within touching distance of) its other side.
    /// </summary>
    internal static IEnumerable<Rect> Outline(IReadOnlyList<DeckArea> areas, float thickness)
    {
        foreach (var a in areas)
        {
            var r = Rect.Of(a);
            // Each side as (along x?, fixed coordinate, outward sign, from, to).
            foreach (var (alongX, at, outward, from, to) in new (bool, float, float, float, float)[]
                         { (false, r.X0, -1, r.Z0, r.Z1), (false, r.X1, 1, r.Z0, r.Z1), (true, r.Z0, -1, r.X0, r.X1), (true, r.Z1, 1, r.X0, r.X1) })
            {
                var cuts = new SortedSet<float> { from, to };
                foreach (var o in areas)
                    foreach (float e in alongX ? new[] { o.Min.X, o.Max.X } : new[] { o.Min.Y, o.Max.Y })
                        if (e > from && e < to) cuts.Add(e);

                float probe = at + outward * DeckArea.Touch, edge = at + outward * thickness;
                float? start = null;
                float last = from;
                foreach (float c in cuts.Skip(1))
                {
                    float middle = (last + c) / 2;
                    bool covered = alongX ? Rect.Holds(areas, middle, probe) : Rect.Holds(areas, probe, middle);
                    if (!covered) start ??= last;
                    else if (start is { } s)
                    {
                        yield return Strip(alongX, at, edge, s, last);
                        start = null;
                    }

                    last = c;
                }

                if (start is { } open) yield return Strip(alongX, at, edge, open, to);
            }
        }
    }

    static Rect Strip(bool alongX, float at, float edge, float from, float to) =>
        alongX ? new(from, MathF.Min(at, edge), to, MathF.Max(at, edge)) : new(MathF.Min(at, edge), from, MathF.Max(at, edge), to);

    /// <summary>
    /// The skirt under the body of a ground vehicle with a deck (none otherwise): from its bottom <see cref="SkirtDepth"/> down (the vehicle's
    /// space; nobody walks or drives under it).
    /// </summary>
    internal static IEnumerable<BodyBox> Skirt(VehicleDefinition d)
    {
        if (d.Deck is null || d.Medium != VehicleMedium.Ground) yield break;

        yield return new(new Vector3(0, -d.Size.Y / 2 - SkirtDepth / 2, 0), d.Size with { Y = SkirtDepth });
    }

    /// <summary>
    /// The fence of a vehicle with a deck between the deck's rectangle and the body's sides, from the deck up <see cref="FenceHeight"/> (the
    /// vehicle's space): along both sides (open onto each pocket there), the bow and the stern, the end with the ramp either side of its gap, and
    /// round each pocket's three other sides; none without a deck.
    /// </summary>
    internal static IEnumerable<BodyBox> Fence(VehicleDefinition d)
    {
        if (d.Deck is not { } deck) return [];

        var half = d.Size / 2;
        float y0 = deck.Height, y1 = deck.Height + FenceHeight;
        RampDefinition? back = d.Ramp is { AtFront: false } ? d.Ramp : null, front = d.Ramp is { AtFront: true } ? d.Ramp : null;
        float backMin = back is null ? 0 : back.Hinge.X - back.Width / 2, backMax = back is null ? 0 : back.Hinge.X + back.Width / 2;
        float frontMin = front is null ? 0 : front.Hinge.X - front.Width / 2, frontMax = front is null ? 0 : front.Hinge.X + front.Width / 2;
        var walls = new List<(Vector3 Min, Vector3 Max)>
        {
            (new(deck.Min.X, y0, deck.Max.Y), new(frontMin, y1, half.Z)),
            (new(frontMax, y0, deck.Max.Y), new(deck.Max.X, y1, half.Z)),
            (new(deck.Min.X, y0, -half.Z), new(backMin, y1, deck.Min.Y)),
            (new(backMax, y0, -half.Z), new(deck.Max.X, y1, deck.Min.Y)),
        };
        Side(deck, -1, -half.X, deck.Min.X, half.Z, y0, y1, walls);
        Side(deck, 1, deck.Max.X, half.X, half.Z, y0, y1, walls);
        foreach (var pocket in deck.Pockets) PocketWalls(deck, pocket, y0, y1, walls);

        return [.. walls.Where(w => w.Max.X > w.Min.X && w.Max.Z > w.Min.Z).Select(w => new BodyBox((w.Min + w.Max) / 2, w.Max - w.Min))];
    }

    /// <summary>
    /// The fence along one side (<paramref name="side"/> -1 left, 1 right), between <paramref name="x0"/> and <paramref name="x1"/> across, from
    /// -<paramref name="halfZ"/> to <paramref name="halfZ"/> along, cut where a pocket opens onto that side.
    /// </summary>
    static void Side(DeckDefinition deck, int side, float x0, float x1, float halfZ, float y0, float y1, List<(Vector3, Vector3)> walls)
    {
        float from = -halfZ;
        foreach (var pocket in deck.Pockets.Where(p => deck.SideOf(p) == side).OrderBy(p => p.Min.Y))
        {
            walls.Add((new(x0, y0, from), new(x1, y1, pocket.Min.Y)));
            from = MathF.Max(from, pocket.Max.Y);
        }

        walls.Add((new(x0, y0, from), new(x1, y1, halfZ)));
    }

    /// <summary>
    /// The fence round a pocket's outer side and its two ends, <see cref="PocketWall"/> thick outside it (the ends from the deck's side out).
    /// </summary>
    static void PocketWalls(DeckDefinition deck, DeckArea pocket, float y0, float y1, List<(Vector3, Vector3)> walls)
    {
        int side = deck.SideOf(pocket);
        float inner = side < 0 ? pocket.Max.X : pocket.Min.X, outer = side < 0 ? pocket.Min.X : pocket.Max.X;
        float lo = MathF.Min(inner, outer + side * PocketWall), hi = MathF.Max(inner, outer + side * PocketWall);
        walls.Add((new(side < 0 ? outer - PocketWall : outer, y0, pocket.Min.Y), new(side < 0 ? outer : outer + PocketWall, y1, pocket.Max.Y)));
        walls.Add((new(lo, y0, pocket.Min.Y - PocketWall), new(hi, y1, pocket.Min.Y)));
        walls.Add((new(lo, y0, pocket.Max.Y), new(hi, y1, pocket.Max.Y + PocketWall)));
    }

    /// <summary>
    /// The pockets' floors (<see cref="DeckDefinition.Pockets"/>): a slab <see cref="PocketFloor"/> thick under each, its top the deck's height.
    /// </summary>
    internal static IEnumerable<BodyBox> PocketFloors(VehicleDefinition d)
    {
        if (d.Deck is not { } deck) yield break;

        foreach (var p in deck.Pockets)
        {
            var min = new Vector3(p.Min.X, deck.Height - PocketFloor, p.Min.Y);
            var max = new Vector3(p.Max.X, deck.Height, p.Max.Y);
            yield return new BodyBox((min + max) / 2, max - min);
        }
    }

    /// <summary>
    /// A box round each wheel where it is drawn now: its radius high and long, <see cref="WheelHalfWidth"/> of it wide each side; cut off at
    /// <paramref name="top"/> (the vehicle's space: a wheel inside the hull does not cut the lowest level's floor).
    /// </summary>
    static void Wheels(VehicleSnapshot v, List<NavBox> boxes, float top)
    {
        var wheels = v.Definition.Wheels;
        for (int i = 0; i < wheels.Count; i++)
        {
            var w = wheels[i];
            float drop = i < v.Wheels.Length ? v.Wheels[i].Drop : 0;
            var centre = w.Mount - new Vector3(0, drop, 0);
            var half = new Vector3(w.Radius * WheelHalfWidth, w.Radius, w.Radius);
            if (centre.Y + half.Y > top)
            {
                float bottom = centre.Y - half.Y;
                if (!(top > bottom)) continue;

                (centre.Y, half.Y) = ((bottom + top) / 2, (top - bottom) / 2);
            }

            boxes.Add(Box(v, centre, half, walkable: false));
        }
    }

    /// <summary>
    /// The lowered plate as a slab under its surface, from the hinge to its free edge at its fitted length, with a rail along each side (nobody
    /// steps off its sides into the air: the mesh over the plate reached past them).
    /// </summary>
    static void Plate(VehicleSnapshot v, RampDefinition ramp, List<NavBox> boxes)
    {
        var (origin, turn, length) = ramp.Plate(1, v.RampFit);
        var centre = origin + Vector3.Transform(new Vector3(0, -PlateThickness / 2, -length / 2), turn);
        boxes.Add(new NavBox(v.World(centre), v.Rotation * turn, new Vector3(ramp.Width / 2, PlateThickness / 2, length / 2), Walkable: true));

        var rail = new Vector3(RailHalfWidth, FenceHeight / 2, length / 2);
        foreach (float side in (ReadOnlySpan<float>)[-1, 1])
        {
            var middle = origin + Vector3.Transform(new Vector3(side * (ramp.Width / 2 + RailHalfWidth), FenceHeight / 2, -length / 2), turn);
            boxes.Add(new NavBox(v.World(middle), v.Rotation * turn, rail, Walkable: false));
        }
    }

    static NavBox Box(VehicleSnapshot v, Vector3 centre, Vector3 half, bool walkable) => new(v.World(centre), v.Rotation, half, walkable);
}
