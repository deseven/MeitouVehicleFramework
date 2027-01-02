using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A deck building destroyed with its vehicle: its BUILDING record and where it stood.
/// </summary>
public readonly record struct BlownSite(string Record, Vector3 Position, Quaternion Rotation);

/// <summary>
/// The terrain's heights round a blast (the bed under water), sampled once on a square grid: the display has no ground to ask, and
/// the debris must land on it.
/// </summary>
public sealed class BlastFloor
{
    /// <summary>
    /// The grid's cell (units) and its cells each way from the middle: 384 units, further than any piece flies.
    /// </summary>
    const float Cell = 32;
    const int Half = 12, Side = 2 * Half + 1;

    readonly float _x, _z;
    readonly float[] _heights = new float[Side * Side];

    /// <summary>
    /// The heights round (<paramref name="x"/>, <paramref name="z"/>) as <paramref name="height"/> gives them.
    /// </summary>
    public BlastFloor(float x, float z, Func<float, float, float> height)
    {
        (_x, _z) = (x - Half * Cell, z - Half * Cell);
        for (int j = 0; j < Side; j++)
            for (int i = 0; i < Side; i++) _heights[j * Side + i] = height(_x + i * Cell, _z + j * Cell);
    }

    /// <summary>
    /// The ground's height at a point (the grid's edge beyond it).
    /// </summary>
    public float At(float x, float z)
    {
        float u = Math.Clamp((x - _x) / Cell, 0, Side - 1.001f), w = Math.Clamp((z - _z) / Cell, 0, Side - 1.001f);
        int i = (int)u, j = (int)w;
        float a = u - i, b = w - j;
        float near = float.Lerp(_heights[j * Side + i], _heights[j * Side + i + 1], a);
        float far = float.Lerp(_heights[(j + 1) * Side + i], _heights[(j + 1) * Side + i + 1], a);
        return float.Lerp(near, far, b);
    }
}
