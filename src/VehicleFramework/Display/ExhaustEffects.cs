using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The running engines' exhaust smoke (README.md "Exhaust"): each outlet of the <see cref="MaxVehicles"/> nearest vehicles to the camera within
/// <see cref="Reach"/> keeps the framework's thin smoke, the thick smoke joining it above the smoke's <see cref="ExhaustSmoke.ThickFrom"/>
/// density and a puff while the throttle surges, sized by the density, on points that move with the vehicle. Display only.
/// </summary>
sealed class ExhaustEffects(ModContext mod, EngineRevs revs)
{
    /// <summary>
    /// The framework's exhaust systems (mod/meitou_exhaust.pu).
    /// </summary>
    const string Thin = "meitou_exhaust_thin", Thick = "meitou_exhaust_thick", Puff = "meitou_exhaust_puff";
    /// <summary>
    /// How many vehicles smoke at once, and how far from the camera (units).
    /// </summary>
    const int MaxVehicles = 8;
    const float Reach = 2500;
    /// <summary>
    /// The seconds each renewal keeps a smoke (renewed each frame).
    /// </summary>
    const float Renewal = 0.5f;
    /// <summary>
    /// How far under <see cref="ExhaustSmoke.ThickFrom"/> the thick smoke goes again, and the weighted surge a puff needs.
    /// </summary>
    const float ThickHold = 0.1f, PuffFrom = 0.12f;

    /// <summary>
    /// A vehicle offered this frame: it, its pose and its distance to the camera, squared.
    /// </summary>
    readonly List<(VehicleSnapshot Vehicle, Vector3 Position, Quaternion Rotation, float Distance)> _offered = [];
    /// <summary>
    /// The smokes kept on each smoking vehicle's outlets (system and outlet), by vehicle.
    /// </summary>
    readonly Dictionary<VehicleId, HashSet<(string System, int Pipe)>> _kept = [];
    /// <summary>
    /// The vehicles smoking this frame (reused).
    /// </summary>
    readonly HashSet<VehicleId> _smoking = [];
    /// <summary>
    /// Whether the systems were seen missing (logged once).
    /// </summary>
    bool _missingLogged;

    /// <summary>
    /// A vehicle drawn this frame at <paramref name="position"/>, turned by <paramref name="rotation"/>: a candidate to smoke.
    /// </summary>
    internal void Offer(VehicleSnapshot v, Vector3 position, Quaternion rotation, Vector3 camera)
    {
        if (v.Definition.Exhausts.Count == 0 || revs.Of(v.Id) is null) return;

        float d2 = Vector3.DistanceSquared(position, camera);
        if (d2 <= Reach * Reach) _offered.Add((v, position, rotation, d2));
    }

    /// <summary>
    /// After the vehicles are offered: the nearest smoke, the others' smoke stops.
    /// </summary>
    internal void Show()
    {
        _smoking.Clear();
        if (_offered.Count > 0 && Available())
        {
            _offered.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            for (int i = 0; i < _offered.Count && i < MaxVehicles; i++)
            {
                var (v, position, rotation, _) = _offered[i];
                Smoke(v, position, rotation);
                _smoking.Add(v.Id);
            }
        }
        _offered.Clear();

        if (_kept.Count == _smoking.Count) return;
        foreach (var id in _kept.Keys.Where(id => !_smoking.Contains(id)).ToArray())
        {
            foreach (var (system, pipe) in _kept[id]) mod.StopEffect(system, Anchor(id, system, pipe, default, default));
            _kept.Remove(id);
        }
    }

    /// <summary>
    /// Whether the exhaust systems are loaded (false while the particles are off or not loaded yet; logged once when they never are).
    /// </summary>
    bool Available()
    {
        if (mod.HasEffect(Thin)) return true;
        if (!_missingLogged && mod.HasEffect("kenshi_smoke1"))
        {
            _missingLogged = true;
            mod.LogError($"the exhaust smoke is off: the particle system {Thin} is not loaded (mod/meitou_exhaust.pu).");
        }
        return false;
    }

    /// <summary>
    /// The vehicle's outlets smoke by its running engine's density this frame.
    /// </summary>
    void Smoke(VehicleSnapshot v, Vector3 position, Quaternion rotation)
    {
        var engine = revs.Of(v.Id)!;
        var style = v.Definition.Smoke ?? ExhaustSmoke.For(engine.Sound.Kind);
        float surge = engine.Surge * style.Puff;
        float density = Math.Clamp(style.Idle + (1 - style.Idle) * (0.7f * engine.Load + 0.3f * engine.RpmShare) + surge, 0, 1);
        float size = style.IdleSize + (style.FullSize - style.IdleSize) * density;

        if (!_kept.TryGetValue(v.Id, out var kept)) _kept[v.Id] = kept = [];
        bool thick = density >= style.ThickFrom || (density >= style.ThickFrom - ThickHold && kept.Contains((Thick, 0)));
        bool puff = surge >= PuffFrom;

        var pipes = v.Definition.Exhausts;
        for (int p = 0; p < pipes.Count; p++)
        {
            var at = position + Vector3.Transform(pipes[p].Position, rotation);
            var turn = Facing(Vector3.Transform(pipes[p].Direction, rotation));
            float scale = MathF.Max(0.1f, pipes[p].Scale);
            Keep(v.Id, kept, Thin, p, at, turn, size * scale, style.Tint, true);
            Keep(v.Id, kept, Thick, p, at, turn, size * scale, style.Tint, thick);
            Keep(v.Id, kept, Puff, p, at, turn, style.FullSize * scale * (0.8f + 0.4f * MathF.Min(1, surge)), style.Tint, puff);
        }
    }

    /// <summary>
    /// <paramref name="system"/> kept on outlet <paramref name="pipe"/> at <paramref name="at"/> while <paramref name="on"/>, else stopped.
    /// </summary>
    void Keep(VehicleId id, HashSet<(string, int)> kept, string system, int pipe, Vector3 at, Quaternion turn, float size, Vector3 tint, bool on)
    {
        var anchor = Anchor(id, system, pipe, at, turn);
        if (on)
        {
            if (mod.KeepEffect(system, anchor.Sized(size).Lit(), Renewal, tint)) kept.Add((system, pipe));
        }
        else if (kept.Remove((system, pipe)))
        {
            mod.StopEffect(system, anchor);
        }
    }

    /// <summary>
    /// The turn from the systems' +Y (the way they emit) to <paramref name="direction"/>.
    /// </summary>
    static Quaternion Facing(Vector3 direction)
    {
        var d = Vector3.Normalize(direction);
        float dot = Vector3.Dot(Vector3.UnitY, d);
        if (dot > 0.9999f) return Quaternion.Identity;
        if (dot < -0.9999f) return Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI);

        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(Vector3.UnitY, d)), MathF.Acos(dot));
    }

    /// <summary>
    /// A vehicle's outlet point for one system, named by the vehicle, the system and the outlet.
    /// </summary>
    static EffectAnchor Anchor(VehicleId id, string system, int pipe, Vector3 at, Quaternion turn) =>
        EffectAnchor.Tracked(string.Create(CultureInfo.InvariantCulture, $"exhaust {system} {id.Value} {pipe}"), at, turn);
}
