using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// <see cref="CombatMode.AirAssault"/>: low and close, round the hostiles that hurt it, so its gunners shoot from near and along its turn (an
/// orbit keeps the middle where a side's gun bears and still relative to the body, which a turret's steady aim needs). It circles the
/// shooters nearest the crowd first (melee can't reach it; they can), else the crowd's middle, at <see cref="Radius"/> and
/// <see cref="Height"/>, never hanging still.
/// </summary>
internal static class AirAssault
{
    /// <summary>
    /// The height over the ground (units: well over a crowd's heads and blows, near enough for its bolts), the radius round the middle (units; at
    /// least <see cref="AirTactics.LeastRadius"/>), its share of its top speed round it and on its way in, and how far from the crowd's middle a
    /// shooter is still the middle it circles (units).
    /// </summary>
    const float Height = 200, Radius = 130, RoundShare = 0.5f, InShare = 0.8f, Hunt = 600;
    /// <summary>
    /// How far over the ground a shooter stands to count as up on something (units).
    /// </summary>
    const float Raised = 30;

    public static CombatPlan Plan(in TacticContext c)
    {
        var v = c.Vehicle;
        bool fresh = AirTactics.Began(c);
        float radius = MathF.Max(Radius, AirTactics.LeastRadius(v));
        var centre = AirTactics.Follow(c, Target(c), radius, fresh);
        float top = v.Definition.TopSpeed;
        return AirTactics.Orbit(c, centre, radius, Height, RoundShare * top, InShare * top, CombatIntent.Orbit, shy: false, fresh);
    }

    /// <summary>
    /// What it circles: the nearest hostile with a crossbow in hand within <see cref="Hunt"/> of the threats' middle
    /// (<see cref="AirTactics.Threats"/>), else that middle. Only one on the ground: one on a wall or a roof (or at a turret) stands behind
    /// its parapet, where the bolts met stone and the circle hugged the wall in its reach.
    /// </summary>
    static Vector2 Target(in TacticContext c)
    {
        var p = c.Picture;
        var middle = AirTactics.Threats(c);
        Vector2 best = middle;
        float nearest = float.MaxValue;
        for (int i = 0; i < p.Count; i++)
        {
            ref readonly var h = ref p.Hostiles[i];
            if (!h.Ranged || Vector2.Distance(h.At, middle) > Hunt || c.World.Characters.Cold(h.Slot) is not { Gunning: null }
                || c.World.Characters.Next[h.Slot].Position.Y - AirTactics.Ground(c.World, h.At) > Raised) continue;
            if (h.Gap < nearest) (best, nearest) = (h.At, h.Gap);
        }

        return best;
    }
}
