using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// The levels of a deck and the stairs between them (<see cref="DeckDefinition.Levels"/>, <see cref="DeckDefinition.Stairs"/>): what a valid
/// deck of several levels is, what is refused, and the way between levels.
/// </summary>
public class DeckLevelProblemTests
{
    static DeckArea Area(float x0, float z0, float x1, float z1) => new(new Vector2(x0, z0), new Vector2(x1, z1));

    static DeckLevel Level(int number, float height, params DeckArea[] areas) => new(number, height) { Areas = areas };

    // A main deck at height 0 (x -14 to 14, z -40 to 40), a hold under it, a bilge under the hold and a bridge over the deck, each the least gap
    // and four apart: wide enough to leave a walker of the ordinary width its way past each stairwell.
    static readonly DeckLevel Hold = Level(-1, -25, Area(-14, -40, 14, 40));
    static readonly DeckLevel Bilge = Level(-2, -50, Area(-14, -5, 14, 32));
    static readonly DeckLevel Bridge = Level(1, 25, Area(-14, 0, 14, 40));

    static DeckStairs Stairs(int lower, float x0, float z0, int upper, float x1, float z1) => new(lower, new Vector2(x0, z0), upper, new Vector2(x1, z1));

    // Each 45 degrees (a run of 25 for a rise of 25), along the vehicle, 10 wide.
    static readonly DeckStairs DeckToHold = Stairs(-1, 3, -30, 0, 3, -5), HoldToBilge = Stairs(-2, 3, 5, -1, 3, 30), DeckToBridge = Stairs(0, -3, 5, 1, -3, 30);

    static DeckDefinition Deck(DeckLevel[] levels, DeckStairs[] stairs) =>
        new(new Vector2(-14, -40), new Vector2(14, 40), 0) { Levels = levels, Stairs = stairs };

    static VehicleDefinition Car(DeckDefinition deck, params VehiclePart[] parts) => TestVehicles.Car() with { Deck = deck, Parts = parts };

    static readonly DeckDefinition Ship = Deck([Hold, Bilge, Bridge], [DeckToHold, HoldToBilge, DeckToBridge]);

    [Fact]
    public void ADeckWithAHoldABilgeAndABridgeJoinedByStairsWithPartsOnThemIsValid()
    {
        var parts = new[] { new VehiclePart("hull"), new VehiclePart("deck") { Level = 0 }, new VehiclePart("hold") { Level = -1 }, new VehiclePart("bridge") { Level = 1 } };

        Assert.Null(Car(Ship, parts).Problem());
    }

    [Fact]
    public void StairsAcrossTheVehicleAreValidToo()
    {
        var wide = new DeckDefinition(new Vector2(-40, -14), new Vector2(40, 14), 0)
        {
            Levels = [Level(-1, -25, Area(-40, -14, 40, 14))],
            Stairs = [Stairs(-1, -30, 3, 0, -5, 3)],
        };

        Assert.Null(Car(wide).Problem());
    }

    [Fact]
    public void ADeckWithoutLevelsIsValidAsBefore()
    {
        Assert.Null(Car(Deck([], [])).Problem());
    }

    public static TheoryData<string, VehicleDefinition> BrokenDecks => new()
    {
        { "a level numbered 0", Car(Deck([Hold with { Number = 0 }], [DeckToHold])) },
        { "two levels of one number", Car(Deck([Hold, Bilge with { Number = -1 }], [DeckToHold])) },
        { "a level number past the most", Car(Deck([Hold with { Number = -DeckDefinition.MaxLevel - 1 }], [])) },
        { "a level without areas", Car(Deck([Level(-1, -25)], [DeckToHold])) },
        { "a level's area without size", Car(Deck([Level(-1, -25, Area(0, 0, 0, 10))], [DeckToHold])) },
        { "a level's areas apart", Car(Deck([Level(-1, -25, Area(-10, -40, 10, 0), Area(-10, 5, 10, 40))], [DeckToHold])) },
        { "a level with no height", Car(Deck([Hold with { Height = float.NaN }], [DeckToHold])) },
        { "a lower number standing higher", Car(Deck([Hold with { Height = 25 }], [DeckToHold])) },
        { "two levels without the headroom between them", Car(Deck([Hold with { Height = -(DeckDefinition.LevelGap - 1) }], [Stairs(-1, 3, -25, 0, 3, -5)])) },
        { "stairs to a level that is not there", Car(Deck([Hold], [DeckToHold, Stairs(-3, 0, 0, -1, 0, 25)])) },
        { "stairs with their upper level first", Car(Deck([Hold], [Stairs(0, 3, -5, -1, 3, -30)])) },
        { "stairs past a level between", Car(Deck([Hold, Bilge], [DeckToHold, Stairs(-2, 3, 5, 0, 3, 35)])) },
        { "stairs whose bottom is off its level", Car(Deck([Hold], [Stairs(-1, 3, 50, 0, 3, -5)])) },
        { "stairs whose top is off its level", Car(Deck([Hold], [Stairs(-1, 3, -30, 0, 50, -5)])) },
        { "a ladder", Car(Deck([Hold], [Stairs(-1, 3, -5, 0, 3, -5)])) },
        { "stairs not straight along or across", Car(Deck([Hold], [Stairs(-1, 3, -30, 0, 4, -5)])) },
        { "stairs steeper than 45 degrees", Car(Deck([Hold], [Stairs(-1, 3, -20, 0, 3, -5)])) },
        { "stairs too narrow", Car(Deck([Hold], [DeckToHold with { Width = DeckDefinition.MinStairsWidth - 1 }])) },
        { "stairs without width", Car(Deck([Hold], [DeckToHold with { Width = float.NaN }])) },
        { "stairs whose rails stand off their lower level", Car(Deck([Hold], [Stairs(-1, 8, -30, 0, 8, -5)])) },
        { "stairs without a landing at their foot", Car(Deck([Hold], [Stairs(-1, 3, -36, 0, 3, -11)])) },
        { "stairs without a landing at their head", Car(Deck([Hold], [Stairs(-1, 3, -10, 0, 3, 15), Stairs(0, -3, 15, 1, -3, 40)])) },
        { "two stairs over each other", Car(Deck([Hold], [DeckToHold, DeckToHold])) },
        { "stairs on another's landing", Car(Deck([Hold], [DeckToHold, Stairs(-1, 3, 0, 0, 3, 25) with { Width = 9 }])) },
        { "a stairwell cutting a level in two", Car(Deck([Hold, Bridge with { Areas = [Area(-9.5f, -20, 3.5f, 40)] }], [DeckToHold, DeckToBridge])) },
        { "a level no stairs lead to", Car(Deck([Hold, Bilge], [DeckToHold])) },
        { "stairs without levels", Car(Deck([], [Stairs(0, 0, 0, 0, 0, 25)])) },
        { "a part on a level that is not there", Car(Deck([Hold], [DeckToHold]), new VehiclePart("bridge") { Level = 1 }) },
        { "a part on a level without a deck", TestVehicles.Car() with { Parts = [new VehiclePart("deck") { Level = 0 }] } },
    };

