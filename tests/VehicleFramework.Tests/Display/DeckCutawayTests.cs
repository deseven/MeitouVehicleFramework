using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The cutaway of a vehicle's deck levels (<see cref="DeckCutaway"/>): what is drawn for the level the player looks at.
/// </summary>
public class DeckCutawayTests
{
    static readonly CharacterId Below = new(1, 1), OnDeck = new(2, 1), Outside = new(3, 1);

    static VehicleSnapshot Truck(int[] levels) =>
        new(new VehicleId(1), new VehicleDefinition("truck"), Vector3.Zero, Quaternion.Identity, [], []) { Aboard = [Below, OnDeck], AboardLevels = levels };

    [Fact]
    public void ThePartsOfTheLevelsAboveTheViewedOneAreHiddenAndUntaggedPartsAlwaysDrawn()
    {
        var hull = new VehiclePart("hull");
        var hold = hull with { Level = -1 };
        var deck = hull with { Level = 0 };
        var cabin = hull with { Level = 1 };
        VehiclePart[] parts = [hull, hold, deck, cabin];

        Assert.All(parts, p => Assert.True(DeckCutaway.Shows(p, null)));
        Assert.All(parts, p => Assert.True(DeckCutaway.Shows(p, 1)));
        Assert.Equal([true, true, true, false], parts.Select(p => DeckCutaway.Shows(p, 0)));
        Assert.Equal([true, true, false, false], parts.Select(p => DeckCutaway.Shows(p, -1)));
    }

    [Fact]
    public void TheViewedLevelIsTheShownCharactersWhenItStandsAboardElseNone()
    {
        var v = Truck([-1, 0]);

        Assert.Equal(-1, DeckCutaway.Viewed(v, Below));
        Assert.Equal(0, DeckCutaway.Viewed(v, OnDeck));
        Assert.Null(DeckCutaway.Viewed(v, Outside));
        Assert.Null(DeckCutaway.Viewed(v, null));
    }

    [Fact]
    public void OnADeckOfOneLevelEveryoneAboardIsOnTheMainDeck()
    {
        var v = Truck([]);

        Assert.Equal(0, DeckCutaway.Viewed(v, Below));
        Assert.True(DeckCutaway.ShowsCargo(DeckCutaway.Viewed(v, Below)));
    }

    [Fact]
    public void TheCargoOnTheMainDeckIsHiddenOnlyWhileTheViewIsBelowIt()
    {
        Assert.True(DeckCutaway.ShowsCargo(null));
        Assert.True(DeckCutaway.ShowsCargo(0));
        Assert.True(DeckCutaway.ShowsCargo(2));
        Assert.False(DeckCutaway.ShowsCargo(-1));
    }
}
