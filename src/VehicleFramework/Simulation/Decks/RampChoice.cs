using System.Numerics;
using static VehicleFramework.Vehicles.BodySpace;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Which of a carrier's lowered ramps a vehicle takes aboard (<see cref="Aboard"/>) and off (<see cref="Off"/>), and off also how: nose first
/// (<see cref="NoseFirst"/>) or the way it stands (<see cref="AsItStands"/>); with what the player is told when none will do. For
/// <see cref="VehicleDeckRoutes"/>, which drives it. Only looks. Serial phases.
/// </summary>
internal static class RampChoice
{
    /// <summary>
    /// How far off a ramp's way out a vehicle leaving nose first may start straight down it (radians, about 10 degrees).
    /// </summary>
    const float LeaveFace = 0.18f;

    /// <summary>
    /// The lowered ramp of <paramref name="c"/> to drive aboard by toward <paramref name="goal"/>: of those <paramref name="v"/> fits through whose
    /// foot is on ground it drives on and with room on the deck, the one whose way to its approach point, over the deck and from its place to the
    /// goal costs least, and its lane's place across it; null with the reason when none.
    /// </summary>
    public static (int Ramp, float Across)? Aboard(World world, VehicleSystem system, Vehicle v, Vehicle c, Vector3 goal, out string why)
    {
        (int Ramp, float Across)? best = null;
        float least = float.MaxValue;
        bool fits = false, dry = false;
        var ways = DeckWays.Of(world, system, v, c);
        var target = Flat(Local(c, goal));
        for (int i = 0; i < c.Definition.Ramps.Count; i++)
        {
            if (!RampLanes.Open(c, i) || RampLanes.Opening(c, i, v) is null) continue;

            fits = true;
            if (!RampLanes.Dry(world, v, c, i)) continue;

            dry = true;
            var ramp = c.Definition.Ramps[i];
            if (RampLanes.Entry(ways, v, c, i, ramp.ToRamp(Local(c, goal)).X) is not { } entry) continue;

            var spread = ways.Spread([entry.Cell]);
            if (DeckParking.Spot(ways, spread, v, c, target, Flat(RampLanes.Inward(ramp))) is not { } spot) continue;

            var trip = new DeckTrip { Carrier = c.Id, Ramp = i, Across = entry.Across };
            float cost = Vector2.Distance(Flat(v.Position), Flat(RampLanes.Approach(world, c, v, trip))) + DeckWays.Units(spread.Cost[spot.Cell])
                + 2 * Vector2.Distance(spot.Print.Centre, target);
            if (cost >= least) continue;

            (least, best) = (cost, (i, entry.Across));
        }

        why = !fits ? TooNarrow(world, v, c) : !dry ? TooDeep(world, v, c) : NoRoom(world, v, c);
        return best;
    }

    /// <summary>
    /// The lowered ramps of <paramref name="c"/> that <paramref name="v"/> gets off by: those it fits through whose foot is on ground it drives on
    /// and climbs away from, each with how far the way on from it to <paramref name="goal"/> is; none with the reason.
    /// </summary>
    public static List<(int Ramp, float On)> Off(World world, VehicleSystem system, Vehicle v, Vehicle c, Vector3 goal, out string? why)
    {
        bool fits = false, dry = false;
        var usable = new List<(int Ramp, float On)>();
        for (int i = 0; i < c.Definition.Ramps.Count; i++)
        {
            if (!RampLanes.Open(c, i) || RampLanes.Opening(c, i, v) is null) continue;

            fits = true;
            if (!RampLanes.Dry(world, v, c, i)) continue;

            dry = true;
            if (!RampLanes.Climbs(world, system, v, c, i)) continue;

            // The way on from the ramp counts from its middle: among its lanes the one nearest the body's way wins, not the one nearer the goal.
            usable.Add((i, Vector2.Distance(Flat(InWorld(c, RampLanes.Point(c.Definition.Ramps[i], 0, -RampLanes.Past(c, i), 0))), Flat(goal))));
        }

        why = usable.Count > 0 ? null : !fits ? TooNarrow(world, v, c) : !dry ? TooDeep(world, v, c)
            : Texts.Tr("{1} can't get off {2}'s deck: the ground past its ramp is too steep.", VehicleSystem.Who(world, v), Name(c));
        return usable;
    }

