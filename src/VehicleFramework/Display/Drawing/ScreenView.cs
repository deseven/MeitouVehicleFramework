using System.Numerics;
using Meitou.Modding;

namespace VehicleFramework.Display;

/// <summary>
/// What of the world the player's screen shows this frame.
/// </summary>
static class ScreenView
{
    /// <summary>
    /// Whether <paramref name="point"/> is on the screen, or within a quarter of it round it (the dust drifts in).
    /// </summary>
    internal static bool Shows(this ModFrame frame, Vector3 point)
    {
        if (frame.Project(point) is not { } pixel) return false;

        var size = frame.ScreenSize;
        return pixel.X > -size.X / 4 && pixel.X < size.X * 1.25f && pixel.Y > -size.Y / 4 && pixel.Y < size.Y * 1.25f;
    }
}
