using System.Numerics;
using static VehicleFramework.Vehicles.BodySpace;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Driving aboard a carrier (a vehicle with a deck and ramps), about on its deck and off it, for a ground vehicle without a deck of its own.
/// A move order's goal is kept (<see cref="VehicleRoute.Final"/>) and reached in stages, each planned when the one before ends; the trip's
/// state is <see cref="VehicleRoute.Trip"/>. Every stage on the carrier is one leg (<see cref="DeckTrip.Leg"/>) kept in the carrier's space,
/// put in the world each tick (<see cref="Follow"/>) and driven at a crawl the way it is given (<see cref="VehicleRoute.Forced"/>): no search,
/// no avoidance, no arrival slack; the deck's own grid (<see cref="DeckWays"/>) finds its way and the place it ends at.
/// <para>Aboard: the lowered ramp the vehicle fits through whose foot is on ground it drives on, the cheapest of its way to the ramp, over the
/// deck and from the goal (else refused with the reason); it drives as usual to an approach point on a lane straight out from the ramp, two body
/// lengths and more past its foot (one behind another in line when others wait for the same ramp), and waits there for its turn: one vehicle at
/// a time drives on or off a carrier's deck. Then it crawls straight up the ramp onto the deck and on to the free place nearest the goal it fits
/// on (whole on one floor, nothing in its way at its height, off every ramp's way in), up a slope to a raised level when its width goes up it.
/// One that reaches the approach point facing away first drives along the lane to come round (<see cref="MaxLineups"/>), so it goes up nose
/// first. Where the deck has room it parks facing a ramp's way out: its way there is a pose search (<see cref="DeckTurns"/>: arcs ahead,
/// straight legs backing, turned about in points), driven one leg at a time and planned again from where it got to when it is off the next.
/// With no room to turn it parks as it comes (the grid's place).</para>
/// <para>Off: to a lowered ramp it fits through whose foot is on dry ground it climbs away from (<see cref="RampLanes.Climbs"/>), nose first wherever a
/// pose search finds it a pose facing down the ramp, turned about on the deck where it has to (on purpose: backing up a bank off a ramp, a car
/// stalled and slid into the lake); only where none is found the deck's grid way, backing when that starts behind it. Then on as usual. A bank too
/// steep for it past every ramp keeps it aboard with that reason. Blocked in by others leaving it waits a while, else it is refused. About on the
/// deck: the grid way to the free place nearest the goal. With no ramp down (the deck closed: carried) every order is refused and the vehicle stays
/// where it is.</para>
/// <para>The driver's stuck escape on such a leg backs off straight along it (<see cref="VehicleDriver"/>): swung, it went over a ramp's side.</para>
/// <para>Which ramp: <see cref="RampChoice"/>; the lanes over it: <see cref="RampLanes"/>; where it stands then: <see cref="DeckParking"/>; whose turn it
/// is: <see cref="DeckTraffic"/>; its legs: <see cref="DeckLegs"/>.</para>
/// Serial phases.
/// </summary>
internal static class VehicleDeckRoutes
{
    /// <summary>
    /// How fast a vehicle at its approach point may still go to start its leg up the ramp (units per second).
    /// </summary>
    const float Slow = 30;
    /// <summary>
    /// How near its place a vehicle turning about counts as there (units), and how many times its way is planned again from where it got to, one
    /// leg driven each time.
    /// </summary>
    const float Settle = 5;
    const int MaxReplans = 10;
    /// <summary>
    /// How many times a vehicle at its approach point not along its lane is driven along it to come to face the ramp before it goes up as it
    /// stands.
    /// </summary>
    const int MaxLineups = 3;

    #region Orders

    /// <summary>
    /// A move order's goal for <paramref name="v"/>: where it leads aboard, off or about a deck, kept as the order's
    /// (<see cref="VehicleRoute.Final"/>) and its first stage planned; else simply driven to, on the way it has until the new one is found. Under
    /// direct control (<paramref name="steer"/>) it is driven to straight, over ramps and decks too, and nothing is planned. One that tows is refused
    /// the stages: turning about on a deck takes backing (user).
    /// </summary>
    public static void Start(World world, VehicleSystem system, Vehicle v, Vector3 goal, bool steer = false)
    {
        var route = v.Route;
        if (!steer && Staged(system, v, goal))
        {
            if (v.Towing is { Definition: var towed })
            {
                Refuse(world, system, v, Texts.Tr("{1} can't drive onto or off a deck with {2} attached.", VehicleSystem.Who(world, v), towed.Text(towed.Name)));
                return;
            }

            route.Set(null);
            route.Final = goal;
            Plan(world, system, v);
            return;
        }

        var kept = route.Keep();
        route.Set(goal);
        route.Resume(kept, steer);
    }

