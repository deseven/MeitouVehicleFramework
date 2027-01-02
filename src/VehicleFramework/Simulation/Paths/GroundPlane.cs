using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The plane through points of the ground by least squares, gathered one at a time.
/// </summary>
internal struct GroundPlane
{
    float _points, _x, _z, _y, _xx, _zz, _xz, _xy, _zy, _yy;

    /// <summary>
    /// Takes in a point <paramref name="off"/> (level, x and z from the middle it is asked about) at <paramref name="height"/>. Heights near 0
    /// (from a height near the points) keep it exact.
    /// </summary>
    public void Add(Vector2 off, float height)
    {
        _points++;
        (_x, _z, _y) = (_x + off.X, _z + off.Y, _y + height);
        (_xx, _zz, _xz) = (_xx + off.X * off.X, _zz + off.Y * off.Y, _xz + off.X * off.Y);
        (_xy, _zy, _yy) = (_xy + off.X * height, _zy + off.Y * height, _yy + height * height);
    }

    /// <summary>
    /// The plane's slope (rise per unit along x and z), its height at the middle and how far off it the points lie (r.m.s., units); all 0
    /// without a point. The slope is held toward <paramref name="expected"/> as hard as by points spread <paramref name="hold"/> units each way
    /// round the middle that lie on it, one for each taken in: what the points themselves don't tell (they lie in a line) is taken from it.
    /// </summary>
    public readonly (Vector2 Grade, float Height, float Rough) Fit(Vector2 expected, float hold)
    {
        if (_points < 1) return default;

        float own = MathF.Max(hold * hold, 1e-3f) * _points;
        float xx = _xx - _x * _x / _points, zz = _zz - _z * _z / _points, xz = _xz - _x * _z / _points;
        float xy = _xy - _x * _y / _points, zy = _zy - _z * _y / _points, yy = _yy - _y * _y / _points;
        float a = xx + own, b = zz + own, p = xy + own * expected.X, q = zy + own * expected.Y, whole = a * b - xz * xz;
        var grade = new Vector2((p * b - q * xz) / whole, (q * a - p * xz) / whole);
        float left = yy - 2 * (grade.X * xy + grade.Y * zy) + grade.X * grade.X * xx + 2 * grade.X * grade.Y * xz + grade.Y * grade.Y * zz;
        return (grade, (_y - grade.X * _x - grade.Y * _z) / _points, MathF.Sqrt(MathF.Max(0, left / _points)));
    }
}
