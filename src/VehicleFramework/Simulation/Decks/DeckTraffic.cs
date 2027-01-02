using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Whose turn it is on a carrier's deck (<see cref="VehicleDeckRoutes"/>): one vehicle at a time drives on or off it, those on their way aboard
/// stand in line for their ramp, and one blocked in waits while others are about to move. Serial phases.
/// </summary>
internal static class DeckTraffic
{
    /// <summary>
    /// How far apart the vehicles waiting in line for one ramp stand (units past a body's length).
    /// </summary>
    const float QueueGap = 15;
    /// <summary>
    /// The seconds a vehicle blocked in on a deck while others leave or drive waits for a way out.
    /// </summary>
    const float BlockedWait = 30;
    /// <summary>
    /// The seconds between two looks for a way on a deck while it, or one that may be in its way, waits for steam (<see cref="Later"/>).
    /// </summary>
    const float LaterSeconds = 2;

    /// <summary>
    /// Whether another vehicle drives a leg on <paramref name="c"/>'s deck now.
    /// </summary>
    public static bool Busy(VehicleSystem system, Vehicle v, Vehicle c)
    {
        foreach (var o in system.All)
            if (o != v && o.Route.Trip is { Driving: true } t && t.Carrier == c.Id) return true;

        return false;
    }

    /// <summary>
    /// Whether <paramref name="v"/> on its way aboard waits where it is: its turn has not come and it is near the approach point, the nearer the
    /// sooner its turn (those later in line stop farther out).
    /// </summary>
    public static bool Waits(World world, VehicleSystem system, Vehicle v, Vehicle c, DeckTrip trip)
    {
        if (!RampLanes.Open(c, trip.Ramp) || !Busy(system, v, c) && !Behind(system, v, trip)) return false;

        var approach = Flat(RampLanes.Approach(world, c, v, trip));
        float near = v.Definition.Radius + RampLanes.Near + (trip.Queue + 1) * (v.Definition.Size.Z + QueueGap);
        return Vector2.Distance(Flat(v.Position), approach) <= near;
    }

    /// <summary>
    /// Whether another vehicle on its way aboard over the same ramp stands before <paramref name="trip"/>'s in line; one that waits for steam
    /// (<see cref="Vehicle.Awaits"/>) lets the others by.
    /// </summary>
    public static bool Behind(VehicleSystem system, Vehicle v, DeckTrip trip)
    {
        foreach (var o in system.All)
            if (o != v && !o.Awaits && o.Route.Trip is { Kind: DeckTripKind.Board, Driving: false } t && t.Carrier == trip.Carrier && t.Ramp == trip.Ramp
                && (t.Queue < trip.Queue || t.Queue == trip.Queue && o.Id.Value < v.Id.Value)) return true;

        return false;
    }

    /// <summary>
    /// How many other vehicles are on their way aboard <paramref name="c"/> over ramp <paramref name="ramp"/> and not on it yet.
    /// </summary>
    public static int Queued(VehicleSystem system, Vehicle v, Vehicle c, int ramp) =>
        system.All.Count(o => o != v && o.Route.Trip is { Kind: DeckTripKind.Board, Driving: false } t && t.Carrier == c.Id && t.Ramp == ramp);

    /// <summary>
    /// The way on a deck found for one that waits for steam (<see cref="Vehicle.Awaits"/>) is not driven yet: on its leg it would keep everybody
    /// off the deck for minutes. It was looked for so that an order it can't carry out is refused at once; it is again now and then, and as it goes.
    /// </summary>
    public static void Later(World world, DeckTrip trip) => trip.Again = world.Tick + (long)MathF.Ceiling(LaterSeconds / world.TickSeconds);

    /// <summary>
    /// Whether <paramref name="v"/>, which finds no way on <paramref name="c"/>'s deck, waits for one to open up: while another is about to drive
    /// there, <see cref="BlockedWait"/> at most. The time it or one of those waits for steam (<see cref="Vehicle.Awaits"/>) doesn't count.
    /// </summary>
    public static bool Blocked(World world, VehicleSystem system, Vehicle v, Vehicle c, DeckTrip trip)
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
}
