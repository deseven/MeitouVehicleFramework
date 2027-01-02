using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The soft leash to where a vehicle belongs (<see cref="TacticContext.Anchor"/>): a pull on every heading's score the farther it is out
/// (<see cref="Pull"/>), and a way back to its place in its group's fight after too long out there (<see cref="Return"/>).
/// </summary>
internal static class CombatLeash
{
    /// <summary>
    /// The soft leash (units from the anchor, <see cref="TacticContext.Anchor"/>): no pull within <see cref="Soft"/>, a pull on every
    /// heading's score rising to <see cref="Weight"/> at <see cref="Firm"/>; <see cref="Seconds"/> beyond the soft radius and
    /// the next leg is a return (<see cref="Return"/>), until it is within <see cref="ReturnTo"/> of it. No hard stop: a manoeuvre may take it
    /// out, the crowd and the ground still count. Left on its own, a vehicle drew the pursuit out 200-400 m from its group and fought there alone.
    /// </summary>
    public const float Soft = 1500, Firm = 2500, Seconds = 20;
    const float Weight = 2 * GroundHeadings.WantWeight, ReturnTo = 0.8f;
    /// <summary>
    /// An armed walker's soft and firm leash (units): it backs from its pursuers while it fires, which takes room.
    /// </summary>
    public const float MechSoft = 2500, MechFirm = 4000;

    static (float Soft, float Firm) Radii(in TacticContext c) =>
        c.State.Mode == CombatMode.MechArmed ? (MechSoft, MechFirm) : (Soft, Firm);

    /// <summary>
    /// How far from the threats' middle on its group's side a returning vehicle heads (units).
    /// </summary>
    const float SideGap = 600;

    /// <summary>
    /// The leash's pull toward the anchor for a vehicle at <paramref name="at"/> (a heading's score weight).
    /// </summary>
    public static float Pull(in TacticContext c, Vector2 at)
    {
        var (soft, firm) = Radii(c);
        return !c.Anchored ? 0 : Weight * Math.Clamp((Vector2.Distance(at, c.Anchor) - soft) / (firm - soft), 0, 1);
    }

    /// <summary>
    /// Counts the time out beyond the soft radius at each look; whether it is on its way back.
    /// </summary>
    public static bool Tether(in TacticContext c)
    {
        var state = c.State;
        if (!c.Anchored) return false;

        float far = Vector2.Distance(c.At, c.Anchor), soft = Radii(c).Soft;
        state.Far = far > soft ? state.Far + VehicleCombat.LookTicks * c.World.TickSeconds : 0;
        if (!state.Returning && state.Far >= Seconds)
        {
            state.Returning = true;
            if (CombatTrace.On) CombatTrace.State(c.World, c.Vehicle, "ai-return", $"far={far / 10:0}");
        }
        else if (state.Returning && far < ReturnTo * soft) (state.Returning, state.Far) = (false, 0);

        return state.Returning;
    }

    /// <summary>
    /// Its place in the fight: <paramref name="gap"/> from the threats' middle (its group's, else its own) on the side of its group (or its
    /// anchor), kept within <see cref="ReturnTo"/> of the soft radius from the anchor; the anchor with no threats in sight.
    /// </summary>
    public static Vector2 Slot(in TacticContext c, float gap)
    {
        var anchor = c.Anchor;
        Vector2? enemy = c.Group is { Facing: true } g ? g.Enemy : c.Picture.Count > 0 ? c.Picture.Centre : null;
        var slot = anchor;
        if (enemy is { } e)
        {
            var side = (c.Group is { Facing: true } h ? h.Centre : anchor) - e;
            slot = e + (side.LengthSquared() > 1 ? Vector2.Normalize(side) : -c.Forward) * gap;
        }

        var off = slot - anchor;
        float most = ReturnTo * Soft;
        return off.Length() > most ? anchor + Vector2.Normalize(off) * most : slot;
    }

    /// <summary>
    /// A return leg: toward its place on its group's side of the fight (<see cref="Slot"/>), at the speed the ground allows, round the crowd.
    /// </summary>
    public static CombatPlan Return(in TacticContext c)
    {
        var (dir, free, _, rough) = GroundHeadings.Choose(c, c.Toward(Slot(c, SideGap)), 1, Vector2.Zero);
        return new CombatPlan(c.At + dir * GroundHeadings.ProbeLength, GroundFeel.Safe(c.Vehicle, free, rough, c.Picture.Near > 0), false, CombatIntent.Return);
    }
}
