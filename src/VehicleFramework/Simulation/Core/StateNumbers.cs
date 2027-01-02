using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A state as numbers in a row, for the save, in either direction: what has the state passes its fields one after another, and each is written to the row or
/// read from it. So one list says the order for both, and a field can't be at one place as it is written and at another as it is read.
/// </summary>
internal ref struct StateNumbers
{
    readonly List<float>? _written;
    ReadOnlySpan<float> _left;

    /// <summary>
    /// Writes the fields passed to the end of <paramref name="written"/>.
    /// </summary>
    public StateNumbers(List<float> written) => _written = written;

    /// <summary>
    /// Reads the fields passed from <paramref name="numbers"/>, which must be as many as they take.
    /// </summary>
    public StateNumbers(ReadOnlySpan<float> numbers) => _left = numbers;

    /// <summary>
    /// Whether the fields passed are set (else they are only looked at).
    /// </summary>
    public readonly bool Reads => _written is null;

    public void Pass(ref float value)
    {
        if (_written is not null)
        {
            _written.Add(value);
            return;
        }

        value = _left[0];
        _left = _left[1..];
    }

    /// <summary>
    /// One number for what is none itself (an enum): <paramref name="value"/> as it is written, or the one read.
    /// </summary>
    public float Pass(float value)
    {
        Pass(ref value);
        return value;
    }

    public void Pass(ref bool value)
    {
        float number = Pass(value ? 1f : 0);
        if (Reads) value = number != 0;
    }

    public void Pass(ref int value)
    {
        float number = Pass((float)value);
        if (Reads) value = (int)number;
    }

    public void Pass(ref byte value)
    {
        float number = Pass((float)value);
        if (Reads) value = (byte)number;
    }

    public void Pass(ref Vector2 value)
    {
        Pass(ref value.X);
        Pass(ref value.Y);
    }

    public void Pass(ref Vector3 value)
    {
        Pass(ref value.X);
        Pass(ref value.Y);
        Pass(ref value.Z);
    }

    public void Pass(ref Vector4 value)
    {
        Pass(ref value.X);
        Pass(ref value.Y);
        Pass(ref value.Z);
        Pass(ref value.W);
    }

    public void Pass(ref Quaternion value)
    {
        Pass(ref value.X);
        Pass(ref value.Y);
        Pass(ref value.Z);
        Pass(ref value.W);
    }

    public void Pass(ref RigidPose value)
    {
        Pass(ref value.Position);
        Pass(ref value.Orientation);
    }

    public void Pass(ref BodyVelocity value)
    {
        Pass(ref value.Linear);
        Pass(ref value.Angular);
    }
}
