using System.Numerics;
using Meitou.Simulation.Navigation;
using Trucks = VehicleFramework.Tests.Simulation.TestVehicles;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// An open deck's navmesh shape (<see cref="VehicleDeckNav.Shape"/>) for a deck of several levels, checked as geometry: the tests cannot build the
/// engine's navmesh, so these are the properties the engine's builder needs from it (each box walkable on its faces up to 60 degrees and removing
/// the floor inside it, an agent 18 high). Every level a floor nothing cuts but the fences standing on it, with its headroom; the stairs a slab
/// from foot to head at their slope, under an open stairwell; fences round the levels and the stairwell, rails along the stairs, the hull solid
/// under the lowest level. A deck of one level keeps its shape as before.
/// </summary>
public class DeckNavShapeTests
{
    static VehicleSnapshot Open(VehicleDefinition d) =>
        new(new VehicleId(1), d, Vector3.Zero, Quaternion.Identity, [], []) { RampDown = true, RampLowered = 1 };

    static readonly VehicleDefinition Truck = Trucks.HoldTruckDefinition;
    static readonly DeckDefinition Deck = Truck.Deck!;
    static readonly StairsShape Stairs = StairsShape.Of(Deck, Deck.Stairs[0])!.Value;
    static readonly IReadOnlyList<NavBox> Boxes = VehicleDeckNav.Shape(Open(Truck))!.Boxes;

    static Vector3 ToBox(NavBox b, Vector3 p) => Vector3.Transform(p - b.Centre, Quaternion.Conjugate(b.Rotation));

    static bool Contains(NavBox b, Vector3 p)
    {
        var local = ToBox(b, p);
        return MathF.Abs(local.X) < b.Half.X && MathF.Abs(local.Y) < b.Half.Y && MathF.Abs(local.Z) < b.Half.Z;
    }

    /// <summary>
    /// How far straight up from <paramref name="p"/> the ray enters <paramref name="b"/> (0 inside it), or null when it misses.
    /// </summary>
    static float? Up(NavBox b, Vector3 p)
    {
        var o = ToBox(b, p);
        var d = Vector3.Transform(Vector3.UnitY, Quaternion.Conjugate(b.Rotation));
        float near = 0, far = float.MaxValue;
        for (int axis = 0; axis < 3; axis++)
        {
            if (MathF.Abs(d[axis]) < 1e-6f)
            {
                if (MathF.Abs(o[axis]) >= b.Half[axis]) return null;
                continue;
            }

            float t0 = (-b.Half[axis] - o[axis]) / d[axis], t1 = (b.Half[axis] - o[axis]) / d[axis];
            (near, far) = (MathF.Max(near, MathF.Min(t0, t1)), MathF.Min(far, MathF.Max(t0, t1)));
            if (near >= far) return null;
        }

        return near;
    }

    static float Top(NavBox b) => Enumerable.Range(0, 8).Max(i => Corner(b, i).Y);
    static float Bottom(NavBox b) => Enumerable.Range(0, 8).Min(i => Corner(b, i).Y);

    static Vector3 Corner(NavBox b, int i) =>
        b.Centre + Vector3.Transform(new Vector3((i & 4) != 0 ? b.Half.X : -b.Half.X, (i & 2) != 0 ? b.Half.Y : -b.Half.Y, (i & 1) != 0 ? b.Half.Z : -b.Half.Z), b.Rotation);

    static bool Upright(NavBox b) => Quaternion.Dot(b.Rotation, Quaternion.Identity) is > 0.99999f or < -0.99999f;

    /// <summary>
    /// The points of each level's floor (every unit over its areas, off the edges of its pieces, at its height and a hair), off the stairs' cuts in it (the stairwell and the
    /// room under the stairs, <see cref="DeckCut"/>), with the level.
    /// </summary>
    static IEnumerable<(int Level, Vector3 At)> FloorPoints()
    {
        foreach (int level in Deck.Levels.Select(l => l.Number).Prepend(0))
        {
            float height = Deck.HeightOf(level)!.Value;
            var cuts = DeckCut.On(Deck, level);
            foreach (var a in Deck.AreasOf(level))
                for (float z = a.Min.Y + 0.3f; z < a.Max.Y; z += 1)
                    for (float x = a.Min.X + 0.3f; x < a.Max.X; x += 1)
                        if (!cuts.Any(c => c.Box.Grow(0.01f).Inside(x, z))) yield return (level, new Vector3(x, height + 0.01f, z));
        }
    }

