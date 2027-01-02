using System.Numerics;

namespace VehicleFramework.Display;

/// <summary>
/// What the water thrown up round a hull has in common, whatever throws it (<see cref="HullSurf"/>, <see cref="BowSpray"/>,
/// <see cref="ThrusterChurn"/>): its colour, and how its systems are turned.
/// </summary>
static class ThrownWater
{
    /// <summary>
    /// The thrown water's colour at night, as the water's foam is then, and the steps the daylight between it and white is taken in. The light the
    /// engine gives a translucent effect (<c>LitTranslucent</c>) falls less at night than the foam's: untinted, a splash was about twice as
    /// bright as the foam beside it by night and as white as it by day. In steps, as a kept effect whose tint changes starts again.
    /// </summary>
    static readonly Vector3 NightTint = new(0.4f, 0.47f, 0.54f);
    const int TintSteps = 8;

    /// <summary>
    /// The colour of thrown water at <paramref name="daylight"/> (0 night, 1 day): <see cref="NightTint"/> to white, in <see cref="TintSteps"/>.
    /// </summary>
    internal static Vector3 Tint(float daylight) => Vector3.Lerp(NightTint, Vector3.One, MathF.Round(Math.Clamp(daylight, 0, 1) * TintSteps) / TintSteps);

    /// <summary>
    /// The horizontal direction of <paramref name="v"/> (zero when it has none).
    /// </summary>
    internal static Vector3 Flat(Vector3 v)
    {
        var flat = v with { Y = 0 };
        return flat.LengthSquared() > 1e-6f ? Vector3.Normalize(flat) : Vector3.Zero;
    }

    /// <summary>
    /// A system's +z turned to <paramref name="way"/>, its x across it.
    /// </summary>
    internal static Quaternion Turn(Vector3 way) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(way.X, way.Z));
}
