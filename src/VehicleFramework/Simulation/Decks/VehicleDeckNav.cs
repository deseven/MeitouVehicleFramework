using System.Numerics;
using Meitou.Simulation.Navigation;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A parked deck in the navmesh: a vehicle with a deck and ramps, one of them fully lowered, is a building anyone
/// walks onto, its shape the boxes of <see cref="Shape"/>: the body box, its levels' slabs and the lowered ramps' plates walkable; the fence round
/// the deck (but for those ramps' gaps), the levels' rails and the plates' sides, the other body boxes, the wheels and a skirt from the body down into the ground (nobody walks under it) obstacles.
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

    public static string Key(VehicleId vehicle) => $"vehicle:{vehicle.Value}";

    /// <summary>
    /// How finely a level's edge is read for a drop to rail (units at most), and how far off its edge the floor beside it is read.
    /// </summary>
    const float RailSample = 2, EdgeProbe = 0.01f;
    /// <summary>
    /// How much a sloped level's slab may rise in one of the steps the ragdolls see it as (units).
    /// </summary>
    const float SlabStep = 2;

    /// <summary>
    /// Whether <paramref name="v"/> is parked with its deck open: it has a deck and a ramp, and a ramp is fully lowered and staying down. Not a
    /// wreck while it moves (thrown by its blast, sinking) or with its deck under the water.
    /// </summary>
    public static bool Open(VehicleSnapshot v) =>
        v.Definition is { Deck: { } deck, Ramp: not null } && v.DeckOpen
        && !(v.Destroyed && (!v.Held || v.Position.Y + deck.Height < Meitou.Data.World.WorldWater.Height));

    /// <summary>
    /// The navmesh shape of <paramref name="v"/>'s open deck where it stands now, or null when the deck is not open (<see cref="Open"/>): the
    /// deck's gaps closed but for the ramps fully down, whose plates are walkable.
    /// </summary>
    public static NavRuntimeShape? Shape(VehicleSnapshot v)
    {
        if (!Open(v)) return null;

        var d = v.Definition;
        bool Gap(int ramp) => ramp < v.Ramps.Count && v.Ramps[ramp].Open;
        var boxes = new List<NavBox> { Box(v, Vector3.Zero, d.Size / 2, walkable: true) };
        foreach (var b in PocketFloors(d))
            boxes.Add(Box(v, b.Centre, b.Size / 2, walkable: true));
        foreach (var slab in LevelSlabs(d))
            boxes.Add(new NavBox(v.World(slab.Centre), v.Rotation * slab.Rotation, slab.Size / 2, Walkable: true));
        foreach (var b in d.Boxes.Concat(Skirt(d)).Concat(Fence(d, Gap)))
            boxes.Add(Box(v, b.Centre, b.Size / 2, walkable: false));
        Wheels(v, boxes);
        for (int i = 0; i < d.Ramps.Count && i < v.Ramps.Count; i++)
            if (v.Ramps[i].Open) Plate(v, d.Ramps[i], v.Ramps[i].Fit, boxes);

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
    /// Whether a ramp at a side is hinged on that side's edge of the deck (within the slack a back ramp's hinge has) with its width along the deck's
    /// length.
    /// </summary>
    internal static bool OnSideEdge(DeckDefinition deck, RampDefinition ramp)
    {
        const float slack = 4;
        var (min, max) = Outline(deck);
        float edge = ramp.Side == RampSide.Port ? max.X : min.X;
        return MathF.Abs(ramp.Hinge.X - edge) <= slack && ramp.Hinge.Z - ramp.Width / 2 >= min.Y - slack && ramp.Hinge.Z + ramp.Width / 2 <= max.Y + slack;
    }

    /// <summary>
    /// The least and greatest x and z of the deck's rectangle and its levels (the pockets stand out of its sides).
    /// </summary>
    internal static (Vector2 Min, Vector2 Max) Outline(DeckDefinition deck)
    {
        var (min, max) = (deck.Min, deck.Max);
        foreach (var l in deck.Levels) (min, max) = (Vector2.Min(min, l.Min), Vector2.Max(max, l.Max));
        return (min, max);
    }

    /// <summary>
    /// The fence of a vehicle with a deck between the deck's outline (<see cref="Outline"/>) and the body's sides, from the floor up
    /// <see cref="FenceHeight"/> (the vehicle's space): along both sides (open onto each pocket there), the bow and the stern, each cut at its
    /// ramps' gaps (<paramref name="gap"/>, by the ramp's index: whether its gap is left open; null: all of them), round each pocket's three other
    /// sides, and a rail along a level's edge where its floor stands more than the deck's <see cref="DeckDefinition.Step"/> over the floor beside
    /// it; none without a deck.
    /// </summary>
    internal static IEnumerable<BodyBox> Fence(VehicleDefinition d, Func<int, bool>? gap = null)
    {
        if (d.Deck is not { } deck) return [];

        var half = d.Size / 2;
        var (min, max) = Outline(deck);
        float y0 = deck.Height, y1 = deck.Height + FenceHeight;
        var walls = new List<(Vector3 Min, Vector3 Max)>();
        End(Gaps(d, gap, RampSide.Front), min.X, max.X, max.Y, half.Z, y0, y1, walls);
        End(Gaps(d, gap, RampSide.Back), min.X, max.X, -half.Z, min.Y, y0, y1, walls);
        Side(deck, -1, -half.X, min.X, half.Z, y0, y1, Gaps(d, gap, RampSide.Starboard), walls);
        Side(deck, 1, max.X, half.X, half.Z, y0, y1, Gaps(d, gap, RampSide.Port), walls);
        foreach (var pocket in deck.Pockets) PocketWalls(deck, pocket, y0, y1, walls);

        var kept = walls.Where(w => w.Max.X > w.Min.X && w.Max.Z > w.Min.Z);
        if (deck.Levels.Count > 0) kept = [.. kept.SelectMany(w => OverFloor(deck, w)), .. Rails(deck)];
        return [.. kept.Select(w => new BodyBox((w.Min + w.Max) / 2, w.Max - w.Min))];
    }

    /// <summary>
    /// The gaps of the ramps at <paramref name="side"/> (from and to across it: x at an end, z at a side), in order, those
    /// <paramref name="gap"/> leaves open.
    /// </summary>
    static List<(float From, float To)> Gaps(VehicleDefinition d, Func<int, bool>? gap, RampSide side)
    {
        var gaps = new List<(float, float)>();
        for (int i = 0; i < d.Ramps.Count; i++)
        {
            var r = d.Ramps[i];
            if (r.Side != side || gap is not null && !gap(i)) continue;

            float middle = side is RampSide.Port or RampSide.Starboard ? r.Hinge.Z : r.Hinge.X;
            gaps.Add((middle - r.Width / 2, middle + r.Width / 2));
        }

        return [.. gaps.OrderBy(g => g.Item1)];
    }

    /// <summary>
    /// The fence across an end, between <paramref name="z0"/> and <paramref name="z1"/> along, cut at its ramps' gaps (with none, in two at the
    /// middle).
    /// </summary>
    static void End(List<(float From, float To)> gaps, float x0, float x1, float z0, float z1, float y0, float y1, List<(Vector3, Vector3)> walls)
    {
        if (gaps.Count == 0) gaps.Add((0, 0));

        float from = x0;
        foreach (var (lo, hi) in gaps)
        {
            walls.Add((new(from, y0, z0), new(lo, y1, z1)));
            from = MathF.Max(from, hi);
        }

        walls.Add((new(from, y0, z0), new(x1, y1, z1)));
    }

    /// <summary>
    /// The fence along one side (<paramref name="side"/> -1 the -x side, 1 the +x side), between <paramref name="x0"/> and <paramref name="x1"/> across, from
    /// -<paramref name="halfZ"/> to <paramref name="halfZ"/> along, cut where a pocket opens onto that side and at its ramps' gaps.
    /// </summary>
    static void Side(DeckDefinition deck, int side, float x0, float x1, float halfZ, float y0, float y1, List<(float From, float To)> gaps,
        List<(Vector3, Vector3)> walls)
    {
        var cuts = deck.Pockets.Where(p => deck.SideOf(p) == side).Select(p => (p.Min.Y, p.Max.Y)).Concat(gaps).OrderBy(c => c.Item1);
        float from = -halfZ;
        foreach (var (lo, hi) in cuts)
        {
            walls.Add((new(x0, y0, from), new(x1, y1, lo)));
            from = MathF.Max(from, hi);
        }

        walls.Add((new(x0, y0, from), new(x1, y1, halfZ)));
    }

    /// <summary>
    /// A fence piece of a deck with levels raised to the floor along it: cut where a level begins or ends along its length, each piece from the
    /// lowest floor along it up <see cref="FenceHeight"/> over the highest (read on the deck's side of it).
    /// </summary>
    static IEnumerable<(Vector3 Min, Vector3 Max)> OverFloor(DeckDefinition deck, (Vector3 Min, Vector3 Max) wall)
    {
        var (min, max) = Outline(deck);
        // A piece along z (a side) is longer that way than across.
        bool alongZ = wall.Max.Z - wall.Min.Z > wall.Max.X - wall.Min.X;
        float lo = alongZ ? wall.Min.Z : wall.Min.X, hi = alongZ ? wall.Max.Z : wall.Max.X;
        var cuts = deck.Levels.SelectMany(l => alongZ ? new[] { l.Min.Y, l.Max.Y } : [l.Min.X, l.Max.X])
            .Where(c => c > lo && c < hi).Append(lo).Append(hi).Distinct().Order().ToList();
        for (int k = 0; k + 1 < cuts.Count; k++)
        {
            float a = cuts[k], b = cuts[k + 1];
            float floorLo = float.MaxValue, floorHi = float.MinValue;
            foreach (float t in (ReadOnlySpan<float>)[a, (a + b) / 2, b])
            {
                // Read just inside the outline, beside the piece.
                var at = alongZ
                    ? new Vector2(Math.Clamp((wall.Min.X + wall.Max.X) / 2, min.X + EdgeProbe, max.X - EdgeProbe), Math.Clamp(t, min.Y + EdgeProbe, max.Y - EdgeProbe))
                    : new Vector2(Math.Clamp(t, min.X + EdgeProbe, max.X - EdgeProbe), Math.Clamp((wall.Min.Z + wall.Max.Z) / 2, min.Y + EdgeProbe, max.Y - EdgeProbe));
                float floor = deck.FloorOr(at);
                (floorLo, floorHi) = (MathF.Min(floorLo, floor), MathF.Max(floorHi, floor));
            }

            yield return alongZ
                ? (new(wall.Min.X, floorLo, a), new(wall.Max.X, floorHi + FenceHeight, b))
                : (new(a, floorLo, wall.Min.Z), new(b, floorHi + FenceHeight, wall.Max.Z));
        }
    }

    /// <summary>
    /// The rails along the levels' edges: where a level's floor and the floor beside its edge differ by more than the deck's step, a rail
    /// <see cref="FenceHeight"/> over the higher one, on its side of the edge (a level's neighbour that is a level of its own railing itself),
    /// from the lower floor up. None along the deck's outline (the fence is there).
    /// </summary>
    static IEnumerable<(Vector3 Min, Vector3 Max)> Rails(DeckDefinition deck)
    {
        foreach (var level in deck.Levels)
        {
            // Each edge: where it lies, whether it runs along x, and which way is out of the level.
            foreach (var (fixedAt, alongX, outward) in new[]
            {
                (level.Min.Y, true, -1f), (level.Max.Y, true, 1f), (level.Min.X, false, -1f), (level.Max.X, false, 1f),
            })
            {
                foreach (var rail in EdgeRails(deck, level, fixedAt, alongX, outward)) yield return rail;
            }
        }
    }

    /// <summary>
    /// The rails along one edge of <paramref name="level"/> (<see cref="Rails"/>): read every <see cref="RailSample"/> along it, a rail for each
    /// run of drops.
    /// </summary>
    static IEnumerable<(Vector3 Min, Vector3 Max)> EdgeRails(DeckDefinition deck, DeckLevel level, float fixedAt, bool alongX, float outward)
    {
        float from = alongX ? level.Min.X : level.Min.Y, to = alongX ? level.Max.X : level.Max.Y;
        int samples = Math.Max(1, (int)MathF.Ceiling((to - from) / RailSample));
        float step = (to - from) / samples;
        Vector2 At(float t, float off) => alongX ? new Vector2(t, fixedAt + off) : new Vector2(fixedAt + off, t);

        int start = -1;
        bool inside = false;
        float low = float.MaxValue, high = float.MinValue;
        for (int k = 0; k <= samples; k++)
        {
            bool drop = false;
            float t = from + (k + 0.5f) * step;
            if (k < samples && deck.FloorAt(At(t, -outward * EdgeProbe)) is { } own && deck.FloorAt(At(t, outward * EdgeProbe)) is { } beside
                && MathF.Abs(own - beside) > deck.Step)
            {
                bool besideLevel = deck.Levels.Any(l => l != level && l.Contains(At(t, outward * EdgeProbe)));
                // The higher side rails; a higher neighbour that is a level rails its own edge.
                if (own > beside || !besideLevel)
                {
                    drop = true;
                    if (start < 0) (inside, low, high) = (own > beside, float.MaxValue, float.MinValue);
                    if (start < 0) start = k;
                    (low, high) = (MathF.Min(low, MathF.Min(own, beside)), MathF.Max(high, MathF.Max(own, beside)));
                }
            }

            if (drop || start < 0) continue;

            float a = from + start * step, b = from + k * step;
            float side = inside ? -outward : outward;
            float c0 = fixedAt, c1 = fixedAt + side * 2 * RailHalfWidth;
            (c0, c1) = (MathF.Min(c0, c1), MathF.Max(c0, c1));
            yield return alongX ? (new(a, low, c0), new(b, high + FenceHeight, c1)) : (new(c0, low, a), new(c1, high + FenceHeight, b));
            start = -1;
        }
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
    /// The levels' slabs (<see cref="DeckDefinition.Levels"/>): a box under each level's floor, its top the floor (turned about x along a slope),
    /// reaching <see cref="PocketFloor"/> under the deck's height at its lowest: solid for the physics and walkable in the navmesh.
    /// </summary>
    internal static IEnumerable<(Vector3 Centre, Vector3 Size, Quaternion Rotation)> LevelSlabs(VehicleDefinition d)
    {
        if (d.Deck is not { } deck) yield break;

        foreach (var l in deck.Levels)
        {
            float length = l.Max.Y - l.Min.Y, rise = l.Fore - l.Aft;
            float thickness = MathF.Max(l.Aft, l.Fore) - deck.Height + PocketFloor;
            var turn = rise == 0 ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.UnitX, -l.Slope);
            var top = new Vector3((l.Min.X + l.Max.X) / 2, (l.Aft + l.Fore) / 2, (l.Min.Y + l.Max.Y) / 2);
            var centre = top - Vector3.Transform(new Vector3(0, thickness / 2, 0), turn);
            yield return (centre, new Vector3(l.Max.X - l.Min.X, thickness, MathF.Sqrt(length * length + rise * rise)), turn);
        }
    }

    /// <summary>
    /// The levels' slabs as boxes along the vehicle's axes (the ragdolls' obstacles take no turned parts): a flat level's slab as it is, a sloped
    /// one as steps of <see cref="SlabStep"/> at most, each up to its middle's floor.
    /// </summary>
    internal static IEnumerable<BodyBox> LevelSteps(VehicleDefinition d)
    {
        if (d.Deck is not { } deck) yield break;

        foreach (var l in deck.Levels)
        {
            int steps = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(l.Fore - l.Aft) / SlabStep));
            float length = (l.Max.Y - l.Min.Y) / steps;
            for (int k = 0; k < steps; k++)
            {
                float z0 = l.Min.Y + k * length, top = l.HeightAt(z0 + length / 2);
                var min = new Vector3(l.Min.X, deck.Height - PocketFloor, z0);
                var max = new Vector3(l.Max.X, top, z0 + length);
                yield return new BodyBox((min + max) / 2, max - min);
            }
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
    /// A lowered plate as a slab under its surface, from the hinge to its free edge at its fitted length (<paramref name="fit"/>), with a rail
    /// along each side (nobody steps off its sides into the air: the mesh over the plate reached past them).
    /// </summary>
    static void Plate(VehicleSnapshot v, RampDefinition ramp, float fit, List<NavBox> boxes)
    {
        var (origin, turn, length) = ramp.Plate(1, fit);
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