    /// <summary>
    /// Whether an obstacle stands on the floor at <paramref name="p"/> (a fence: its bottom on the floor's height).
    /// </summary>
    static bool UnderFence(Vector3 p) => Boxes.Any(b => !b.Walkable && Contains(b, p) && MathF.Abs(Bottom(b) - (p.Y - 0.01f)) < 0.02f);

    [Fact]
    public void EveryLevelIsAFloorSlabNothingCutsButTheFencesStandingOnIt()
    {
        foreach (var (level, p) in FloorPoints())
        {
            Assert.True(Boxes.Any(b => b.Walkable && Upright(b) && MathF.Abs(Top(b) - (p.Y - 0.01f)) < 0.01f && Up(b, p with { Y = p.Y - 1 }) is not null),
                $"no floor under {p} on level {level}");
            foreach (var b in Boxes.Where(b => Contains(b, p)))
                Assert.True(!b.Walkable && MathF.Abs(Bottom(b) - (p.Y - 0.01f)) < 0.02f, $"{p} on level {level} is inside a box that cuts its floor");
        }

        Assert.All(Boxes.Where(b => b.Walkable && Upright(b) && b.Half.Y < 2), b => Assert.Equal(DeckDefinition.FloorThickness / 2, b.Half.Y, 0.001f));
    }

    [Fact]
    public void EveryFloorHasTheHeadroomOverIt()
    {
        foreach (var (level, p) in FloorPoints().Where(f => !UnderFence(f.At)))
        {
            float clear = Boxes.Select(b => Up(b, p)).Where(t => t is not null).Select(t => t!.Value).DefaultIfEmpty(float.MaxValue).Min();
            Assert.True(clear >= DeckDefinition.Headroom - 0.02f, $"only {clear} over {p} on level {level}");
        }
    }

    [Fact]
    public void TheStairsAreASlabFromFootToHeadAtTheirSlopeUnderAnOpenStairwell()
    {
        var slab = Assert.Single(Boxes, b => b.Walkable && !Upright(b) && Stairs.Footprint.Inside(b.Centre.X, b.Centre.Z));
        var top = Enumerable.Range(0, 8).Select(i => Corner(slab, i)).OrderByDescending(c => Vector3.Dot(c - slab.Centre, Vector3.Transform(Vector3.UnitY, slab.Rotation))).Take(4).ToList();
        Vector3 At(float along, float side, float height) => new(Stairs.At(along, side).X, height, Stairs.At(along, side).Y);
        foreach (var expected in new[] { At(0, -Stairs.Half, Stairs.Lower), At(0, Stairs.Half, Stairs.Lower), At(Stairs.Run, -Stairs.Half, Stairs.Upper), At(Stairs.Run, Stairs.Half, Stairs.Upper) })
            Assert.Contains(top, c => Vector3.Distance(c, expected) < 0.01f);

        // Its top face's slope: 45 degrees, under the navmesh's 60 for building faces.
        float slope = MathF.Acos(Vector3.Transform(Vector3.UnitY, slab.Rotation).Y) * 180 / MathF.PI;
        Assert.Equal(45, slope, 0.01f);

        // Over the slope nothing cuts it and the headroom is clear all the way (the stairwell is open over it), with the slope's own allowance: the
        // navmesh takes a cell's surface at its highest point, and with only the flat headroom the slope under the stairwell's edge was cut and the
        // stairs lost their foot (seen in the game: the lower level dropped from the navmesh).
        for (float along = 0.5f; along < Stairs.Run; along += 0.5f)
        {
            for (float side = -Stairs.Half + 0.5f; side < Stairs.Half; side += 1)
            {
                var p = At(along, side, Stairs.SurfaceAt(along) + 0.01f);
                Assert.DoesNotContain(Boxes, b => Contains(b, p));
                float clear = Boxes.Select(b => Up(b, p)).Where(t => t is not null).Select(t => t!.Value).DefaultIfEmpty(float.MaxValue).Min();
                Assert.True(clear >= Stairs.SlopeHeadroom - 0.02f, $"only {clear} over the stairs at {p}");
            }
        }
    }