    /// <summary>
    /// Whether an order takes <paramref name="v"/> to <paramref name="goal"/> in stages: a ground vehicle without a deck of its own that stands on a
    /// carrier's deck or is sent onto one.
    /// </summary>
    static bool Staged(VehicleSystem system, Vehicle v, Vector3 goal) =>
        v.Definition.Deck is null && v.Definition.Medium == VehicleMedium.Ground && (Standing(system, v) is not null || Holding(system, v, goal) is not null);

    /// <summary>
    /// Whether a move to <paramref name="goal"/> takes <paramref name="v"/> aboard a carrier (<see cref="Holding"/>).
    /// </summary>
    public static bool Onto(VehicleSystem system, Vehicle v, Vector3 goal) =>
        v.Definition.Deck is null && v.Definition.Medium == VehicleMedium.Ground && Holding(system, v, goal) is not null;

    /// <summary>
    /// Whether <paramref name="v"/> stands on a carrier's deck.
    /// </summary>
    public static bool Aboard(VehicleSystem system, Vehicle v) => v.Definition.Deck is null && Standing(system, v) is not null;

    /// <summary>
    /// Whether <paramref name="goal"/> lies on <paramref name="c"/>'s own deck (its floor's outline in its x and z): a move there is no move of
    /// its own.
    /// </summary>
    public static bool OwnDeck(Vehicle c, Vector3 goal) => c.Definition.Deck?.FloorAt(Flat(Local(c, goal))) is not null;

    /// <summary>
    /// No way found to <paramref name="v"/>'s approach point aboard (a steep or blocked shore before the ramp): its next one nearer the ramp's foot,
    /// planned anew; false (the order given up as any other) once the nearest one failed too.
    /// </summary>
    public static bool Closer(Vehicle v)
    {
        var route = v.Route;
        if (route.Trip is not { Kind: DeckTripKind.Board, Driving: false } trip || trip.Closer >= 1) return false;

        trip.Closer++;
        route.Arrive(v);
        return true;
    }

    /// <summary>
    /// The next stage of the order's goal once the last one ended (<see cref="VehicleRoute.Arrive"/>), or the wait for one's turn: off the deck it
    /// stands on, about on it, aboard the carrier whose deck holds the goal, or as usual; nothing more once its leg on a deck is driven.
    /// </summary>
    public static void Plan(World world, VehicleSystem system, Vehicle v)
    {
        var route = v.Route;
        if (route.Final is not { } final) return;

        if (route.Trip is { Driving: true } done)
        {
            // The next leg of a turn about where the last one ended near its start, else its way planned again from there.
            if (done is { Turning: true, Out: false } && system.Find(done.Carrier) is { Destroyed: false } carrier)
            {
                if (done.Rest.Count > 0 && (DeckLegs.AtStart(v, carrier, done.Rest[0]) || done.Replans >= MaxReplans))
                {
                    DeckLegs.Next(v, carrier, done);
                    return;
                }

                if (done.Replans < MaxReplans && Turn(world, system, v, carrier, done)) return;

                // No way on nose first from here: off as any vehicle standing on the deck.
                if (done.Kind == DeckTripKind.Leave)
                {
                    route.Trip = null;
                    Leave(world, system, v, carrier, final);
                    return;
                }
            }

            route.Trip = null;
            // Parked: the order is done.
            if (done.Kind != DeckTripKind.Leave)
            {
                route.Final = null;
                return;
            }

            // Off the deck: on as usual, or aboard another carrier.
            if (Holding(system, v, final) is { } next && next.Id != done.Carrier)
            {
                Board(world, system, v, next, final);
                return;
            }

            route.Final = null;
            route.Set(final);
            return;
        }

        var on = Standing(system, v);
        var into = Holding(system, v, final);
        if (on is not null)
        {
            if (!on.DeckOpen) Refuse(world, system, v, Texts.Tr("{1} stays on {2}'s deck: no ramp is down.", VehicleSystem.Who(world, v), RampChoice.Name(on)));
            else if (into == on) Move(world, system, v, on, final);
            else Leave(world, system, v, on, final);
            return;
        }

        if (into is not null)
        {
            Board(world, system, v, into, final);
            return;
        }

        (route.Final, route.Trip) = (null, null);
        route.Set(final);
    }

