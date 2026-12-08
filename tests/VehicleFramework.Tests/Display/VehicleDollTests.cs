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
    public void ABoxWithoutAPlaceOfItsOwnIsCentredOnItsInstallPoint()
    {
        DollSlot[] slots = [Slot(60, 80, new(0.5f, 0.2f)), Slot(60, 80, new(0.5f, 0.8f)), Slot(40, 50, new(0.15f, 0.5f))];

        var layout = VehicleDoll.Arrange(slots, new Vector2(24, 50), s_area, s_room)!;

        AssertTidy(layout, slots, s_room);
        var picture = Assert.NotNull(layout.Picture);
        for (int i = 0; i < slots.Length; i++)
        {
            AssertNear(On(picture, slots[i].Point!.Value), Middle(layout.Slots[i]));
            AssertNear(On(picture, slots[i].Point!.Value), layout.Points[i]!.Value);
            Assert.Null(VehicleDoll.Leader(layout.Points[i]!.Value, layout.Slots[i]));
        }
    }

    [Fact]
    public void AComponentsOwnSlotsStandInItsBoxInARowOfSmallerCells()
    {
        const float cell = 20;
        var bare = Simulation.TestVehicles.CarDefinition;
        var tuned = bare.WithInstalled(new Dictionary<string, Vehicles.ComponentDefinition> { [Simulation.TestVehicles.EngineSlot] = Simulation.TestVehicles.TunedEngine });
        float[] Captions(Vehicles.VehicleDefinition d) => [.. d.Bare.Slots.Select(_ => 10f)];

        var plain = VehicleWindow.Doll(bare, bare.AllSlots, Captions(bare), cell, 300, s_room)!;
        var fitted = VehicleWindow.Doll(tuned, tuned.AllSlots, Captions(tuned), cell, 300, s_room)!;
        var (row, size) = VehicleWindow.Fitted(tuned.AllSlots, Simulation.TestVehicles.EngineSlot, cell);

        // Only the vehicle's own slots have boxes; the engine's grows by its row, the others stay as they were.
        Assert.Equal(bare.Slots.Count, fitted.Slots.Count);
        int engine = bare.Slots.ToList().FindIndex(s => s.Id == Simulation.TestVehicles.EngineSlot);
        Assert.True(fitted.Slots[engine].Height > plain.Slots[engine].Height + size.Y - 0.01f);
        Assert.True(fitted.Slots[engine].Width >= size.X);
        Assert.Equal([Simulation.TestVehicles.UpgradeSlot1, Simulation.TestVehicles.UpgradeSlot2], row.Select(r => r.Slot.Id));
        Assert.True(size.Y < cell * row[0].Slot.Height);
        Assert.True(row[0].At.X + row[0].Slot.Width * cell / 2 < row[1].At.X);
    }

    [Fact]
    public void ABoxStandsWhereItIsPutAlsoBesideThePictureWithALeaderFromItsInstallPoint()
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
        var (from, to) = Assert.NotNull(VehicleDoll.Leader(layout.Points[0]!.Value, layout.Slots[0]));
        AssertNear(layout.Points[0]!.Value, from);
        // Straight across to the box's nearest edge.
        AssertNear(new Vector2(layout.Slots[0].X, from.Y), to);
        Assert.Null(VehicleDoll.Leader(layout.Points[2]!.Value, layout.Slots[2]));
    }

    [Fact]
    public void ThePictureFillsTheAreaAskedForAndNoMoreThanTheRoom()
    {
        var tall = VehicleDoll.Arrange([], new Vector2(1, 4), s_area, s_room)!.Picture!.Value;
        var wide = VehicleDoll.Arrange([], new Vector2(4, 1), s_area, s_room)!.Picture!.Value;
        var huge = VehicleDoll.Arrange([], new Vector2(1, 1), new Vector2(5000), s_room)!;

        Assert.Equal(s_area.Y, tall.Height, 0.01f);
        Assert.Equal(s_area.Y / 4, tall.Width, 0.01f);
        Assert.Equal(s_area.X, wide.Width, 0.01f);
        AssertTidy(huge, [], s_room);
        Assert.Equal(s_room.X - 2 * VehicleDoll.Margin, huge.Picture!.Value.Width, 0.01f);
    }

    [Fact]
    public void BoxesThatMeetAreMovedApartAndTheOthersStay()
    {
        DollSlot[] slots = [Slot(60, 60, new(0.5f, 0.5f)), Slot(60, 60, new(0.5f, 0.55f)), Slot(40, 40, new(0.5f, 0.05f))];

        var layout = VehicleDoll.Arrange(slots, new Vector2(1, 2), s_area, s_room)!;

        AssertTidy(layout, slots, s_room);
        var picture = Assert.NotNull(layout.Picture);
        AssertNear(On(picture, slots[2].Point!.Value), Middle(layout.Slots[2]));
        // The pair shares what it takes: the upper one went up as far as the lower one down, neither sideways.
        float up = On(picture, slots[0].Point!.Value).Y - Middle(layout.Slots[0]).Y, down = Middle(layout.Slots[1]).Y - On(picture, slots[1].Point!.Value).Y;
        Assert.True(up > 0);
        Assert.Equal(up, down, 0.01f);
        Assert.Equal(Middle(layout.Slots[0]).X, Middle(layout.Slots[1]).X, 0.01f);
        Assert.NotNull(layout.Points[0]);
    }

    [Fact]
    public void BoxesGivenTheSamePlaceArePushedApart()
    {
        DollSlot[] slots = [.. Enumerable.Range(0, 5).Select(_ => Slot(62, 82, new(0.5f, 0.5f)))];

        var layout = VehicleDoll.Arrange(slots, new Vector2(1, 2), s_area, s_room)!;

        AssertTidy(layout, slots, s_room);
        Assert.NotNull(layout.Picture);
    }

    [Fact]
    public void ABoxPutOutsideTheRoomIsMovedBackIn()
    {
        DollSlot[] slots = [Slot(100, 100, new(0.5f, 0.5f), new(9, 0.5f))];

        var layout = VehicleDoll.Arrange(slots, new Vector2(1, 2), s_area, s_room)!;

        AssertTidy(layout, slots, s_room);
        var picture = Assert.NotNull(layout.Picture);
        Assert.True(layout.Slots[0].X > picture.Right);
        Assert.Equal(On(picture, new(0.5f, 0.5f)).Y, Middle(layout.Slots[0]).Y, 0.01f);
    }

    [Fact]
    public void AVehicleWithoutAPictureShowsItsBoxesInRows()
    {
        DollSlot[] slots = [Slot(50, 50, null), Slot(75, 50, null), Slot(150, 25, null), Slot(50, 50, null), Slot(25, 25, null), Slot(150, 250, null)];

        var layout = VehicleDoll.Arrange(slots, null, s_area, s_room)!;

        AssertTidy(layout, slots, s_room);
        Assert.Null(layout.Picture);
        Assert.All(layout.Points, p => Assert.Null(p));
        Assert.Equal(layout.Slots[0].Y, layout.Slots[1].Y);
        Assert.True(layout.Slots[1].X > layout.Slots[0].Right);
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

        Assert.Equal(layout.Slots[0].Y, layout.Slots[2].Y);
        Assert.True(layout.Slots[2].X > layout.Slots[0].Right);
    }

    [Fact]
    public void NothingToShowGivesNoDollAndAPictureAloneGivesThePicture()
    {
        Assert.Null(VehicleDoll.Arrange([], null, s_area, s_room));

        var layout = VehicleDoll.Arrange([], new Vector2(13, 29), s_area, s_room)!;
        Assert.Empty(layout.Slots);
        Assert.Equal(s_area.Y, layout.Picture!.Value.Height, 0.01f);
    }

    [Fact]
    public void TheSameDefinitionGivesTheSameLayout()
    {
        DollSlot[] slots = [Slot(60, 80, new(0.5f, 0.5f)), Slot(60, 80, new(0.5f, 0.5f)), Slot(90, 40, new(0.2f, 0.4f), new(1.4f, 0.4f)), Slot(30, 30, null)];

        var first = VehicleDoll.Arrange(slots, new Vector2(2, 5), s_area, s_room)!;
        var second = VehicleDoll.Arrange(slots, new Vector2(2, 5), s_area, s_room)!;

        Assert.Equal(first.Slots, second.Slots);
        Assert.Equal(first.Picture, second.Picture);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void WhateverAModGivesTheBoxesStayApartAndInside(int seed)
    {
        var random = new Random(seed);
        Vector2 Place() => new((float)random.NextDouble() * 3 - 1, (float)random.NextDouble() * 1.6f - 0.3f);
        int tidy = 0;
        for (int round = 0; round < 200; round++)
        {
            DollSlot[] slots = [.. Enumerable.Range(0, random.Next(1, 9)).Select(_ => Slot(random.Next(25, 170), random.Next(45, 280),
                random.Next(4) == 0 ? null : Place(), random.Next(3) == 0 ? Place() : null))];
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
