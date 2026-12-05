using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.World;
using Meitou.Game.Rendering.Water;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The hulls in the engine's wave field (PATCHES.md "Hull wakes"; display only): while the game's water contact switch is
/// on, each hull afloat near the camera's target is given to the field as a few capsules along its water line, as the host gives the
/// characters' bodies, so a moving hull raises a bow wave, leaves a hollow and a V of ripples behind it and churns foam where it cuts the
/// surface, all the field's own. The capsules are made in the frame callback and handed over by a Harmony postfix on the host's wake update.
/// </summary>
static class HullWakes
{
    const string HostType = "Meitou.Game.GameHost", OwnerType = "Meitou.Game.Effects.WaterWakes", UpdateMethod = "UpdateWakes", GpuField = "Gpu", WaterField = "Water";
    /// <summary>
    /// The widest a row of capsules is (its radius, units), the most rows across a hull and the longest a capsule is (the field drops one
    /// four times its largest radius long).
    /// </summary>
    const float RowRadius = 10, MaxLength = 100;
    const int MaxRows = 5;
    /// <summary>
    /// How much shorter a row ends at the bow per unit off the centreline (a pointed bow).
    /// </summary>
    const float BowTaper = 0.8f;
    /// <summary>
    /// The share of the field's reach, round the camera's target, within which a capsule's ends must lie, and the least length of a row (units).
    /// </summary>
    const float NearReach = 1.5f, MinRowLength = 0.1f;

    /// <summary>
    /// The frame's hulls, each its capsules; filled by the frame callback, taken by the patch (both on the host's thread, locked all the same).
    /// </summary>
    static readonly List<WaterBody[]> Pending = [];
    static readonly List<WaterBody> Parts = [];
    static volatile FieldInfo? _gpu, _water, _hostOf;
    static ModContext? _log;
    static bool _ran;

    /// <summary>
    /// Installs the patch; false (with a log line) when the engine is not as expected: the hulls then push no water.
    /// </summary>
    internal static bool Install(ModContext mod)
    {
        _log = mod;
        try
        {
            const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            if (typeof(ModContext).Assembly.GetType(HostType) is not { } host) return Refuse($"the engine has no {HostType}");

            if (EngineHost.Update(host, OwnerType, UpdateMethod, out var update, out var hostOf) is { } problem) return Refuse(problem);
            if (host.GetField(GpuField, Own) is not { } gpu) return Refuse($"{HostType}.{GpuField} is gone");
            if (gpu.FieldType.GetField(WaterField, Own) is not { } water || water.FieldType != typeof(WaterRenderer))
                return Refuse($"{gpu.FieldType.Name}.{WaterField} is not the water renderer");

            var postfix = new HarmonyMethod(typeof(HullWakes), nameof(AfterUpdate));
            mod.Harmony.Patch(update!, postfix: postfix);
            if (Harmony.GetPatchInfo(update!)?.Postfixes.Any(p => p.owner == mod.Id) != true) return Refuse("the patch was not applied");

            (_hostOf, _gpu, _water) = (hostOf, gpu, water);
            return true;
        }
        catch (Exception e)
        {
            return Refuse(e.GetType().Name + ": " + e.Message);
        }
    }

    internal static void Begin()
    {
        lock (Pending) Pending.Clear();
    }

    /// <summary>
    /// Offers a vehicle drawn at this pose this frame: a hull afloat within the field's reach of <paramref name="focus"/> (the camera's
    /// target) is queued as rows of capsules along its length at the water's level, the outer rows ending sooner at the bow.
    /// </summary>
    internal static void Offer(VehicleSnapshot v, Vector3 position, Quaternion rotation, Vector3 focus)
    {
        if (_gpu is null || !WaterContact.Enabled || !WakeEffects.Afloat(v, position)) return;

        var d = v.Definition;
        float reach = WaterRipples.Reach + d.Radius;
        if (MathF.Abs(position.X - focus.X) > reach || MathF.Abs(position.Z - focus.Z) > reach) return;

        float half = d.Size.X / 2, length = d.Size.Z / 2;
        int rows = Math.Clamp((int)MathF.Ceiling(half / RowRadius), 1, MaxRows);
        float radius = half / rows, near = NearReach * WaterRipples.Reach;
        Parts.Clear();
        for (int r = 0; r < rows; r++)
        {
            float x = -half + radius * (2 * r + 1);
            float back = -length + radius, front = MathF.Max(back + MinRowLength, length - radius - MathF.Abs(x) * BowTaper);
            int pieces = Math.Max(1, (int)MathF.Ceiling((front - back) / MaxLength));
            for (int p = 0; p < pieces; p++)
            {
                var a = Level(position, rotation, x, back + (front - back) * p / pieces);
                var b = Level(position, rotation, x, back + (front - back) * (p + 1) / pieces);
                if (Vector3.Distance(a, focus) < near && Vector3.Distance(b, focus) < near) Parts.Add(new WaterBody(a, b, radius));
            }
        }

        if (Parts.Count == 0) return;

        lock (Pending) Pending.Add([.. Parts]);
    }

    static Vector3 Level(Vector3 position, Quaternion rotation, float x, float z) =>
        (position + Vector3.Transform(new Vector3(x, 0, z), rotation)) with { Y = WorldWater.Height };

    /// <summary>
    /// The postfix: after the host gave the field the characters' bodies, the frame's hulls.
    /// </summary>
    static void AfterUpdate(object __instance)
    {
        if (_gpu is not { } gpu || _water is not { } field) return;

        try
        {
            if (!_ran)
            {
                _ran = true;
                _log?.Log("the hull wakes patch runs.");
            }

            lock (Pending)
            {
                if (Pending.Count == 0 || !WaterContact.Enabled) return;

                if (EngineHost.Of(__instance, _hostOf) is { } host && gpu.GetValue(host) is { } world && field.GetValue(world) is WaterRenderer { Ripples: { } ripples })
                    foreach (var hull in Pending) ripples.AddBody(hull);

                Pending.Clear();
            }
        }
        catch (Exception e)
        {
            _gpu = null;
            _log?.LogError("the hull wakes patch failed and is off: " + e.GetType().Name + ": " + e.Message);
        }
    }

    static bool Refuse(string reason)
    {
        _log?.LogError("the boats' waves are not available: " + reason + ".");
        return false;
    }
}