    /// <summary>
    /// Before its driver drives: a leg on a deck put where its carrier has it now; dropped when the carrier or its ramp is gone. One on its way
    /// to a ramp whose turn has not come stops once near enough (<see cref="DeckTraffic.Waits"/>).
    /// </summary>
    public static void Follow(World world, VehicleSystem system, Vehicle v)
    {
        var route = v.Route;
        if (route.Trip is { Kind: DeckTripKind.Board, Driving: false } coming)
        {
            if (route.Goal is not null && system.Find(coming.Carrier) is { } carrier && DeckTraffic.Waits(world, system, v, carrier, coming)) route.Arrive(v);
            return;
        }

        if (route.Trip is not { Driving: true } trip) return;

        if (system.Find(trip.Carrier) is not { Destroyed: false } c || (trip.Ramp >= 0 ? !RampLanes.Open(c, trip.Ramp) : !c.DeckOpen))
        {
            route.Set(null);
            return;
        }

        DeckLegs.Put(v, c);
    }

    #endregion

    #region Stages

    /// <summary>
    /// Aboard <paramref name="c"/> toward <paramref name="goal"/>: the ramp chosen, to its approach point, the wait for its turn there, then the leg
    /// up the ramp to its place.
    /// </summary>
    static void Board(World world, VehicleSystem system, Vehicle v, Vehicle c, Vector3 goal)
    {
        var route = v.Route;
        var trip = route.Trip;
        if (trip is not { Kind: DeckTripKind.Board } || trip.Carrier != c.Id || !RampLanes.Open(c, trip.Ramp))
        {
            if (!c.DeckOpen)
            {
                Refuse(world, system, v, Texts.Tr("{1} can't drive aboard {2}: no ramp is down.", VehicleSystem.Who(world, v), RampChoice.Name(c)));
                return;
            }

            if (RampChoice.Aboard(world, system, v, c, goal, out string why) is not { } choice)
            {
                Refuse(world, system, v, why);
                return;
            }

            route.Trip = trip = new DeckTrip
            {
                Carrier = c.Id, Kind = DeckTripKind.Board, Ramp = choice.Ramp, Across = choice.Across, Queue = DeckTraffic.Queued(system, v, c, choice.Ramp),
            };
        }

        if (DeckTraffic.Waits(world, system, v, c, trip)) return;

        var approach = RampLanes.Approach(world, c, v, trip);
        sbyte way = RampLanes.Lined(v, c, trip, approach, out bool there);
        if (!there)
        {
            // Kept as it is: moved off to where the body has room, it lay beside the carrier, past the ramp, or beyond the shore.
            (route.Goal, route.Placed) = (approach, true);
            return;
        }

        if (v.Awaits || DeckTraffic.Busy(system, v, c) || DeckTraffic.Behind(system, v, trip)) return;

        // Facing away and off the lane: driven as usual along it first, from the approach point to the line-up point and back, so it comes
        // to face the ramp or to stand straight in front of it.
        if (way == 0 && trip.Lineups < MaxLineups)
        {
            trip.Lineups++;
            var line = RampLanes.OnGround(world, c, c.Definition.Ramps[trip.Ramp], trip.Across, RampLanes.LineUp(c, trip.Ramp, v));
            (route.Goal, route.Placed) = (Vector2.Distance(Flat(v.Position), Flat(line)) > v.Definition.Radius ? line : approach, true);
            return;
        }

        // Slowed down first: a leg taken at speed swung wide of the plate.
        if (MathF.Abs(v.Speed) > Slow)
        {
            if (route.Goal is not null) route.Arrive(v);
            return;
        }

        GoUp(world, system, v, c, trip, way, goal);
    }

