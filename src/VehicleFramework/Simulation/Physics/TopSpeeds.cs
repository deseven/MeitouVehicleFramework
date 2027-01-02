using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The one place a vehicle's speeds come from: its top speed (<see cref="Of"/>, the definition's <see cref="VehicleDefinition.TopSpeed"/>,
/// which <see cref="VehicleDefinition.WithInstalled"/> sets from here), what it makes in ideal conditions and no limit of the physics; what
/// it makes now with the power and mass it has (<see cref="Attainable"/>); and the real limit of its drive (<see cref="DriveLimit"/>). An
/// engine's is worked out of its power: on wheels against the rolling of the laden weight and what resists its way (<see cref="Along"/>), on water against the hull's drag, under a rotor from what hovering leaves, under
/// gas from the propeller's push against the drag. The laden weight is the definition's <see cref="VehicleDefinition.DesignMass"/>: its
/// design load and its tanks full. Everything is in the world's units (10 to a metre) but the powers, in watts.
/// </summary>
public static class TopSpeeds
{
    /// <summary>
    /// Watts in the world's units (kg units² / s³).
    /// </summary>
    const float UnitsPerWatt = VehicleDynamics.UnitsPerWatt;
    /// <summary>
    /// The least an engine's top speed is (units per second): one worked out lower is none, and the vehicle does not move as
    /// fitted (<see cref="VehicleDefinition.Powerless"/>).
    /// </summary>
    public const float Least = 1;

    /// <summary>
    /// The top speed of <paramref name="d"/> as it is fitted (units per second). Worked out for an engine's: a hull's and an
    /// airship's always (their physics is that balance), a wheeled vehicle's and a rotor craft's when the definition gives its
    /// <see cref="VehicleDefinition.Resistance"/>. Any other's is the definition's own (muscle power, a chassis without the figure), and 0
    /// for one without a drive.
    /// A ground vehicle's is no more than its gearing's (<see cref="Gearing.TopSpeed"/>), and none when its pull does not take its
    /// <see cref="VehicleDefinition.LeastClimb"/>. One under <see cref="Least"/> is 0.
    /// </summary>
    public static float Of(VehicleDefinition d)
    {
        if (d.Power.Source != PowerSource.Engine) return d.Power.Source == PowerSource.None ? 0 : d.TopSpeed;

        float speed = Engine(d);
        return speed >= Least ? speed : 0;
    }

    /// <summary>
    /// The top speed of <paramref name="d"/> going backwards (units per second). A hull's is where its screw's push there,
    /// <see cref="WaterHull.Astern"/> of its push ahead, meets the same resistance; a paddled hull's its pace times the cube root of that share. On
    /// wheels or legs it is where the drive gives no more that way: a walker's <see cref="WalkerDefinition.BackShare"/> of its top speed, any
    /// other's <see cref="VehicleDefinition.BackShare"/> of it (null: <see cref="ReverseShare"/>, and no less than drivers back it at by
    /// themselves, <see cref="VehicleDriver.BackingSpeed"/>; just that on two wheels in line, which have no reverse gear: its rider walks it back).
    /// An air vehicle's is its <see cref="VehicleDefinition.TopSpeed"/>.
    /// </summary>
    public static float Astern(VehicleDefinition d)
    {
        switch (d.Medium)
        {
            case VehicleMedium.Water:
                float share = (d.Hull ?? new WaterHull()).Astern;
                return d.Power.Source == PowerSource.Engine ? MathF.Min(d.TopSpeed, Hull(d, d.Power.Watts, share)) : d.TopSpeed * MathF.Cbrt(share);
            case VehicleMedium.Ground when (d.Walker?.BackShare ?? d.BackShare) is { } given:
                return given * d.TopSpeed;
            case VehicleMedium.Ground:
                return MathF.Min(d.TopSpeed, MathF.Max(d.Balance is null ? ReverseShare * d.TopSpeed : 0, VehicleDriver.BackingSpeed));
            default:
                return d.TopSpeed;
        }
    }

    /// <summary>
    /// A reverse gear's top as a share of the top speed: about a car's, whose reverse is geared as its first.
    /// </summary>
    const float ReverseShare = 0.25f;

    static float Engine(VehicleDefinition d)
    {
        float watts = d.Power.Watts, laden = d.DesignMass;
        switch (d.Medium)
        {
            case VehicleMedium.Water:
                return Hull(d, watts);
            case VehicleMedium.Air when d.Flight is { Gas: not null } flight:
                return Gas(flight, d.Drag, watts);
            case VehicleMedium.Air when d.Flight is { } flight:
                return d.Resistance > 0 ? Rotor(flight, Along(d), watts, laden) : flight.TakesOff(watts, laden) ? d.TopSpeed : 0;
            default:
                if (d.Resistance > 0) return OnWheels(d)?.Speed ?? 0;
                if (!Climbs(d.LeastClimb, Rolling(d), watts, PullSpeed(d), laden)) return 0;
                return MathF.Min(d.TopSpeed, Cap(d) ?? float.PositiveInfinity);
        }
    }

