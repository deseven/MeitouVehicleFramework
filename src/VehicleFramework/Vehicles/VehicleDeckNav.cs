using System.Numerics;
using Meitou.Simulation.Navigation;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A parked deck in the navmesh (README.md "Parked deck"): a vehicle with a deck and a ramp whose ramp is fully lowered is a building anyone
/// walks onto, its shape the boxes of <see cref="Shape"/>: the body box and the ramp's plate walkable; the fence round the deck (but for the ramp's
/// gap) and the plate's sides, the other body boxes, the wheels and a skirt from the body down into the ground (nobody walks under it) obstacles.
/// </summary>
public static class VehicleDeckNav
{
    /// <summary>
    /// The fence's height above the deck (units; higher than a character steps), and the plate's thickness under its surface.
    /// </summary>
    internal const float FenceHeight = 12, PlateThickness = 2;
    /// <summary>
    /// Half the width of the rail along each side of the plate.
    /// </summary>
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
    /// The key of <paramref name="vehicle"/>'s shape in the navmesh's runtime shapes.
    /// </summary>
    public static string Key(VehicleId vehicle) => $"vehicle:{vehicle.Value}";

    /// <summary>
    /// Whether <paramref name="v"/> is parked with its deck open: it has a deck and a ramp, and the ramp is fully lowered and staying down. Not a wreck
    /// while it moves (thrown by its blast, sinking) or with its deck under the water.
    /// </summary>
    public static bool Open(VehicleSnapshot v) =>
        v.Definition is { Deck: { } deck, Ramp: not null } && v.RampDown && v.RampLowered >= 1
        && !(v.Destroyed && (!v.Held || v.Position.Y + deck.Height < Meitou.Data.World.WorldWater.Height));

    /// <summary>
    /// The navmesh shape of <paramref name="v"/>'s open deck where it stands now, or null when the deck is not open (<see cref="Open"/>).
    /// </summary>
    public static NavRuntimeShape? Shape(VehicleSnapshot v)
    {
        if (!Open(v)) return null;

        var d = v.Definition;
        var boxes = new List<NavBox> { Box(v, Vector3.Zero, d.Size / 2, walkable: true) };
        foreach (var b in PocketFloors(d))
            boxes.Add(Box(v, b.Centre, b.Size / 2, walkable: true));
        foreach (var b in d.Boxes.Concat(Skirt(d)).Concat(Fence(d)))
            boxes.Add(Box(v, b.Centre, b.Size / 2, walkable: false));
        Wheels(v, boxes);
        Plate(v, d.Ramp!, boxes);
        return new NavRuntimeShape(Key(v.Id), v.Position, boxes);
    }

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
    /// A box round each wheel where it is drawn now: its radius high and long, <see cref="WheelHalfWidth"/> of it wide each side.
    /// </summary>
    static void Wheels(VehicleSnapshot v, List<NavBox> boxes)
    {
        var wheels = v.Definition.Wheels;
        for (int i = 0; i < wheels.Count; i++)
        {
            var w = wheels[i];
            float drop = i < v.Wheels.Length ? v.Wheels[i].Drop : 0;
            boxes.Add(Box(v, w.Mount - new Vector3(0, drop, 0), new Vector3(w.Radius * WheelHalfWidth, w.Radius, w.Radius), walkable: false));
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

    /// <summary>
    /// A box of the vehicle's space (<paramref name="centre"/>, <paramref name="half"/> its half size) placed where the vehicle stands.
    /// </summary>
    static NavBox Box(VehicleSnapshot v, Vector3 centre, Vector3 half, bool walkable) => new(v.World(centre), v.Rotation, half, walkable);
}
