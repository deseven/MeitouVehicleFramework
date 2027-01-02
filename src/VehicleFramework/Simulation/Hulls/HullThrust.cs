using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A hull's side (tunnel) thrusters (<see cref="HullThrusters"/>): a screw in a tunnel across the hull at the bow and one at the stern, each
/// on half the thrusters' power, pushing across. Each is the screw's actuator disc (<see cref="HullScrew.Thrust(float, float, float, float, float)"/>)
/// on the tunnel's disc, with the tunnel's losses (<see cref="Efficiency"/>: a tunnel thruster gives about 130 N a kW at rest, against the
/// 330 an ideal disc of its size would), the tunnel by default as wide as its power needs (<see cref="KilowattMetres"/>: 1.2 m for 150 kW, as
/// built), no wider than <see cref="DraftShare"/> of the draft. Its push fades as the hull gathers way (the stream past the tunnel's mouths
/// bends its jet back along the hull and sucks on the hull behind it): half at <see cref="FadeSpeed"/>, about 2 knots, and a fifth at 4,
/// after Brix's Manoeuvring Technical Manual (1993).
/// </summary>
public static class HullThrust
{
    /// <summary>
    /// World units a metre, and the most a tunnel's diameter is of the hull's draft.
    /// </summary>
    const float Metre = 10;
    public const float DraftShare = 0.7f;
    /// <summary>
    /// The share of their power tunnel thrusters turn into the water's momentum (motor, gear and tunnel losses taken out).
    /// </summary>
    public const float Efficiency = 0.4f;
    /// <summary>
    /// A tunnel's diameter in metres for the root of its kilowatts, and the least (units).
    /// </summary>
    const float KilowattMetres = 0.1f, LeastDiameter = 1.5f;
    /// <summary>
    /// The hull's way (units a second) at which the thrusters' push is half its push at rest.
    /// </summary>
    public const float FadeSpeed = 10;
    /// <summary>
    /// How far from the middle the thrusters are by default, as a share of the length.
    /// </summary>
    const float EndShare = 0.4f;

    /// <summary>
    /// Whether <paramref name="d"/> has thrusters that push.
    /// </summary>
    public static bool Fitted(VehicleDefinition d) => d.Hull?.Thrusters is { Watts: > 0 };

    /// <summary>
    /// Where <paramref name="d"/>'s bow thruster (<paramref name="bow"/>) or stern thruster is in the vehicle's space.
    /// </summary>
    public static Vector3 Position(VehicleDefinition d, bool bow)
    {
        var hull = d.Hull ?? new WaterHull();
        var given = bow ? hull.Thrusters?.Bow : hull.Thrusters?.Stern;
        return given ?? new Vector3(0, -d.Size.Y / 2 + hull.Draft / 2, (bow ? 1 : -1) * EndShare * d.Size.Z);
    }

    /// <summary>
    /// The diameter of <paramref name="d"/>'s tunnels (units).
    /// </summary>
    public static float Diameter(VehicleDefinition d)
    {
        var hull = d.Hull ?? new WaterHull();
        if (hull.Thrusters is not { } thrusters) return 0;
        if (thrusters.Diameter is { } given) return given;

        float sized = KilowattMetres * MathF.Sqrt(MathF.Max(thrusters.Watts, 0) / 2 / 1000) * Metre;
        return MathF.Max(LeastDiameter, MathF.Min(sized, DraftShare * hull.Draft));
    }

    /// <summary>
    /// What each of <paramref name="d"/>'s two thrusters pushes across with at full power with the hull going <paramref name="speed"/> units a
    /// second along its length (a force in the world's units; 0 without thrusters).
    /// </summary>
    public static float Push(VehicleDefinition d, float speed)
    {
        if (d.Hull?.Thrusters is not { Watts: > 0 } thrusters) return 0;

        return HullScrew.Thrust(Diameter(d), thrusters.Watts / 2, 0, Efficiency) * Fade(speed);
    }

    /// <summary>
    /// The share of their push at rest thrusters keep with the hull going <paramref name="speed"/> units a second.
    /// </summary>
    public static float Fade(float speed)
    {
        float s = speed / FadeSpeed;
        return 1 / (1 + s * s);
    }
}
