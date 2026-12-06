using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Display;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The cutaway of a vehicle's deck levels (<see cref="DeckCutaway"/>): what is drawn for the level the player looks at, and which level a
/// character stands on, aboard a closed deck or on an open one; a press onto a lower level's floor (<see cref="VehiclePicks.LevelT"/>); no
/// building in a stairwell (<see cref="VehicleDisplay.OnStairs"/>).
/// </summary>
public class DeckCutawayTests
{
    static readonly CharacterId Below = new(1, 1), OnDeck = new(2, 1), Outside = new(3, 1);

    static VehicleSnapshot Truck(int[] levels) =>
        new(new VehicleId(1), new VehicleDefinition("truck"), Vector3.Zero, Quaternion.Identity, [], []) { Aboard = [Below, OnDeck], AboardLevels = levels };

    /// <summary>
    /// The hold truck standing at <paramref name="at"/>, turned by <paramref name="yaw"/>, nobody aboard, its deck open or closed.
    /// </summary>
    static VehicleSnapshot HoldTruck(bool open, Vector3 at = default, float yaw = 0) =>
        new(new VehicleId(1), TestVehicles.HoldTruckDefinition, at, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw), [], [])
        {
            RampDown = open, RampLowered = open ? 1 : 0,
        };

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
    public void ASeatsTurretIsHiddenWithTheLevelItStandsOnAndOneOffTheLevelsAlwaysDrawn()
    {
        var definition = TestVehicles.HoldTruckDefinition;
        var onDeck = new SeatDefinition(new Vector3(-6, TestVehicles.UpperDeck, -14));
        var inHold = new SeatDefinition(new Vector3(-6, TestVehicles.HoldHeight, 12));
        var offDeck = new SeatDefinition(new Vector3(60, 0, 0));
        SeatDefinition[] seats = [onDeck, inHold, offDeck];

        Assert.All(seats, s => Assert.True(DeckCutaway.Shows(definition, s, null)));
        Assert.All(seats, s => Assert.True(DeckCutaway.Shows(definition, s, 0)));
        Assert.Equal([false, true, true], seats.Select(s => DeckCutaway.Shows(definition, s, TestVehicles.Hold)));
        Assert.True(DeckCutaway.Shows(TestVehicles.DeckTruckDefinition, onDeck, -1));
    }

    [Fact]
    public void TheViewedLevelIsTheShownCharactersWhenItStandsAboardElseNone()
    {
        var v = Truck([-1, 0]);

        Assert.Equal(-1, DeckCutaway.Viewed(v, Below, null));
        Assert.Equal(0, DeckCutaway.Viewed(v, OnDeck, null));
        Assert.Null(DeckCutaway.Viewed(v, Outside, null));
        Assert.Null(DeckCutaway.Viewed(v, null, null));
    }

    [Fact]
    public void OnAnOpenDeckOfLevelsTheViewedLevelIsWhereTheCharacterStands()
    {
        var at = new Vector3(100, 50, -30);
        var v = HoldTruck(open: true, at, yaw: 0.7f);
        Vector3 World(float x, float y, float z) => v.World(new Vector3(x, y, z));

        Assert.Equal(TestVehicles.Hold, DeckCutaway.Viewed(v, Outside, World(-6, TestVehicles.HoldHeight, 12)));
        Assert.Equal(0, DeckCutaway.Viewed(v, Outside, World(-6, TestVehicles.UpperDeck, -14)));
        // On the stairs: the level of the end it is nearer.
        Assert.Equal(TestVehicles.Hold, DeckCutaway.Viewed(v, Outside, World(5, TestVehicles.HoldHeight + 3, -8)));
        Assert.Equal(0, DeckCutaway.Viewed(v, Outside, World(5, TestVehicles.UpperDeck - 3, 8)));
        // Off the vehicle, or on a closed deck without being aboard: none.
        Assert.Null(DeckCutaway.Viewed(v, Outside, World(60, 0, 0)));
        Assert.Null(DeckCutaway.Viewed(HoldTruck(open: false, at, yaw: 0.7f), Outside, World(-6, TestVehicles.HoldHeight, 12)));
    }

    [Fact]
    public void OnADeckOfOneLevelEveryoneAboardIsOnTheMainDeck()
    {
        var v = Truck([]);

        Assert.Equal(0, DeckCutaway.Viewed(v, Below, null));
        Assert.True(DeckCutaway.ShowsCargo(0, DeckCutaway.Viewed(v, Below, null)));
    }

    [Fact]
    public void TheCargoOnALevelIsHiddenOnlyWhileTheViewIsBelowIt()
    {
        Assert.True(DeckCutaway.ShowsCargo(0, null));
        Assert.True(DeckCutaway.ShowsCargo(0, 0));
        Assert.True(DeckCutaway.ShowsCargo(0, 2));
        Assert.False(DeckCutaway.ShowsCargo(0, -1));
        Assert.True(DeckCutaway.ShowsCargo(-1, -1));
        Assert.False(DeckCutaway.ShowsCargo(1, 0));
    }

    [Fact]
    public void APressOverTheHoldMeetsItsFloorThroughTheDeckAndAPressOffItMissesIt()
    {
        var v = HoldTruck(open: false, new Vector3(40, 1000, 20), yaw: 0.4f);
        var target = v.World(new Vector3(-6, TestVehicles.HoldHeight, 12));
        var eye = target + new Vector3(30, 80, -20);
        var ray = (eye, Vector3.Normalize(target - eye));

        var t = Assert.NotNull(VehiclePicks.LevelT(ray, v, TestVehicles.Hold));
        Assert.True(Vector3.Distance(eye + ray.Item2 * t, target) < 0.01f);

        // Off the hold's areas, looking up at it, or onto a level the deck does not have: no floor met.
        var beside = v.World(new Vector3(-30, TestVehicles.HoldHeight, 12));
        Assert.Null(VehiclePicks.LevelT((eye, Vector3.Normalize(beside - eye)), v, TestVehicles.Hold));
        Assert.Null(VehiclePicks.LevelT((target - new Vector3(0, 30, 0), Vector3.UnitY), v, TestVehicles.Hold));
        Assert.Null(VehiclePicks.LevelT(ray, v, 3));
    }

    [Fact]
    public void NothingIsBuiltInAStairwellOnStairsOrOnTheirLandingsOnAnyLevel()
    {
        var v = HoldTruck(open: true, new Vector3(40, 1000, 20), yaw: 0.4f);
        bool On(float x, float y, float z, int level) => VehicleDisplay.OnStairs(v, v.World(new Vector3(x, y, z)), level);

        // The main deck: the stairwell and the landing at the stairs' head; beside them, and over the hold's landing, free.
        Assert.True(On(5, TestVehicles.UpperDeck, 0, 0));
        Assert.True(On(5, TestVehicles.UpperDeck, 15, 0));
        Assert.False(On(-6, TestVehicles.UpperDeck, 0, 0));
        Assert.False(On(5, TestVehicles.UpperDeck, -15, 0));
        // The hold: under the stairs where they are too low to walk under and the landing at their foot; beside them, free.
        Assert.True(On(5, TestVehicles.HoldHeight, -8, TestVehicles.Hold));
        Assert.True(On(5, TestVehicles.HoldHeight, -15, TestVehicles.Hold));
        Assert.False(On(-6, TestVehicles.HoldHeight, 12, TestVehicles.Hold));
        var small = new VehicleSnapshot(new VehicleId(2), TestVehicles.DeckTruckDefinition, Vector3.Zero, Quaternion.Identity, [], []);
        Assert.False(VehicleDisplay.OnStairs(small, new Vector3(0, TestVehicles.DeckHeight, 0), 0));
    }
}