    /// <summary>
    /// From its approach point up the ramp of <paramref name="trip"/> to its place on <paramref name="c"/>'s deck, <paramref name="way"/> as it
    /// stands there (<see cref="RampLanes.Lined"/>; 0: whichever it faces more).
    /// </summary>
    static void GoUp(World world, VehicleSystem system, Vehicle v, Vehicle c, DeckTrip trip, sbyte way, Vector3 goal)
    {
        var ramp = c.Definition.Ramps[trip.Ramp];
        float lineUp = RampLanes.LineUp(c, trip.Ramp, v);
        var ways = DeckWays.Of(world, system, v, c);
        var here = ramp.ToRamp(Local(c, v.Position));
        var inward = Flat(RampLanes.Inward(ramp));
        if (way == 0) way = Vector2.Dot(Toward(c, v.Forward), inward) >= 0 ? (sbyte)1 : (sbyte)-1;
        if (RampLanes.Entry(ways, v, c, trip.Ramp, here.X) is not { } entry)
        {
            Refuse(world, system, v, RampChoice.NoRoom(world, v, c));
            return;
        }

        var foot = RampLanes.Point(ramp, entry.Across, -RampLanes.Past(c, trip.Ramp), ramp.Edge(1, c.Ramps[trip.Ramp].Fit).Y);
        var lane = new List<Vector3> { Local(c, v.Position) };
        // Onto the lane half a body out from the foot first: it comes onto the plate straight, not round the corner over its side.
        if (-here.Z > lineUp + DeckWays.Cell) lane.Add(Local(c, RampLanes.OnGround(world, c, ramp, entry.Across, lineUp)));

        lane.Add(foot);
        var inside = Flat(RampLanes.Point(ramp, entry.Across, entry.Depth, 0));
        var goalAt = Flat(Local(c, goal));
        // Parked facing a ramp it leaves by nose first, turned about on the deck where it has room; else as it comes in.
        var turns = new DeckTurns(ways, v.Definition, inside, way * inward, way);
        if (DeckParking.FacingOut(ways, turns, v, c, goalAt, 0) is { } park)
        {
            var segments = turns.Way(park.Pose);
            if (segments.Count == 0 || segments[0].Way != way) segments.Insert(0, new DeckTurns.Segment([inside], way, way * inward));
            lane.AddRange(ways.OnFloor(segments[0].Points));
            (trip.Spot, trip.Turning, trip.Rest) = (park.Print, true, DeckLegs.Of(ways, segments[1..]));
            DeckLegs.Drive(v, c, trip, lane, way);
            return;
        }

        if (DeckParking.Spot(ways, ways.Spread([entry.Cell]), v, c, goalAt, way * inward) is not { } spot)
        {
            Refuse(world, system, v, RampChoice.NoRoom(world, v, c));
            return;
        }

        lane.AddRange(ways.OnFloor(spot.Way));
        trip.Spot = spot.Print;
        DeckLegs.Drive(v, c, trip, lane, way);
    }

    /// <summary>
    /// Off <paramref name="c"/>'s deck toward <paramref name="goal"/>: over the deck to the ramp chosen, down it and out past its foot, once no
    /// other vehicle drives on the deck.
    /// </summary>
    static void Leave(World world, VehicleSystem system, Vehicle v, Vehicle c, Vector3 goal)
    {
        var route = v.Route;
        if (route.Trip is not { Kind: DeckTripKind.Leave } trip || trip.Carrier != c.Id)
            route.Trip = trip = new DeckTrip { Carrier = c.Id, Kind = DeckTripKind.Leave, Ramp = -1 };

        if (world.Tick < trip.Again || DeckTraffic.Busy(system, v, c)) return;

        var usable = RampChoice.Off(world, system, v, c, goal, out string? why);
        if (why is not null)
        {
            Refuse(world, system, v, why);
            return;
        }

        var ways = DeckWays.Of(world, system, v, c);
        var here = Flat(Local(c, v.Position));
        var forward = Facing(c, v);
        if (RampChoice.NoseFirst(ways, v, c, here, forward, usable, 0) is { } ahead)
        {
            if (v.Awaits)
            {
                DeckTraffic.Later(world, trip);
                return;
            }

            (trip.Ramp, trip.Turning) = (ahead.Ramp, true);
            DeckLegs.Start(v, c, trip, ahead.Legs);
            return;
        }

        if (RampChoice.AsItStands(ways, v, c, here, forward, usable) is not { } chosen)
        {
            if (!DeckTraffic.Blocked(world, system, v, c, trip))
                Refuse(world, system, v, Texts.Tr("{1} can't get off {2}'s deck: its way to a ramp is blocked.", VehicleSystem.Who(world, v), RampChoice.Name(c)));
            return;
        }

        if (v.Awaits)
        {
            DeckTraffic.Later(world, trip);
            return;
        }

        trip.Ramp = chosen.Ramp;
        DeckLegs.Drive(v, c, trip, chosen.Leg, DeckLegs.Way(v, c, chosen.Leg));
    }