    /// <summary>
    /// <paramref name="d"/> with the <see cref="VehicleDefinition.Resistance"/> its given <see cref="VehicleDefinition.TopSpeed"/> stands for,
    /// where it gives none: an engine's on wheels or legs (its power against rolling on dirt and the resistance, with its
    /// <see cref="VehicleDefinition.DesignMass"/>) and under a rotor (what hovering with that mass leaves). The physics meets that resistance,
    /// so the figure is again what it makes in ideal conditions; one whose power falls short of the figure even without it gets the air's
    /// <see cref="VehicleDefinition.Drag"/>, and its figure is what its power makes. Any other is as given.
    /// </summary>
    internal static VehicleDefinition Resolved(VehicleDefinition d)
    {
        float top = d.TopSpeed;
        if (d.Power.Source != PowerSource.Engine || d.Resistance > 0 || !(top >= Least) || !float.IsFinite(top) || !(d.Power.Watts > 0)) return d;

        float power = d.Power.Watts * UnitsPerWatt, laden = d.DesignMass;
        switch (d.Medium)
        {
            case VehicleMedium.Ground:
                float rolling = MathF.Max(0, Rolling(d)) * laden * VehiclePhysics.Gravity;
                return d with { Resistance = MathF.Max(d.Drag, (power - rolling * top) / (top * top * top)) };
            case VehicleMedium.Air when d.Flight is { Gas: null } flight && flight.TakesOff(d.Power.Watts, laden):
                // As much as both its spare power and its lean at its tilt carry at the figure.
                float spare = flight.Efficiency * (d.Power.Watts - flight.HoverPower(laden)) * UnitsPerWatt;
                return spare > 0 ? d with { Resistance = MathF.Min(spare / (top * top * top), Leaning(flight, laden) / (top * top)) } : d;
            default:
                return d;
        }
    }

    /// <summary>
    /// What resists a wheeled vehicle's or a rotor craft's way besides rolling or hovering (as <see cref="VehicleDefinition.Drag"/>, kg per
    /// unit), in its physics and its figure alike: the larger of its <see cref="VehicleDefinition.Resistance"/> and its drag.
    /// </summary>
    internal static float Along(VehicleDefinition d) => MathF.Max(d.Resistance, d.Drag);

    /// <summary>
    /// The speed <paramref name="d"/> makes at full throttle with <paramref name="mass"/> kilograms and <paramref name="watts"/> of drive (units
    /// per second): on level dirt or in still air, by the model <see cref="Of"/> works the figure out with, with what it has now instead of its
    /// design mass and rated power. Lighter, it makes more than its figure; laden, less. A hull's is <see cref="HullDynamics.Attainable"/>;
    /// muscle's and a figure given without a resistance are the figure.
    /// </summary>
    internal static float Attainable(VehicleDefinition d, float mass, float watts)
    {
        if (d.Power.Source != PowerSource.Engine || !(d.TopSpeed > 0)) return d.TopSpeed;

        switch (d.Medium)
        {
            case VehicleMedium.Air when d.Flight is { Gas: not null } flight:
                return Gas(flight, d.Drag, watts);
            case VehicleMedium.Air when d.Flight is { } flight:
                return d.Resistance > 0 ? Rotor(flight, Along(d), watts, mass) : d.TopSpeed;
            case VehicleMedium.Ground when d.Resistance > 0:
                return MathF.Min(Ground(Rolling(d), Along(d), watts, mass), Cap(d) ?? float.PositiveInfinity);
            default:
                return d.TopSpeed;
        }
    }

    /// <summary>
    /// The same for <paramref name="v"/> as it is now, with those it tows: its power meets their rolling and what resists their way too.
    /// </summary>
    internal static float Attainable(Vehicle v)
    {
        var d = v.Definition;
        if (v.Towing is null || d.Power.Source != PowerSource.Engine || !(d.TopSpeed > 0 && d.Resistance > 0)) return Attainable(d, v.Mass, v.Watts);

        float mass = 0, rolling = 0, along = 0;
        foreach (var one in new Train(v)) (mass, rolling, along) = (mass + one.Mass, rolling + Rolling(one.Definition) * one.Mass, along + Along(one.Definition));
        return MathF.Min(Ground(rolling / mass, along, v.Watts, mass), Cap(d) ?? float.PositiveInfinity);
    }

