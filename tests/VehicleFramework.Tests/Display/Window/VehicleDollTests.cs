using System.Numerics;
using VehicleFramework.Display;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The vehicle window's doll: boxes that stand clear are exactly where the definition puts them, and whatever places and sizes a
/// mod gives, they keep their size, stand clear of each other and stay inside the room.
/// </summary>
public class VehicleDollTests
{
    static readonly Vector2 s_room = new(760, 860), s_area = new(320, 400);

    static DollSlot Slot(float width, float height, Vector2? point, Vector2? box = null) => new(new Vector2(width, height), point, box);

    static Vector2 Middle(DollBox box) => new(box.X + box.Width / 2, box.Y + box.Height / 2);

    static Vector2 On(DollBox picture, Vector2 at) => new(picture.X + at.X * picture.Width, picture.Y + at.Y * picture.Height);

    static void AssertNear(Vector2 expected, Vector2 actual) => Assert.True(Vector2.Distance(expected, actual) < 0.01f, $"expected {expected}, got {actual}");

    static void AssertTidy(DollLayout layout, IReadOnlyList<DollSlot> slots, Vector2 room)
    {
        Assert.Equal(slots.Count, layout.Slots.Count);
        Assert.Equal(slots.Count, layout.Points.Count);
        Assert.True(layout.Size.X <= room.X + 0.01f && layout.Size.Y <= room.Y + 0.01f, $"the doll {layout.Size} is larger than the room {room}");
        if (layout.Picture is { } picture)
            Assert.True(picture.X >= 0 && picture.Y >= 0 && picture.Right <= layout.Size.X + 0.01f && picture.Bottom <= layout.Size.Y + 0.01f, $"the picture reaches out: {picture}");
        for (int a = 0; a < slots.Count; a++)
        {
            var box = layout.Slots[a];
            Assert.Equal(slots[a].Size.X, box.Width, 0.01f);
            Assert.Equal(slots[a].Size.Y, box.Height, 0.01f);
            Assert.True(box.X >= 0 && box.Y >= 0 && box.Right <= layout.Size.X + 0.01f && box.Bottom <= layout.Size.Y + 0.01f, $"box {a} reaches out: {box}");
            for (int b = a + 1; b < slots.Count; b++)
                Assert.False(box.Near(layout.Slots[b], VehicleDoll.Gap - 0.01f), $"boxes {a} and {b} meet: {box} {layout.Slots[b]}");
        }
    }

    [Fact]
    public void EverySlotHasABlockOfOneSizeWhateverIsInstalled()
    {
        var bare = Simulation.TestVehicles.CarDefinition;
        var tuned = bare.WithInstalled(new Dictionary<string, Vehicles.ComponentDefinition> { [Simulation.TestVehicles.EngineSlot] = Simulation.TestVehicles.TunedEngine });
        float width = DollPage.Block([10, 400]);

        var plain = DollPage.Doll(bare, bare.Bare.Slots, width, s_room)!;
        var fitted = DollPage.Doll(tuned, tuned.Bare.Slots, width, s_room)!;

        Assert.True(width > 400);
        Assert.Equal(bare.Bare.Slots.Count, plain.Slots.Count);
        Assert.Equal(plain.Slots, fitted.Slots);
        Assert.All(plain.Slots, box => Assert.Equal((width, plain.Slots[0].Height), (box.Width, box.Height)));
    }

    [Fact]
    public void AnOpenSlotTooLargeForItsViewIsMadeSmallerToFit()
    {
        const float cell = 25;
        var tuned = Simulation.TestVehicles.CarDefinition.WithInstalled(new Dictionary<string, Vehicles.ComponentDefinition> { [Simulation.TestVehicles.EngineSlot] = Simulation.TestVehicles.TunedEngine });
        var slot = tuned.AllSlots.Single(s => s.Id == Simulation.TestVehicles.EngineSlot);
        Vehicles.SlotDefinition[] fittings = [.. tuned.AllSlots.Where(s => s.Host == slot.Id)];
        // Room for the slot's cells at about half the game's cell.
        var view = new Vector2(slot.Width * cell / 2 + 2 * VehicleDoll.Margin, 400);

        var layout = DollPage.OpenView(slot, fittings, [.. fittings.Select(_ => 1f)], cell, view);

        Assert.True(layout.Cell < cell && layout.Cell >= cell / 4);
        Assert.True(layout.Cells.X >= VehicleDoll.Margin - 0.01f && layout.Cells.X + slot.Width * layout.Cell <= view.X - VehicleDoll.Margin + 0.01f);
        Assert.All(layout.Fittings, f => Assert.True(f.X >= -0.01f && f.Right <= view.X + 0.01f && f.Bottom <= view.Y + 0.01f));
    }

