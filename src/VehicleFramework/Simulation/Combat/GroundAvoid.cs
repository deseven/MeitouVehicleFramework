using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// <see cref="CombatMode.GroundAvoid"/> (nothing to fight with): keeps out of the hostiles' way while staying with its group, there for the
/// player's orders (taking the injured, pulling back, stopping for repairs: all the player's, none of its own). It stands at its hold point
/// behind its group (<see cref="Point"/>) and, when a hostile comes near or runs for it, moves on at its top speed away from them, toward its
/// hold point and its heavy mates, holding a heading a while, then back to the point. It never flees the fight: a straight run away took a
/// vehicle 300-500 m from its group, alone with its pursuers.
/// </summary>
internal static class GroundAvoid
{
    /// <summary>
    /// The hold point: how far behind its group's middle along the group's axis (units), how far apart its members stand across it (units), and
    /// how near counts as there (units).
    /// </summary>
    const float Back = GroundTactics.RearGap, Apart = 200, There = 100;
    /// <summary>
    /// The nearest hostile's gap that moves it on (or one after it within <see cref="Chased"/>) and the gap beyond which it goes back to its
    /// point (units).
    /// </summary>
    const float Pressed = 400, Chased = 600, Clear = 600;
    /// <summary>
    /// What the way back to its point and to its heavy mates weigh against straight away from the hostiles, moving on.
    /// </summary>
    const float PointWeight = 0.6f, HeavyWeight = 0.4f;
    /// <summary>
    /// The seconds a heading is held before another is taken, unless one scores better by <see cref="Switch"/>; its share of its top speed on
    /// its way to its point.
    /// </summary>
    const float HoldSeconds = 2, Switch = 0.4f, CruiseShare = 0.6f;

    public static CombatPlan Plan(in TacticContext c)
    {
        var state = c.State;
        var v = c.Vehicle;
        var point = Point(c);
        state.Avoiding = state.Avoiding ? c.Picture.Nearest < Clear : c.Picture.Nearest < Pressed || Chaser(c.Picture);
        if (!state.Avoiding)
        {
            var to = point - c.At;
            if (to.Length() <= There) return new CombatPlan(c.At, 0, false, CombatIntent.Hold);

            var (way, open, _, bumps) = GroundHeadings.Choose(c, Vector2.Normalize(to), 1, Vector2.Zero);
            // Wheels go to the place itself by near searches (GroundTactics.Leg); a walker steers along the heading.
            return new CombatPlan(v.Walk is null ? point : c.At + way * GroundHeadings.ProbeLength,
                MathF.Min(v.Definition.TopSpeed * CruiseShare, GroundFeel.Safe(v, open, bumps)), false, CombatIntent.Hold);
        }

        var want = GroundTactics.Away(c) + PointWeight * c.Toward(point) + HeavyWeight * c.Toward(GroundTactics.Heavy(c) ?? c.At);
        want = want.LengthSquared() > 1e-6f ? Vector2.Normalize(want) : GroundTactics.Away(c);
        var keep = c.Held;
        var (dir, free, _, rough) = GroundHeadings.Choose(c, want, 1, keep * (1 + Switch), escape: true);
        c.Hold(dir, HoldSeconds);

        return new CombatPlan(c.At + dir * GroundHeadings.ProbeLength, GroundFeel.Safe(v, free, rough, c.Picture.Near > 0), false, CombatIntent.Avoid);
    }

    /// <summary>
    /// Its hold point: behind the middle of its group's members the AI drives (<see cref="CombatGroup.Centre"/>), across the axis by its place
    /// among them, within the soft leash of the anchor; alone, its own anchor.
    /// </summary>
    public static Vector2 Point(in TacticContext c)
    {
        if (c.Group is not { } g) return c.Anchor;

        int index = g.Members.IndexOf(c.Vehicle);
        var across = new Vector2(g.Axis.Y, -g.Axis.X) * ((index - (g.Members.Count - 1) / 2f) * Apart);
        var point = g.Centre - (g.Facing ? g.Axis * Back : Vector2.Zero) + across;
        var off = point - g.Anchor;
        return off.Length() > CombatLeash.Soft ? g.Anchor + Vector2.Normalize(off) * CombatLeash.Soft : point;
    }

    /// <summary>
    /// Whether a hostile after it (its fight's target aboard, or besieging it) is within <see cref="Chased"/>.
    /// </summary>
    static bool Chaser(CombatPicture p)
    {
        for (int i = 0; i < p.Count; i++)
            if (p.Hostiles[i].Threatens && p.Hostiles[i].Gap < Chased) return true;

        return false;
    }
}
