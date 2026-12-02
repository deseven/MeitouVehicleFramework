using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Driving onto and off an open deck in a straight line (README.md "Deck lanes", engine choice). A ground vehicle without a deck of its own
/// sent to a goal on the open deck of a vehicle with a ramp takes one of the deck's lanes (straight lines along the ramp's way through its opening,
/// as many as fit side by side, a lane another vehicle is going into taken last): it drives as usual to a lead-in point on that lane's line
/// two body lengths and more outside the ramp (one that must share its lane waits there while another goes to a deeper place of it), then crawls straight along the line
/// onto its place in the lane (the goal's depth, short of the deck's end, the body boxes standing there and the vehicles already in the lane),
/// nose first, or tail first when it reached the lead-in point facing away. One standing on an open deck sent elsewhere first crawls straight out
/// along its own line until it is clear of the plate, forward when it faces the ramp, backing when it does not; then it goes on as usual. A
/// vehicle's order is kept (<see cref="VehicleRoute.Final"/>) and each stage planned when the one before ends. Serial phases.
/// </summary>
internal static class VehicleDeckRoutes
{
    /// <summary>
    /// The clearance between two lanes' bodies, between a body and the opening's sides, and before a body ahead in the lane or behind the plate's
    /// hinge (units).
    /// </summary>
    const float LaneGap = 12, SideGap = 4, SpotGap = 15;
    /// <summary>
    /// How far past the plate's free edge the lead-in point and the way out's end lie, past the body's half length (units).
    /// </summary>
    const float LeadIn = 60, ExitGap = 20;
    /// <summary>
    /// How many body lengths more the lead-in point lies out, so the straight leg has room to bring the body onto its line before the plate.
    /// </summary>
    const float RunIn = 2;
    /// <summary>
    /// How far above or below the deck a goal or a vehicle's origin still counts as on it (units).
    /// </summary>
    const float DeckReach = 30;

    /// <summary>
    /// A lane's place for a vehicle: the deck's carrier, the lane's x in the carrier's space and the depth inward from the hinge it stops at.
    /// </summary>
    readonly record struct Place(Vehicle Carrier, float X, float Depth);

    #region Planning

    /// <summary>
    /// A move order's goal for <paramref name="v"/>: kept as the order's (<see cref="VehicleRoute.Final"/>) and its first stage planned; a vehicle
    /// with a deck of its own or on water simply drives there.
    /// </summary>
    public static void Start(VehicleSystem system, Vehicle v, Vector3 goal)
    {
        var route = v.Route;
        var kept = route.Keep();
        route.Set(goal);
        if (v.Definition.Deck is null && v.Definition.Medium == VehicleMedium.Ground)
        {
            route.Set(null);
            route.Final = goal;
            Plan(system, v, start: true);
        }

        // A plain drive (no deck stages) keeps its old path until the new one is in (README.md "Driving").
        if (route.Goal == goal && route.Final is null && route.Forced == 0) route.Resume(kept);
    }

    /// <summary>
    /// The next stage of the order's goal once the last one ended (<see cref="VehicleRoute.Arrive"/>): off the deck it stands on, onto the deck
    /// that holds the goal (to the lead-in point, then the lane), or as usual; nothing more once it got onto the goal's deck.
    /// </summary>
    public static void Plan(VehicleSystem system, Vehicle v, bool start = false)
    {
        var route = v.Route;
        if (route.Final is not { } final) return;

        var on = Standing(system, v);
        var into = Holding(system, final);
        if (on is not null && on != into && Leave(v, on)) return;
        if (into is not null && on != into && Enter(system, v, into, final)) return;

        (route.Final, route.Lane) = (null, null);
        if (start || on is null || on != into) route.Set(final);
    }

    /// <summary>
    /// The way out of <paramref name="carrier"/>'s deck: along the vehicle's own line (kept in the opening) to past the plate, forward when it
    /// faces the ramp's way out, else backing. False when the opening has no room for its body.
    /// </summary>
    static bool Leave(Vehicle v, Vehicle carrier)
    {
        var ramp = carrier.Definition.Ramp!;
        if (Opening(carrier, v) is not { } opening) return false;

        float x = Math.Clamp(Local(carrier, v.Position).X, opening.Lo, opening.Hi);
        float past = Past(carrier) + v.Definition.Size.Z / 2 + ExitGap;
        var outward = World(carrier, new Vector3(0, 0, ramp.Out)) - carrier.Position;
        sbyte way = Vector3.Dot(v.Forward, outward) >= 0 ? (sbyte)1 : (sbyte)-1;
        Leg(v, way, [LanePoint(carrier, x, 0), LanePoint(carrier, x, -past)]);
        return true;
    }

