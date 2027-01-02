using System.Numerics;
using static VehicleFramework.Display.MarkerPlate;

namespace VehicleFramework.Display;

/// <summary>
/// The marker of a steered vehicle that stops (<see cref="VehicleMarker"/>, <see cref="MarkerPlate"/>): a square in an eight-sided ring about the
/// origin, two of the ring's sides and the square's across +z.
/// </summary>
static class StopSign
{
    /// <summary>
    /// How far the ring's outer and inner sides and the square's are from the middle.
    /// </summary>
    internal const float Outer = 0.36f, Inner = 0.26f, Square = 0.13f;

    internal static float[] Make()
    {
        var data = new List<float>();
        Vector2[] outer = Corners(8, Outer), outerTop = Corners(8, Outer - Slope), innerTop = Corners(8, Inner + Slope), inner = Corners(8, Inner);
        for (int i = 0; i < 8; i++)
        {
            int j = (i + 1) % 8;
            Flat(data, Low(outer[i]), Low(outer[j]), High(outerTop[j]), High(outerTop[i]));
            Flat(data, High(outerTop[i]), High(outerTop[j]), High(innerTop[j]), High(innerTop[i]));
            Flat(data, High(innerTop[i]), High(innerTop[j]), Low(inner[j]), Low(inner[i]));
        }

        Convex(data, Corners(4, Square), Vector2.Zero, Square);
        return [.. data];
    }

    /// <summary>
    /// The corners of a regular form of <paramref name="sides"/> whose sides are <paramref name="far"/> from its middle, counterclockwise from above.
    /// </summary>
    static Vector2[] Corners(int sides, float far) =>
        [.. Enumerable.Range(0, sides).Select(i => MathF.Tau * (i + 0.5f) / sides).Select(a => new Vector2(MathF.Sin(a), MathF.Cos(a)) * (far / MathF.Cos(MathF.PI / sides)))];
}
