using System.Globalization;
using System.Numerics;
using Meitou.Data.World;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A broken vehicle's engine burns, and a destroyed one's for a while (<see cref="VehicleSnapshot.Burning"/>; README.md "Wrecks"): the game's small fire on top of it, a tenth wider than the engine (<see cref="VehicleDefinition.WreckFire"/>, <see cref="VehicleDefinition.WreckFireSize"/>; none
/// without one) and dark smoke rising from it (the exhaust's thick smoke, tinted, sized with the fire), kept on points that move with the vehicle
/// (<see cref="EffectAnchor.Tracked"/>), put out once it is repaired or gone, or while the fire's point is under the water. The vehicle itself is drawn as it is. Display only.
/// </summary>
sealed class WreckEffects(ModContext mod)
{
    /// <summary>
    /// The game's particle systems of the fire and the smoke.
    /// </summary>
    const string FireSystem = "kenshi_fire1_small", SmokeSystem = "meitou_exhaust_thick";
    /// <summary>
    /// The seconds each renewal keeps the effects (renewed each frame while it burns).
    /// </summary>
    const float Renewal = 1;
    /// <summary>
    /// How wide the game's small fire is at size 1 (units: its emitter's sphere and its largest flames), how much wider than the engine
    /// the fire is made, and the smoke's rise over the fire (units) and size for a fire of size 1 (both grow with it).
    /// </summary>
    const float FireWidth = 6, Over = 1.1f, SmokeRise = 2, SmokeSize = 0.8f;
    static readonly Vector3 SmokeTint = new(0.32f, 0.3f, 0.28f);

    /// <summary>
    /// The vehicles burning now.
    /// </summary>
    readonly HashSet<VehicleId> _burning = [];

    /// <summary>
    /// A broken vehicle's fire and smoke kept where it is this frame; a mended one's put out.
    /// </summary>
    internal void Burn(VehicleSnapshot v, Vector3 position, Quaternion rotation)
    {
        if (!v.Burning || v.Definition.WreckFire is not { } engine)
        {
            PutOut(v.Id);
            return;
        }

        var at = position + Vector3.Transform(engine, rotation);
        // Under water nothing burns; it lights again when the point comes up while the vehicle still burns.
        if (at.Y < WorldWater.Height)
        {
            PutOut(v.Id);
            return;
        }

        // The whole engine burns: the fire a tenth wider than it.
        float size = Math.Clamp(Over * v.Definition.WreckFireSize / FireWidth, 0.5f, 100);
        mod.KeepEffect(FireSystem, Anchor(v.Id, "fire", at).Sized(size).Lit(), Renewal);
        // The exhaust's smoke leaves along its anchor's +y: straight up here, whatever the vehicle's turn.
        mod.KeepEffect(SmokeSystem, Anchor(v.Id, "smoke", at + Vector3.UnitY * (SmokeRise * size)).Sized(SmokeSize * size).Lit(), Renewal, SmokeTint);
        _burning.Add(v.Id);
    }

    /// <summary>
    /// The fires of vehicles that are gone put out.
    /// </summary>
    internal void Forget(IReadOnlyList<VehicleSnapshot> now)
    {
        if (_burning.Count == 0) return;

        foreach (var id in _burning.Where(id => !now.Any(v => v.Id == id)).ToArray()) PutOut(id);
    }

    /// <summary>
    /// A vehicle's fire or smoke point, named by the vehicle.
    /// </summary>
    static EffectAnchor Anchor(VehicleId id, string what, Vector3 at) =>
        EffectAnchor.Tracked("wreck " + what + " " + id.Value.ToString(CultureInfo.InvariantCulture), at);

    /// <summary>
    /// A vehicle's fire and smoke end.
    /// </summary>
    void PutOut(VehicleId id)
    {
        if (!_burning.Remove(id)) return;

        mod.StopEffect(FireSystem, Anchor(id, "fire", default));
        mod.StopEffect(SmokeSystem, Anchor(id, "smoke", default));
    }
}