    /// <summary>
    /// The way onto <paramref name="carrier"/>'s deck toward <paramref name="goal"/>: to the lead-in point of its lane as usual, or, there, along
    /// the lane to its place, nose first unless it faces away. False when no lane has room for it.
    /// </summary>
    static bool Enter(VehicleSystem system, Vehicle v, Vehicle carrier, Vector3 goal)
    {
        if (Reserved(system, v, carrier, goal) is not { } place) return false;

        float lead = Past(carrier) + v.Definition.Size.Z * (0.5f + RunIn) + LeadIn;
        var start = LanePoint(carrier, place.X, -lead);
        if (Vector2.Distance(Flat(v.Position), Flat(start)) > v.Definition.Radius + 2 * LeadIn / 3)
        {
            v.Route.Goal = start;
            return true;
        }

        if (Waits(system, v, place)) return true;

        var inward = World(carrier, new Vector3(0, 0, -carrier.Definition.Ramp!.Out)) - carrier.Position;
        sbyte way = Vector3.Dot(v.Forward, inward) >= 0 ? (sbyte)1 : (sbyte)-1;
        Leg(v, way, [start, LanePoint(carrier, place.X, 0), LanePoint(carrier, place.X, place.Depth)]);
        return true;
    }

    /// <summary>
    /// The lane place <paramref name="v"/> keeps (<see cref="VehicleRoute.Lane"/>), taken now when it has none on this deck.
    /// </summary>
    static Place? Reserved(VehicleSystem system, Vehicle v, Vehicle carrier, Vector3 goal)
    {
        if (v.Route.Lane is { } kept && kept.Carrier == carrier.Id) return new Place(carrier, kept.X, kept.Depth);
        if (Lane(system, v, carrier, goal) is not { } place) return null;

        v.Route.Lane = (carrier.Id, place.X, place.Depth);
        return place;
    }

    /// <summary>
    /// Whether <paramref name="v"/> waits at its lead-in point: another vehicle going to a deeper place of the same lane is not there yet.
    /// </summary>
    static bool Waits(VehicleSystem system, Vehicle v, Place place)
    {
        foreach (var other in system.All)
            if (other != v && SameLane(other, place, v) is { } depth && depth > place.Depth) return true;

        return false;
    }

    /// <summary>
    /// The depth of the place in <paramref name="place"/>'s lane <paramref name="other"/> is going to (its body and <paramref name="v"/>'s
    /// overlapping sideways), or null when it is going to none there.
    /// </summary>
    static float? SameLane(Vehicle other, Place place, Vehicle v)
    {
        if (other.Route.Lane is not { } lane || lane.Carrier != place.Carrier.Id) return null;

        float apart = other.Definition.Size.X / 2 + v.Definition.Size.X / 2;
        return MathF.Abs(lane.X - place.X) < apart ? lane.Depth : null;
    }

    /// <summary>
    /// A straight leg through <paramref name="points"/> driven <paramref name="way"/> (1 forward, -1 backing; <see cref="VehicleRoute.Forced"/>).
    /// </summary>
    static void Leg(Vehicle v, sbyte way, Vector3[] points)
    {
        var final = v.Route.Final;
        v.Route.Set(points[^1]);
        (v.Route.Final, v.Route.Path, v.Route.Forced) = (final, points, way);
    }

    #endregion

    #region Decks

    /// <summary>
    /// The vehicle whose open deck <paramref name="v"/> stands on, or null.
    /// </summary>
    static Vehicle? Standing(VehicleSystem system, Vehicle v)
    {
        foreach (var c in system.All)
            if (c != v && Open(c) && c.Definition.Deck!.Holds(Local(c, v.Position), DeckReach)) return c;

        return null;
    }

    /// <summary>
    /// The vehicle whose open deck holds <paramref name="goal"/>, or null.
    /// </summary>
    static Vehicle? Holding(VehicleSystem system, Vector3 goal)
    {
        foreach (var c in system.All)
            if (Open(c) && c.Definition.Deck!.Holds(Local(c, goal), DeckReach)) return c;

        return null;
    }

    /// <summary>
    /// Whether <paramref name="c"/> has a deck and a ramp and its ramp is fully down.
    /// </summary>
    static bool Open(Vehicle c) => c.Definition is { Deck: not null, Ramp: not null } && c.RampDown && c.RampLowered >= 1;

    /// <summary>
    /// The lane place nearest <paramref name="goal"/> with room for <paramref name="v"/>: the lanes no other vehicle is going into first, each
    /// group in order of their distance from the goal's x, the first whose free length reaches the body's; null when none has room.
    /// </summary>
    static Place? Lane(VehicleSystem system, Vehicle v, Vehicle carrier, Vector3 goal)
    {
        if (Opening(carrier, v) is not { } opening) return null;

        var local = Local(carrier, goal);
        float width = v.Definition.Size.X + LaneGap;
        int lanes = (int)MathF.Floor((opening.Hi - opening.Lo) / width) + 1;
        float step = lanes > 1 ? (opening.Hi - opening.Lo) / (lanes - 1) : 0;
        var xs = Enumerable.Range(0, lanes).Select(i => lanes > 1 ? opening.Lo + i * step : (opening.Lo + opening.Hi) / 2);
        foreach (float x in xs.OrderBy(x => Busy(system, v, carrier, x)).ThenBy(x => MathF.Abs(x - local.X)))
        {
            float far = Room(system, v, carrier, x);
            float near = v.Definition.Size.Z / 2 + SpotGap;
            if (far >= near) return new Place(carrier, x, Math.Clamp(Depth(carrier, local), near, far));
        }

        return null;
    }