    [Fact]
    public void ABoxStandsWhereItIsPutOrOnItsInstallPointAndALeaderJoinsThemOnlyWhenApart()
    {
        DollSlot[] slots = [Slot(100, 120, new(0.5f, 0.3f), new(1.6f, 0.3f)), Slot(80, 60, new(0.5f, 0.7f), new(-0.5f, 0.9f)), Slot(50, 50, new(0.5f, 0.5f))];

        var layout = VehicleDoll.Arrange(slots, new Vector2(1, 2), s_area, s_room)!;

        AssertTidy(layout, slots, s_room);
        var picture = Assert.NotNull(layout.Picture);
        for (int i = 0; i < slots.Length; i++)
        {
            AssertNear(On(picture, slots[i].Box ?? slots[i].Point!.Value), Middle(layout.Slots[i]));
            AssertNear(On(picture, slots[i].Point!.Value), layout.Points[i]!.Value);
        }

        Assert.True(layout.Slots[0].X > picture.Right && layout.Slots[1].Right < picture.X);
        var aim = Middle(layout.Slots[0]) + new Vector2(0, -20);
        var (from, to) = Assert.NotNull(VehicleDoll.Leader(layout.Points[0]!.Value, layout.Slots[0], aim));
        AssertNear(layout.Points[0]!.Value, from);
        // Toward the aim, ending on the box's edge.
        Assert.Equal(layout.Slots[0].X, to.X, 0.01f);
        Assert.True(MathF.Abs((to.X - from.X) * (aim.Y - from.Y) - (to.Y - from.Y) * (aim.X - from.X)) < 0.1f, $"{to} is off the way from {from} to {aim}");
        Assert.Null(VehicleDoll.Leader(layout.Points[2]!.Value, layout.Slots[2], Middle(layout.Slots[2])));
    }

    /// <summary>
    /// The picture is given up, the boxes in rows, only where they can't be pushed apart on it.
    /// </summary>
    [Fact]
    public void BoxesThatMeetArePushedApartOnThePictureAndTheOthersStay()
    {
        DollSlot[] slots = [.. Enumerable.Repeat(Slot(62, 82, new(0.5f, 0.6f)), 4), Slot(40, 40, new(0.5f, 0.05f))];

        var layout = VehicleDoll.Arrange(slots, new Vector2(1, 2), s_area, s_room)!;

        AssertTidy(layout, slots, s_room);
        AssertNear(On(Assert.NotNull(layout.Picture), slots[^1].Point!.Value), Middle(layout.Slots[^1]));
    }

    [Fact]
    public void BoxesWithoutAPlaceAreSetOutInRowsUnderThePictureAndThePlacedOnesStayOnIt()
    {
        DollSlot[] slots = [Slot(75, 75, null), Slot(50, 50, new(0.5f, 0.8f)), Slot(40, 40, null), Slot(40, 40, null), Slot(150, 25, null)];

        var layout = VehicleDoll.Arrange(slots, new Vector2(53, 230), s_area, s_room)!;

        AssertTidy(layout, slots, s_room);
        var picture = Assert.NotNull(layout.Picture);
        AssertNear(On(picture, new(0.5f, 0.8f)), Middle(layout.Slots[1]));
        foreach (int loose in (int[])[0, 2, 3, 4])
        {
            Assert.True(layout.Slots[loose].Y >= picture.Bottom, $"box {loose} lies on the picture");
            Assert.Null(layout.Points[loose]);
        }

    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void WhateverAModGivesTheBoxesStayApartAndInside(int seed)
    {
        var random = new Random(seed);
        Vector2 Place() => new((float)random.NextDouble() * 3 - 1, (float)random.NextDouble() * 1.6f - 0.3f);
        int tidy = 0;
        for (int round = 0; round < 200; round++)
        {
            // Some share their place to the point.
            Vector2[] places = [.. Enumerable.Range(0, random.Next(1, 9)).Select(_ => Place())];
            DollSlot[] slots = [.. places.Select(_ => Slot(random.Next(25, 170), random.Next(45, 280),
                random.Next(4) == 0 ? null : places[random.Next(places.Length)], random.Next(3) == 0 ? places[random.Next(places.Length)] : null))];
            Vector2? picture = random.Next(5) == 0 ? null : new Vector2(random.Next(5, 150), random.Next(5, 500));
            var area = new Vector2(random.Next(100, 900), random.Next(100, 900));
            var room = new Vector2(random.Next(500, 900), random.Next(500, 900));

            var layout = VehicleDoll.Arrange(slots, picture, area, room)!;

            // Only boxes too many for the room, shown in rows, make the doll larger than it.
            if (layout.Picture is null && (layout.Size.X > room.X || layout.Size.Y > room.Y)) continue;

            AssertTidy(layout, slots, room);
            tidy++;
        }

        Assert.True(tidy > 150, $"only {tidy} of 200 layouts fitted their room");
    }
}
