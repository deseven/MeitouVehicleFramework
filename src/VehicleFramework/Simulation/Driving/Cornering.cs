using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How tightly a vehicle turns and how fast it may while it does.
/// </summary>
internal static class Cornering
{
    /// <summary>
    /// The share of gravity a turn may ask of the tyres sideways before the driver slows for it.
    /// </summary>
    internal const float CornerGrip = 0.5f;

    /// <summary>
    /// The share of its tip (<see cref="Vehicle.Tip"/>) a turn may ask sideways of a vehicle that goes over before its tyres slide: its
    /// springs lean it and a bend's start throws it past the steady pull (a sidecar rig, tipping at 0.6 g, went over at the common 0.5 g).
    /// </summary>
    internal const float TipShare = 0.5f;

    /// <summary>
    /// A skid-steered vehicle (<see cref="SkidSteering"/>): how fast it turns toward its aim per radian off it (per second, up to its turn
    /// rate), the angle off its nose from which it slows for the turn and the one from which it stands and turns on the spot (radians:
    /// about 10 and 30 degrees: setting off further off its way, it drove a wide arc back onto it).
    /// </summary>
    internal const float SkidGain = 2, SkidSlowFrom = 0.15f, SkidPivot = 0.5f;

    /// <summary>
    /// The least steering lock (radians) a turning circle is counted with, and the least bend (radians) of a path that is a bend at all.
    /// </summary>
    internal const float MinLock = 0.05f, MinBend = 0.05f;

    /// <summary>
    /// The widest bend (radians) a bend's radius is counted for, and the turn (radians of steering) under which a vehicle counts as going straight.
    /// </summary>
    internal const float MaxBend = 3, StraightTurn = 0.02f;

    /// <summary>
    /// The sideways pull (g) the driver lets a turn ask of <paramref name="v"/>: <see cref="CornerGrip"/>, less for one that goes over
    /// first (<see cref="TipShare"/> of its tip).
    /// </summary>
    internal static float Grip(Vehicle v) => MathF.Min(CornerGrip, TipShare * v.Tip);

    /// <summary>
    /// The fastest the vehicle takes a turn of <paramref name="turn"/> radians of steering: the speed whose sideways pull on its arc is its
    /// grip (<see cref="Grip"/>).
    /// </summary>
    internal static float CornerSpeed(Vehicle v, float turn)
    {
        var definition = v.Definition;
        if (MathF.Abs(turn) < StraightTurn) return float.MaxValue;

        // The wheels turn no further than their lock: the turn asked for an aim close beside the vehicle is far past it, and its
        // speed, counted for that turn, was a crawl too slow to move the vehicle at all (it stood beside a path point, going back
        // and forth by a hand's width).
        float radius = Wheelbase(definition) / MathF.Tan(MathF.Min(MathF.Abs(turn), MathF.Max(definition.MaxSteer, MinLock)));
        return MathF.Sqrt(Grip(v) * VehiclePhysics.Gravity * radius);
    }

    /// <summary>
    /// A skid-steered vehicle's steering toward an aim <paramref name="angle"/> off the way it faces it with (its nose, or backing its
    /// rear): the share of its turn rate that turns it there at <see cref="SkidGain"/>. The same going either way: it asks for the
    /// body's turn, not for a wheel's.
    /// </summary>
    internal static float SkidSteer(SkidSteering skid, float angle) => Math.Clamp(angle * SkidGain / skid.TurnRate, -1, 1);

    /// <summary>
    /// The fastest a skid-steered vehicle goes toward an aim <paramref name="angle"/> off its nose: the speed whose sideways pull at the
    /// turn rate it asks for is <see cref="CornerGrip"/> g, less from <see cref="SkidSlowFrom"/> on and none from <see cref="SkidPivot"/>
    /// on (it stands and turns on the spot).
    /// </summary>
    internal static float SkidSpeed(VehicleDefinition d, SkidSteering skid, float angle)
    {
        float off = MathF.Abs(angle), rate = MathF.Abs(SkidSteer(skid, angle)) * skid.TurnRate;
        float share = Math.Clamp((SkidPivot - off) / (SkidPivot - SkidSlowFrom), 0, 1);
        return MathF.Min(share < 1 ? d.TopSpeed * share : float.MaxValue, rate > 0 ? CornerGrip * VehiclePhysics.Gravity / rate : float.MaxValue);
    }

    /// <summary>
    /// The steering and the speed for a turn of a vehicle that tows, given those (<paramref name="steer"/>, <paramref name="speed"/>) it would have alone:
    /// it turns no tighter than its drawbars follow (<see cref="TrainShape.Circle"/>). So a skid-steered one drives on round that circle where it would
    /// stand and turn on the spot.
    /// </summary>
    internal static (float Steer, float Speed) Towing(Vehicle v, float steer, float speed)
    {
        float most = TrainShape.Lock(v);
        if (v.Definition.Turning is { } skid)
        {
            float circle = TrainShape.Circle(v);
            most = MathF.Min(1, MathF.Abs(v.Speed) / (circle * skid.TurnRate));
            speed = MathF.Max(speed, MathF.Min(VehicleDriver.TurningSpeed, MathF.Sqrt(Grip(v) * VehiclePhysics.Gravity * circle)));
        }

        return (Math.Clamp(steer, -most, most), speed);
    }

    /// <summary>
    /// The front-to-back distance of the wheels (the body's length when they share an axle).
    /// </summary>
    internal static float Wheelbase(VehicleDefinition definition)
    {
        float min = float.MaxValue, max = float.MinValue;
        foreach (var wheel in definition.Wheels) (min, max) = (MathF.Min(min, wheel.Mount.Z), MathF.Max(max, wheel.Mount.Z));

        return max - min > 1 ? max - min : definition.Size.Z;
    }

    /// <summary>
    /// The radius of the vehicle's tightest turn (units), for a search whose goal is too far to back up to (0: near enough, or it backs now:
    /// the search lets it turn freely). Any goal is for one that tows.
    /// </summary>
    internal static float TurnRadius(Vehicle v, Vector3 goal)
    {
        if (v.Towing is not null) return TrainShape.Circle(v);

        var d = v.Definition;
        return v.Route.Backing || v.Speed < -StuckWatch.StuckSpeed || Vector2.Distance(Flat(v.Position), Flat(goal)) < VehicleDriver.BackLengths * d.Size.Z ? 0 : VehicleDriver.TurningCircle(d);
    }
}
