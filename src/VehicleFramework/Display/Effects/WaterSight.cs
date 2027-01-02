using System.Numerics;

namespace VehicleFramework.Display;

/// <summary>
/// Whether the drawn water hides a point from the camera. The engine's water writes no depth and its particles are drawn over it, so
/// white water thrown at a hull's water line behind a crest showed on top of that crest, as if out in the open water before the hull:
/// what throws it asks here first and throws nothing where a wave stands in the way.
/// </summary>
static class WaterSight
{
    /// <summary>
    /// How far the water must stand over the line of sight to hide a point, and how far from the point the line is read (units): not
    /// nearer, the wave that throws the water stands right there, against the hull.
    /// </summary>
    const float Margin = 2;
    static readonly float[] Steps = [25, 40, 60, 85, 115, 150];

    /// <summary>
    /// Whether the water (<paramref name="surface"/>: its height over a point) stands in the line from <paramref name="eye"/> to what
    /// is thrown <paramref name="over"/> units high from <paramref name="point"/> on it: only what a wave hides whole is hidden (looked
    /// at where it starts, on the water, nearly every splash of a wave's hit was, by that wave).
    /// </summary>
    internal static bool Hidden(Func<Vector3, float> surface, Vector3 eye, Vector3 point, float over)
    {
        var from = point with { Y = point.Y + over };
        var line = eye - from;
        float length = line.Length();
        if (length < Steps[0]) return false;

        line /= length;
        foreach (float step in Steps)
        {
            if (step >= length) break;

            var at = from + line * step;
            if (surface(at) > at.Y + Margin) return true;
        }

        return false;
    }
}
