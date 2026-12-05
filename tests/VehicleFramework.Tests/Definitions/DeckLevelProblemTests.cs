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

    static readonly DeckLevel Hold = Level(-1, -20, Area(-10, -20, 10, 20));
    static readonly DeckLevel Bilge = Level(-2, -40, Area(-10, -10, 10, 10));
    static readonly DeckLevel Bridge = Level(1, 20, Area(-5, 0, 5, 10));

    static DeckStairs Stairs(int lower, float x0, float z0, int upper, float x1, float z1) => new(lower, new Vector2(x0, z0), upper, new Vector2(x1, z1));

    static readonly DeckStairs DeckToHold = Stairs(-1, 5, -10, 0, 5, 5), HoldToBilge = Stairs(-2, 0, 0, -1, 0, 0), DeckToBridge = Stairs(0, -3, -5, 1, -3, 5);

    /// <summary>
    /// A main deck at height 0 (x -10 to 10, z -25 to 25) with the levels and stairs given.
    /// </summary>
    static DeckDefinition Deck(DeckLevel[] levels, DeckStairs[] stairs) =>
        new(new Vector2(-10, -25), new Vector2(10, 25), 0) { Levels = levels, Stairs = stairs };

    static VehicleDefinition Car(DeckDefinition deck, params VehiclePart[] parts) => TestVehicles.Car() with { Deck = deck, Parts = parts };

    static readonly DeckDefinition Ship = Deck([Hold, Bilge, Bridge], [DeckToHold, HoldToBilge, DeckToBridge]);

    [Fact]
    public void ADeckWithAHoldABilgeAndABridgeJoinedByStairsAndALadderWithPartsOnThemIsValid()
    {
        var parts = new[] { new VehiclePart("hull"), new VehiclePart("deck") { Level = 0 }, new VehiclePart("hold") { Level = -1 }, new VehiclePart("bridge") { Level = 1 } };

        Assert.Null(Car(Ship, parts).Problem());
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
        { "a level without areas", Car(Deck([Level(-1, -20)], [DeckToHold])) },
        { "a level's area without size", Car(Deck([Level(-1, -20, Area(0, 0, 0, 10))], [DeckToHold])) },
        { "a level's areas apart", Car(Deck([Level(-1, -20, Area(-10, -20, 10, 0), Area(-10, 5, 10, 20))], [DeckToHold])) },
        { "a level with no height", Car(Deck([Hold with { Height = float.NaN }], [DeckToHold])) },
        { "a lower number standing higher", Car(Deck([Hold with { Height = 20 }], [DeckToHold])) },
        { "two levels too near in height", Car(Deck([Hold with { Height = -DeckDefinition.LevelGap / 2 }], [DeckToHold])) },
        { "stairs to a level that is not there", Car(Deck([Hold], [DeckToHold, Stairs(-3, 0, 0, -1, 0, 0)])) },
        { "stairs with their upper level first", Car(Deck([Hold], [Stairs(0, 5, 5, -1, 5, -10)])) },
        { "stairs whose bottom is off its level", Car(Deck([Hold], [Stairs(-1, 5, 30, 0, 5, 5)])) },
        { "stairs whose top is off its level", Car(Deck([Hold], [Stairs(-1, 5, -10, 0, 50, 5)])) },
        { "stairs without pace", Car(Deck([Hold], [DeckToHold with { Pace = 0 }])) },
        { "a level no stairs lead to", Car(Deck([Hold, Bilge], [DeckToHold])) },
        { "stairs without levels", Car(Deck([], [Stairs(0, 0, 0, 0, 0, 5)])) },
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
    public void AnAirVehicleTakesNoDeckOfLevels()
    {
        Assert.False(string.IsNullOrWhiteSpace((TestVehicles.Helicopter() with { Deck = Ship }).Problem()));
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
    }

    [Fact]
    public void APointIsOnTheLevelWithinReachOfItsHeightOrOnTheStairsBetween()
    {
        Assert.Equal(0, Ship.LevelAt(new Vector3(0, 2, 20)));
        Assert.Equal(-1, Ship.LevelAt(new Vector3(0, -21, 15)));
        Assert.Null(Ship.LevelAt(new Vector3(0, -21, 22)));   // over the main deck only, far under it
        Assert.Null(Ship.LevelAt(new Vector3(0, -10, 0)));    // between two levels

        var (bottom, top) = Ship.Ends(DeckToHold);
        var halfway = Assert.NotNull(Ship.StairsAt((bottom + top) / 2, 1));
        Assert.Equal(0, halfway.Stairs);
        Assert.Equal(0.5f, halfway.Along, 0.01f);

        // Between the hold and the deck, nearer the deck: the deck's height.
        Assert.Equal(0, Ship.NearestLevel(new Vector3(0, -8, 0), 20));
        Assert.Equal(-1, Ship.NearestLevel(new Vector3(0, -12, 0), 20));
    }
}
