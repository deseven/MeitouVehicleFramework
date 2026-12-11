using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The one place a vehicle's top speed comes from (<see cref="Of"/>): what the window shows, the planners reckon with and the
/// drivers ask for is the definition's <see cref="VehicleDefinition.TopSpeed"/>, which <see cref="VehicleDefinition.WithInstalled"/>
/// sets from here. An engine's is worked out of its power: on wheels against the rolling of the laden weight and the chassis'
/// <see cref="VehicleDefinition.Resistance"/>, on water against the hull's drag, under a rotor from what hovering leaves, under
/// gas from the propeller's push against the drag. Everything is in the world's units (10 to a metre) but the powers, in watts.
/// </summary>
public static class TopSpeeds
{
    /// <summary>
    /// Watts in the world's units (kg units² / s³).
    /// </summary>
    const float UnitsPerWatt = VehicleDynamics.UnitsPerWatt;
    /// <summary>
    /// Under this speed a hull's drive is no longer its power over its speed but a constant push (units per second, as
    /// <see cref="HullDynamics"/> has it).
    /// </summary>
    const float HullLowSpeed = 5;
    /// <summary>
    /// The least an engine's top speed is (units per second): one worked out lower is none, and the vehicle does not move as
    /// fitted (<see cref="VehicleDefinition.Powerless"/>).
    /// </summary>
    public const float Least = 1;

    /// <summary>
    /// The top speed of <paramref name="d"/> as it is fitted (units per second). Worked out for an engine's: a hull's and an
    /// airship's always (their physics is that balance), a wheeled vehicle's and a rotor craft's when the definition gives its
    /// <see cref="VehicleDefinition.Resistance"/>. Any other's is the definition's own (muscle power, a chassis without the figure).
    /// A ground vehicle's is no more than its gearing's (<see cref="Gearing.TopSpeed"/>), and none when its pull does not take its
    /// <see cref="VehicleDefinition.LeastClimb"/>. One under <see cref="Least"/> is 0.
    /// </summary>
    public static float Of(VehicleDefinition d)
    {
        if (d.Power.Source != PowerSource.Engine) return d.TopSpeed;

        float speed = Engine(d);
        return speed >= Least ? speed : 0;
    }

    static float Engine(VehicleDefinition d)
    {
        float watts = d.Power.Watts, laden = d.Mass + d.DesignLoad;
        switch (d.Medium)
        {
            case VehicleMedium.Water:
                return Hull((d.Hull ?? new WaterHull()).Drag, watts);
            case VehicleMedium.Air when d.Flight is { Gas: not null } flight:
                return Gas(flight, d.Drag, watts);
            case VehicleMedium.Air when d.Flight is { } flight:
                return d.Resistance > 0 ? Rotor(flight, d.Resistance, watts, laden) : d.TopSpeed;
            default:
                if (d.Resistance > 0) return OnWheels(d)?.Speed ?? 0;
                if (!Climbs(d.LeastClimb, Rolling(d), watts, PullSpeed(d), laden)) return 0;
                return MathF.Min(d.TopSpeed, Cap(d) ?? float.PositiveInfinity);
        }
    }

    /// <summary>
    /// What the top speed of a ground vehicle with an engine and a <see cref="VehicleDefinition.Resistance"/> is made of (the one
    /// <see cref="Of"/> takes), or null for any other or one that makes no way as fitted.
    /// </summary>
    public static GroundLimits? Limits(VehicleDefinition d) => d.Medium == VehicleMedium.Ground ? OnWheels(d) : null;

    static GroundLimits? OnWheels(VehicleDefinition d)
    {
        if (d.Power.Source != PowerSource.Engine || !(d.Resistance > 0)) return null;

        float watts = d.Power.Watts, laden = d.Mass + d.DesignLoad, rolling = Rolling(d), bare = d.Bare.Resistance;
        if (!Climbs(d.LeastClimb, rolling, watts, PullSpeed(d), laden)) return null;

        var limits = new GroundLimits(Ground(rolling, d.Resistance, watts, laden), Cap(d), bare > 0 ? d.Resistance / bare : 1);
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
    static float Rolling(VehicleDefinition d) => (d.Ground ?? (d.Walker is null ? GroundResponse.Default : WalkerDynamics.Feet))[GroundType.Dirt].Rolling;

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
    /// On water: where the drive, <paramref name="watts"/> over the speed, meets the hull's <paramref name="drag"/> (times the
    /// square of the speed).
    /// </summary>
    public static float Hull(float drag, float watts)
    {
        if (!(watts > 0 && drag > 0)) return 0;

        float power = watts * UnitsPerWatt, speed = MathF.Cbrt(power / drag);
        return speed < HullLowSpeed ? MathF.Sqrt(power / (HullLowSpeed * drag)) : speed;
    }

    /// <summary>
    /// Under a rotor: what <paramref name="watts"/> leave over hovering with <paramref name="mass"/> kilograms, turned into way
    /// against <paramref name="resistance"/>. A heavier one is slower, and one that does not take off with it
    /// (<see cref="FlightDefinition.TakesOff"/>) makes no way at all.
    /// </summary>
    public static float Rotor(FlightDefinition flight, float resistance, float watts, float mass)
    {
        if (!flight.TakesOff(watts, mass)) return 0;

        float spare = flight.Efficiency * (watts - flight.HoverPower(mass));
        return spare > 0 && resistance > 0 ? MathF.Cbrt(spare * UnitsPerWatt / resistance) : 0;
    }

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
/// <param name="Power">What its power alone gives against its rolling and its resistance, laden with its design load.</param>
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
