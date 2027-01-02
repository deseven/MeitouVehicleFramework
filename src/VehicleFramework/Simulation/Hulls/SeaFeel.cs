namespace VehicleFramework.Vehicles;

/// <summary>
/// A hull's navigation in a seaway, the water's counterpart of a ground vehicle's driving over rough ground: the speed its driver takes it at
/// here and now (<see cref="Safe"/>), from the sea it rides (anticipated: <see cref="HullSea.Roughness"/> against its length) and from how it
/// rides it (felt: <see cref="Watch"/> eases off each time it is thrown clear of the water, and comes back up once the ride is
/// steady). Only the water under and round a hull is known (and only where it is drawn), so this is no route planning: a route is not chosen
/// by the sea, only driven at its speed. No waves to read is flat water and no easing off; <see cref="WaterHull.SeaKeeping"/> 0 switches it
/// off. Direct control is the player's and never eased (<see cref="VehicleDriver"/>). Accepted by the user for now, not happily: on a big wave
/// scale it holds a fast skiff to about half its speed.
/// </summary>
internal static class SeaFeel
{
    /// <summary>
    /// The least it eases off to: a share of what it makes now, and no less than <see cref="Crawl"/> (units per second), never more than it makes.
    /// </summary>
    const float FloorShare = 0.4f, Crawl = 30;
    /// <summary>
    /// What one throw takes off the speed it is held to (a share).
    /// </summary>
    const float EaseStep = 0.15f;
    /// <summary>
    /// The seconds of a steady ride before it comes back up, and how fast it does then (a share of what it makes, per second).
    /// </summary>
    const float SteadySeconds = 10, RecoverShare = 0.02f;

    /// <summary>
    /// The fastest hull <paramref name="v"/>'s driver takes it in the sea it rides now (units per second; <see cref="float.MaxValue"/>: no
    /// limit): the lesser of what the sea allows its length (<see cref="BySea"/>, at its share of the waves) and what it eased off to after being
    /// thrown about (<see cref="Vehicle.SeaEased"/>), no lower than its floor (<see cref="FloorShare"/>, <see cref="Crawl"/>).
    /// </summary>
    public static float Safe(Vehicle v)
    {
        if (v.Definition is not { Medium: VehicleMedium.Water, Hull.SeaKeeping: > 0 } d || v.SeaShare <= 0) return float.MaxValue;

        float safe = MathF.Min(BySea(d, HullSea.Roughness(v) * v.SeaShare), v.SeaEased);
        if (safe >= v.Makes) return float.MaxValue;

        return MathF.Max(safe, MathF.Min(v.Makes, MathF.Max(FloorShare * v.Makes, Crawl)));
    }

    /// <summary>
    /// The speed (units per second) at which a hull of <paramref name="d"/> would be thrown clear of a sea of <paramref name="roughness"/>
    /// (the root mean square of its height, units): a hull follows the waves it does not bridge, so running over one of height H and length
    /// λ at speed U heaves it at (H/2)(2πU/λ)²; the waves it follows are lengths of its own (λ ∝ L) and the highest it meets twice the
    /// significant height (H ≈ 8σ); it leaves the water where that reaches g, at a Froude number U/√(gL) ∝ √(L/σ).
    /// <see cref="WaterHull.SeaKeeping"/> is that constant (fitted to the game's sea: a 5 m skiff held its course at 10 m/s at σ about 1 m and
    /// was thrown at 23 m/s, and at 15 m/s where σ was 0.9 m; at 0.8 it is held to 13 m/s there). So a long hull, and any hull on a calm sea, never meets it.
    /// </summary>
    internal static float BySea(VehicleDefinition d, float roughness)
    {
        if (d.Hull is not { SeaKeeping: > 0 } hull || !(roughness > 0)) return float.MaxValue;

        float length = HullShape.Of(d).Length;
        return hull.SeaKeeping * length * MathF.Sqrt(VehiclePhysics.Gravity / roughness);
    }

    /// <summary>
    /// One tick of how hull <paramref name="v"/> rides the waves. Thrown while making way (clear of the water for as long as it takes to rise
    /// <see cref="ThrowShare"/> of its length and fall back, <see cref="Airborne"/>), it eases off <see cref="EaseStep"/> of the speed it is
    /// held to (the lesser of the sea's, <see cref="BySea"/>, what it eased off to before and what it makes): one throw, one step. After
    /// <see cref="SteadySeconds"/> with no throw it comes back up at <see cref="RecoverShare"/> of what it makes a second, until it is free
    /// again (also while it has no waves to read: <see cref="Safe"/> holds it to nothing then). With the rule off it is free.
    /// </summary>
    public static void Watch(Vehicle v, float dt)
    {
        // Not reset while the waves are not read: the drawn water's sampler loses a hull leaping high off a crest, and the throw went uncounted.
        if (v.Definition is not { Hull.SeaKeeping: > 0 } d || v.Destroyed)
        {
            (v.SeaEased, v.SeaSteady, v.SeaAir) = (float.MaxValue, 0, 0);
            return;
        }

        float air = Clear(v) ? v.SeaAir + dt : 0, airborne = Airborne(d);
        bool thrown = v.SeaAir < airborne && air >= airborne && MathF.Abs(v.Speed) > Crawl;
        (v.SeaAir, v.SeaSteady) = (air, v.SeaSteady + dt);
        if (thrown)
        {
            float held = MathF.Min(MathF.Min(v.SeaEased, BySea(d, HullSea.Roughness(v) * v.SeaShare)), v.Makes);
            (v.SeaEased, v.SeaSteady) = (held * (1 - EaseStep), 0);
        }
        else if (v.SeaSteady >= SteadySeconds && v.SeaEased < float.MaxValue)
        {
            v.SeaEased += RecoverShare * v.Makes * dt;
            if (v.SeaEased >= v.Makes) v.SeaEased = float.MaxValue;
        }
    }

    /// <summary>
    /// The share of its length a hull rises clear of the water in a throw: a planing skiff's hops off the crests of an ordinary sea (a few
    /// tenths of a metre, half a second clear) are its normal ride, a leap of a metre and more off a storm's is a throw.
    /// </summary>
    const float ThrowShare = 0.25f;

    /// <summary>
    /// How long (seconds) a hull of <paramref name="d"/> is clear of the water in a throw: what a body takes to rise <see cref="ThrowShare"/>
    /// of its waterline length and fall back (√(8h/g); a 5 m skiff's second).
    /// </summary>
    internal static float Airborne(VehicleDefinition d) => MathF.Sqrt(8 * ThrowShare * HullShape.Of(d).Length / VehiclePhysics.Gravity);

    /// <summary>
    /// Whether no part of hull <paramref name="v"/> was in the water at the last physics step (it moved no water with it, <see cref="Vehicle.Added"/>).
    /// Its screw alone out of the water is no sign (a skiff's shallow screw clears every ripple), nor is a jolt (its own hard turns and stops
    /// jolt a fast skiff as hard as a landing does).
    /// </summary>
    static bool Clear(Vehicle v) => v.Added.Linear == default;
}
