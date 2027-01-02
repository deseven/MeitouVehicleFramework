using System.Numerics;
using Meitou.Data.World;
using static VehicleFramework.Vehicles.BodySpace;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The lanes a vehicle drives over a carrier's ramps by (<see cref="VehicleDeckRoutes"/>), straight in and out: which are wide enough and clear,
/// where the ground before a lowered ramp lets it on and off, and the point it goes up from. In the ramp's own frame
/// (<see cref="RampDefinition.ToRamp"/>). Only looks. Serial phases.
/// </summary>
internal static class RampLanes
{
    /// <summary>
    /// How many body lengths past the ramp's foot (and the body's half length) the approach point lies, so the straight leg has room to bring the
    /// body onto its lane before the plate; how near it a vehicle counts as there (units past its radius).
    /// </summary>
    const float RunIn = 2;
    public const float Near = 40;
    /// <summary>
    /// The steepest ground (rise per unit) the way out to the approach point keeps to: past it (a bank, a drop) the point is nearer the foot.
    /// </summary>
    const float Rise = 0.3f;
    /// <summary>
    /// How far past the ramp's foot a vehicle leaving ends its leg (units past its half length).
    /// </summary>
    const float ExitGap = 5;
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
    /// Whether ramp <paramref name="index"/> of <paramref name="c"/> is fully down.
    /// </summary>
    public static bool Open(Vehicle c, int index) => index >= 0 && index < c.Ramps.Length && index < c.Definition.Ramps.Count && c.Ramps[index].Open;

    /// <summary>
    /// The way in from the ramp's hinge onto the deck (the carrier's space).
    /// </summary>
    public static Vector3 Inward(RampDefinition ramp) => -ramp.Outward;

    /// <summary>
    /// The point of the carrier's space <paramref name="across"/> the ramp's middle and <paramref name="depth"/> in from its hinge (negative: out
    /// past it), at <paramref name="y"/>.
    /// </summary>
    public static Vector3 Point(RampDefinition ramp, float across, float depth, float y) => ramp.FromRamp(new Vector3(across, 0, depth)) with { Y = y };

    /// <summary>
    /// How far out from the hinge ramp <paramref name="index"/>'s lowered plate's free edge lies, flat.
    /// </summary>
    public static float Past(Vehicle c, int index)
    {
        var ramp = c.Definition.Ramps[index];
        return -ramp.ToRamp(ramp.Edge(1, c.Ramps[index].Fit)).Z;
    }

    /// <summary>
    /// How far out from the hinge of ramp <paramref name="index"/> the middle of <paramref name="v"/>'s body stands lined up before its foot, and at
    /// the end of its leg off.
    /// </summary>
    public static float LineUp(Vehicle c, int index, Vehicle v) => Past(c, index) + v.Definition.Size.Z / 2;

    public static float Exit(Vehicle c, int index, Vehicle v) => LineUp(c, index, v) + ExitGap;

    /// <summary>
    /// The point (the world) on the ground under the lane <paramref name="across"/> of <paramref name="ramp"/>, <paramref name="out_"/> from its
    /// hinge.
    /// </summary>
    public static Vector3 OnGround(World world, Vehicle c, RampDefinition ramp, float across, float out_)
    {
        var at = InWorld(c, Point(ramp, across, -out_, 0));
        return at with { Y = world.Walkability.GroundHeight(at.X, at.Z) };
    }

    /// <summary>
    /// How far a lane's middle may lie each side of ramp <paramref name="index"/>'s middle for <paramref name="v"/>'s body with
    /// <see cref="DeckWays.SideGap"/> each side; null when the body does not fit.
    /// </summary>
    public static float? Opening(Vehicle c, int index, Vehicle v)
    {
        float half = c.Definition.Ramps[index].Width / 2 - v.Definition.HalfWidth - DeckWays.SideGap;
        return half >= 0 ? half : null;
    }