    /// <summary>
    /// The speed past which a ground vehicle's drive gives nothing going ahead (units per second; backwards: <see cref="Astern"/>): a real limit
    /// of its drive, never its figure. An engine's gearing's top gear at its redline (<see cref="Gearing.TopSpeed"/>: a rev limiter, which gravity
    /// can still take it past); muscle's its puller's or rider's own pace, the <see cref="VehicleDefinition.TopSpeed"/> given.
    /// </summary>
    internal static float DriveLimit(VehicleDefinition d) =>
        d.Power.Source == PowerSource.Engine ? d.Gearing?.TopSpeed ?? float.PositiveInfinity : d.TopSpeed;

    /// <summary>
    /// What the top speed of a ground vehicle with an engine and a <see cref="VehicleDefinition.Resistance"/> is made of (the one
    /// <see cref="Of"/> takes), or null for any other or one that makes no way as fitted.
    /// </summary>
    public static GroundLimits? Limits(VehicleDefinition d) => d.Medium == VehicleMedium.Ground ? OnWheels(d) : null;

    static GroundLimits? OnWheels(VehicleDefinition d)
    {
        if (d.Power.Source != PowerSource.Engine || !(d.Resistance > 0)) return null;

        float watts = d.Power.Watts, laden = d.DesignMass, rolling = Rolling(d), bare = d.Bare.Resistance;
        if (!Climbs(d.LeastClimb, rolling, watts, PullSpeed(d), laden)) return null;

        var limits = new GroundLimits(Ground(rolling, Along(d), watts, laden), Cap(d), bare > 0 ? d.Resistance / bare : 1);
        return limits.Speed >= Least ? limits : null;
    }

    /// <summary>
    /// What caps a ground vehicle's speed beyond its power: its gearing's top speed and a walker's pace, the lower (null: nothing).
    /// </summary>
    static float? Cap(VehicleDefinition d) => (d.Gearing?.TopSpeed, d.Walker?.Pace) switch
    {
        ({ } gears, { } pace) => MathF.Min(gears, pace),
        var (gears, pace) => gears ?? pace,
    };

    /// <summary>
    /// The share of a ground vehicle's weight its rolling takes on dirt, the ground its top speed is worked out on.
    /// </summary>
    internal static float Rolling(VehicleDefinition d) => (d.Ground ?? (d.Walker is null ? GroundResponse.Default : WalkerDynamics.Feet))[GroundType.Dirt].Rolling;

    /// <summary>
    /// A ground vehicle's speed under which its drive no longer grows as power over speed (units per second): its gearing's, else
    /// <see cref="Gearing.PullSpeed"/>'s default.
    /// </summary>
    public static float PullSpeed(VehicleDefinition d) => d.Gearing?.PullSpeed ?? DefaultPull;

    static readonly float DefaultPull = new Gearing().PullSpeed;

    /// <summary>
    /// Whether a pull from rest of <paramref name="watts"/> over <paramref name="pullSpeed"/> takes <paramref name="mass"/> kilograms
    /// up a slope of <paramref name="degrees"/> rolling the share <paramref name="rolling"/> of its weight (0 degrees: always).
    /// </summary>
    public static bool Climbs(float degrees, float rolling, float watts, float pullSpeed, float mass)
    {
        if (!(degrees > 0)) return true;

        float slope = degrees * MathF.PI / 180, weight = mass * VehiclePhysics.Gravity;
        return watts * UnitsPerWatt / pullSpeed >= weight * (MathF.Sin(slope) + MathF.Max(0, rolling) * MathF.Cos(slope));
    }

    /// <summary>
    /// On wheels: the speed at which rolling <paramref name="mass"/> kilograms (the share <paramref name="rolling"/> of the weight,
    /// whatever the speed) and <paramref name="resistance"/> (times the square of the speed) together take <paramref name="watts"/>.
    /// </summary>
    public static float Ground(float rolling, float resistance, float watts, float mass)
    {
        if (!(watts > 0)) return 0;

        double power = watts * UnitsPerWatt, drag = MathF.Max(0, rolling) * mass * VehiclePhysics.Gravity;
        if (!(resistance > 0)) return drag > 0 ? (float)(power / drag) : 0;

        // v³ + p v = q has one real root for p >= 0 (Cardano).
        double p = drag / resistance, q = power / resistance, root = Math.Sqrt(q * q / 4 + p * p * p / 27);
        return (float)(Math.Cbrt(q / 2 + root) + Math.Cbrt(q / 2 - root));
    }