    /// <summary>
    /// About on <paramref name="c"/>'s deck to the free place nearest <paramref name="goal"/>, once no other vehicle drives on it.
    /// </summary>
    static void Move(World world, VehicleSystem system, Vehicle v, Vehicle c, Vector3 goal)
    {
        var route = v.Route;
        if (route.Trip is not { Kind: DeckTripKind.Move } trip || trip.Carrier != c.Id)
            route.Trip = trip = new DeckTrip { Carrier = c.Id, Kind = DeckTripKind.Move, Ramp = -1 };

        if (world.Tick < trip.Again || DeckTraffic.Busy(system, v, c)) return;

        var ways = DeckWays.Of(world, system, v, c);
        var here = Flat(Local(c, v.Position));
        if (ways.NearestOpen(here, v.Definition.Size.Z) is not int start
            || DeckParking.Spot(ways, ways.Spread([start]), v, c, Flat(Local(c, goal)), Facing(c, v)) is not { } spot)
        {
            if (DeckTraffic.Blocked(world, system, v, c, trip)) return;

            Refuse(world, system, v, RampChoice.NoRoom(world, v, c));
            return;
        }

        // Where it stands already.
        if (Vector2.Distance(spot.Print.Centre, here) < DeckWays.Cell)
        {
            (route.Final, route.Trip) = (null, null);
            return;
        }

        if (v.Awaits)
        {
            DeckTraffic.Later(world, trip);
            return;
        }

        var leg = new List<Vector3> { Local(c, v.Position) };
        leg.AddRange(ways.OnFloor(spot.Way.Skip(spot.Way.Count > 1 ? 1 : 0)));
        trip.Spot = spot.Print;
        DeckLegs.Drive(v, c, trip, leg, DeckLegs.Way(v, c, leg));
    }

    /// <summary>
    /// A leg of a turn about driven: its way planned again from where the body got to (it never follows the arcs exactly), its next leg driven;
    /// false once it stands at its place (aboard or about), or its way off can't be found from there (it is planned as a new leave).
    /// </summary>
    static bool Turn(World world, VehicleSystem system, Vehicle v, Vehicle c, DeckTrip trip)
    {
        trip.Replans++;
        var ways = DeckWays.Of(world, system, v, c);
        var here = Flat(Local(c, v.Position));
        var forward = Facing(c, v);
        if (trip.Kind == DeckTripKind.Leave)
        {
            if (RampChoice.NoseFirst(ways, v, c, here, forward, [(trip.Ramp, 0)], trip.Way) is not { } ahead) return false;

            DeckLegs.Start(v, c, trip, ahead.Legs);
            return true;
        }

        // Parked where it got to when that faces out with room round it within half a body of its place: chasing the place itself, it shuffled.
        // Its body, not its room, kept out of a ramp's way in, and half the room round it: the place was planned with all of it.
        var body = new DeckWays.Footprint(here, forward, trip.Spot.Half);
        if (Vector2.Distance(here, trip.Spot.Centre) <= MathF.Max(Settle, v.Definition.Size.Z / 2) && DeckParking.FacesOut(v, c, forward) && !DeckParking.InWay(c, v, body)
            && ways.Fits(body with { Half = body.Half + new Vector2(DeckParking.ParkGap / 2) })) return false;

        var turns = new DeckTurns(ways, v.Definition, here, forward, trip.Way);
        // Toward the place first planned, which stays taken for the others.
        if (DeckParking.FacingOut(ways, turns, v, c, trip.Spot.Centre, Settle) is not { } park || turns.Way(park.Pose) is not { Count: > 0 } segments) return false;

        DeckLegs.Start(v, c, trip, DeckLegs.Of(ways, segments));
        return true;
    }

    /// <summary>
    /// The order refused: the player is told why and the vehicle stays.
    /// </summary>
    static void Refuse(World world, VehicleSystem system, Vehicle v, string why) => system.Refuse(world, v, why);

    #endregion

    #region Carriers

    /// <summary>
    /// The carrier whose deck <paramref name="v"/> stands on (open or closed), or null.
    /// </summary>
    static Vehicle? Standing(VehicleSystem system, Vehicle v)
    {
        foreach (var c in system.All)
            if (c != v && Carrier(c) && VehicleLoads.OnDeck(v, c)) return c;

        return null;
    }

    /// <summary>
    /// The carrier whose deck lies under <paramref name="goal"/> (its floor's outline in the carrier's x and z, whatever the goal's height: a
    /// point picked on a deck may lie on the ground or the water under it), or null. Not one in the air.
    /// </summary>
    static Vehicle? Holding(VehicleSystem system, Vehicle v, Vector3 goal)
    {
        foreach (var c in system.All)
            if (c != v && Carrier(c) && !c.Aloft && c.Definition.Deck!.FloorAt(Flat(Local(c, goal))) is not null) return c;

        return null;
    }

    /// <summary>
    /// Whether <paramref name="c"/> carries vehicles: it has a deck and a ramp and is no wreck.
    /// </summary>
    static bool Carrier(Vehicle c) => c.Definition is { Deck: not null, Ramps.Count: > 0 } && !c.Destroyed;

    #endregion
}
