using System.Globalization;
using System.Numerics;
using Meitou.Data.World;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicles' lamps (<see cref="VehicleDefinition.Lights"/>): the light of the lit ones (<see cref="ModMeshes.Lamps"/>) and, at night, the glow on
/// their glass. Display only.
/// </summary>
sealed class VehicleLamps(ModContext mod)
{
    /// <summary>
    /// A lamp's glow on its glass: the framework's particle system, its size (units) and how long a renewal keeps it.
    /// </summary>
    internal const string GlowSystem = "vehicle_lamp_glow";
    const float GlowSize = 2.2f;
    internal const float GlowRenewal = 0.25f;

    /// <summary>
    /// How far a glow sits back into its lamp, as a share of its radius, and how far under a glow going out is moved to fade out of sight
    /// (units).
    /// </summary>
    const float GlowSetBack = 0.33f;
    internal const float GlowHide = 200;

    readonly HashSet<(int Vehicle, int Lamp)> _glowing = [];

    /// <summary>
    /// This frame's lamps of the lit vehicles, in the world's space.
    /// </summary>
    readonly List<WorldLight> _lamps = [];

    /// <summary>
    /// Once a frame, before the vehicles are offered.
    /// </summary>
    internal void NewFrame() => _lamps.Clear();

    /// <summary>
    /// After every vehicle's <see cref="Offer"/>: this frame's lamps handed to the engine.
    /// </summary>
    internal void Show() => mod.Meshes.Lamps(_lamps);

    /// <summary>
    /// <paramref name="v"/>'s lamps at its pose this frame, while its lights may shine: spots under the game's night rule, so they light only
    /// when its outdoor lamps do.
    /// </summary>
    internal void Offer(VehicleSnapshot v, Vector3 position, Quaternion rotation)
    {
        for (int i = 0; i < v.Definition.Lights.Count; i++)
        {
            var l = v.Definition.Lights[i];
            Glow(v, i, l, position, rotation);
            if (!v.LightsLit) continue;

            _lamps.Add(new WorldLight(position + Vector3.Transform(l.Position, rotation), l.Colour, l.Brightness, l.Radius, WorldLightType.Spot,
                Vector3.Normalize(Vector3.Transform(l.Direction, rotation)), l.Inner, l.Outer, l.Falloff, WorldLightEffect.None,
                WorldLightRule.Night, false, 0, "vehicle light", VehicleFrameworkMod.Id, VehicleDrawing.Key(v.Id)));
        }
    }

    /// <summary>
    /// Lamp <paramref name="lamp"/>'s glow while it shines, set back into the lamp by a third of its radius along the lamp's
    /// facing; renewed each frame, it goes out by itself. A stopped effect's particles stay where it last was, so a glow going out is renewed
    /// once more under the ground (<see cref="GlowHide"/>): its last points follow it there out of sight instead of hanging where a moving
    /// vehicle left them.
    /// </summary>
    void Glow(VehicleSnapshot v, int lamp, VehicleLight l, Vector3 position, Quaternion rotation)
    {
        var key = (v.Id.Value, lamp);
        bool shines = v.LightsShine;
        if (!shines && !_glowing.Remove(key)) return;

        var glass = position + Vector3.Transform(l.Position - Vector3.Normalize(l.Direction) * (GlowSize / 2 * GlowSetBack), rotation);
        if (shines) _glowing.Add(key);
        var anchor = EffectAnchor.Tracked(string.Create(CultureInfo.InvariantCulture, $"lamp glow {v.Id.Value} {lamp}"),
            shines ? glass : glass - Vector3.UnitY * GlowHide);
        mod.KeepEffect(GlowSystem, anchor.Sized(GlowSize), GlowRenewal, l.Colour);
    }

    internal void Forget(IReadOnlySet<int> present) => _glowing.RemoveWhere(k => !present.Contains(k.Vehicle));
}
