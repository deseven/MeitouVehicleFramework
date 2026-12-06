using System.Numerics;
using Trucks = VehicleFramework.Tests.Simulation.TestVehicles;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// Walking over a level of a deck of several levels (<see cref="DeckWalkMap"/>): a way is found over any shape of areas, round the stairwells,
/// the room under the stairs and the body boxes, and the walker's footprint stays on the level all along it; following a way and finding the next
/// stairs allocate nothing.
/// </summary>
public class DeckWalkMapTests
{
    /// <summary>
    /// A person's footprint radius (the engine's default).
    /// </summary>
    const float Radius = 4;

    static DeckArea Area(float x0, float z0, float x1, float z1) => new(new Vector2(x0, z0), new Vector2(x1, z1));

    /// <summary>
    /// A deck with a hold shaped as a U: two arms joined at their foot (the arms' tips near each other across the gap between them).
    /// </summary>
    static readonly DeckDefinition UDeck = new(new Vector2(-20, -20), new Vector2(20, 20), 0)
    {
        Levels = [new DeckLevel(-1, -25) { Areas = [Area(-20, -20, -10, 20), Area(-20, -20, 20, -10), Area(10, -20, 20, 20)] }],
    };

    /// <summary>
    /// Whether the square of half side <paramref name="radius"/> round (x, z) lies on <paramref name="areas"/>, sampled every half unit (apart from
    /// the map's own reckoning).
    /// </summary>
    static bool OnAreas(IReadOnlyList<DeckArea> areas, Vector2 at, float radius)
    {
        for (float dz = -radius; dz <= radius + 1e-3f; dz += 0.5f)
            for (float dx = -radius; dx <= radius + 1e-3f; dx += 0.5f)
                if (!areas.Any(a => a.Holds(at + new Vector2(dx, dz)))) return false;

        return true;
    }

    /// <summary>
    /// The points every quarter unit along a way from <paramref name="from"/>.
    /// </summary>
    static IEnumerable<Vector2> Along(Vector2 from, List<Vector2> way)
    {
        var at = from;
        foreach (var next in way)
        {
            float length = Vector2.Distance(at, next);
            for (float s = 0; s < length; s += 0.25f) yield return Vector2.Lerp(at, next, s / length);
            at = next;
        }

        yield return at;
    }

    static float Length(Vector2 from, List<Vector2> way)
    {
        float length = 0;
        foreach (var next in way) (length, from) = (length + Vector2.Distance(from, next), next);
        return length;
    }

    [Fact]
    public void AWayFromOneArmOfAUToTheOtherGoesRoundItsFootWithTheWalkerOnTheLevelAllAlong()
    {
        var map = DeckWalkMap.Of(UDeck, -1, [], Radius);
        var (from, to) = (new Vector2(-15, 15), new Vector2(15, 15));
        var way = new List<Vector2>();

        Assert.True(map.Route(from, to, way));
        Assert.Equal(to, way[^1]);
        var areas = UDeck.AreasOf(-1);
        Assert.All(Along(from, way), p => Assert.True(OnAreas(areas, p, Radius), $"off the level at {p}"));
        // Round the foot, pulled tight: down one arm, across and up the other, no longer than the arms and the foot with some slack.
        Assert.InRange(Length(from, way), 60, 95);

        var again = new List<Vector2>();
        Assert.True(map.Route(from, to, again));
        Assert.Equal(way, again);
    }

    [Fact]
    public void AWayOnTheHoldTrucksDeckGoesRoundTheStairwellAndOnlyTheHeadTouchesIt()
    {
        var truck = Trucks.HoldTruckDefinition;
        var deck = truck.Deck!;
        var map = DeckWalkMap.Of(deck, 0, truck.Boxes, Radius);
        var well = DeckCut.On(deck, 0).Single();
        var (from, to) = (new Vector2(-6, -14), new Vector2(6, 14));
        var way = new List<Vector2>();

        Assert.True(map.Route(from, to, way));
        Assert.All(Along(from, way), p => Assert.True(OnAreas(deck.AreasOf(0), p, Radius) && !well.Box.Grow(Radius - 0.01f, well.Open).Inside(p.X, p.Y), $"over the stairwell at {p}"));

        // A point in the stairwell is moved out of it; the stairs' head, at the stairwell's open side, is a place to stand.
        Assert.False(well.Box.Grow(Radius - 0.01f, well.Open).Inside(map.Nearest(new Vector2(5, 0)).X, map.Nearest(new Vector2(5, 0)).Y));
        Assert.Equal(Trucks.StairsTop, map.Nearest(Trucks.StairsTop));
        var foot = DeckWalkMap.Of(deck, Trucks.Hold, truck.Boxes, Radius);
        Assert.Equal(Trucks.StairsBottom, foot.Nearest(Trucks.StairsBottom));
    }

    [Fact]
    public void ALevelCutInTwoIsNotOneFloorAndNoWayCrossesTheCut()
    {
        var deck = new DeckDefinition(new Vector2(-10, -40), new Vector2(10, 40), 0)
        {
            Levels = [new DeckLevel(-1, -25) { Areas = [Area(-10, -40, 10, 40)] }, new DeckLevel(1, 25) { Areas = [Area(-9.5f, 0, 3.5f, 40)] }],
            Stairs = [new DeckStairs(-1, new Vector2(3, -30), 0, new Vector2(3, -5)), new DeckStairs(0, new Vector2(-3, 5), 1, new Vector2(-3, 30))],
        };
        var map = DeckWalkMap.Of(deck, 1, [], 0);

        Assert.False(map.Joined());
        Assert.False(map.Route(new Vector2(0, 2), new Vector2(0, 35), []));
        Assert.True(DeckWalkMap.Of(deck, 0, [], 0).Joined());
    }

    [Fact]
    public void FollowingAWayAndFindingTheNextStairsAllocateNothing()
    {
        var deck = Trucks.HoldTruckDefinition.Deck!;
        var place = new DeckPlace(new VehicleId(1), new Vector3(0, 0, 0), 0) { Route = [new(0, 10), new(10, 10), new(10, 20)], RouteCount = 3 };
        VehicleDecks.Follow(place, 0.1f);
        _ = deck.NextStairs(0, Trucks.Hold);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < 200; k++)
        {
            VehicleDecks.Follow(place, 0.1f);
            _ = deck.NextStairs(0, Trucks.Hold);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(new Vector3(10, 0, 10.1f), place.Local, new Vector3Comparer(1e-3f));
    }

    sealed class Vector3Comparer(float tolerance) : IEqualityComparer<Vector3>
    {
        public bool Equals(Vector3 a, Vector3 b) => Vector3.Distance(a, b) <= tolerance;
        public int GetHashCode(Vector3 v) => 0;
    }
}
