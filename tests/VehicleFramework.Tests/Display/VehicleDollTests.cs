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
            Assert.Null(VehicleDoll.Leader(layout.Points[i]!.Value, layout.Slots[i], Middle(layout.Slots[i])));
        }
    }

    [Fact]
    public void EverySlotHasABlockOfOneSizeWhateverIsInstalled()
    {
        var bare = Simulation.TestVehicles.CarDefinition;
        var tuned = bare.WithInstalled(new Dictionary<string, Vehicles.ComponentDefinition> { [Simulation.TestVehicles.EngineSlot] = Simulation.TestVehicles.TunedEngine });
        float width = VehicleWindow.Block([10, 400]);

        var plain = VehicleWindow.Doll(bare, bare.Bare.Slots, width, 300, s_room)!;
        var fitted = VehicleWindow.Doll(tuned, tuned.Bare.Slots, width, 300, s_room)!;

        Assert.True(width > 400);
        Assert.Equal(bare.Bare.Slots.Count, plain.Slots.Count);
        Assert.Equal(plain.Slots, fitted.Slots);
        Assert.All(plain.Slots, box => Assert.Equal((width, plain.Slots[0].Height), (box.Width, box.Height)));
    }

    [Fact]
    public void AnOpenSlotIsAtTheGamesCellWithItsComponentsOwnSlotsInARowAtTheBottom()
    {
        const float cell = 25;
        var tuned = Simulation.TestVehicles.CarDefinition.WithInstalled(new Dictionary<string, Vehicles.ComponentDefinition> { [Simulation.TestVehicles.EngineSlot] = Simulation.TestVehicles.TunedEngine });
        var slot = tuned.AllSlots.Single(s => s.Id == Simulation.TestVehicles.EngineSlot);
        Vehicles.SlotDefinition[] fittings = [.. tuned.AllSlots.Where(s => s.Host == slot.Id)];
        var view = new Vector2(600, 700);

        var layout = VehicleWindow.OpenView(slot, fittings, [.. fittings.Select(_ => 30f)], cell, view);

        Assert.Equal(cell, layout.Cell);
        Assert.Equal([Simulation.TestVehicles.UpgradeSlot1, Simulation.TestVehicles.UpgradeSlot2], fittings.Select(f => f.Id));
        Assert.Equal(view.X / 2, layout.Cells.X + slot.Width * cell / 2, 0.01f);
        float left = layout.Fittings[0].X, right = layout.Fittings[^1].Right, bottom = layout.Fittings.Max(f => f.Bottom);
        Assert.Equal(view.X / 2, (left + right) / 2, 0.01f);
        Assert.Equal(view.Y - VehicleDoll.Margin, bottom, 0.01f);
        Assert.All(layout.Fittings, f => Assert.True(f.Y > layout.Cells.Y + slot.Height * cell));
        Assert.True(layout.Fittings[0].Right < layout.Fittings[1].X);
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

        var layout = VehicleWindow.OpenView(slot, fittings, [.. fittings.Select(_ => 1f)], cell, view);

        Assert.True(layout.Cell < cell && layout.Cell >= cell / 4);
        Assert.True(layout.Cells.X >= VehicleDoll.Margin - 0.01f && layout.Cells.X + slot.Width * layout.Cell <= view.X - VehicleDoll.Margin + 0.01f);
        Assert.All(layout.Fittings, f => Assert.True(f.X >= -0.01f && f.Right <= view.X + 0.01f && f.Bottom <= view.Y + 0.01f));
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
        var aim = Middle(layout.Slots[0]) + new Vector2(0, -20);
        var (from, to) = Assert.NotNull(VehicleDoll.Leader(layout.Points[0]!.Value, layout.Slots[0], aim));
        AssertNear(layout.Points[0]!.Value, from);
        // Toward the aim, ending on the box's edge.
        Assert.Equal(layout.Slots[0].X, to.X, 0.01f);
        Assert.True(MathF.Abs((to.X - from.X) * (aim.Y - from.Y) - (to.Y - from.Y) * (aim.X - from.X)) < 0.1f, $"{to} is off the way from {from} to {aim}");
        Assert.Null(VehicleDoll.Leader(layout.Points[2]!.Value, layout.Slots[2], Middle(layout.Slots[2])));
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
