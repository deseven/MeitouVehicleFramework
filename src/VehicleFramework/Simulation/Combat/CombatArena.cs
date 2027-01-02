using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The open area a walker's fight is laid in: as it starts, the nearest round of open ground its turns and passes fit in
/// (<see cref="ArenaRadius"/>), and back to it by a near search whenever a manoeuvre other than a pass took it out
/// (<see cref="CombatIntent.Gather"/>): the pursuit comes to it there, away from the rocks and walls a town's gate has.
/// </summary>
internal static class CombatArena
{
    /// <summary>
    /// How far round it an open area is looked for as a fight starts (units), the step between the centres tried and between the points
    /// sampled inside one, and the map's blocks worked out for the search at most.
    /// </summary>
    const float ArenaReach = 1500, ArenaStep = 100, ArenaSample = 40;
    const int Budget = 256;
    /// <summary>
    /// Out of its area further than this share of its radius it goes back; it is back within the second share.
    /// </summary>
    const float ArenaLeave = 1.3f, ArenaBack = 0.6f;

    /// <summary>
    /// Finds its open area at the fight's first look (<see cref="CombatState.Arena"/>; null: none in reach).
    /// </summary>
    public static void Ask(in TacticContext c)
    {
        var state = c.State;
        if (!state.ArenaAsked)
        {
            state.ArenaAsked = true;
            state.Arena = Arena(c);
            if (CombatTrace.On)
                CombatTrace.State(c.World, c.Vehicle, "ai-arena", state.Arena is { } a ? $"off={Vector2.Distance(a, c.At):0} radius={ArenaRadius(c.Vehicle.Definition):0}" : "none");
        }
    }

    /// <summary>
    /// The radius of open ground its passes and turns need (units): its turn at its top speed, and its length.
    /// </summary>
    public static float ArenaRadius(VehicleDefinition d) =>
        (d.Turning is { TurnRate: > 0 } skid ? d.TopSpeed / skid.TurnRate : 0) + d.Size.Z;

    /// <summary>
    /// The middle of the round of open ground its passes and turns fit in (<see cref="ArenaRadius"/>) nearest its anchor
    /// (<see cref="TacticContext.Anchor"/>: it stays with its group), centres tried out to <see cref="ArenaReach"/>; null when none.
    /// </summary>
    public static Vector2? Arena(in TacticContext c)
    {
        int budget = Budget;
        float radius = ArenaRadius(c.Vehicle.Definition);
        var from = c.Anchored ? c.Anchor : c.At;
        if (Fits(c.Map, from, radius, ref budget)) return from;

        for (float r = ArenaStep; r <= ArenaReach; r += ArenaStep)
        {
            int count = Math.Max(8, (int)(2 * MathF.PI * r / ArenaStep));
            for (int k = 0; k < count; k++)
            {
                float a = k * 2 * MathF.PI / count;
                var centre = from + new Vector2(MathF.Sin(a), MathF.Cos(a)) * r;
                if (Fits(c.Map, centre, radius, ref budget)) return centre;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether the round of <paramref name="radius"/> about <paramref name="centre"/> is open, sampled every <see cref="ArenaSample"/>.
    /// </summary>
    static bool Fits(GroundMap? map, Vector2 centre, float radius, ref int budget)
    {
        if (map is null) return true;

        for (float r = 0; r <= radius; r += ArenaSample)
        {
            int count = r == 0 ? 1 : Math.Max(6, (int)(2 * MathF.PI * r / ArenaSample));
            for (int k = 0; k < count; k++)
            {
                float a = k * 2 * MathF.PI / count;
                if (GroundFeel.CostAt(map, centre + new Vector2(MathF.Sin(a), MathF.Cos(a)) * r, ref budget) < 0) return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The walk to its open area (<see cref="CombatState.Arena"/>) when it is out of it on a manoeuvre that is no pass, by the near search; null
    /// when it is in it (or charging through the crowd, or breaking out: those may leave it, and it comes back after).
    /// </summary>
    public static CombatPlan? Gather(in TacticContext c, CombatPlan plan)
    {
        var state = c.State;
        if (state.Arena is not { } arena || plan.Intent is CombatIntent.Charge or CombatIntent.BreakOut or CombatIntent.Avoid) return null;

        float radius = ArenaRadius(c.Vehicle.Definition), off = Vector2.Distance(c.At, arena);
        bool was = state.Gathering;
        state.Gathering = off > radius * (was ? ArenaBack : ArenaLeave);
        if (!state.Gathering) return null;

        if (!was && CombatTrace.On) CombatTrace.State(c.World, c.Vehicle, "ai-gather", $"to={off:0}");
        return new CombatPlan(arena, plan.Speed, false, CombatIntent.Gather, Seek: true);
    }
}