    /// <summary>
    /// The way off nose first: over the deck pose by pose (<see cref="DeckTurns"/>, turned about in points where it has to) to where the body
    /// faces one of the <paramref name="usable"/> ramps' way out (within <see cref="LeaveFace"/>) in front of its opening with its band clear
    /// to the hinge, then straight down it and out past its foot; the cheapest of its way and the way on from the ramp. Null when no such pose
    /// is reached (no room to turn: <see cref="AsItStands"/>).
    /// </summary>
    public static (List<DeckTrip.TurnLeg> Legs, int Ramp)? NoseFirst(DeckWays ways, Vehicle v, Vehicle c, Vector2 here, Vector2 forward,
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
                if (r.Z < 0 || MathF.Abs(r.X) > RampLanes.Opening(c, i, v)!.Value) continue;
                if (!ways.Band(at, Flat(RampLanes.Point(ramp, r.X, RampLanes.Rim(ramp, c.Definition.Deck!), 0)), v.Definition.HalfWidth + DeckWays.SideGap)) continue;

                (least, best) = (cost, (p, i, r.X));
            }
        }

        if (best is not { } chosen) return null;

        var segments = turns.Way(chosen.Pose);
        var down = c.Definition.Ramps[chosen.Ramp];
        float y = down.Edge(1, c.Ramps[chosen.Ramp].Fit).Y, exit = RampLanes.Exit(c, chosen.Ramp, v);
        var end = turns.At(chosen.Pose);
        if (segments.Count == 0 || segments[^1].Way < 0) segments.Add(new DeckTurns.Segment([end], 1, turns.Facing(chosen.Pose)));
        // Straight out: the foot and past it are off the deck's grid, their heights the ramp's.
        var legs = DeckLegs.Of(ways, segments);
        legs[^1] = legs[^1] with { Points = [.. legs[^1].Points, RampLanes.Point(down, chosen.Across, -RampLanes.Past(c, chosen.Ramp), y), RampLanes.Point(down, chosen.Across, -exit, y)] };
        return (legs, chosen.Ramp);
    }

    /// <summary>
    /// The way off over the deck's grid to one of the <paramref name="usable"/> ramps, down it and out past its foot, for a vehicle that finds no
    /// room to come round: backing where that starts behind it. The cheapest of its way and the way on from the ramp, as a leg of the carrier's
    /// space; null when it reaches none.
    /// </summary>
    public static (List<Vector3> Leg, int Ramp)? AsItStands(DeckWays ways, Vehicle v, Vehicle c, Vector2 here, Vector2 forward, List<(int Ramp, float On)> usable)
    {
        if (ways.NearestOpen(here, v.Definition.Size.Z) is not int start) return null;

        float least = float.MaxValue;
        (List<Vector3> Leg, int Ramp)? best = null;
        var reach = ways.Spread([start]);
        foreach (var (i, on) in usable)
        {
            var ramp = c.Definition.Ramps[i];
            foreach (var entry in RampLanes.Entries(ways, v, c, i))
            {
                if (reach.Cost[entry.Cell] == DeckWays.NoWay) continue;

                var way = ways.Way(reach.From, entry.Cell);
                float deck = DeckWays.Units(reach.Cost[entry.Cell]);
                float cost = deck + on;
                // Backing all the way is slower and blind: its deck counts twice.
                var first = way.Count > 1 ? way[1] - here : Flat(RampLanes.Point(ramp, entry.Across, 0, 0)) - here;
                if (Vector2.Dot(first, forward) < 0) cost += deck;
                if (cost >= least) continue;

                float foot = ramp.Edge(1, c.Ramps[i].Fit).Y;
                var leg = new List<Vector3> { Local(c, v.Position) };
                leg.AddRange(ways.OnFloor(way.Skip(way.Count > 1 && Vector2.Distance(way[0], here) < DeckWays.Cell ? 1 : 0)));
                leg.Add(RampLanes.Point(ramp, entry.Across, -RampLanes.Past(c, i), foot));
                leg.Add(RampLanes.Point(ramp, entry.Across, -RampLanes.Exit(c, i, v), foot));
                (least, best) = (cost, (leg, i));
            }
        }

        return best;
    }

    static string TooNarrow(World world, Vehicle v, Vehicle c) =>
        Texts.Tr("{1} doesn't fit through any of {2}'s lowered ramps.", VehicleSystem.Who(world, v), Name(c));

    static string TooDeep(World world, Vehicle v, Vehicle c) =>
        Texts.Tr("{1} can't use {2}'s ramp: it ends in deep water.", VehicleSystem.Who(world, v), Name(c));

    public static string NoRoom(World world, Vehicle v, Vehicle c) =>
        Texts.Tr("There is no room for {1} on {2}'s deck.", VehicleSystem.Who(world, v), Name(c));

    public static string Name(Vehicle c) => c.Definition.Text(c.Definition.Name);
}
