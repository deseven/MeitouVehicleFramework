using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A leg whose knee bends fore and aft, by how its joints are turned (radians, one <see cref="Vector4"/>): its thigh and its shin from straight down (ahead over 0), its
/// sole's pitch (toes down over 0) and its sole's roll. Its ankle is meant from its hip in the body's heading (y up, z ahead).
/// </summary>
internal static class LegJoints
{
    /// <summary>
    /// The most a sole is pitched and rolled (radians).
    /// </summary>
    const float MostPitch = 1.5f, MostRoll = 1.2f;

    /// <summary>
    /// The joints of a leg as it is drawn with its hip at <paramref name="hip"/> (world), and how far beside that its ankle is (units along <paramref name="across"/>).
    /// </summary>
    public static (Vector4 Turn, float Side) Of(LegDefinition leg, in LegState state, Vector3 hip, Vector3 along, Vector3 across)
    {
        var off = WalkerDynamics.Drawn(leg, state) - hip;
        var up = WalkerDynamics.Sole(leg, state).Normal;
        return (new Vector4(To(leg, new Vector3(0, off.Y, Vector3.Dot(off, along))), MathF.Atan2(Vector3.Dot(up, along), up.Y), MathF.Atan2(Vector3.Dot(up, across), up.Y)), Vector3.Dot(off, across));
    }

    /// <summary>
    /// How its thigh and its shin are turned with its ankle at <paramref name="ankle"/>, or as near to that as they reach.
    /// </summary>
    public static Vector2 To(LegDefinition leg, Vector3 ankle)
    {
        float t = leg.Thigh, s = leg.Shin, far = Math.Clamp(MathF.Sqrt(ankle.Y * ankle.Y + ankle.Z * ankle.Z), MathF.Abs(t - s) + 0.5f, t + s - 0.05f), way = MathF.Atan2(ankle.Z, -ankle.Y);
        float hip = MathF.Acos(Math.Clamp((t * t + far * far - s * s) / (2 * t * far), -1, 1)), foot = MathF.Acos(Math.Clamp((s * s + far * far - t * t) / (2 * s * far), -1, 1));
        return leg.Knee == KneeBend.Backward ? new(way - hip, way + foot) : new(way + hip, way - foot);
    }

    /// <summary>
    /// Where its ankle is as its thigh and its shin are turned.
    /// </summary>
    public static Vector3 Ankle(LegDefinition leg, Vector4 turn)
    {
        var (sin, cos) = MathF.SinCos(turn.X);
        var (low, far) = MathF.SinCos(turn.Y);
        return new(0, -(leg.Thigh * cos + leg.Shin * far), leg.Thigh * sin + leg.Shin * low);
    }

    /// <summary>
    /// The way its knee stands out from the line between its hip and its ankle (in the body's heading): the leg is drawn by that (<see cref="LegState.Bend"/>). Drawn by the way its knee
    /// bends on a standing leg, it turned over where the foot was lifted as high as the hip.
    /// </summary>
    public static Vector3 Knee(LegDefinition leg, Vector4 turn)
    {
        var (sin, cos) = MathF.SinCos(turn.X);
        var (knee, line) = (new Vector3(0, -leg.Thigh * cos, leg.Thigh * sin), Vector3.Normalize(Ankle(leg, turn)));
        var way = knee - line * Vector3.Dot(knee, line);
        return way.LengthSquared() > 1e-4f ? Vector3.Normalize(way) : Vector3.Zero;
    }

    /// <summary>
    /// The way its toes point and its sole's up (world, unit).
    /// </summary>
    public static (Vector3 Toes, Vector3 Up) Sole(Vector4 turn, Vector3 along, Vector3 across)
    {
        float roll = Math.Clamp(turn.W, -MostRoll, MostRoll);
        var (sin, cos) = MathF.SinCos(Math.Clamp(turn.Z, -MostPitch, MostPitch));
        var up = Vector3.Normalize(Vector3.UnitY * cos + along * sin + across * (MathF.Tan(roll) * cos));
        return (Vector3.Normalize(along - up * Vector3.Dot(along, up)), up);
    }

    /// <summary>
    /// How far ahead and up its ankle goes as the heel of a standing foot is lifted by <paramref name="push"/> (radians), the sole turned about its toes' tip.
    /// </summary>
    public static (float Ahead, float Up) OnToes(LegDefinition leg, float push)
    {
        var (sin, cos) = MathF.SinCos(push);
        float tip = leg.Sole.Y / 2 + leg.SoleAhead;
        return (tip - tip * cos + leg.Ankle * sin, tip * sin + leg.Ankle * cos - leg.Ankle);
    }
}