    [Fact]
    public void FencesRunRoundTheHoldAndTheStairwellButTheHeadAndRailsAlongTheStairs()
    {
        static bool Fenced(Vector3 p) => Boxes.Any(b => !b.Walkable && Contains(b, p));
        float hold = Trucks.HoldHeight + 1, deck = Stairs.Upper + 1;
        var area = Deck.AreasOf(Trucks.Hold)[0];

        // Round the hold, just outside its outline.
        for (float z = area.Min.Y + 0.5f; z < area.Max.Y; z += 1)
        {
            Assert.True(Fenced(new Vector3(area.Min.X - 0.75f, hold, z)));
            Assert.True(Fenced(new Vector3(area.Max.X + 0.75f, hold, z)));
        }
        for (float x = area.Min.X + 0.5f; x < area.Max.X; x += 1)
        {
            Assert.True(Fenced(new Vector3(x, hold, area.Min.Y - 0.75f)));
            Assert.True(Fenced(new Vector3(x, hold, area.Max.Y + 0.75f)));
        }

        // Round the stairwell on the deck beside it: both sides and its far end.
        Vector3 At(float along, float side, float height) => new(Stairs.At(along, side).X, height, Stairs.At(along, side).Y);
        for (float along = Stairs.Opening + 0.5f; along < Stairs.Run; along += 1)
            foreach (float side in new[] { -1f, 1f })
                Assert.True(Fenced(At(along, side * (Stairs.Half + 0.75f), deck)), $"no fence beside the stairwell {along} along");
        for (float side = -Stairs.Half; side <= Stairs.Half; side += 1)
            Assert.True(Fenced(At(Stairs.Opening - 0.75f, side, deck)), "no fence at the stairwell's far end");

        // The head is open: off the stairs' top step onto the deck.
        for (float side = -Stairs.Half + 0.5f; side < Stairs.Half; side += 1)
        {
            Assert.False(Fenced(At(Stairs.Run - 1, side, deck)));
            Assert.False(Fenced(At(Stairs.Run + 1, side, deck)));
        }

        // A rail either side of the slope, all along it.
        for (float along = 0.5f; along < Stairs.Run; along += 1)
            foreach (float side in new[] { -1f, 1f })
                Assert.True(Fenced(At(along, side * (Stairs.Half + DeckDefinition.RailThickness / 2), Stairs.SurfaceAt(along) + 1)), $"no rail {along} along");
    }

    [Fact]
    public void TheHullIsSolidUnderTheLowestLevelAndTheGroundUnderTheTruckCut()
    {
        static bool Solid(Vector3 p) => Boxes.Any(b => !b.Walkable && Contains(b, p));

        Assert.True(Solid(new Vector3(0, Trucks.HoldHeight - DeckDefinition.FloorThickness - 0.5f, 0)));
        Assert.True(Solid(new Vector3(5, -Truck.Size.Y / 2 - 20, -10)));
        // Nothing solid inside the hull between the hold and the deck but the stairs and their rails.
        Assert.DoesNotContain(Boxes, b => Contains(b, new Vector3(-6, 0, 0)));
    }

    [Fact]
    public void ADeckOfOneLevelKeepsItsShapeAsBefore()
    {
        var d = Trucks.DeckTruckDefinition;
        var boxes = VehicleDeckNav.Shape(Open(d))!.Boxes;

        // The whole body box walkable first, then the pockets' floors; every other box an obstacle but the ramp's plate.
        Assert.Equal(new NavBox(Vector3.Zero, Quaternion.Identity, d.Size / 2, true), boxes[0]);
        Assert.Equal(2, boxes.Count(b => b.Walkable));
        Assert.Equal(1 + d.Boxes.Count + 1 + VehicleDeckNav.Fence(d).Count() + d.Wheels.Count + 1 + 2, boxes.Count);
    }
}