    /// <summary>
    /// Whether another vehicle is going to a place of lane <paramref name="x"/>.
    /// </summary>
    static bool Busy(VehicleSystem system, Vehicle v, Vehicle carrier, float x)
    {
        var place = new Place(carrier, x, 0);
        return system.All.Any(o => o != v && SameLane(o, place, v) is not null);
    }

    /// <summary>
    /// The deepest place along lane <paramref name="x"/> <paramref name="v"/>'s middle may stop at: short of the deck's end, of a body box
    /// standing in the lane, of another vehicle on the deck in it (its footprint's circle) and of the place another is going to in it.
    /// </summary>
    static float Room(VehicleSystem system, Vehicle v, Vehicle carrier, float x)
    {
        var d = carrier.Definition;
        float half = v.Definition.Size.Z / 2, side = v.Definition.Size.X / 2;
        float room = Depth(carrier, new Vector3(0, 0, d.Ramp!.Out > 0 ? d.Deck!.Min.Y : d.Deck!.Max.Y)) - half - SideGap;
        foreach (var box in d.Boxes)
        {
            if (MathF.Abs(box.Centre.X - x) >= box.Size.X / 2 + side) continue;

            room = MathF.Min(room, Depth(carrier, box.Centre) - box.Size.Z / 2 - half - SpotGap);
        }

        foreach (var other in system.All)
        {
            if (other == v || other == carrier || !d.Deck.Holds(Local(carrier, other.Position), DeckReach)) continue;

            var at = Local(carrier, other.Position);
            if (MathF.Abs(at.X - x) >= other.Definition.Radius + side) continue;

            room = MathF.Min(room, Depth(carrier, at) - other.Definition.Radius - half - SpotGap);
        }

        foreach (var other in system.All)
            if (other != v && SameLane(other, new Place(carrier, x, 0), v) is { } going)
                room = MathF.Min(room, going - other.Definition.Radius - half - SpotGap);

        return room;
    }

    /// <summary>
    /// The range of x (the carrier's space) a lane's middle may take for <paramref name="v"/>: the deck's and the ramp's widths both, less the
    /// body's half width and <see cref="SideGap"/> each side; null when that leaves none.
    /// </summary>
    static (float Lo, float Hi)? Opening(Vehicle carrier, Vehicle v)
    {
        var d = carrier.Definition;
        var ramp = d.Ramp!;
        float inset = v.Definition.Size.X / 2 + SideGap;
        float lo = MathF.Max(d.Deck!.Min.X, ramp.Hinge.X - ramp.Width / 2) + inset;
        float hi = MathF.Min(d.Deck.Max.X, ramp.Hinge.X + ramp.Width / 2) - inset;
        return lo <= hi ? (lo, hi) : null;
    }

    /// <summary>
    /// How far a point of the carrier's space lies inward from the hinge, along the deck (away from the ramp).
    /// </summary>
    static float Depth(Vehicle carrier, Vector3 local)
    {
        var ramp = carrier.Definition.Ramp!;
        return (local.Z - ramp.Hinge.Z) * -ramp.Out;
    }

    /// <summary>
    /// How far out from the hinge the lowered plate's free edge lies, flat.
    /// </summary>
    static float Past(Vehicle carrier)
    {
        var ramp = carrier.Definition.Ramp!;
        var edge = ramp.Edge(1, carrier.RampFit);
        return MathF.Abs(edge.Z - ramp.Hinge.Z);
    }

    /// <summary>
    /// The world point of lane <paramref name="x"/> at <paramref name="depth"/> inward from the hinge (negative: out past it), at the deck's height.
    /// </summary>
    static Vector3 LanePoint(Vehicle carrier, float x, float depth)
    {
        var ramp = carrier.Definition.Ramp!;
        return World(carrier, new Vector3(x, carrier.Definition.Deck!.Height, ramp.Hinge.Z - ramp.Out * depth));
    }

    #endregion

    /// <summary>
    /// A world point in <paramref name="c"/>'s space.
    /// </summary>
    static Vector3 Local(Vehicle c, Vector3 at) => Vector3.Transform(at - c.Position, Quaternion.Conjugate(c.Rotation));

    /// <summary>
    /// A point of <paramref name="c"/>'s space in the world.
    /// </summary>
    static Vector3 World(Vehicle c, Vector3 local) => c.Position + Vector3.Transform(local, c.Rotation);

    /// <summary>
    /// A point's X and Z.
    /// </summary>
    static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
