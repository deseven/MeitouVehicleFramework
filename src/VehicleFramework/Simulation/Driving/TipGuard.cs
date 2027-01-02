using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What keeps a vehicle on its wheels: the pull and the braking that would lift its front or its back, and the lock that would roll it over.
/// </summary>
internal static class TipGuard
{
    /// <summary>
    /// The share of the pull that lifts its front wheels off the ground (<see cref="FrontPull"/>) a vehicle that rears may drive with, and
    /// the one with them already up: held at full throttle, a strong motorcycle's front rose on every bump and it went over backward.
    /// </summary>
    const float RearShare = 0.8f, RearedShare = 0.4f;

    /// <summary>
    /// For a vehicle that goes over on ground the maps leave open (<see cref="Tippy"/>), against its edges (<see cref="Stability.Use"/>,
    /// the ground's fall ahead and its lean across as one pull): the share its brakes may use, and the one past which, on a bank, it turns
    /// down the fall line; and the least share of its brakes it counts on where its tip leaves it less. A sidecar rig braking from 56 to
    /// 20 units per second down a 23-degree slope went over its front corner.
    /// </summary>
    const float BrakeUse = 0.6f, TurnInUse = 0.9f, TipBrakeFloor = 0.05f;

    /// <summary>
    /// The share of its lock (1: all of it) its driver may turn the wheels of <paramref name="v"/> at <paramref name="speed"/>, for one
    /// that goes over before its tyres slide (<see cref="Cornering.Grip"/> under <see cref="Cornering.CornerGrip"/>): the turn whose pull
    /// at the speed it has now, not the one asked, is its grip, less the ground's tilt under it. The combat AI's point jumps behind it as a
    /// manoeuvre ends; turned to at once while it braked, a sidecar rig at 8-14 m/s went over toward its sidecar in 20 of 39 losses; under
    /// a held button it did the same.
    /// </summary>
    internal static float TippyLock(Vehicle v, float speed)
    {
        var d = v.Definition;
        if (TippyPull(v) is not { } pull || MathF.Abs(speed) < 1) return 1;

        float radius = speed * speed / (pull * VehiclePhysics.Gravity);
        return Math.Clamp(MathF.Atan(Cornering.Wheelbase(d) / radius) / MathF.Max(d.MaxSteer, Cornering.MinLock), 0, 1);
    }

    /// <summary>
    /// The sideways pull (g) a turn may ask of a vehicle that goes over before its tyres slide, less the ground's tilt under it
    /// (null: one that slides first, or skid-steered).
    /// </summary>
    static float? TippyPull(Vehicle v)
    {
        if (v.Definition.Turning is not null || Cornering.Grip(v) >= Cornering.CornerGrip) return null;

        float roll = MathF.Abs(Vector3.Transform(Vector3.UnitX, v.Rotation).Y);
        return Cornering.TipShare * MathF.Max(v.Tip - roll / MathF.Sqrt(MathF.Max(1 - roll * roll, 1e-3f)), Cornering.TipShare * v.Tip);
    }

    /// <summary>
    /// The share of the speed its pull allows at full lock (<see cref="TippyPull"/>) at which a tippy vehicle turns round toward a point behind
    /// it: at the common <see cref="VehicleDriver.TurningSpeed"/>, and at 2.5 m/s on a slope, a sidecar rig went over turning round.
    /// </summary>
    const float TippyTurnShare = 0.7f;

    /// <summary>
    /// The steering (-1 .. 1) of a vehicle steered by its wheels toward an aim <paramref name="angle"/> off its nose
    /// (<paramref name="turn"/> the wheels' for it, <see cref="PathPursuit.Pursuit"/>), and the fastest it goes there: all it may turn
    /// toward one behind it, and one that goes over before its tyres slide no more than it takes at the <paramref name="speed"/> it has
    /// (<see cref="TippyLock"/>). For who drives straight at a point: the combat AI and direct control.
    /// </summary>
    internal static (float Steer, float Full) Turned(Vehicle v, float angle, float turn, float speed)
    {
        var d = v.Definition;
        bool behind = MathF.Abs(angle) > MathF.PI / 2;
        float full = MathF.Min(MathF.Min(Pedals.Full(v), Cornering.CornerSpeed(v, turn)), behind ? VehicleDriver.TurningSpeed : float.MaxValue), most = TippyLock(v, speed);
        if (behind && TippyPull(v) is { } pull) full = MathF.Min(full, TippyTurnShare * MathF.Sqrt(pull * VehiclePhysics.Gravity * VehicleDriver.TurningCircle(d)));
        return (Math.Clamp(behind ? MathF.Sign(angle) : turn / d.MaxSteer, -most, most), full);
    }

    /// <summary>
    /// Whether a vehicle of <paramref name="d"/> is short and high enough to go over backward by its own drive: a balanced one, or one
    /// that tips on open ground (<see cref="Stability.Across"/>).
    /// </summary>
    internal static bool Rears(VehicleDefinition d) => d.Balance is not null || Stability.Across(Stability.Tip(d)) is not null;

    /// <summary>
    /// The drive (g, along the ground) that takes the weight off the front wheels of <paramref name="d"/> on level ground, times
    /// <paramref name="share"/>, with the pull <paramref name="side"/> across it (<see cref="BodyPull"/>).
    /// </summary>
    static float FrontPull(VehicleDefinition d, float side, float share)
    {
        if (d.Balance is null) return Stability.Push(d, side, -1, share);

        return share * MathF.Max(0, d.CentreOfMass.Z - d.Wheels.Min(w => w.Mount.Z)) / VehicleBalance.Arm(d);
    }