    [Theory]
    [MemberData(nameof(BrokenDecks))]
    public void AWronglyMadeDeckOfLevelsIsRefusedWithAMessage(string wrong, VehicleDefinition car)
    {
        Assert.False(string.IsNullOrWhiteSpace(car.Problem()), wrong);
    }

    [Fact]
    public void AStairwellLeavingAWayNarrowerThanAWalkerPartsTheLevel()
    {
        // A hold 20 wide: the room under the stairs and their rails take 13 of it, leaving 6.5 beside them, less than a walker's 8.
        var narrow = Deck([Hold with { Areas = [Area(-10, -40, 10, 40)] }], [DeckToHold]);

        Assert.Equal("A level must stay one floor around its stairwells.", Car(narrow).Problem());
    }

    [Fact]
    public void AnAirshipTakesADeckOfLevels()
    {
        Assert.Null(Simulation.TestVehicles.HoldAirshipDefinition.Problem());
    }

    [Fact]
    public void TheWayBetweenTwoLevelsBeginsWithTheFirstStairsOfTheFewestOnTheWay()
    {
        Assert.Equal(0, Ship.NextStairs(0, -1));
        Assert.Equal(0, Ship.NextStairs(0, -2));
        Assert.Equal(1, Ship.NextStairs(-2, 0));
        Assert.Equal(1, Ship.NextStairs(-2, -1));
        Assert.Equal(0, Ship.NextStairs(-1, 1));
        Assert.Equal(2, Ship.NextStairs(0, 1));
        Assert.Null(Ship.NextStairs(0, 0));
        Assert.Null(Ship.NextStairs(0, 5));
        Assert.Null(Ship.NextStairs(0, DeckDefinition.MaxLevel + 5));
    }

    [Fact]
    public void APointIsOnTheLevelWithinReachOfItsHeightOrOnTheStairsBetween()
    {
        Assert.Equal(0, Ship.LevelAt(new Vector3(0, 2, 20)));
        Assert.Equal(-1, Ship.LevelAt(new Vector3(0, -26, 15)));
        Assert.Null(Ship.LevelAt(new Vector3(0, -26, 45)));   // off every level
        Assert.Null(Ship.LevelAt(new Vector3(0, -12, 0)));    // between two levels

        var (bottom, top) = Ship.Ends(DeckToHold);
        var halfway = Assert.NotNull(Ship.StairsAt((bottom + top) / 2, 1));
        Assert.Equal(0, halfway.Stairs);
        Assert.Equal(0.5f, halfway.Along, 0.01f);
        // On the stairs' slope at their side; not beside them, nor under their slope on the hold's floor.
        Assert.NotNull(Ship.StairsAt((bottom + top) / 2 + new Vector3(DeckToHold.Width / 2 - 0.5f, 0, 0), 1));
        Assert.Null(Ship.StairsAt((bottom + top) / 2 + new Vector3(DeckToHold.Width / 2 + 0.5f, 0, 0), 1));
        Assert.Null(Ship.StairsAt(((bottom + top) / 2) with { Y = Hold.Height }, 6));

        // Between the hold and the deck, nearer the deck: the deck's height.
        Assert.Equal(0, Ship.NearestLevel(new Vector3(0, -8, 0), 20));
        Assert.Equal(-1, Ship.NearestLevel(new Vector3(0, -15, 0), 20));
    }
}
