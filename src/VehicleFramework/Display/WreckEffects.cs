using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A broken vehicle's engine burns (README.md "Wrecks"): the game's small fire on top of it (<see cref="VehicleDefinition.WreckFire"/>; none
/// without one) and mild dark smoke rising from it (the exhaust's thick smoke, tinted and sized down), kept on points that move with the vehicle
/// (<see cref="EffectAnchor.Tracked"/>), put out once it is repaired or gone. The vehicle itself is drawn as it is. Display only.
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
    /// How far over the fire the smoke starts (units), the fire's and the smoke's size, and the smoke's colour (a dark grey, mild).
    /// </summary>
    const float SmokeRise = 2, FireSize = 1, SmokeSize = 0.8f;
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
        if (!v.Broken || v.Definition.WreckFire is not { } engine)
        {
            PutOut(v.Id);
            return;
        }

        var at = position + Vector3.Transform(engine, rotation);
        mod.KeepEffect(FireSystem, Anchor(v.Id, "fire", at).Sized(FireSize).Lit(), Renewal);
        // The exhaust's smoke leaves along its anchor's +y: straight up here, whatever the vehicle's turn.
        mod.KeepEffect(SmokeSystem, Anchor(v.Id, "smoke", at + Vector3.UnitY * SmokeRise).Sized(SmokeSize).Lit(), Renewal, SmokeTint);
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
