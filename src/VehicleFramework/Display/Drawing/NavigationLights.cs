using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicles' navigation lights (<see cref="VehicleDefinition.NavigationLights"/>) while they shine (<see cref="VehicleSnapshot.NavigationShine"/>):
/// each a glow of its colour (the lamps' glass glow, <c>vehicle_lamp_glow</c>) seen within its arc from the camera. Display only.
/// </summary>
/// <remarks>
/// The glow's arc is shown through its size, never its tint: the engine restarts a kept effect whose tint changes, while the size is read
/// afresh every frame. Across its edge the glow shrinks to nothing (<see cref="NavigationLight.Seen"/>); outside it, it goes out as a dark
/// light does, its short-lived points fading within 0.25 s.
/// </remarks>
sealed class NavigationLights(ModContext mod)
{
    readonly HashSet<(int Vehicle, int Light)> _glowing = [];
    /// <summary>
    /// Each glow's anchor name, made once.
    /// </summary>
    readonly Dictionary<(int Vehicle, int Light), string> _names = [];

    /// <summary>
    /// <paramref name="v"/>'s navigation lights at its pose this frame, seen from <paramref name="eye"/>.
    /// </summary>
    internal void Offer(VehicleSnapshot v, Vector3 position, Quaternion rotation, Vector3 eye)
    {
        var lights = v.Definition.NavigationLights;
        if (lights.Count == 0) return;

        bool shines = v.NavigationShine;
        var back = Quaternion.Conjugate(rotation);
        for (int i = 0; i < lights.Count; i++)
        {
            var l = lights[i];
            var key = (v.Id.Value, i);
            var at = position + Vector3.Transform(l.Position, rotation);
            float seen = shines ? l.Seen(Vector3.Transform(eye - at, back)) : 0;
            bool glows = seen > 0;
            if (!glows && !_glowing.Remove(key)) continue;

            if (glows) _glowing.Add(key);
            if (!_names.TryGetValue(key, out var name))
                _names[key] = name = string.Create(CultureInfo.InvariantCulture, $"navigation glow {v.Id.Value} {i}");
            var anchor = EffectAnchor.Tracked(name, glows ? at : at - Vector3.UnitY * VehicleLamps.GlowHide);
            mod.KeepEffect(VehicleLamps.GlowSystem, anchor.Sized(l.GlowSize * (glows ? seen : 1)), VehicleLamps.GlowRenewal, l.Colour * l.Glow);
        }
    }

    internal void Forget(IReadOnlySet<int> present)
    {
        _names.KeepOnly(present, static k => k.Vehicle);
        _glowing.RemoveWhere(k => !present.Contains(k.Vehicle));
    }
}
