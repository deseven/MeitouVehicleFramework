using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The ground modes' planner (<see cref="CombatMode.GroundAssault"/>, <see cref="CombatMode.GroundRange"/>, <see cref="CombatMode.GroundAvoid"/>
/// and the walkers' <see cref="CombatMode.MechArmed"/> and <see cref="CombatMode.MechAvoid"/>): a look's plan from its mode, its leash
/// (<see cref="CombatLeash"/>) and how a body on wheels or legs is driven to it (<see cref="Plan"/>), and what the modes ask of its group. Their
/// headings come from <see cref="GroundHeadings"/>. Every plan but an avoiding vehicle's at its hold point moves.
/// </summary>
internal static class GroundTactics
{
    /// <summary>
    /// The plan of the vehicle's mode, or its way back on the leash, as wheels (<see cref="Leg"/>) or a walker (<see cref="WalkerPlan.Mind"/>)
    /// drive it.
    /// </summary>
    public static CombatPlan? Plan(in TacticContext c)
    {
        if (c.Vehicle.Walk is not null) c.State.Notes.Sight = MechSight.Look(c);
        var plan = c.State.Mode switch
        {
            CombatMode.MechArmed => MechFight.Plan(c),
            CombatMode.GroundAssault => GroundAssault.Plan(c),
            CombatMode.GroundRange => GroundRange.Plan(c),
            CombatMode.GroundAvoid or CombatMode.MechAvoid => GroundAvoid.Plan(c),
            _ => (CombatPlan?)null,
        };
        if (plan is not { } planned) return null;
        if (CombatLeash.Tether(c) && c.State.Phase is not (CombatIntent.Charge or CombatIntent.BreakOut or CombatIntent.Smash or CombatIntent.Back or CombatIntent.Trample)
            && (c.State.Mode != CombatMode.MechArmed || MechFight.Settled(c)))
        {
            c.State.Phase = CombatIntent.None;
            planned = CombatLeash.Return(c);
        }

        // Wheels keep their own probes and no open area: laid in one, they made one pass a run and broke out for the rest (stage 5).
        if (c.Vehicle.Walk is not { } walk) return Leg(c, c.Vehicle.Tip < TippyTip ? planned with { Speed = MathF.Min(planned.Speed, TippySpeed) } : planned);

        return WalkerPlan.Mind(c, walk, planned);
    }

    /// <summary>
    /// A wheeled vehicle's leg as it is driven: a pass, a break-out and a reverse smash straight along their line (checked on the searches'
    /// window when they were chosen, <see cref="GroundHeadings.Lines"/>), anything else to its point by near searches on its own
    /// map (<see cref="CombatPlan.Seek"/>), as every other drive gets there: a leg's point is where to go, not a heading pushed at (a heading's
    /// put out to <see cref="LegLength"/>, a place in its group kept). Steered straight at a point along a heading, vehicles climbed faces their
    /// map had closed and turned round off ledges.
    /// </summary>
    static CombatPlan Leg(in TacticContext c, CombatPlan plan)
    {
        if (plan.Intent is CombatIntent.Charge or CombatIntent.BreakOut or CombatIntent.Smash || plan.Speed <= 0) return plan;

        var to = plan.Point - c.At;
        float length = to.Length();
        var point = plan.Intent != CombatIntent.Hold && length > 1 && length < LegLength ? c.At + to * (LegLength / length) : plan.Point;
        return plan with { Point = point, Seek = true };
    }

    /// <summary>
    /// How far out a wheeled vehicle's leg point is put at least (units): far enough that the driver does not brake for its end before the
    /// next look moves it on, within a near search's reach.
    /// </summary>
    const float LegLength = 600;

    /// <summary>
    /// The tip (<see cref="Stability.Tip"/>) under which a wheeled vehicle is driven no faster than <see cref="TippySpeed"/> in a fight (units per
    /// second: faster than a guard runs). Its turns are held to what its tip takes at the speed it has (<see cref="VehicleDriver"/>), and at
    /// 12-15 m/s a manoeuvre's turn back took it 50-80 m out; at 8-14 m/s, turned at once, a sidecar rig went over.
    /// </summary>
    const float TippyTip = 1, TippySpeed = 100;

    /// <summary>
    /// <paramref name="away"/> turned toward its group's middle by <paramref name="weight"/>; as it was alone (or the group facing nothing).
    /// </summary>
    public static Vector2 ToGroup(in TacticContext c, Vector2 away, float weight)
    {
        if (c.Group is not { Facing: true } g) return away;

        var rear = g.Centre - c.At;
        if (rear.LengthSquared() < 1) return away;

        var want = away + Vector2.Normalize(rear) * weight;
        return want.LengthSquared() > 1e-6f ? Vector2.Normalize(want) : away;
    }

    /// <summary>
    /// The middle of its group's other members that assault (null: none): where a cautious member draws its pursuers, onto them.
    /// </summary>
    public static Vector2? Heavy(in TacticContext c)
    {
        if (c.Group is not { } g) return null;

        Vector2 sum = Vector2.Zero;
        int n = 0;
        foreach (var m in g.Members)
            if (m != c.Vehicle && m.Combat is { Engaged: true, Assaults: true })
                (sum, n) = (sum + new Vector2(m.Position.X, m.Position.Z), n + 1);

        return n > 0 ? sum / n : null;
    }

    /// <summary>
    /// Where a cautious member runs for when pressed: between its group's rear (<see cref="RearGap"/> behind its middle along the axis) and its
    /// heavy mates (<see cref="Heavy"/>); null alone or with its group facing nothing.
    /// </summary>
    public static Vector2? Refuge(in TacticContext c)
    {
        if (c.Group is not { Facing: true } g) return null;

        var rear = g.Centre - g.Axis * RearGap;
        return Heavy(c) is { } heavy ? (rear + heavy) / 2 : rear;
    }

    internal const float RearGap = 600;

    /// <summary>
    /// The direction from the threats' middle to the vehicle (its group's threats' with none of its own; its nose's way when it stands on it).
    /// </summary>
    public static Vector2 Away(in TacticContext c)
    {
        // None of its own in sight: its group's (its own picture's middle is then where it stands, and it went on along its nose).
        var away = c.At - (c.Picture.Count == 0 && c.Group is { Facing: true } g ? g.Enemy : c.Picture.Centre);
        return away.LengthSquared() > 1 ? Vector2.Normalize(away) : c.Forward;
    }

    /// <summary>
    /// The least reach of the weapons worked now (units; <see cref="DefaultReach"/> when none is known).
    /// </summary>
    public static float TurretReach(World world, Vehicle v)
    {
        float least = VehicleWeapons.Reach(v);
        return float.IsFinite(least) ? least : DefaultReach;
    }

    const float DefaultReach = 600;
}
