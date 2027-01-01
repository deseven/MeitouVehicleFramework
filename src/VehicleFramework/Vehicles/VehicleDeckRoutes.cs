using System.Numerics;
using Meitou.Data.World;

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
/// <para>Off: to a lowered ramp it fits through whose foot is on dry ground it climbs away from (<see cref="Climbs"/>), nose first wherever a
/// pose search finds it a pose facing down the ramp, turned about on the deck where it has to (on purpose: backing up a bank off a ramp, a car
/// stalled and slid into the lake); only where none is found the deck's grid way, backing when that starts behind it. Then on as usual. A bank too
/// steep for it past every ramp keeps it aboard with that reason. Blocked in by others leaving it waits a while, else it is refused. About on the
/// deck: the grid way to the free place nearest the goal. With no ramp down (the deck closed: carried) every order is refused and the vehicle stays
/// where it is.</para>
/// <para>The driver's stuck escape on such a leg backs off straight along it (<see cref="VehicleDriver"/>): swung, it went over a ramp's side.</para>
/// Serial phases.
/// </summary>
internal static class VehicleDeckRoutes
{
    /// <summary>
    /// How many body lengths past the ramp's foot (and the body's half length) the approach point lies, so the straight leg has room to bring the
    /// body onto its lane before the plate; how near it a vehicle counts as there (units past its radius); how far apart the vehicles waiting in
    /// line for one ramp stand (units past a body's length).
    /// </summary>
    const float RunIn = 2, Near = 40, QueueGap = 15;
    /// <summary>
    /// How fast a vehicle at its approach point may still go to start its leg up the ramp (units per second).
    /// </summary>
    const float Slow = 30;
    /// <summary>
    /// The steepest ground (rise per unit) the way out to the approach point keeps to: past it (a bank, a drop) the point is nearer the foot.
    /// </summary>
    const float Rise = 0.3f;
    /// <summary>
    /// How far past the ramp's foot a vehicle leaving ends its leg (units past its half length).
    /// </summary>
    const float ExitGap = 5;
    /// <summary>
    /// The room kept round a parked body (units), and how far in from a ramp's hinge past a body's length no place is taken (its way in).
    /// </summary>
    const float ParkGap = 6, ZoneGap = 10;
    /// <summary>
    /// How many places nearest the goal are tried before the deck counts as full, those in a ramp's way in left out: beside a wide ramp they
    /// alone were more, and an empty deck was full.
    /// </summary>
    const int SpotTries = 2000;
    /// <summary>
    /// The seconds a vehicle blocked in on a deck while others leave or drive waits for a way out.
    /// </summary>
    const float BlockedWait = 30;
    /// <summary>
    /// The seconds between two looks for a way on a deck while it, or one that may be in its way, waits for steam (<see cref="Later"/>).
    /// </summary>
    const float LaterSeconds = 2;
    /// <summary>
    /// How far past the side of a ramp's opening a vehicle in front of it may stand (units) and turned off its way (radians, about 30 degrees) to
    /// count as at its approach point.
    /// </summary>
    const float LaneSlack = 10, LaneTurn = 0.5f;
    /// <summary>
    /// How far a vehicle at its approach point may face away from the ramp (the cosine past a right angle, about 107 degrees) and still turn
    /// onto its lane driving ahead: backed up a ramp from across its lane, a car swung off its side.
    /// </summary>
    const float AcrossLane = 0.3f;
    /// <summary>
    /// How far off a ramp's way out a parked body may face and still count as facing it (radians, about 30 degrees), and how far off it one
    /// leaving nose first may start straight down it (about 10 degrees).
    /// </summary>
    const float FaceOut = 0.5f, LeaveFace = 0.18f;
    /// <summary>
    /// How near its place a vehicle turning about counts as there (units), the crawl it turns about at (units per second) and how many times
    /// its way is planned again from where it got to, one leg driven each time.
    /// </summary>
    const float Settle = 5, TurnPace = 15;
    const int MaxReplans = 10;
    /// <summary>
    /// How many times a vehicle at its approach point not along its lane is driven along it to come to face the ramp before it goes up as it
    /// stands.
    /// </summary>
    const int MaxLineups = 3;
    /// <summary>
    /// How far from where its next leg starts (units) and turned off its way there (radians, about 20 degrees) a vehicle turning about may
    /// stand to drive it as planned; farther, its way is planned again from where it is.
    /// </summary>
    const float OffLeg = 8, OffTurn = 0.35f;

    #region Orders