    /// <summary>
    /// On water: where the push of <paramref name="d"/>'s screw on <paramref name="watts"/> (<see cref="HullScrew.Thrust(VehicleDefinition, float, float)"/>,
    /// <paramref name="share"/> of it) meets the hull's resistance (<see cref="HullDynamics.Resistance"/>) on calm water, weighing
    /// <paramref name="mass"/> kilograms (null: its design mass).
    /// </summary>
    public static float Hull(VehicleDefinition d, float watts, float share = 1, float? mass = null)
    {
        if (!(watts > 0 && share > 0)) return 0;

        float weighs = mass ?? d.DesignMass;
        // The push falls with the speed and the resistance grows: one crossing, found by halving.
        double low = 0, high = Least;
        while (high < 1e5 && share * HullScrew.Thrust(d, watts, (float)high) > HullDynamics.Resistance(d, (float)high, weighs)) high *= 2;
        for (int i = 0; i < 50; i++)
        {
            double mid = (low + high) / 2;
            if (share * HullScrew.Thrust(d, watts, (float)mid) > HullDynamics.Resistance(d, (float)mid, weighs)) low = mid;
            else high = mid;
        }

        return (float)low;
    }

    /// <summary>
    /// The water's resistance to hull <paramref name="d"/> going <paramref name="speed"/> units a second on calm water with its design mass (a
    /// force in the world's units, <see cref="HullDynamics.Resistance"/>): what its screw's push meets at its top speed.
    /// </summary>
    public static float HullResistance(VehicleDefinition d, float speed) => HullDynamics.Resistance(d, speed, d.DesignMass);

    /// <summary>
    /// Under a rotor: what <paramref name="watts"/> leave over hovering with <paramref name="mass"/> kilograms, turned into way
    /// against <paramref name="resistance"/>, and no faster than leaning at its <see cref="FlightDefinition.MaxTilt"/> holds that
    /// resistance with its lift (its weight's). A heavier one is slower by its power, and one that does not take off with it
    /// (<see cref="FlightDefinition.TakesOff"/>) makes no way at all.
    /// </summary>
    public static float Rotor(FlightDefinition flight, float resistance, float watts, float mass)
    {
        if (!flight.TakesOff(watts, mass)) return 0;

        float spare = flight.Efficiency * (watts - flight.HoverPower(mass));
        return spare > 0 && resistance > 0 ? MathF.Min(MathF.Cbrt(spare * UnitsPerWatt / resistance), MathF.Sqrt(Leaning(flight, mass) / resistance)) : 0;
    }

    /// <summary>
    /// The most a rotor craft's lift leaning at its tilt pushes it along with <paramref name="mass"/> kilograms (its weight times the tilt's
    /// tangent, a force in the world's units).
    /// </summary>
    static float Leaning(FlightDefinition flight, float mass) => mass * VehiclePhysics.Gravity * MathF.Tan(flight.MaxTilt);

    /// <summary>
    /// Under gas: where the propeller's push on <paramref name="watts"/> (<see cref="FlightDefinition.Push"/>: a standing
    /// propeller's, and no more than its power gives at the speed) meets the body's <paramref name="drag"/>.
    /// </summary>
    public static float Gas(FlightDefinition flight, float drag, float watts)
    {
        if (!(watts > 0 && drag > 0)) return 0;

        float standing = MathF.Sqrt(flight.Push(watts, 0) / drag);
        return flight.Push(watts, standing) * 1.0001f >= drag * standing * standing ? standing : MathF.Cbrt(flight.Efficiency * watts * UnitsPerWatt / drag);
    }
}

/// <summary>
/// What a ground vehicle's top speed is made of (<see cref="TopSpeeds.Limits"/>): speeds in units per second.
/// </summary>
/// <param name="Power">What its power alone gives against its rolling and its resistance, laden with its design load and full tanks.</param>
/// <param name="Gearbox">Its gearing's top speed (<see cref="Gearing.TopSpeed"/>) or a walker's pace (<see cref="WalkerDefinition.Pace"/>), the lower, or null without either.</param>
/// <param name="Drag">Its <see cref="VehicleDefinition.Resistance"/> as fitted over the bare chassis' (1: as the chassis has it).</param>
public sealed record GroundLimits(float Power, float? Gearbox, float Drag)
{
    /// <summary>
    /// Whether the gearing, not the power, sets the top speed.
    /// </summary>
    public bool ByGearbox => Gearbox < Power;
    /// <summary>
    /// The top speed: the lower of the two.
    /// </summary>
    public float Speed => ByGearbox ? Gearbox!.Value : Power;
}
