using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepuPhysics;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The fields of a state between ticks, one by one: for the tests that none of them is forgotten by the save or the state hash, which list them by hand.
/// </summary>
static class StateFields
{
    /// <summary>
    /// The fields of <paramref name="type"/> that somebody wrote (an automatic property's is not one).
    /// </summary>
    public static IEnumerable<FieldInfo> Of(Type type) => type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        .Where(f => !f.IsDefined(typeof(CompilerGeneratedAttribute)));

    /// <summary>
    /// Another value than <paramref name="field"/> has in <paramref name="state"/>. The numbers of a field of several all differ, and rise in the order they are
    /// written in: <paramref name="next"/> is the next to take.
    /// </summary>
    public static object Other(FieldInfo field, object state, ref float next)
    {
        var (type, value) = (Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType, field.GetValue(state));
        if (type.IsEnum) return Enum.ToObject(type, Convert.ToInt32(value) + 1);
        if (type == typeof(bool)) return !(bool)(value ?? false);
        if (type == typeof(int)) return (int)(value ?? 0) + 1;
        if (type == typeof(byte)) return (byte)((byte)(value ?? 0) + 1);
        if (type == typeof(float)) return next++;
        if (type == typeof(Vector2)) return new Vector2(next++, next++);
        if (type == typeof(Vector3)) return new Vector3(next++, next++, next++);
        if (type == typeof(Vector4)) return new Vector4(next++, next++, next++, next++);
        if (type == typeof(Quaternion)) return new Quaternion(next++, next++, next++, next++);
        if (type == typeof(RigidPose)) return new RigidPose(new Vector3(next++, next++, next++), new Quaternion(next++, next++, next++, next++));
        if (type == typeof(BodyVelocity)) return new BodyVelocity(new Vector3(next++, next++, next++), new Vector3(next++, next++, next++));
        throw new NotSupportedException($"{field.DeclaringType!.Name}.{field.Name} is a {type.Name}: say here how another value of it is made");
    }
}
