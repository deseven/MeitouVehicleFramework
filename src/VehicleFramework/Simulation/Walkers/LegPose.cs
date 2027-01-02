using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A leg as its body has it (vehicle space): its ankle from its hip, the way its knee bends (unit, square to that) and its sole's turn.
/// </summary>
internal readonly record struct LegPose(Vector3 Ankle, Vector3 Knee, Quaternion Sole)
{
    /// <summary>
    /// <paramref name="leg"/> as <paramref name="state"/> has it on a body with its origin at <paramref name="origin"/>, turned by <paramref name="turn"/>.
    /// </summary>
    public static LegPose Of(LegDefinition leg, in LegState state, Vector3 origin, Quaternion turn)
    {
        var back = Quaternion.Conjugate(turn);
        var (up, toes) = WalkerLimbs.Sole(state);
        var ankle = Vector3.Transform(state.Foot + up * leg.Ankle - toes * leg.SoleAhead - origin, back) - leg.Hip;
        float far = ankle.Length();
        var down = far > 1e-3f ? ankle / far : -Vector3.UnitY;
        var knee = WalkerLimbs.Square(state.Bend.LengthSquared() > 1e-6f ? Vector3.Transform(state.Bend, back) : WalkerDynamics.KneeWay(leg, Quaternion.Identity), down);
        if (knee == Vector3.Zero) knee = WalkerLimbs.Square(MathF.Abs(down.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitY, down);
        return new LegPose(down * Math.Clamp(far, MathF.Abs(leg.Thigh - leg.Shin) + 0.1f, leg.Thigh + leg.Shin - 0.1f), knee, Quaternion.Normalize(back * WalkerLimbs.Turn(Vector3.Cross(up, toes), up, toes)));
    }

    /// <summary>
    /// This leg brought <paramref name="share"/> of the way to <paramref name="to"/>: swung about its hip in its own plane, its knee folding.
    /// </summary>
    public LegPose Toward(in LegPose to, float share)
    {
        float far = Ankle.Length(), goal = to.Ankle.Length();
        Vector3 down = Ankle / far, end = to.Ankle / goal;
        var swing = WalkerLimbs.Swung(down, end, share, Vector3.Cross(Knee, down));
        var line = Vector3.Normalize(Vector3.Transform(down, swing));
        Vector3 knee = WalkerLimbs.Square(Vector3.Transform(Knee, swing), line), way = WalkerLimbs.Square(to.Knee, line);
        if (way == Vector3.Zero) way = knee;
        knee = WalkerLimbs.Square(Vector3.Transform(knee, WalkerLimbs.Swung(knee, way, share, line)), line);
        return new LegPose(line * float.Lerp(far, goal, share), knee, Quaternion.Normalize(Quaternion.Slerp(Sole, to.Sole, share)));
    }

    /// <summary>
    /// Puts it into <paramref name="state"/>, in the air, on a body with its origin at <paramref name="origin"/>, turned by <paramref name="turn"/>.
    /// </summary>
    public void Put(LegDefinition leg, ref LegState state, Vector3 origin, Quaternion turn)
    {
        var sole = turn * Sole;
        Vector3 up = Vector3.Transform(Vector3.UnitY, sole), toes = Vector3.Transform(Vector3.UnitZ, sole);
        state.Foot = origin + Vector3.Transform(leg.Hip + Ankle, turn) - up * leg.Ankle + toes * leg.SoleAhead;
        (state.Normal, state.Toes, state.Yaw, state.Bend) = (up, toes, WalkerLimbs.Heading(up, toes) ?? state.Yaw, Vector3.Transform(Knee, turn));
    }

    /// <summary>
    /// Where its knee is from its hip.
    /// </summary>
    public Vector3 Bent(LegDefinition leg)
    {
        float far = Ankle.Length(), cos = Math.Clamp((leg.Thigh * leg.Thigh + far * far - leg.Shin * leg.Shin) / (2 * leg.Thigh * far), -1, 1);
        return Ankle * (leg.Thigh * cos / far) + Knee * (leg.Thigh * MathF.Sqrt(1 - cos * cos));
    }
}
