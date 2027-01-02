using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// <see cref="CombatMode.GroundRange"/>: keeps the nearest hostile that fights hand to hand between <see cref="KeepOut"/> and its gunners'
/// reach, circling the crowd on long legs (a turret fires only steady, and the body's turns swing its base): out and round when they come
/// near, round at a cruise in the band, in toward the crowd when they are out of reach.
/// </summary>
internal static class GroundRange
{
    /// <summary>
    /// The least gap kept to a hostile that fights hand to hand (units: inside it, it goes at its top speed), the gap it settles at (a share of
    /// the turrets' reach, at least <see cref="SettleRoom"/> past the least), and how far out past it counts as too far. Kept at 15 m, a
    /// cruising vehicle was run down by guards faster than its cruise and had one at its side a third of the time.
    /// </summary>
    const float KeepOut = 300, Settle = 0.35f, SettleRoom = 150, TooFar = 1.6f;
    /// <summary>
    /// How much the way to its group's refuge (<see cref="GroundTactics.Refuge"/>) weighs against its way out and round when they come near:
    /// its pursuers run onto its heavy mates.
    /// </summary>
    const float RefugeWeight = 0.6f;
    /// <summary>
    /// How far round from straight away it circles (radians: about 50 degrees out of reach of them and 90 in the band) and its share of its top
    /// speed in the band and closing in.
    /// </summary>
    const float OutArc = 0.9f, BandArc = 1.57f, CruiseShare = 0.7f, CloseShare = 0.6f;
    /// <summary>
    /// The seconds a leg is held, and how much better another must score to be taken before.
    /// </summary>
    const float LegSeconds = 3, Switch = 0.5f;
    /// <summary>
    /// How short the open way along its side's tangent may be before it turns the other way round (units).
    /// </summary>
    const float SideRoom = 150;
    /// <summary>
    /// The cosine between the heading taken and the one wanted under which its way round counts as turned off (60 degrees).
    /// </summary>
    const float SideTurn = 0.5f;

    public static CombatPlan Plan(in TacticContext c)
    {
        var state = c.State;
        var v = c.Vehicle;
        float near = Nearest(c.Picture);
        float settle = MathF.Max(KeepOut + SettleRoom, Settle * GroundTactics.TurretReach(c.World, v));
        var away = GroundTactics.Away(c);
        Vector2 want;
        float speed;
        CombatIntent intent;
        if (near < settle)
        {
            // Out and round: the nearer they are, the straighter away.
            float arc = near < KeepOut ? OutArc : OutArc + (BandArc - OutArc) * (near - KeepOut) / (settle - KeepOut);
            want = GroundHeadings.Rotate(away, state.Side * arc);
            if (GroundTactics.Refuge(c) is { } refuge && refuge - c.At is var to && to.LengthSquared() > 1)
                want = Vector2.Normalize(want + RefugeWeight * Vector2.Normalize(to));
            speed = near < KeepOut ? v.Definition.TopSpeed : v.Definition.TopSpeed * CruiseShare;
            intent = CombatIntent.Kite;
        }
        // Closing in only within the soft leash: beyond it, it circles where it is.
        else if (near > TooFar * settle && (!c.Anchored || Vector2.Distance(c.At, c.Anchor) <= CombatLeash.Soft))
        {
            want = GroundHeadings.Rotate(-away, state.Side * OutArc / 2);
            speed = v.Definition.TopSpeed * CloseShare;
            intent = CombatIntent.Close;
        }
        else
        {
            want = GroundHeadings.Rotate(away, state.Side * BandArc);
            speed = v.Definition.TopSpeed * CruiseShare;
            intent = CombatIntent.Kite;
        }

        if (Arc(c, settle) is { } back) (want, intent) = (back, CombatIntent.Kite);
        if (c.Idle && CombatLeash.Slot(c, settle) - c.At is { } slot && slot.LengthSquared() > 1)
            (want, speed, intent) = (Vector2.Normalize(slot), v.Definition.TopSpeed * CloseShare, CombatIntent.Close);

        var keep = c.Held;
        var (dir, free, _, rough) = GroundHeadings.Choose(c, want, 1, keep * (1 + Switch), escape: intent == CombatIntent.Kite);
        // Its way round runs into the ground or the crowd: round the other way.
        if (free < SideRoom && Vector2.Dot(dir, want) < SideTurn) state.Side = -state.Side;
        c.Hold(dir, LegSeconds);

        return new CombatPlan(c.At + dir * GroundHeadings.ProbeLength, MathF.Min(speed, GroundFeel.Safe(v, free, rough, near < KeepOut)), false, intent);
    }

    /// <summary>
    /// How far round the threats' middle from its group's side a group's range vehicle may circle (radians, about 70 degrees): past it, it was
    /// round behind the gate's structures, out of its mates' fight.
    /// </summary>
    const float GroupArc = 1.2f;

    /// <summary>
    /// The way back into its group's arc (<see cref="GroupArc"/> either side of the group's side of the threats, at <paramref name="settle"/>
    /// from their middle) when it circled out of it; null within it or alone.
    /// </summary>
    static Vector2? Arc(in TacticContext c, float settle)
    {
        if (c.Group is not { Facing: true } g) return null;

        var from = c.At - g.Enemy;
        if (from.LengthSquared() < 1) return null;

        var side = -g.Axis;
        float off = GroundFeel.Angle(MathF.Atan2(from.X, from.Y) - MathF.Atan2(side.X, side.Y));
        if (MathF.Abs(off) <= GroupArc) return null;

        float heading = MathF.Atan2(side.X, side.Y) + Math.Clamp(off, -GroupArc, GroupArc);
        var to = g.Enemy + new Vector2(MathF.Sin(heading), MathF.Cos(heading)) * settle - c.At;
        return to.LengthSquared() > 1 ? Vector2.Normalize(to) : null;
    }

    /// <summary>
    /// The gap to the nearest hostile that fights hand to hand (units; the picture's radius without one).
    /// </summary>
    static float Nearest(CombatPicture p)
    {
        float near = CombatPicture.Radius;
        for (int i = 0; i < p.Count; i++)
            if (!p.Hostiles[i].Ranged && p.Hostiles[i].Gap < near) near = p.Hostiles[i].Gap;

        return near;
    }
}
