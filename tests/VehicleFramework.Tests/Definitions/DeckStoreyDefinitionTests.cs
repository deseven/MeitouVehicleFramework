using System.Numerics;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// Hollow deck levels and doorways as a mod defines them (the tower of <see cref="DeckStoreyTests"/>): the floors over one another, which one a
/// height stands on, the floor carried vehicles keep to, the rail on a hollow level's floor only, its slab as thick as it says, the doorway's
/// gap in the fence, and what a definition may not do with them.
/// </summary>
public class DeckStoreyDefinitionTests
{
    static readonly VehicleDefinition Tower = DeckStoreyTests.TowerDefinition;
    static readonly DeckDefinition Deck = Tower.Deck!;
    static readonly Vector2 UnderTheStorey = new(10, -30);

    [Fact]
    public void TheFloorsUnderAHollowLevelStay()
    {
        Assert.Equal([DeckStoreyTests.Deck, DeckStoreyTests.Upper], Deck.FloorsAt(UnderTheStorey));
        Assert.Equal(DeckStoreyTests.Upper, Deck.FloorAt(UnderTheStorey));
        Assert.Equal(DeckStoreyTests.Deck, Deck.GroundAt(UnderTheStorey));
    }

    [Theory]
    [InlineData(0, DeckStoreyTests.Deck)]
    [InlineData(DeckStoreyTests.Deck + 2, DeckStoreyTests.Deck)]
    [InlineData(DeckStoreyTests.Upper - 2, DeckStoreyTests.Upper)]
    [InlineData(DeckStoreyTests.Upper + 10, DeckStoreyTests.Upper)]
    public void AHeightStandsOnTheHighestFloorWithinAStepOverIt(float height, float floor) =>
        Assert.Equal(floor, Deck.FloorAt(UnderTheStorey, height));

    [Fact]
    public void ASolidLevelStillTakesThePlaceOfEveryFloorUnderIt()
    {
        var deck = Deck with { Levels = [.. Deck.Levels, new DeckLevel(new Vector2(0, -40), new Vector2(18, -20), 20, 20)] };

        Assert.Equal([20f], deck.FloorsAt(UnderTheStorey));
        Assert.Equal(20, deck.FloorAt(UnderTheStorey, 0));
    }

    [Fact]
    public void AHollowLevelsSlabIsAsThickAsItSaysWithItsTopAtTheFloor()
    {
        var slabs = VehicleDeckNav.LevelSlabs(Tower).ToList();
        Assert.All(slabs, s => Assert.Equal(DeckStoreyTests.Floor, s.Size.Y, 0.001f));
        Assert.Contains(slabs, s => MathF.Abs(s.Centre.Y + s.Size.Y / 2 - DeckStoreyTests.Upper) < 0.001f);
    }

    static bool Covers(BodyBox box, Vector3 point)
    {
        var d = Vector3.Abs(point - box.Centre) - box.Size / 2;
        return d.X <= 0.01f && d.Y <= 0.01f && d.Z <= 0.01f;
    }

    [Fact]
    public void AHollowLevelsRailStandsOnItsFloorAndLeavesTheRoomUnderIt()
    {
        var fence = VehicleDeckNav.Fence(Tower).ToList();

        // The storey's front edge at z 0 over the deck (beside the stairwell): railed over the storey, not under it.
        Assert.Contains(fence, b => Covers(b, new Vector3(10, DeckStoreyTests.Upper + 5, -0.5f)));
        Assert.DoesNotContain(fence, b => Covers(b, new Vector3(10, DeckStoreyTests.Deck + 5, -0.5f)));
        // Where the flight meets the storey the floor goes on.
        Assert.DoesNotContain(fence, b => Covers(b, new Vector3(0, DeckStoreyTests.Upper + 5, -10)));
    }

    [Fact]
    public void ADoorwayOpensTheFenceFromItsFloorUpItsHeadroom()
    {
        var fence = VehicleDeckNav.Fence(Tower).ToList();
        var door = Deck.Doors[0];

        Assert.DoesNotContain(fence, b => Covers(b, new Vector3(19, DeckStoreyTests.Deck + 5, 20)));
        Assert.Contains(fence, b => Covers(b, new Vector3(19, DeckStoreyTests.Deck + 5, 20 + door.Width / 2 + 1)));
        Assert.Equal(DeckStoreyTests.Deck, VehicleDeckNav.DoorFloor(Deck, door));
    }

    [Fact]
    public void TheTowerIsWellDefined() => Assert.Null(Tower.Problem());

    [Theory]
    [InlineData(40)]
    [InlineData(-1)]
    public void AHollowLevelMayNotBeThickerThanItsHeightOverTheDeck(float thickness) =>
        Assert.NotNull((Tower with { Deck = Deck with { Levels = [Deck.Levels[0] with { Thickness = thickness }] } }).Problem());

    [Theory]
    [InlineData(0, 0, 10, 6)]
    [InlineData(18, 45, 10, 6)]
    [InlineData(18, 20, 0, 6)]
    [InlineData(18, 20, 10, 0)]
    public void ADoorwayMustStandOnAnEdgeWithinItWithAWidthAndADrop(float x, float z, float width, float drop) =>
        Assert.NotNull((Tower with { Deck = Deck with { Doors = [new DeckDoor(new Vector2(x, z), width, drop)] } }).Problem());
}
