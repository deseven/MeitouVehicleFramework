using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where on a carrier's deck a vehicle stands at the end of its way (<see cref="VehicleDeckRoutes"/>): whole on one floor, clear of what else is
/// there and off every ramp's way in, as it comes (<see cref="Spot"/>) or turned about to face a way out (<see cref="FacingOut"/>). Only looks.
/// Serial phases.
/// </summary>
internal static class DeckParking
{
    /// <summary>
    /// The room kept round a parked body (units), and how far in from a ramp's hinge past a body's length no place is taken (its way in).
    /// </summary>
    public const float ParkGap = 6;
    const float ZoneGap = 10;
    /// <summary>
    /// How many places nearest the goal are tried before the deck counts as full, those in a ramp's way in left out: beside a wide ramp they
    /// alone were more, and an empty deck was full.
    /// </summary>
    const int SpotTries = 2000;
    /// <summary>
    /// How far off a ramp's way out a parked body may face and still count as facing it (radians, about 30 degrees).
    /// </summary>
    const float FaceOut = 0.5f;

    /// <summary>
    /// A place on the deck: its cell, the body's footprint there and the way to it from the spread's seed (the carrier's x and z).
    /// </summary>
    public readonly record struct Place(int Cell, DeckWays.Footprint Print, List<Vector2> Way);

    /// <summary>
    /// The free place nearest <paramref name="goal"/> the spread reaches where <paramref name="v"/>'s body fits facing the way it gets there
    /// (<paramref name="along"/> where it starts), with <see cref="ParkGap"/> round it and off every lowered ramp's way in; null when none of the
    /// <see cref="SpotTries"/> nearest does.
    /// </summary>
    public static Place? Spot(DeckWays ways, (int[] Cost, int[] From) spread, Vehicle v, Vehicle c, Vector2 goal, Vector2 along)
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
    public static (int Pose, DeckWays.Footprint Print)? FacingOut(DeckWays ways, DeckTurns turns, Vehicle v, Vehicle c, Vector2 goal, float settle)
    {
        var poses = new List<int>();
        for (int p = 0; p < turns.Count; p++)
            if (turns.Reached(p) && FacesOut(v, c, turns.Facing(p))) poses.Add(p);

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
    public static bool FacesOut(Vehicle v, Vehicle c, Vector2 facing)
    {
        for (int i = 0; i < c.Definition.Ramps.Count; i++)
            if (RampLanes.Open(c, i) && RampLanes.Opening(c, i, v) is not null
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
    public static bool InWay(Vehicle c, Vehicle v, DeckWays.Footprint print)
    {
        float zone = v.Definition.Size.Z + ZoneGap;
        var side = new Vector2(print.Along.Y, -print.Along.X);
        for (int i = 0; i < c.Definition.Ramps.Count; i++)
        {
            if (!RampLanes.Open(c, i)) continue;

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
}