    /// <summary>
    /// The most throttle that keeps the front wheels of a vehicle that rears (<see cref="Rears"/>) on the ground: <see cref="RearShare"/> of
    /// the drive that lifts them, with them up <see cref="RearedShare"/> of it, and less the further the nose stands over the way it goes.
    /// </summary>
    internal static float FrontDown(Vehicle v)
    {
        var d = v.Definition;
        if (!(v.Watts > 0) || d.Wheels.Count == 0) return 1;

        bool up = FrontUp(v);
        float edge = FrontPull(d, BodyPull(v).X, up ? RearedShare : RearShare);
        if (edge == float.MaxValue) return 1;

        // The ground's grade: the body's own, with the front up the way it moves.
        float sin = v.Forward.Y, grade = up && v.Speed > SteadyWay ? v.Velocity.Y / v.Velocity.Length() : sin;
        float nose = MathF.Tan(Math.Clamp(MathF.Asin(Math.Clamp(sin, -1, 1)) - MathF.Asin(Math.Clamp(grade, -1, 1)), 0, SteepestNose));
        float most = MathF.Max(0, (edge - nose) / (1 + edge * nose)) * MathF.Sqrt(MathF.Max(0, 1 - grade * grade));
        float push = v.Watts * VehicleDynamics.UnitsPerWatt / MathF.Max(MathF.Abs(v.Speed), TopSpeeds.PullSpeed(d));
        return most * v.Mass * VehiclePhysics.Gravity / push;
    }

    /// <summary>
    /// The steepest the nose is counted over the ground (radians), short of straight up; and the speed (units per second) from which the way
    /// the body moves tells the ground's grade.
    /// </summary>
    const float SteepestNose = 1.2f, SteadyWay = 20;

    /// <summary>
    /// Whether one of the front wheels of <paramref name="v"/> hangs free while it stands on one behind them.
    /// </summary>
    static bool FrontUp(Vehicle v)
    {
        var wheels = v.Definition.Wheels;
        float front = wheels.Max(w => w.Mount.Z) - 1;
        bool hangs = false, stands = false;
        for (int i = 0; i < v.Wheels.Length; i++)
            if (wheels[i].Mount.Z > front) hangs |= !v.Wheels[i].Grounded;
            else stands |= v.Wheels[i].Grounded;

        return hangs && stands;
    }

    /// <summary>
    /// Whether <paramref name="v"/> goes over on ground its maps leave open (<see cref="Stability.Across"/>): its driver minds its edges
    /// against the ground's fall and lean and its own braking (<see cref="SpeedAhead.SlopeSpeed"/>, <see cref="TipBrake"/>,
    /// <see cref="TurnIn"/>). Any other drives as it did.
    /// </summary>
    internal static bool Tippy(Vehicle v) => Stability.Across(v.Tip) is not null;

    /// <summary>
    /// What its edges are scaled by: its column's least tip over its own.
    /// </summary>
    internal static float TipScale(Vehicle v) => MathF.Min(1, v.Tip / Stability.Tip(v.Definition));

    /// <summary>
    /// The pull of the ground under the body on its centre of mass (g; x right: its lean toward its low side, y ahead: its fall ahead).
    /// </summary>
    internal static Vector2 BodyPull(Vehicle v) => new(-Vector3.Transform(Vector3.UnitX, v.Rotation).Y, -v.Forward.Y);

    /// <summary>
    /// The braking (units per second squared, less the slope's pull) a tippy vehicle counts on over ground pulling it by
    /// <paramref name="pull"/>: no more than <paramref name="braking"/>, nor than keeps its edges' use to <see cref="BrakeUse"/>, nor less
    /// than <see cref="TipBrakeFloor"/> of its brakes.
    /// </summary>
    internal static float TipBraking(Vehicle v, Vector2 pull, float braking)
    {
        float push = Stability.Push(v.Definition, pull.X, 1, BrakeUse, TipScale(v));
        if (push == float.MaxValue) return braking;

        return MathF.Min(braking, MathF.Max((push - pull.Y) * VehiclePhysics.Gravity, v.Definition.Braking * TipBrakeFloor));
    }

    /// <summary>
    /// The most brake a tippy vehicle going ahead puts on: what keeps its edges' use with the lean under it to <see cref="BrakeUse"/>, and no
    /// less than holds the slope's pull (<paramref name="hold"/>). Braked hard on a slope, it went over its front corner.
    /// </summary>
    internal static float TipBrake(Vehicle v, float hold)
    {
        var pull = BodyPull(v);
        float push = Stability.Push(v.Definition, pull.X, 1, BrakeUse, TipScale(v));
        return push == float.MaxValue ? 1 : MathF.Max(hold, push * VehiclePhysics.Gravity / MathF.Max(v.Definition.Braking, 1));
    }

    /// <summary>
    /// The steering of a tippy vehicle leaning across its way past <see cref="TurnInUse"/> of what it takes: full lock toward its low
    /// side, down the fall line (null: it steers as it would). Crawling on along such a bank, a sidecar rig rolled.
    /// </summary>
    internal static float? TurnIn(Vehicle v)
    {
        float side = BodyPull(v).X;
        return Stability.Use(v.Definition, new Vector2(side, 0), TipScale(v)) >= TurnInUse ? MathF.Sign(side) : null;
    }
}
