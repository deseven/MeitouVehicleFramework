using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// <see cref="CombatMode.AirAvoid"/>: a shy orbit (as <see cref="AirRange"/>'s) high over its group's rear (behind its middle along the axis
/// from the threats; alone, over its anchor), out of the shooters' reach: it stays with its group, there for the player's orders. A run
/// straight away took a helicopter 300 m from its group, and pulling out is the player's order.
/// </summary>
internal static class AirAvoid
{
    /// <summary>
    /// The least height over the ground (units; its cruise height if higher), how far behind its group's middle (alone, its anchor) it circles (units), its radius
    /// (units, at least <see cref="AirTactics.LeastRadius"/>), the widest a shooter's reach pushes it (a share of the radius), and its share of
    /// its top speed round and on its way in.
    /// </summary>
    const float Height = 320, Back = 600, Radius = 300, Widest = 3, RoundShare = 0.3f, InShare = 0.7f;

    public static CombatPlan Plan(in TacticContext c)
    {
        var v = c.Vehicle;
        bool fresh = AirTactics.Began(c);
        float height = MathF.Max(Height, v.CruiseHeight);
        float radius = MathF.Max(Radius, AirTactics.LeastRadius(v));
        var centre = AirTactics.Follow(c, Rear(c), radius, fresh);
        float top = v.Definition.TopSpeed;
        return AirTactics.Orbit(c, centre, radius, height, RoundShare * top, InShare * top, CombatIntent.Avoid, shy: true, fresh, Widest * radius);
    }

    /// <summary>
    /// <see cref="Back"/> behind its group's middle (alone, its anchor) away from the threats: over the anchor itself, an order's place by a
    /// gate, it circled over the gate.
    /// </summary>
    static Vector2 Rear(in TacticContext c)
    {
        if (c.Group is { Facing: true } g) return g.Centre - g.Axis * Back;

        var from = c.Anchored ? c.Anchor : c.At;
        if (c.Picture.Count == 0) return from;

        var axis = AirTactics.Threats(c) - from;
        return axis.LengthSquared() > 1 ? from - Vector2.Normalize(axis) * Back : from;
    }
}
