using System.Reflection;

namespace VehicleFramework.Display;

/// <summary>
/// Finds a once-a-frame update of the engine's host for a patch (PATCHES.md): the method on the host type itself, or on the class of its
/// own the engine has since moved it to, which keeps the host in a field.
/// </summary>
static class EngineHost
{
    const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// <summary>
    /// The parameterless <paramref name="method"/> of <paramref name="host"/>, else of the engine's <paramref name="ownerType"/>;
    /// <paramref name="hostOf"/> is then that class's field holding the host (null: the method is the host's own). Returns what is
    /// wrong, null when found.
    /// </summary>
    internal static string? Update(Type host, string ownerType, string method, out MethodInfo? update, out FieldInfo? hostOf)
    {
        (update, hostOf) = (null, null);
        if (Single(host, method) is { } own)
        {
            update = own;
            return null;
        }

        if (host.Assembly.GetType(ownerType) is not { } owner) return $"neither {host.Name} nor {ownerType} has {method}()";
        if (Single(owner, method) is not { } moved) return $"{ownerType} has no single {method}()";

        var hosts = owner.GetFields(Own).Where(f => f.FieldType == host).ToArray();
        if (hosts.Length != 1) return $"{ownerType} has {hosts.Length} fields holding its {host.Name}";

        (update, hostOf) = (moved, hosts[0]);
        return null;
    }

    /// <summary>
    /// The host a patched update runs for: <paramref name="instance"/> itself, or the one its class keeps.
    /// </summary>
    internal static object? Of(object instance, FieldInfo? hostOf) => hostOf is null ? instance : hostOf.GetValue(instance);

    static MethodInfo? Single(Type type, string method) =>
        type.GetMethods(Own).Where(m => m.Name == method && m.GetParameters().Length == 0).ToArray() is [var only] ? only : null;
}
