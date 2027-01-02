using System.Numerics;
using Meitou.Simulation.Session;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// Where a vehicle's moving parts (<see cref="VehiclePart.Motion"/>) are drawn: the value of each motion's input in this frame and the pose it gives
/// the part. What adds up or follows its input at a rate is kept here from frame to frame.
/// </summary>
sealed class PartMotions(EngineRevs revs)
{
    /// <summary>
    /// How far each moving part's accumulated input has come (<see cref="PartInput.Travel"/> in units, <see cref="PartInput.Engine"/> in
    /// crank turns), by vehicle and part.
    /// </summary>
    readonly Dictionary<(int Vehicle, int Part, int Depth), double> _accumulated = [];
    /// <summary>
    /// Where each moving part that follows its input at a rate (<see cref="PartMotion.Rate"/>) or runs up and down (a screw) was drawn,
    /// by vehicle and part.
    /// </summary>
    readonly Dictionary<(int Vehicle, int Part, int Depth), float> _eased = [];

    const float SecondsPerMinute = 60;

    /// <summary>
    /// The least share of its push at which a screw counts as in gear, and the share of its full speed its shaft turns at idle in gear.
    /// </summary>
    const float ScrewGear = 0.02f, ScrewIdle = 0.2f;

    /// <summary>
    /// The value of <paramref name="motion"/>'s input this frame: the snapshots' own values between the two by the alpha (followed at its
    /// rate, if it has one), the travelled way, the engine's crank turns and a screw's shaft turns accumulated here (0 for a wreck).
    /// <paramref name="key"/> is the part's: the vehicle, its index and how deep in its motions' chain this one lies.
    /// </summary>
    internal float Value(VehicleSnapshot now, VehicleSnapshot? before, float alpha, float seconds, PartMotion motion, (int Vehicle, int Part, int Depth) key)
    {
        if (now.Destroyed) return 0;

        float Mixed(Func<VehicleSnapshot, float> of) => before is null ? of(now) : float.Lerp(of(before), of(now), alpha);
        switch (motion.Input)
        {
            case PartInput.Steer: return Followed(key, motion, seconds, Math.Clamp(Mixed(static s => s.Steer), -1, 1));
            case PartInput.Throttle: return Followed(key, motion, seconds, Math.Clamp(Mixed(static s => MathF.Abs(s.Throttle)), 0, 1));
            case PartInput.Brake: return Followed(key, motion, seconds, Math.Clamp(Mixed(static s => s.Brake), 0, 1));
            case PartInput.Ramp: return Followed(key, motion, seconds, Math.Clamp(Mixed(s => RampInput(s, motion.Ramp)), 0, 1));
            case PartInput.Rudder: return Followed(key, motion, seconds, Mixed(static s => s.Rudder));
            case PartInput.DrawbarTurn: return Followed(key, motion, seconds, Interp.LerpAngle((before ?? now).Coupling?.Turn ?? 0, now.Coupling?.Turn ?? 0, alpha));
            case PartInput.DrawbarTilt: return Followed(key, motion, seconds, Mixed(static s => s.Coupling?.Tilt ?? 0));
            case PartInput.Coupled: return Followed(key, motion, seconds, Towed(now, before, alpha));
        }

        var crank = motion.Input == PartInput.Engine ? revs.Direct(now.Id)?.Crank : null;
        double step = motion.Input switch
        {
            PartInput.Travel => now.Speed * seconds,
            PartInput.Screw => ScrewStep(key, motion, now, seconds),
            _ when crank is not null => crank.Step,
            _ => revs.Of(now.Id) is { } engine ? engine.Rpm / SecondsPerMinute * seconds : 0,
        };
        double most = MostStep(motion), value = _accumulated.GetValueOrDefault(key) + Math.Clamp(step, -most, most);
        // What is geared to a crank stands where that does, or the parts of one engine wouldn't fit together. Blades are still kept from seeming to turn back.
        if (crank is not null && double.IsPositiveInfinity(most)) value = crank.Turns;
        value = Kept(value, motion);
        _accumulated[key] = value;
        return (float)value;
    }

    /// <summary>
    /// What is kept of an accumulated <paramref name="value"/>: a pure turn repeats after a whole one, which keeps the sum small.
    /// </summary>
    internal static double Kept(double value, PartMotion motion) =>
        motion.Slide == Vector3.Zero && motion.Turn != 0 ? value % (Math.Tau / Math.Abs(motion.Turn)) : value;