    /// <summary>
    /// A move order's goal for <paramref name="v"/>: where it leads aboard, off or about a deck, kept as the order's
    /// (<see cref="VehicleRoute.Final"/>) and its first stage planned; else simply driven to, on the way it has until the new one is found. Under
    /// direct control (<paramref name="steer"/>) it is driven to straight, over ramps and decks too, and nothing is planned.
    /// </summary>
    public static void Start(World world, VehicleSystem system, Vehicle v, Vector3 goal, bool steer = false)
    {
        var route = v.Route;
        if (!steer && Staged(system, v, goal))
        {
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
                if (done.Rest.Count > 0 && (OnLeg(v, carrier, done.Rest[0]) || done.Replans >= MaxReplans))
                {
                    Next(v, carrier, done);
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
            if (!on.DeckOpen) Refuse(world, system, v, Texts.Tr("{1} stays on {2}'s deck: no ramp is down.", VehicleSystem.Who(world, v), Name(on)));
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
    /// to a ramp whose turn has not come stops once near enough (<see cref="Waits"/>).
    /// </summary>
    public static void Follow(World world, VehicleSystem system, Vehicle v)
    {
        var route = v.Route;
        if (route.Trip is { Kind: DeckTripKind.Board, Driving: false } coming)
        {
            if (route.Goal is not null && system.Find(coming.Carrier) is { } carrier && Waits(world, system, v, carrier, coming)) route.Arrive(v);
            return;
        }

        if (route.Trip is not { Driving: true } trip) return;

        if (system.Find(trip.Carrier) is not { Destroyed: false } c || (trip.Ramp >= 0 ? !RampOpen(c, trip.Ramp) : !c.DeckOpen))
        {
            route.Set(null);
            return;
        }

        Put(v, c);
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
        if (trip is not { Kind: DeckTripKind.Board } || trip.Carrier != c.Id || !RampOpen(c, trip.Ramp))
        {
            if (!c.DeckOpen)
            {
                Refuse(world, system, v, Texts.Tr("{1} can't drive aboard {2}: no ramp is down.", VehicleSystem.Who(world, v), Name(c)));
                return;
            }

            if (Choose(world, system, v, c, goal, out string why) is not { } choice)
            {
                Refuse(world, system, v, why);
                return;
            }

            route.Trip = trip = new DeckTrip
            {
                Carrier = c.Id, Kind = DeckTripKind.Board, Ramp = choice.Ramp, Across = choice.Across, Queue = Queued(system, v, c, choice.Ramp),
            };
        }

        if (Waits(world, system, v, c, trip)) return;

        var approach = Approach(world, c, v, trip);
        var ramp = c.Definition.Ramps[trip.Ramp];
        sbyte way = Lined(v, c, trip, approach, out bool there);
        if (!there)
        {
            // Kept as it is: moved off to where the body has room, it lay beside the carrier, past the ramp, or beyond the shore.
            (route.Goal, route.Placed) = (approach, true);
            return;
        }

        if (v.Awaits || Busy(system, v, c) || Ahead(system, v, trip)) return;

        // Facing away and off the lane: driven as usual along it first, from the approach point to the line-up point and back, so it comes
        // to face the ramp or to stand straight in front of it.
        float lineUp = Past(c, trip.Ramp) + v.Definition.Size.Z / 2;
        if (way == 0 && trip.Lineups < MaxLineups)
        {
            trip.Lineups++;
            var line = World(c, LanePoint(ramp, trip.Across, -lineUp, 0));
            line.Y = world.Walkability.GroundHeight(line.X, line.Z);
            (route.Goal, route.Placed) = (Vector2.Distance(Flat(v.Position), Flat(line)) > v.Definition.Radius ? line : approach, true);
            return;
        }

        // Slowed down first: a leg taken at speed swung wide of the plate.
        if (MathF.Abs(v.Speed) > Slow)
        {
            if (route.Goal is not null) route.Arrive(v);
            return;
        }

        var ways = Ways(world, system, v, c);
        var here = ramp.ToRamp(Local(c, v.Position));
        var inward = Flat(Inward(ramp));
        if (way == 0) way = Vector2.Dot(Flat(Local(c, c.Position + v.Forward) - Local(c, c.Position)), inward) >= 0 ? (sbyte)1 : (sbyte)-1;
        if (Entry(ways, v, c, trip.Ramp, here.X) is not { } entry)
        {
            Refuse(world, system, v, Texts.Tr("There is no room for {1} on {2}'s deck.", VehicleSystem.Who(world, v), Name(c)));
            return;
        }

        var foot = LanePoint(ramp, entry.Across, -Past(c, trip.Ramp), ramp.Edge(1, c.Ramps[trip.Ramp].Fit).Y);
        var lane = new List<Vector3> { Local(c, v.Position) };
        // Onto the lane half a body out from the foot first: it comes onto the plate straight, not round the corner over its side.
        if (-here.Z > lineUp + DeckWays.Cell)
        {
            var at = World(c, LanePoint(ramp, entry.Across, -lineUp, 0));
            lane.Add(Local(c, at with { Y = world.Walkability.GroundHeight(at.X, at.Z) }));
        }

        lane.Add(foot);
        var inside = Flat(LanePoint(ramp, entry.Across, entry.Depth, 0));
        var goalAt = Flat(Local(c, goal));
        // Parked facing a ramp it leaves by nose first, turned about on the deck where it has room; else as it comes in.
        var turns = new DeckTurns(ways, v.Definition, inside, way * inward, way);
        if (Parking(ways, turns, v, c, goalAt, 0) is { } park)
        {
            var segments = turns.Way(park.Pose);
            if (segments.Count == 0 || segments[0].Way != way) segments.Insert(0, new DeckTurns.Segment([inside], way, way * inward));
            lane.AddRange(OnFloor(ways, segments[0].Points));
            (trip.Spot, trip.Turning, trip.Rest) = (park.Print, true, Legs(ways, segments[1..]));
            Drive(v, c, trip, lane, way);
            return;
        }

        if (Spot(ways, ways.Spread([entry.Cell]), v, c, goalAt, way * inward) is not { } spot)
        {
            Refuse(world, system, v, Texts.Tr("There is no room for {1} on {2}'s deck.", VehicleSystem.Who(world, v), Name(c)));
            return;
        }

        lane.AddRange(OnFloor(ways, spot.Way));
        trip.Spot = spot.Print;
        Drive(v, c, trip, lane, way);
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

        if (world.Tick < trip.Again || Busy(system, v, c)) return;

        var ways = Ways(world, system, v, c);
        bool fits = false, dry = false, climbs = false;
        var here = Flat(Local(c, v.Position));
        var forward = Vector2.Normalize(Flat(Local(c, c.Position + v.Forward) - Local(c, c.Position)) + new Vector2(0, 1e-6f));
        var usable = new List<(int Ramp, float On)>();
        for (int i = 0; i < c.Definition.Ramps.Count; i++)
        {
            if (!RampOpen(c, i) || Opening(c, i, v) is null) continue;

            fits = true;
            if (!Dry(world, v, c, i)) continue;

            dry = true;
            if (!Climbs(world, system, v, c, i)) continue;

            climbs = true;
            // The way on from the ramp counts from its middle: among its lanes the one nearest the body's way wins, not the one nearer the goal.
            usable.Add((i, Vector2.Distance(Flat(World(c, LanePoint(c.Definition.Ramps[i], 0, -Past(c, i), 0))), Flat(goal))));
        }

        if (usable.Count > 0 && Ahead(ways, v, c, here, forward, usable, 0) is { } ahead)
        {
            if (v.Awaits)
            {
                Later(world, trip);
                return;
            }

            (trip.Ramp, trip.Turning) = (ahead.Ramp, true);
            DriveFirst(v, c, trip, ahead.Legs);
            return;
        }

        float least = float.MaxValue;
        (List<Vector3> Leg, int Ramp)? best = null;
        var spread = ways.NearestOpen(here, v.Definition.Size.Z) is int start ? ways.Spread([start]) : ((int[] Cost, int[] From)?)null;
        foreach (var (i, on) in usable)
        {
            if (spread is not { } reach) continue;

            var ramp = c.Definition.Ramps[i];
            foreach (var entry in Entries(ways, v, c, i))
            {
                if (reach.Cost[entry.Cell] == DeckWays.NoWay) continue;

                var way = ways.Way(reach.From, entry.Cell);
                var foot = LanePoint(ramp, entry.Across, -Past(c, i), ramp.Edge(1, c.Ramps[i].Fit).Y);
                float deck = DeckWays.Units(reach.Cost[entry.Cell]);
                float cost = deck + on;
                // Backing all the way is slower and blind: its deck counts twice.
                var first = way.Count > 1 ? way[1] - here : Flat(LanePoint(ramp, entry.Across, 0, 0)) - here;
                if (Vector2.Dot(first, forward) < 0) cost += deck;
                if (cost >= least) continue;

                float exit = Past(c, i) + v.Definition.Size.Z / 2 + ExitGap;
                var leg = new List<Vector3> { Local(c, v.Position) };
                leg.AddRange(OnFloor(ways, way.Skip(way.Count > 1 && Vector2.Distance(way[0], here) < DeckWays.Cell ? 1 : 0)));
                leg.Add(foot);
                leg.Add(LanePoint(ramp, entry.Across, -exit, foot.Y));
                (least, best) = (cost, (leg, i));
            }
        }

        if (best is not { } chosen)
        {
            string who = VehicleSystem.Who(world, v);
            if (fits && dry && climbs && Blocked(world, system, v, c, trip)) return;

            Refuse(world, system, v, !fits ? Texts.Tr("{1} doesn't fit through any of {2}'s lowered ramps.", who, Name(c))
                : !dry ? Texts.Tr("{1} can't use {2}'s ramp: it ends in deep water.", who, Name(c))
                : !climbs ? Texts.Tr("{1} can't get off {2}'s deck: the ground past its ramp is too steep.", who, Name(c))
                : Texts.Tr("{1} can't get off {2}'s deck: its way to a ramp is blocked.", who, Name(c)));
            return;
        }

        if (v.Awaits)
        {
            Later(world, trip);
            return;
        }

        trip.Ramp = chosen.Ramp;
        Drive(v, c, trip, chosen.Leg, Way(v, c, chosen.Leg));
    }

    /// <summary>
    /// The way off nose first: over the deck pose by pose (<see cref="DeckTurns"/>, turned about in points where it has to) to where the body
    /// faces one of the <paramref name="usable"/> ramps' way out (within <see cref="LeaveFace"/>) in front of its opening with its band clear
    /// to the hinge, then straight down it and out past its foot; the cheapest of its way and the way on from the ramp. Null when no such pose
    /// is reached (no room to turn: it backs off).
    /// </summary>
    static (List<DeckTrip.TurnLeg> Legs, int Ramp)? Ahead(DeckWays ways, Vehicle v, Vehicle c, Vector2 here, Vector2 forward,
        List<(int Ramp, float On)> usable, sbyte way)
    {
        var turns = new DeckTurns(ways, v.Definition, here, forward, way);
        float least = float.MaxValue, face = MathF.Cos(LeaveFace);
        (int Pose, int Ramp, float Across)? best = null;
        for (int p = 0; p < turns.Count; p++)
        {
            if (!turns.Reached(p)) continue;

            foreach (var (i, on) in usable)
            {
                float cost = turns.Cost(p) + on;
                var ramp = c.Definition.Ramps[i];
                if (cost >= least || Vector2.Dot(turns.Facing(p), Flat(ramp.Outward)) < face) continue;

                var at = turns.At(p);
                var r = ramp.ToRamp(new Vector3(at.X, ramp.Hinge.Y, at.Y));
                if (r.Z < 0 || MathF.Abs(r.X) > Opening(c, i, v)!.Value) continue;
                if (!ways.Band(at, Flat(LanePoint(ramp, r.X, Rim(ramp, c.Definition.Deck!), 0)), v.Definition.HalfWidth + DeckWays.SideGap)) continue;

                (least, best) = (cost, (p, i, r.X));
            }
        }

        if (best is not { } chosen) return null;

        var segments = turns.Way(chosen.Pose);
        var down = c.Definition.Ramps[chosen.Ramp];
        float y = down.Edge(1, c.Ramps[chosen.Ramp].Fit).Y, exit = Past(c, chosen.Ramp) + v.Definition.Size.Z / 2 + ExitGap;
        var end = turns.At(chosen.Pose);
        if (segments.Count == 0 || segments[^1].Way < 0) segments.Add(new DeckTurns.Segment([end], 1, turns.Facing(chosen.Pose)));
        // Straight out: the foot and past it are off the deck's grid, their heights the ramp's.
        var legs = Legs(ways, segments);
        legs[^1] = legs[^1] with { Points = [.. legs[^1].Points, LanePoint(down, chosen.Across, -Past(c, chosen.Ramp), y), LanePoint(down, chosen.Across, -exit, y)] };
        return (legs, chosen.Ramp);
    }

    /// <summary>
    /// About on <paramref name="c"/>'s deck to the free place nearest <paramref name="goal"/>, once no other vehicle drives on it.
    /// </summary>
    static void Move(World world, VehicleSystem system, Vehicle v, Vehicle c, Vector3 goal)
    {
        var route = v.Route;
        if (route.Trip is not { Kind: DeckTripKind.Move } trip || trip.Carrier != c.Id)
            route.Trip = trip = new DeckTrip { Carrier = c.Id, Kind = DeckTripKind.Move, Ramp = -1 };

        if (world.Tick < trip.Again || Busy(system, v, c)) return;

        var ways = Ways(world, system, v, c);
        var here = Flat(Local(c, v.Position));
        var forward = Flat(Local(c, c.Position + v.Forward) - Local(c, c.Position));
        if (ways.NearestOpen(here, v.Definition.Size.Z) is not int start
            || Spot(ways, ways.Spread([start]), v, c, Flat(Local(c, goal)), Vector2.Normalize(forward + new Vector2(0, 1e-6f))) is not { } spot)
        {
            if (Blocked(world, system, v, c, trip)) return;

            Refuse(world, system, v, Texts.Tr("There is no room for {1} on {2}'s deck.", VehicleSystem.Who(world, v), Name(c)));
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
            Later(world, trip);
            return;
        }

        var leg = new List<Vector3> { Local(c, v.Position) };
        leg.AddRange(OnFloor(ways, spot.Way.Skip(spot.Way.Count > 1 ? 1 : 0)));
        trip.Spot = spot.Print;
        Drive(v, c, trip, leg, Way(v, c, leg));
    }

    /// <summary>
    /// A turn about's legs (the carrier's space) kept and the first driven; off the deck the last goes out past the ramp's foot.
    /// </summary>
    static void DriveFirst(Vehicle v, Vehicle c, DeckTrip trip, List<DeckTrip.TurnLeg> legs)
    {
        trip.Rest = legs;
        Next(v, c, trip);
    }

    /// <summary>
    /// The next of a turn about's legs driven from where the body stands (at a crawl but for the last one out).
    /// </summary>
    static void Next(Vehicle v, Vehicle c, DeckTrip trip)
    {
        var leg = trip.Rest[0];
        trip.Rest.RemoveAt(0);
        trip.Out = trip.Kind == DeckTripKind.Leave && trip.Rest.Count == 0;
        Drive(v, c, trip, [Local(c, v.Position), .. leg.Points.Skip(1)], leg.Way, trip.Out ? float.MaxValue : TurnPace);
    }

    /// <summary>
    /// Whether the body stands where <paramref name="leg"/> starts, near enough and facing its way (<see cref="OffLeg"/>, <see cref="OffTurn"/>).
    /// </summary>
    static bool OnLeg(Vehicle v, Vehicle c, DeckTrip.TurnLeg leg)
    {
        var forward = Vector2.Normalize(Flat(Local(c, c.Position + v.Forward) - Local(c, c.Position)) + new Vector2(0, 1e-6f));
        return Vector2.Distance(Flat(Local(c, v.Position)), Flat(leg.Points[0])) <= OffLeg && Vector2.Dot(forward, leg.Facing) >= MathF.Cos(OffTurn);
    }

    /// <summary>
    /// A turn about's way as legs of the carrier's space on its floor.
    /// </summary>
    static List<DeckTrip.TurnLeg> Legs(DeckWays ways, List<DeckTurns.Segment> segments) =>
        [.. segments.Select(g => new DeckTrip.TurnLeg([.. OnFloor(ways, g.Points)], g.Way, g.Facing))];

    /// <summary>
    /// A leg of a turn about driven: its way planned again from where the body got to (it never follows the arcs exactly), its next leg driven;
    /// false once it stands at its place (aboard or about), or its way off can't be found from there (it is planned as a new leave).
    /// </summary>
    static bool Turn(World world, VehicleSystem system, Vehicle v, Vehicle c, DeckTrip trip)
    {
        trip.Replans++;
        var ways = Ways(world, system, v, c);
        var here = Flat(Local(c, v.Position));
        var forward = Vector2.Normalize(Flat(Local(c, c.Position + v.Forward) - Local(c, c.Position)) + new Vector2(0, 1e-6f));
        if (trip.Kind == DeckTripKind.Leave)
        {
            if (Ahead(ways, v, c, here, forward, [(trip.Ramp, 0)], trip.Way) is not { } ahead) return false;

            DriveFirst(v, c, trip, ahead.Legs);
            return true;
        }

        // Parked where it got to when that faces out with room round it within half a body of its place: chasing the place itself, it shuffled.
        // Its body, not its room, kept out of a ramp's way in, and half the room round it: the place was planned with all of it.
        var body = new DeckWays.Footprint(here, forward, trip.Spot.Half);
        if (Vector2.Distance(here, trip.Spot.Centre) <= MathF.Max(Settle, v.Definition.Size.Z / 2) && Facing(v, c, forward) && !InWay(c, v, body)
            && ways.Fits(body with { Half = body.Half + new Vector2(ParkGap / 2) })) return false;

        var turns = new DeckTurns(ways, v.Definition, here, forward, trip.Way);
        // Toward the place first planned, which stays taken for the others.
        if (Parking(ways, turns, v, c, trip.Spot.Centre, Settle) is not { } park || turns.Way(park.Pose) is not { Count: > 0 } segments) return false;

        DriveFirst(v, c, trip, Legs(ways, segments));
        return true;
    }

    /// <summary>
    /// The leg <paramref name="leg"/> (the carrier's space) driven <paramref name="way"/> (1 forward, -1 backing), no faster than
    /// <paramref name="pace"/> besides the crawl.
    /// </summary>
    static void Drive(Vehicle v, Vehicle c, DeckTrip trip, List<Vector3> leg, sbyte way, float pace = float.MaxValue)
    {
        var route = v.Route;
        // A point within a stretch's turning room of the one before it adds only a twist: the later one stands for both.
        for (int k = leg.Count - 1; k > 1; k--)
            if (Vector2.Distance(Flat(leg[k]), Flat(leg[k - 1])) < 2 * DeckWays.Cell) leg.RemoveAt(k - 1);

        (trip.Leg, trip.Driving) = ([.. leg], true);
        var final = route.Final;
        route.Set(World(c, leg[^1]));
        (route.Final, route.Trip, route.Forced, route.Pace, trip.Way) = (final, trip, way, pace, way);
        Put(v, c);
        RouteTrace.DeckLeg(v, $"{trip.Kind} replans={trip.Replans} rest={trip.Rest.Count}", way, route.Path);
    }

    /// <summary>
    /// The leg (<see cref="DeckTrip.Leg"/>) put in the world where its carrier <paramref name="c"/> stands now: the path and its goal.
    /// </summary>
    static void Put(Vehicle v, Vehicle c)
    {
        var trip = v.Route.Trip!;
        var path = new Vector3[trip.Leg.Length];
        for (int k = 0; k < path.Length; k++) path[k] = World(c, trip.Leg[k]);
        (v.Route.Path, v.Route.Goal) = (path, path[^1]);
    }

    /// <summary>
    /// Backing when the leg's first point a body's length away lies well behind the vehicle, else forward (one off to the side is turned into
    /// driving on).
    /// </summary>
    static sbyte Way(Vehicle v, Vehicle c, List<Vector3> leg)
    {
        var first = Flat(v.Forward);
        for (int k = 1; k < leg.Count; k++)
        {
            first = Flat(World(c, leg[k]) - v.Position);
            if (first.Length() >= v.Definition.Size.Z) break;
        }

        if (first.LengthSquared() < 1e-6f) return 1;

        return Vector2.Dot(Vector2.Normalize(first), Vector2.Normalize(Flat(v.Forward))) >= -0.5f ? (sbyte)1 : (sbyte)-1;
    }

    /// <summary>
    /// The order refused: the player is told why and the vehicle stays.
    /// </summary>
    static void Refuse(World world, VehicleSystem system, Vehicle v, string why) => system.Refuse(world, v, why);

    static string Name(Vehicle c) => c.Definition.Text(c.Definition.Name);

    #endregion

    #region Turns

    /// <summary>
    /// Whether another vehicle drives a leg on <paramref name="c"/>'s deck now.
    /// </summary>
    static bool Busy(VehicleSystem system, Vehicle v, Vehicle c)
    {
        foreach (var o in system.All)
            if (o != v && o.Route.Trip is { Driving: true } t && t.Carrier == c.Id) return true;

        return false;
    }

    /// <summary>
    /// Whether <paramref name="v"/> on its way aboard waits where it is: its turn has not come and it is near the approach point, the nearer the
    /// sooner its turn (those later in line stop farther out).
    /// </summary>
    static bool Waits(World world, VehicleSystem system, Vehicle v, Vehicle c, DeckTrip trip)
    {
        if (!RampOpen(c, trip.Ramp) || !Busy(system, v, c) && !Ahead(system, v, trip)) return false;

        var approach = Flat(Approach(world, c, v, trip));
        float near = v.Definition.Radius + Near + (trip.Queue + 1) * (v.Definition.Size.Z + QueueGap);
        return Vector2.Distance(Flat(v.Position), approach) <= near;
    }

    /// <summary>
    /// Whether another vehicle on its way aboard over the same ramp stands before <paramref name="trip"/>'s in line; one that waits for steam
    /// (<see cref="Vehicle.Awaits"/>) lets the others by.
    /// </summary>
    static bool Ahead(VehicleSystem system, Vehicle v, DeckTrip trip)
    {
        foreach (var o in system.All)
            if (o != v && !o.Awaits && o.Route.Trip is { Kind: DeckTripKind.Board, Driving: false } t && t.Carrier == trip.Carrier && t.Ramp == trip.Ramp
                && (t.Queue < trip.Queue || t.Queue == trip.Queue && o.Id.Value < v.Id.Value)) return true;

        return false;
    }

    /// <summary>
    /// How many other vehicles are on their way aboard <paramref name="c"/> over ramp <paramref name="ramp"/> and not on it yet.
    /// </summary>
    static int Queued(VehicleSystem system, Vehicle v, Vehicle c, int ramp) =>
        system.All.Count(o => o != v && o.Route.Trip is { Kind: DeckTripKind.Board, Driving: false } t && t.Carrier == c.Id && t.Ramp == ramp);

    /// <summary>
    /// The way on a deck found for one that waits for steam (<see cref="Vehicle.Awaits"/>) is not driven yet: on its leg it would keep everybody
    /// off the deck for minutes. It was looked for so that an order it can't carry out is refused at once; it is again now and then, and as it goes.
    /// </summary>
    static void Later(World world, DeckTrip trip) => trip.Again = world.Tick + (long)MathF.Ceiling(LaterSeconds / world.TickSeconds);

    /// <summary>
    /// Whether <paramref name="v"/>, which finds no way on <paramref name="c"/>'s deck, waits for one to open up: while another is about to drive
    /// there, <see cref="BlockedWait"/> at most. The time it or one of those waits for steam (<see cref="Vehicle.Awaits"/>) doesn't count.
    /// </summary>
    static bool Blocked(World world, VehicleSystem system, Vehicle v, Vehicle c, DeckTrip trip)
    {
        if (trip.Waited >= BlockedWait || !Stirring(system, v, c)) return false;

        if (v.Awaits || system.All.Any(o => o.Awaits && o.Route.Trip is { } t && t.Carrier == c.Id && t.Kind != DeckTripKind.Board)) Later(world, trip);
        else trip.Waited += world.TickSeconds;
        return true;
    }

    /// <summary>
    /// Whether another vehicle is about to drive on <paramref name="c"/>'s deck or does (its way may open up).
    /// </summary>
    static bool Stirring(VehicleSystem system, Vehicle v, Vehicle c)
    {
        foreach (var o in system.All)
            if (o != v && o.Route.Trip is { } t && t.Carrier == c.Id && t.Kind != DeckTripKind.Board) return true;

        return Busy(system, v, c);
    }

    #endregion

    #region Ramps

    /// <summary>
    /// A ramp and lane chosen to drive aboard by.
    /// </summary>
    readonly record struct Choice(int Ramp, float Across);

    /// <summary>
    /// The lowered ramp of <paramref name="c"/> to drive aboard by toward <paramref name="goal"/>: of those <paramref name="v"/> fits through whose
    /// foot is on ground it drives on and with room on the deck, the one whose way to its approach point, over the deck and from its place to the
    /// goal costs least; null with the reason when none.
    /// </summary>
    static Choice? Choose(World world, VehicleSystem system, Vehicle v, Vehicle c, Vector3 goal, out string why)
    {
        Choice? best = null;
        float least = float.MaxValue;
        bool fits = false, dry = false;
        var ways = Ways(world, system, v, c);
        var target = Flat(Local(c, goal));
        for (int i = 0; i < c.Definition.Ramps.Count; i++)
        {
            if (!RampOpen(c, i) || Opening(c, i, v) is null) continue;

            fits = true;
            if (!Dry(world, v, c, i)) continue;

            dry = true;
            var ramp = c.Definition.Ramps[i];
            if (Entry(ways, v, c, i, ramp.ToRamp(Local(c, goal)).X) is not { } entry) continue;

            var spread = ways.Spread([entry.Cell]);
            if (Spot(ways, spread, v, c, target, Flat(Inward(ramp))) is not { } spot) continue;

            var trip = new DeckTrip { Carrier = c.Id, Ramp = i, Across = entry.Across };
            float cost = Vector2.Distance(Flat(v.Position), Flat(Approach(world, c, v, trip))) + DeckWays.Units(spread.Cost[spot.Cell])
                + 2 * Vector2.Distance(spot.Print.Centre, target);
            if (cost >= least) continue;

            (least, best) = (cost, new Choice(i, entry.Across));
        }

        string who = VehicleSystem.Who(world, v);
        why = !fits ? Texts.Tr("{1} doesn't fit through any of {2}'s lowered ramps.", who, Name(c))
            : !dry ? Texts.Tr("{1} can't use {2}'s ramp: it ends in deep water.", who, Name(c))
            : Texts.Tr("There is no room for {1} on {2}'s deck.", who, Name(c));
        return best;
    }

    /// <summary>
    /// The approach point of <paramref name="trip"/> (the world): on its lane straight out from the ramp, <see cref="Run"/> past its foot.
    /// </summary>
    static Vector3 Approach(World world, Vehicle c, Vehicle v, DeckTrip trip)
    {
        var ramp = c.Definition.Ramps[trip.Ramp];
        float out_ = Past(c, trip.Ramp) + Run(world, c, v, trip);
        var at = World(c, LanePoint(ramp, trip.Across, -out_, 0));
        return at with { Y = world.Walkability.GroundHeight(at.X, at.Z) };
    }

    /// <summary>
    /// How far past the ramp's foot <paramref name="trip"/>'s approach point lies (units): <see cref="RunIn"/> body lengths and a half, short of
    /// where the ground out along the lane first gets steeper than <see cref="Rise"/> (a bank behind a beach, a drop) or deeper in water than
    /// the body wades, at least three quarters of a body; only that once no way was found to it.
    /// </summary>
    static float Run(World world, Vehicle c, Vehicle v, DeckTrip trip)
    {
        float length = v.Definition.Size.Z, least = 0.75f * length;
        if (trip.Closer > 0) return least;

        var ramp = c.Definition.Ramps[trip.Ramp];
        float past = Past(c, trip.Ramp), run = least;
        float? before = null;
        for (float d = least; d <= length * (0.5f + RunIn); d += GroundMap.Cell)
        {
            var at = World(c, LanePoint(ramp, trip.Across, -(past + d), 0));
            float height = world.Walkability.GroundHeight(at.X, at.Z);
            if (before is { } b && MathF.Abs(height - b) > Rise * GroundMap.Cell
                || WorldWater.Height - world.Walkability.TerrainHeight(at.X, at.Z) > GroundMap.Wading(v.Definition)) break;

            (before, run) = (height, d);
        }

        return run;
    }

    /// <summary>
    /// Whether <paramref name="v"/> is <paramref name="there"/>, at its approach point: near it, or in front of the ramp's opening between it
    /// and the line-up point (it takes the lane nearest where it stands); and the way it drives up the ramp from there: 1 facing the ramp or
    /// across its lane (no more than <see cref="AcrossLane"/> turned away: it turns onto the lane), -1 facing straight away from it in front
    /// of its opening (within <see cref="LaneTurn"/>: it backs aboard), 0 neither.
    /// </summary>
    static sbyte Lined(Vehicle v, Vehicle c, DeckTrip trip, Vector3 approach, out bool there)
    {
        var ramp = c.Definition.Ramps[trip.Ramp];
        var at = ramp.ToRamp(Local(c, v.Position));
        float far = -ramp.ToRamp(Local(c, approach)).Z, half = Opening(c, trip.Ramp, v) ?? 0;
        bool front = MathF.Abs(at.X) <= half + LaneSlack && -at.Z <= far + Near && -at.Z >= Past(c, trip.Ramp) + v.Definition.Size.Z / 2 - 2 * DeckWays.Cell;
        there = front || Vector2.Distance(Flat(v.Position), Flat(approach)) <= v.Definition.Radius + Near;

        var inward = World(c, Inward(ramp)) - c.Position;
        float along = Vector2.Dot(Vector2.Normalize(Flat(v.Forward) + new Vector2(0, 1e-6f)), Vector2.Normalize(Flat(inward)));
        return front && along <= -MathF.Cos(LaneTurn) ? (sbyte)-1 : there && along >= -AcrossLane ? (sbyte)1 : (sbyte)0;
    }

    /// <summary>
    /// A lane's way onto the deck over a ramp: the cell of its point inside the hinge and its place across the ramp.
    /// </summary>
    readonly record struct Lane(int Cell, float Across, float Depth);

    /// <summary>
    /// The lane over ramp <paramref name="index"/> nearest <paramref name="across"/> (the ramp's own frame) whose way onto the deck is clear.
    /// </summary>
    static Lane? Entry(DeckWays ways, Vehicle v, Vehicle c, int index, float across)
    {
        Lane? best = null;
        foreach (var lane in Entries(ways, v, c, index))
            if (best is null || MathF.Abs(lane.Across - across) < MathF.Abs(best.Value.Across - across)) best = lane;

        return best;
    }

    /// <summary>
    /// Every lane over ramp <paramref name="index"/> a cell apart whose way from the hinge to its point inside it is clear and whose point is an
    /// open cell. The point lies a body's length deeper than where the body first stands whole on the deck when that is clear (the body comes
    /// in straight before it turns), else just there.
    /// </summary>
    static IEnumerable<Lane> Entries(DeckWays ways, Vehicle v, Vehicle c, int index)
    {
        if (Opening(c, index, v) is not { } half) yield break;

        var ramp = c.Definition.Ramps[index];
        var deck = c.Definition.Deck!;
        float length = v.Definition.Size.Z, shallow = length / 2 + ways.Reach + DeckWays.Cell, rim = Rim(ramp, deck);

        int count = (int)MathF.Floor(half / DeckWays.Cell);
        for (int k = -count; k <= count; k++)
        {
            float across = k * DeckWays.Cell;
            var start = Flat(LanePoint(ramp, across, rim, 0));
            foreach (float inner in (ReadOnlySpan<float>)[shallow + length, shallow])
            {
                var point = Flat(LanePoint(ramp, across, inner, 0));
                if (ways.OpenAt(point) is not int cell || !ways.Band(start, point, v.Definition.HalfWidth + DeckWays.SideGap)) continue;

                yield return new Lane(cell, across, inner);
                break;
            }
        }
    }

    /// <summary>
    /// Where the floor begins inside a ramp's hinge (a hinge may stand a little out past the deck's edge).
    /// </summary>
    static float Rim(RampDefinition ramp, DeckDefinition deck)
    {
        float rim = 0;
        while (rim < 2 * DeckWays.Cell && deck.FloorAt(Flat(LanePoint(ramp, 0, rim, 0))) is null) rim += 0.5f;
        return rim;
    }

    /// <summary>
    /// Whether <paramref name="v"/> drives up the ground past ramp <paramref name="index"/>'s foot along its middle lane, as far as its leg
    /// off goes and its body's length on: no rise there steeper than it climbs on that ground (<see cref="ClimbLimits"/>), whichever way it
    /// faces. Steeper, it stalled on the bank and slid back.
    /// </summary>
    static bool Climbs(World world, VehicleSystem system, Vehicle v, Vehicle c, int index)
    {
        var ramp = c.Definition.Ramps[index];
        var limits = ClimbLimits.Of(v.Definition, v.Mass);
        // The grade over half a body's length, as its wheels feel it: a bump a cell long is a step, no grade.
        float past = Past(c, index), end = past + 1.5f * v.Definition.Size.Z + ExitGap, span = MathF.Max(GroundMap.Cell, v.Definition.Size.Z / 2);
        float Height(float d)
        {
            var at = World(c, LanePoint(ramp, 0, -d, 0));
            return world.Walkability.GroundHeight(at.X, at.Z);
        }

        for (float d = past + span; d <= end; d += GroundMap.Cell)
        {
            float rise = (Height(d) - Height(d - span)) / span;
            var at = World(c, LanePoint(ramp, 0, -d, 0));
            if (rise > limits[(int)system.GroundAt(at.X, at.Z, 1 - 1 / MathF.Sqrt(1 + rise * rise))]) return false;
        }

        return true;
    }

    /// <summary>
    /// How far a lane's middle may lie each side of ramp <paramref name="index"/>'s middle for <paramref name="v"/>'s body with
    /// <see cref="DeckWays.SideGap"/> each side; null when the body does not fit.
    /// </summary>
    static float? Opening(Vehicle c, int index, Vehicle v)
    {
        float half = c.Definition.Ramps[index].Width / 2 - v.Definition.HalfWidth - DeckWays.SideGap;
        return half >= 0 ? half : null;
    }

    /// <summary>
    /// Whether ramp <paramref name="index"/> ends on ground <paramref name="v"/> drives on: at its foot and a body's length past it the water is
    /// no deeper than it wades.
    /// </summary>
    static bool Dry(World world, Vehicle v, Vehicle c, int index)
    {
        var ramp = c.Definition.Ramps[index];
        float past = Past(c, index), wading = GroundMap.Wading(v.Definition);
        foreach (float out_ in (ReadOnlySpan<float>)[past, past + v.Definition.Size.Z])
        {
            var at = World(c, LanePoint(ramp, 0, -out_, 0));
            if (WorldWater.Height - world.Walkability.TerrainHeight(at.X, at.Z) > wading) return false;
        }

        return true;
    }

    /// <summary>
    /// The way in from the ramp's hinge onto the deck (the carrier's space).
    /// </summary>
    static Vector3 Inward(RampDefinition ramp) => -ramp.Outward;

    /// <summary>
    /// Whether ramp <paramref name="index"/> of <paramref name="c"/> is fully down.
    /// </summary>
    static bool RampOpen(Vehicle c, int index) => index >= 0 && index < c.Ramps.Length && index < c.Definition.Ramps.Count && c.Ramps[index].Open;

    /// <summary>
    /// How far out from the hinge ramp <paramref name="index"/>'s lowered plate's free edge lies, flat.
    /// </summary>
    static float Past(Vehicle c, int index)
    {
        var ramp = c.Definition.Ramps[index];
        return -ramp.ToRamp(ramp.Edge(1, c.Ramps[index].Fit)).Z;
    }

    /// <summary>
    /// The point of the carrier's space <paramref name="across"/> the ramp's middle and <paramref name="depth"/> in from its hinge (negative: out
    /// past it), at <paramref name="y"/>.
    /// </summary>
    static Vector3 LanePoint(RampDefinition ramp, float across, float depth, float y) => ramp.FromRamp(new Vector3(across, 0, depth)) with { Y = y };

    #endregion

    #region Places

    /// <summary>
    /// A place on the deck: its cell, the body's footprint there and the way to it from the spread's seed (the carrier's x and z).
    /// </summary>
    readonly record struct Place(int Cell, DeckWays.Footprint Print, List<Vector2> Way);

    /// <summary>
    /// The free place nearest <paramref name="goal"/> the spread reaches where <paramref name="v"/>'s body fits facing the way it gets there
    /// (<paramref name="along"/> where it starts), with <see cref="ParkGap"/> round it and off every lowered ramp's way in; null when none of the
    /// <see cref="SpotTries"/> nearest does.
    /// </summary>
    static Place? Spot(DeckWays ways, (int[] Cost, int[] From) spread, Vehicle v, Vehicle c, Vector2 goal, Vector2 along)
    {
        var cells = new List<int>();
        for (int i = 0; i < ways.Count; i++)
            if (spread.Cost[i] != DeckWays.NoWay) cells.Add(i);

        cells.Sort((a, b) =>
        {
            int near = Vector2.DistanceSquared(ways.Middle(a), goal).CompareTo(Vector2.DistanceSquared(ways.Middle(b), goal));
            return near != 0 ? near : spread.Cost[a] != spread.Cost[b] ? spread.Cost[a].CompareTo(spread.Cost[b]) : a.CompareTo(b);
        });

        var half = new Vector2(v.Definition.HalfWidth, v.Definition.Size.Z / 2);
        int tries = 0;
        foreach (int cell in cells)
        {
            var facing = Arriving(ways, spread.From, cell, v.Definition.Size.Z / 2) ?? along;
            var print = new DeckWays.Footprint(ways.Middle(cell), facing, half + new Vector2(ParkGap));
            if (InWay(c, v, print)) continue;
            if (ways.Fits(print)) return new Place(cell, print with { Half = half }, ways.Way(spread.From, cell));
            if (++tries >= SpotTries) break;
        }

        return null;
    }

    /// <summary>
    /// The pose <paramref name="turns"/> reach nearest <paramref name="goal"/> where the body faces the way out of a lowered ramp it fits through
    /// (within <see cref="FaceOut"/>), with <see cref="ParkGap"/> round it and off every lowered ramp's way in; null when none of the
    /// <see cref="SpotTries"/> nearest does (no room to turn about).
    /// </summary>
    static (int Pose, DeckWays.Footprint Print)? Parking(DeckWays ways, DeckTurns turns, Vehicle v, Vehicle c, Vector2 goal, float settle)
    {
        var poses = new List<int>();
        for (int p = 0; p < turns.Count; p++)
            if (turns.Reached(p) && Facing(v, c, turns.Facing(p))) poses.Add(p);

        // By how far off the goal in half bodies past the settling distance, then by the way there: a little farther with fewer turns.
        int Band(int p) => (int)(MathF.Max(0, Vector2.Distance(turns.At(p), goal) - settle) / (v.Definition.Size.Z / 2));

        poses.Sort((a, b) =>
        {
            int near = Band(a).CompareTo(Band(b));
            return near != 0 ? near : turns.Cost(a) != turns.Cost(b) ? turns.Cost(a).CompareTo(turns.Cost(b)) : a.CompareTo(b);
        });

        var half = new Vector2(v.Definition.HalfWidth, v.Definition.Size.Z / 2);
        int tries = 0;
        foreach (int p in poses)
        {
            var print = new DeckWays.Footprint(turns.At(p), turns.Facing(p), half + new Vector2(ParkGap));
            if (InWay(c, v, print)) continue;
            if (ways.Fits(print)) return (p, print with { Half = half });
            if (++tries >= SpotTries) break;
        }

        return null;
    }

    /// <summary>
    /// Whether a body facing <paramref name="facing"/> (the carrier's x and z) faces the way out of a lowered ramp it fits through, within
    /// <see cref="FaceOut"/>.
    /// </summary>
    static bool Facing(Vehicle v, Vehicle c, Vector2 facing)
    {
        for (int i = 0; i < c.Definition.Ramps.Count; i++)
            if (RampOpen(c, i) && Opening(c, i, v) is not null
                && Vector2.Dot(facing, Vector2.Normalize(Flat(c.Definition.Ramps[i].Outward))) >= MathF.Cos(FaceOut)) return true;

        return false;
    }

    /// <summary>
    /// The way the body faces arriving at <paramref name="cell"/>: from the cell <paramref name="back"/> back along the spread's chain (its seed
    /// when nearer); null at the seed itself.
    /// </summary>
    static Vector2? Arriving(DeckWays ways, int[] from, int cell, float back)
    {
        var end = ways.Middle(cell);
        int at = cell;
        while (from[at] >= 0 && Vector2.Distance(ways.Middle(at), end) < back) at = from[at];

        var way = end - ways.Middle(at);
        return way.LengthSquared() > 1e-3f ? Vector2.Normalize(way) : null;
    }

    /// <summary>
    /// Whether a footprint lies in a lowered ramp's way in: across its width and within a body's length and <see cref="ZoneGap"/> of its hinge.
    /// </summary>
    static bool InWay(Vehicle c, Vehicle v, DeckWays.Footprint print)
    {
        float zone = v.Definition.Size.Z + ZoneGap;
        var side = new Vector2(print.Along.Y, -print.Along.X);
        for (int i = 0; i < c.Definition.Ramps.Count; i++)
        {
            if (!RampOpen(c, i)) continue;

            var ramp = c.Definition.Ramps[i];
            foreach (var (sx, sz) in (ReadOnlySpan<(int, int)>)[(0, 0), (-1, -1), (-1, 1), (1, -1), (1, 1)])
            {
                var p = print.Centre + side * (sx * print.Half.X) + print.Along * (sz * print.Half.Y);
                var at = ramp.ToRamp(new Vector3(p.X, ramp.Hinge.Y, p.Y));
                if (MathF.Abs(at.X) <= ramp.Width / 2 && at.Z < zone) return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The deck as <paramref name="v"/> drives it now: the other vehicles on it and the places those driving there go to are solid.
    /// </summary>
    static DeckWays Ways(World world, VehicleSystem system, Vehicle v, Vehicle c)
    {
        var others = new List<DeckWays.Footprint>();
        foreach (var o in system.All)
        {
            if (o == v || o == c || o.Aloft) continue;

            if (VehicleLoads.OnDeck(o, c))
            {
                var forward = Flat(Local(c, c.Position + o.Forward) - Local(c, c.Position));
                others.Add(new DeckWays.Footprint(Flat(Local(c, o.Position)), Vector2.Normalize(forward + new Vector2(0, 1e-6f)),
                    new Vector2(o.Definition.HalfWidth, o.Definition.Size.Z / 2)));
            }

            if (o.Route.Trip is { Driving: true, Kind: not DeckTripKind.Leave } t && t.Carrier == c.Id) others.Add(t.Spot);
        }

        return new DeckWays(world, c, v.Definition, others);
    }

    /// <summary>
    /// A way of the deck's grid as points of the carrier's space on its floor.
    /// </summary>
    static IEnumerable<Vector3> OnFloor(DeckWays ways, IEnumerable<Vector2> way) => way.Select(p => new Vector3(p.X, ways.FloorOr(p), p.Y));

    #endregion

    #region Decks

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

    /// <summary>
    /// A world point in <paramref name="c"/>'s space.
    /// </summary>
    static Vector3 Local(Vehicle c, Vector3 at) => Vector3.Transform(at - c.Position, Quaternion.Conjugate(c.Rotation));

    /// <summary>
    /// A point of <paramref name="c"/>'s space in the world.
    /// </summary>
    static Vector3 World(Vehicle c, Vector3 local) => c.Position + Vector3.Transform(local, c.Rotation);

    static Vector2 Flat(Vector3 p) => new(p.X, p.Z);

    #endregion
}

/// <summary>
/// What a stage on a carrier's deck is (<see cref="DeckTrip"/>).
/// </summary>
internal enum DeckTripKind : byte
{
    /// <summary>
    /// Aboard, over a ramp to a place on the deck.
    /// </summary>
    Board,
    /// <summary>
    /// Off the deck, over a ramp.
    /// </summary>
    Leave,
    /// <summary>
    /// About on the deck, to another place on it.
    /// </summary>
    Move,
}

/// <summary>
/// A ground vehicle's trip aboard, off or about on a carrier's deck (<see cref="VehicleDeckRoutes"/>, <see cref="VehicleRoute.Trip"/>): kept
/// with the order's goal, not saved (a route is not).
/// </summary>
internal sealed class DeckTrip
{
    public VehicleId Carrier;
    public DeckTripKind Kind;
    /// <summary>
    /// The ramp it goes over (-1: none yet, or none on a move about the deck), and its lane's place across it (the ramp's frame).
    /// </summary>
    public int Ramp;
    public float Across;
    /// <summary>
    /// Its place in line for its ramp (aboard: how many were on their way to it before).
    /// </summary>
    public int Queue;
    /// <summary>
    /// Whether it drives its leg (<see cref="Leg"/>): the deck is taken until it ends.
    /// </summary>
    public bool Driving;
    /// <summary>
    /// The leg's points in the carrier's space.
    /// </summary>
    public Vector3[] Leg = [];
    /// <summary>
    /// The way its leg is driven (1 ahead, -1 backing).
    /// </summary>
    public sbyte Way;
    /// <summary>
    /// Whether it turns about on the deck pose by pose (<see cref="DeckTurns"/>), a leg at a time, each planned again from where the one before
    /// ended; how many times it was; whether its leg now goes out past a ramp's foot (the last).
    /// </summary>
    public bool Turning, Out;
    public int Replans;
    /// <summary>
    /// How many times it was driven along its lane to face the ramp.
    /// </summary>
    public int Lineups;
    /// <summary>
    /// A turn about's legs still to drive.
    /// </summary>
    public List<TurnLeg> Rest = [];

    /// <summary>
    /// A leg of a turn about: its points (the carrier's space), the way it is driven and the way the body faces where it starts.
    /// </summary>
    public readonly record struct TurnLeg(Vector3[] Points, sbyte Way, Vector2 Facing);
    /// <summary>
    /// Where its body will stand at the leg's end aboard or about (solid for the others' ways while it drives there).
    /// </summary>
    public DeckWays.Footprint Spot;
    /// <summary>
    /// The seconds it has waited blocked in for others to make way.
    /// </summary>
    public float Waited;
    /// <summary>
    /// The tick from which on it looks for its way on the deck again (<see cref="VehicleDeckRoutes.Later"/>; 0: any).
    /// </summary>
    public long Again;
    /// <summary>
    /// How many times no way was found to its approach point, each one brought nearer the ramp's foot (<see cref="VehicleDeckRoutes.Closer"/>).
    /// </summary>
    public int Closer;
}
