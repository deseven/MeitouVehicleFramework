using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A new order starts from nothing: what the driver kept for the last one (<see cref="VehicleRoute"/>) is set back.
/// </summary>
public class VehicleRouteTests
{
    /// <summary>
    /// What a new order leaves as it is, each for the reason <see cref="VehicleRoute.Set"/> gives.
    /// </summary>
    static readonly string[] Kept = [nameof(VehicleRoute.SinceAsk), nameof(VehicleRoute.SinceOrder), nameof(VehicleRoute.Failure), nameof(VehicleRoute.SwingLeft),
        nameof(VehicleRoute.EscapeLeft), nameof(VehicleRoute.DetourAt), nameof(VehicleRoute.NearTarget), nameof(VehicleRoute.Aim), nameof(VehicleRoute.TraceClock)];

    [Fact]
    public void NothingOfAnOrderIsLeftForTheNext()
    {
        var route = new VehicleRoute();
        var fields = typeof(VehicleRoute).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        foreach (var field in fields.Where(f => !f.IsInitOnly)) field.SetValue(route, Used(field.FieldType));
        route.Blocks.Add((Vector2.One, 1, 1));

        route.Set(null);

        var fresh = new VehicleRoute();
        var left = fields.Where(f => !Same(f.GetValue(route), f.GetValue(fresh))).Select(f => f.Name);
        Assert.Equal(Kept.Order(), left.Order());
    }

    /// <summary>
    /// A value of <paramref name="type"/> no new route has.
    /// </summary>
    static object Used(Type type)
    {
        if (type == typeof(bool)) return true;
        if (type == typeof(Vector2)) return new Vector2(1, 2);
        if (type == typeof(Vector3)) return new Vector3(1, 2, 3);
        if (type == typeof(IReadOnlyList<Vector3>)) return new[] { Vector3.One };
        if (type == typeof(IReadOnlyList<float>)) return new[] { 1f };
        if (type.IsEnum) return Enum.ToObject(type, 1);
        if (type.IsPrimitive) return Convert.ChangeType(7, type);

        return RuntimeHelpers.GetUninitializedObject(Nullable.GetUnderlyingType(type) ?? type);
    }

    static bool Same(object? a, object? b) => a is IEnumerable x && b is IEnumerable y ? x.Cast<object>().SequenceEqual(y.Cast<object>()) : Equals(a, b);
}
