using System.Numerics;
using static VehicleFramework.Vehicles.BodySpace;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The legs of a trip on a carrier's deck (<see cref="DeckTrip.Leg"/>, <see cref="DeckTrip.Rest"/>) handed to the driver one at a time, kept in
/// the carrier's space and put in the world each tick. Serial phases.
/// </summary>
internal static class DeckLegs
{
    /// <summary>
    /// The crawl a vehicle turns about at (units per second).
    /// </summary>
    const float TurnPace = 15;
    /// <summary>
    /// How far from where its next leg starts (units) and turned off its way there (radians, about 20 degrees) a vehicle turning about may
    /// stand to drive it as planned; farther, its way is planned again from where it is.
    /// </summary>
    const float OffLeg = 8, OffTurn = 0.35f;

    /// <summary>
    /// A turn about's way as legs of the carrier's space on its floor.
    /// </summary>
    public static List<DeckTrip.TurnLeg> Of(DeckWays ways, List<DeckTurns.Segment> segments) =>
        [.. segments.Select(g => new DeckTrip.TurnLeg([.. ways.OnFloor(g.Points)], g.Way, g.Facing))];

    /// <summary>
    /// A turn about's legs (the carrier's space) kept and the first driven; off the deck the last goes out past the ramp's foot.
    /// </summary>
    public static void Start(Vehicle v, Vehicle c, DeckTrip trip, List<DeckTrip.TurnLeg> legs)
    {
        trip.Rest = legs;
        Next(v, c, trip);
    }

    /// <summary>
    /// The next of a turn about's legs driven from where the body stands (at a crawl but for the last one out).
    /// </summary>
    public static void Next(Vehicle v, Vehicle c, DeckTrip trip)
    {
        var leg = trip.Rest[0];
        trip.Rest.RemoveAt(0);
        trip.Out = trip.Kind == DeckTripKind.Leave && trip.Rest.Count == 0;
        Drive(v, c, trip, [Local(c, v.Position), .. leg.Points.Skip(1)], leg.Way, trip.Out ? float.MaxValue : TurnPace);
    }

    /// <summary>
    /// Whether the body stands where <paramref name="leg"/> starts, near enough and facing its way (<see cref="OffLeg"/>, <see cref="OffTurn"/>).
    /// </summary>
    public static bool AtStart(Vehicle v, Vehicle c, DeckTrip.TurnLeg leg)
    {
        var forward = Facing(c, v);
        return Vector2.Distance(Flat(Local(c, v.Position)), Flat(leg.Points[0])) <= OffLeg && Vector2.Dot(forward, leg.Facing) >= MathF.Cos(OffTurn);
    }

    /// <summary>
    /// The leg <paramref name="leg"/> (the carrier's space) driven <paramref name="way"/> (1 forward, -1 backing), no faster than
    /// <paramref name="pace"/> besides the crawl.
    /// </summary>
    public static void Drive(Vehicle v, Vehicle c, DeckTrip trip, List<Vector3> leg, sbyte way, float pace = float.MaxValue)
    {
        var route = v.Route;
        // A point within a stretch's turning room of the one before it adds only a twist: the later one stands for both.
        for (int k = leg.Count - 1; k > 1; k--)
            if (Vector2.Distance(Flat(leg[k]), Flat(leg[k - 1])) < 2 * DeckWays.Cell) leg.RemoveAt(k - 1);

        (trip.Leg, trip.Driving) = ([.. leg], true);
        var final = route.Final;
        route.Set(InWorld(c, leg[^1]));
        (route.Final, route.Trip, route.Forced, route.Pace, trip.Way) = (final, trip, way, pace, way);
        Put(v, c);
        RouteTrace.DeckLeg(v, $"{trip.Kind} replans={trip.Replans} rest={trip.Rest.Count}", way, route.Path);
    }

    /// <summary>
    /// The leg (<see cref="DeckTrip.Leg"/>) put in the world where its carrier <paramref name="c"/> stands now: the path and its goal.
    /// </summary>
    public static void Put(Vehicle v, Vehicle c)
    {
        var trip = v.Route.Trip!;
        var path = new Vector3[trip.Leg.Length];
        for (int k = 0; k < path.Length; k++) path[k] = InWorld(c, trip.Leg[k]);
        (v.Route.Path, v.Route.Goal) = (path, path[^1]);
    }

    /// <summary>
    /// Backing when the leg's first point a body's length away lies well behind the vehicle, else forward (one off to the side is turned into
    /// driving on).
    /// </summary>
    public static sbyte Way(Vehicle v, Vehicle c, List<Vector3> leg)
    {
        var first = Flat(v.Forward);
        for (int k = 1; k < leg.Count; k++)
        {
            first = Flat(InWorld(c, leg[k]) - v.Position);
            if (first.Length() >= v.Definition.Size.Z) break;
        }

        if (first.LengthSquared() < 1e-6f) return 1;

        return Vector2.Dot(Vector2.Normalize(first), Vector2.Normalize(Flat(v.Forward))) >= -0.5f ? (sbyte)1 : (sbyte)-1;
    }
}
