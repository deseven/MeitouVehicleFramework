namespace VehicleFramework.Vehicles;

/// <summary>
/// <see cref="CombatMode.AirRange"/>: high and farther out, round the crowd's leading edge (the picture's middle weighs the near ones most) at
/// a radius its turrets reach from, turning back or going wider where its way runs into a shooter's reach: its gunners work the front of the
/// enemy while their bolts fall short, and it backs off as they come on (the middle moves with them).
/// </summary>
internal static class AirRange
{
    /// <summary>
    /// The height over the ground (units: from 30 m over its targets its bolts get the most from it and theirs the least), the radius as a
    /// share of its turrets' reach from there (at least <see cref="AirTactics.LeastRadius"/>) and the widest it goes from shooters, and its share of its top speed round it and on
    /// its way in.
    /// </summary>
    const float Height = 320, ReachShare = 0.55f, WidestShare = 0.9f, RoundShare = 0.3f, InShare = 0.7f;

    public static CombatPlan Plan(in TacticContext c)
    {
        var v = c.Vehicle;
        bool fresh = AirTactics.Began(c);
        float reach = AirTactics.Reach(c.World, v, Height);
        float flat = MathF.Sqrt(MathF.Max(0, reach * reach - Height * Height));
        float radius = MathF.Max(ReachShare * flat, AirTactics.LeastRadius(v));
        var centre = AirTactics.Follow(c, AirTactics.Threats(c), radius, fresh);
        float top = v.Definition.TopSpeed;
        return AirTactics.Orbit(c, centre, radius, Height, RoundShare * top, InShare * top, CombatIntent.Orbit, shy: true, fresh, WidestShare * flat);
    }
}