    /// <summary>
    /// <paramref name="asked"/> as part <paramref name="key"/> is drawn following it: at once, or at most its motion's
    /// <see cref="PartMotion.Rate"/> a second from where it was last drawn.
    /// </summary>
    float Followed((int Vehicle, int Part, int Depth) key, PartMotion motion, float seconds, float asked)
    {
        if (!(motion.Rate > 0)) return asked;

        float was = _eased.TryGetValue(key, out float drawn) ? drawn : asked;
        return _eased[key] = Toward(was, asked, motion.Rate * seconds);
    }

    /// <summary>
    /// <paramref name="from"/> moved toward <paramref name="to"/> by no more than <paramref name="most"/>.
    /// </summary>
    internal static float Toward(float from, float to, float most) => from + Math.Clamp(to - from, -most, most);

    /// <summary>
    /// The most an accumulated input moves in one frame (in the input's units): a share of the turn between two of its blades
    /// (<see cref="PartMotion.Blades"/>, <see cref="RotorTurns.RotorStep"/>), or no limit.
    /// </summary>
    internal static double MostStep(PartMotion motion) =>
        motion.Blades > 0 && motion.Turn != 0 ? RotorTurns.RotorStep * MathF.Tau / motion.Blades / MathF.Abs(motion.Turn) : double.PositiveInfinity;

    /// <summary>
    /// How far screw part <paramref name="key"/>'s shaft turns this frame (turns): at the speed its screw works at
    /// (<see cref="ScrewTurning"/>), run up and down to it over <see cref="RotorTurns.PropellerSeconds"/> for a whole range of it.
    /// </summary>
    double ScrewStep((int Vehicle, int Part, int Depth) key, PartMotion motion, VehicleSnapshot now, float seconds)
    {
        float share = motion.Screw >= 0 && motion.Screw < now.Screws.Count ? now.Screws[motion.Screw] : 0;
        float turning = Toward(_eased.GetValueOrDefault(key), ScrewTurning(share, now.EngineOn), seconds / RotorTurns.PropellerSeconds);
        _eased[key] = turning;
        return turning * motion.Rpm / SecondsPerMinute * seconds;
    }

    /// <summary>
    /// The share of its full speed a screw's shaft turns at (signed: negative astern) when it works at <paramref name="share"/> of its full
    /// push: standing with the engine stopped or out of gear (a share under <see cref="ScrewGear"/>, as it reverses through idle), at
    /// <see cref="ScrewIdle"/> at least in gear.
    /// </summary>
    internal static float ScrewTurning(float share, bool running)
    {
        float size = MathF.Abs(share);
        return !running || !(size >= ScrewGear) ? 0 : MathF.Sign(share) * (ScrewIdle + (1 - ScrewIdle) * MathF.Min(1, size));
    }

    /// <summary>
    /// How far ramp <paramref name="ramp"/> of <paramref name="v"/> is lowered (<see cref="PartMotion.Ramp"/>; 0 for a ramp it has not).
    /// </summary>
    internal static float RampInput(VehicleSnapshot v, int ramp) => ramp >= 0 && ramp < v.Ramps.Count ? v.Ramps[ramp].Lowered : 0;

    /// <summary>
    /// Whether another vehicle tows this one, 0 or 1, and in between in the tick in which that changed.
    /// </summary>
    internal static float Towed(VehicleSnapshot now, VehicleSnapshot? before, float alpha)
    {
        static float Is(VehicleSnapshot v) => v.Coupling is { TowedBy.IsNone: false } ? 1 : 0;
        return float.Lerp(Is(before ?? now), Is(now), alpha);
    }

    /// <summary>
    /// A moving part's turn and origin in the vehicle's space: its own pose turned about the motion's axis through its pivot by
    /// <paramref name="value"/> times the turn and shifted by the slide.
    /// </summary>
    internal static (Quaternion Turn, Vector3 Origin) Moved(VehiclePart part, PartMotion motion, float value)
    {
        var swing = motion.Turn == 0 || motion.Axis == Vector3.Zero
            ? Quaternion.Identity
            : Quaternion.CreateFromAxisAngle(Vector3.Normalize(motion.Axis), motion.Turn * value);
        return (swing * part.Rotation, motion.Pivot + Vector3.Transform(part.Offset - motion.Pivot, swing) + motion.Slide * value);
    }

    internal void Forget(IReadOnlySet<int> present)
    {
        _accumulated.KeepOnly(present, static k => k.Vehicle);
        _eased.KeepOnly(present, static k => k.Vehicle);
    }
}