    /// <summary>
    /// Whether ramp <paramref name="index"/> ends on ground <paramref name="v"/> drives on: at its foot and a body's length past it the water is
    /// no deeper than it wades.
    /// </summary>
    public static bool Dry(World world, Vehicle v, Vehicle c, int index)
    {
        var ramp = c.Definition.Ramps[index];
        float past = Past(c, index), wading = GroundMap.Wading(v.Definition);
        foreach (float out_ in (ReadOnlySpan<float>)[past, past + v.Definition.Size.Z])
        {
            var at = InWorld(c, Point(ramp, 0, -out_, 0));
            if (WorldWater.Height - world.Walkability.TerrainHeight(at.X, at.Z) > wading) return false;
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="v"/> drives up the ground past ramp <paramref name="index"/>'s foot along its middle lane, as far as its leg
    /// off goes and its body's length on: no rise there steeper than it climbs on that ground (<see cref="ClimbLimits"/>), whichever way it
    /// faces. Steeper, it stalled on the bank and slid back.
    /// </summary>
    public static bool Climbs(World world, VehicleSystem system, Vehicle v, Vehicle c, int index)
    {
        var ramp = c.Definition.Ramps[index];
        var limits = ClimbLimits.Of(v.Definition, v.Mass);
        // The grade over half a body's length, as its wheels feel it: a bump a cell long is a step, no grade.
        float past = Past(c, index), end = past + 1.5f * v.Definition.Size.Z + ExitGap, span = MathF.Max(GroundMap.Cell, v.Definition.Size.Z / 2);
        float Height(float d)
        {
            var at = InWorld(c, Point(ramp, 0, -d, 0));
            return world.Walkability.GroundHeight(at.X, at.Z);
        }

        for (float d = past + span; d <= end; d += GroundMap.Cell)
        {
            float rise = (Height(d) - Height(d - span)) / span;
            var at = InWorld(c, Point(ramp, 0, -d, 0));
            if (rise > limits[(int)system.GroundAt(at.X, at.Z, 1 - 1 / MathF.Sqrt(1 + rise * rise))]) return false;
        }

        return true;
    }

    /// <summary>
    /// The approach point of <paramref name="trip"/> (the world): on its lane straight out from the ramp, <see cref="Run"/> past its foot.
    /// </summary>
    public static Vector3 Approach(World world, Vehicle c, Vehicle v, DeckTrip trip) =>
        OnGround(world, c, c.Definition.Ramps[trip.Ramp], trip.Across, Past(c, trip.Ramp) + Run(world, c, v, trip));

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
            var at = InWorld(c, Point(ramp, trip.Across, -(past + d), 0));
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
    public static sbyte Lined(Vehicle v, Vehicle c, DeckTrip trip, Vector3 approach, out bool there)
    {
        var ramp = c.Definition.Ramps[trip.Ramp];
        var at = ramp.ToRamp(Local(c, v.Position));
        float far = -ramp.ToRamp(Local(c, approach)).Z, half = Opening(c, trip.Ramp, v) ?? 0;
        bool front = MathF.Abs(at.X) <= half + LaneSlack && -at.Z <= far + Near && -at.Z >= LineUp(c, trip.Ramp, v) - 2 * DeckWays.Cell;
        there = front || Vector2.Distance(Flat(v.Position), Flat(approach)) <= v.Definition.Radius + Near;

        var inward = InWorld(c, Inward(ramp)) - c.Position;
        float along = Vector2.Dot(Vector2.Normalize(Flat(v.Forward) + new Vector2(0, 1e-6f)), Vector2.Normalize(Flat(inward)));
        return front && along <= -MathF.Cos(LaneTurn) ? (sbyte)-1 : there && along >= -AcrossLane ? (sbyte)1 : (sbyte)0;
    }

    /// <summary>
    /// A lane's way onto the deck over a ramp: the cell of its point inside the hinge and its place across the ramp.
    /// </summary>
    public readonly record struct Lane(int Cell, float Across, float Depth);

    /// <summary>
    /// The lane over ramp <paramref name="index"/> nearest <paramref name="across"/> (the ramp's own frame) whose way onto the deck is clear.
    /// </summary>
    public static Lane? Entry(DeckWays ways, Vehicle v, Vehicle c, int index, float across)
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
    public static IEnumerable<Lane> Entries(DeckWays ways, Vehicle v, Vehicle c, int index)
    {
        if (Opening(c, index, v) is not { } half) yield break;

        var ramp = c.Definition.Ramps[index];
        var deck = c.Definition.Deck!;
        float length = v.Definition.Size.Z, shallow = length / 2 + ways.Reach + DeckWays.Cell, rim = Rim(ramp, deck);

        int count = (int)MathF.Floor(half / DeckWays.Cell);
        for (int k = -count; k <= count; k++)
        {
            float across = k * DeckWays.Cell;
            var start = Flat(Point(ramp, across, rim, 0));
            foreach (float inner in (ReadOnlySpan<float>)[shallow + length, shallow])
            {
                var point = Flat(Point(ramp, across, inner, 0));
                if (ways.OpenAt(point) is not int cell || !ways.Band(start, point, v.Definition.HalfWidth + DeckWays.SideGap)) continue;

                yield return new Lane(cell, across, inner);
                break;
            }
        }
    }

    /// <summary>
    /// Where the floor begins inside a ramp's hinge (a hinge may stand a little out past the deck's edge).
    /// </summary>
    public static float Rim(RampDefinition ramp, DeckDefinition deck)
    {
        float rim = 0;
        while (rim < 2 * DeckWays.Cell && deck.FloorAt(Flat(Point(ramp, 0, rim, 0))) is null) rim += 0.5f;
        return rim;
    }
}
