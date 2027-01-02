using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The running engines' exhaust smoke each outlet of the <see cref="MaxVehicles"/> nearest vehicles to the camera within
/// <see cref="Reach"/> keeps the framework's thin smoke, the thick smoke joining it above the smoke's <see cref="ExhaustSmoke.ThickFrom"/>
/// density and a puff while the throttle surges, sized by the density, on points that move with the vehicle. A steam engine's smoke is its fire's, as dense
/// as that burns hard, and none once it is out; the pipes its steam leaves by have that instead (<see cref="SteamExhaust"/>). While it pulls, the thick smoke
/// is gone: its blast draws the fire clean, and of the two drawn in one place each would hide the other by turns. Display only.
/// </summary>
sealed class ExhaustEffects(ModContext mod, EngineRevs revs)
{
    /// <summary>
    /// The framework's exhaust systems (mod/vehicle_exhaust.pu).
    /// </summary>
    const string Thin = "vehicle_exhaust_thin", Thick = "vehicle_exhaust_thick", Puff = "vehicle_exhaust_puff", Blow = "vehicle_steam_blow", Wisp = "vehicle_steam_wisp";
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
    const float LoadWeight = 0.7f, RevWeight = 0.3f;
    const float MinOutletScale = 0.1f;
    const float PuffSizeBase = 0.8f, PuffSizeSpread = 0.4f;
    const float ParallelDot = 0.9999f;
    /// <summary>
    /// How much nearer to the camera than its pipe's mouth the steam starts (units). Effects are drawn whole, the farthest first: at the same distance as the
    /// smoke's it would be over or under that by chance.
    /// </summary>
    const float Nearer = 1;

    /// <summary>
    /// A vehicle offered this frame: it, its pose and its distance to the camera, squared.
    /// </summary>
    readonly List<(VehicleSnapshot Vehicle, Vector3 Position, Quaternion Rotation, float Distance)> _offered = [];
    readonly Dictionary<VehicleId, HashSet<(string System, int Pipe)>> _kept = [];
    readonly Dictionary<VehicleId, SteamExhaust> _steam = [];
    readonly HashSet<VehicleId> _smoking = [];
    Vector3 _camera;
    bool _missingLogged;

    internal void Offer(VehicleSnapshot v, Vector3 position, Quaternion rotation, Vector3 camera)
    {
        _camera = camera;
        if (v.Definition.Exhausts.Count == 0 || !Smokes(v, revs.Of(v.Id) is not null)) return;

        float d2 = Vector3.DistanceSquared(position, camera);
        if (d2 <= Reach * Reach) _offered.Add((v, position, rotation, d2));
    }

    /// <summary>
    /// Whether anything leaves <paramref name="v"/>'s pipes: its engine <paramref name="runs"/>, or its boiler has a fire, or still pressure a while after that
    /// went out. One that blew up has none.
    /// </summary>
    internal static bool Smokes(VehicleSnapshot v, bool runs) =>
        runs || v is { Destroyed: false, Boiler: { } boiler } && (boiler.Fire > 0 || SteamExhaust.Heat(boiler) > SteamExhaust.Hisses);

    /// <summary>
    /// After the vehicles are offered: the nearest smoke, <paramref name="seconds"/> of game time after the last time, the others' smoke stops.
    /// </summary>
    internal void Show(float seconds)
    {
        _smoking.Clear();
        if (_offered.Count > 0 && Available())
        {
            _offered.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            for (int i = 0; i < _offered.Count && i < MaxVehicles; i++)
            {
                var (v, position, rotation, _) = _offered[i];
                Smoke(v, position, rotation, seconds);
                _smoking.Add(v.Id);
            }
        }
        _offered.Clear();

        if (_kept.Count == _smoking.Count) return;
        foreach (var id in _kept.Keys.Where(id => !_smoking.Contains(id)).ToArray())
        {
            foreach (var (system, pipe) in _kept[id]) mod.StopEffect(system, Anchor(id, system, pipe, default, default));
            _kept.Remove(id);
            _steam.Remove(id);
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
            mod.LogError($"the exhaust smoke is off: the particle system {Thin} is not loaded (mod/vehicle_exhaust.pu).");
        }
        return false;
    }

    /// <summary>
    /// What leaves a pipe: the size of each system there (0: none of it).
    /// </summary>
    internal readonly record struct Outlet(float Thin, float Thick, float Puff, float Blow, float Wisp);

    /// <summary>
    /// What leaves <paramref name="pipe"/> of <paramref name="v"/>: its smoke, <paramref name="engine"/>'s or the boiler's fire's (<paramref name="thick"/>:
    /// it was thick before), or its <paramref name="steam"/> (<see cref="SteamExhaust.Step"/>).
    /// </summary>
    internal static Outlet Leaves(ExhaustPipe pipe, VehicleSnapshot v, EngineRevs.Engine? engine, ExhaustSmoke style, bool thick, (float Blow, float Wisp) steam)
    {
        float scale = MathF.Max(MinOutletScale, pipe.Scale);
        if (pipe.Steam) return new Outlet(0, 0, 0, steam.Blow * scale, steam.Wisp * scale);
        if (v.Boiler is { Fire: <= 0 } || v.Boiler is null && engine is null) return default;

        float surge = v.Boiler is null ? engine!.Surge * style.Puff : 0;
        float works = v.Boiler is { Fire: var fire } ? fire : LoadWeight * engine!.Load + RevWeight * engine.RpmShare;
        float density = Math.Clamp(style.Idle + (1 - style.Idle) * works + surge, 0, 1);
        float size = (style.IdleSize + (style.FullSize - style.IdleSize) * density) * scale;
        bool dense = density >= style.ThickFrom || density >= style.ThickFrom - ThickHold && thick, clean = v.Boiler is not null && SteamExhaust.Works(engine);
        return new Outlet(size, dense && !clean ? size : 0,
            surge >= PuffFrom ? style.FullSize * scale * (PuffSizeBase + PuffSizeSpread * MathF.Min(1, surge)) : 0, 0, 0);
    }

    void Smoke(VehicleSnapshot v, Vector3 position, Quaternion rotation, float seconds)
    {
        var engine = revs.Direct(v.Id) ?? revs.Of(v.Id);
        var style = v.Definition.Smoke ?? ExhaustSmoke.For(v.Definition.EngineSound?.Kind ?? default);
        if (!_kept.TryGetValue(v.Id, out var kept)) _kept[v.Id] = kept = [];
        bool thick = kept.Any(static k => k.System == Thick);
        (float, float) steam = default;
        if (v.Boiler is not null)
        {
            if (!_steam.TryGetValue(v.Id, out var exhaust)) _steam[v.Id] = exhaust = new SteamExhaust();
            steam = exhaust.Step(v, engine, seconds);
        }

        var pipes = v.Definition.Exhausts;
        for (int p = 0; p < pipes.Count; p++)
        {
            var at = position + Vector3.Transform(pipes[p].Position, rotation);
            var turn = Facing(Vector3.Transform(pipes[p].Direction, rotation));
            var outlet = Leaves(pipes[p], v, engine, style, thick, steam);
            Keep(v.Id, kept, Thin, p, at, turn, outlet.Thin, style.Tint);
            Keep(v.Id, kept, Thick, p, at, turn, outlet.Thick, style.Tint);
            Keep(v.Id, kept, Puff, p, at, turn, outlet.Puff, style.Tint);
            var near = Vector3.Lerp(at, _camera, Nearer / MathF.Max(Nearer, Vector3.Distance(at, _camera)));
            Keep(v.Id, kept, Blow, p, near, turn, outlet.Blow, Vector3.One);
            Keep(v.Id, kept, Wisp, p, near, turn, outlet.Wisp, Vector3.One);
        }
    }

    void Keep(VehicleId id, HashSet<(string, int)> kept, string system, int pipe, Vector3 at, Quaternion turn, float size, Vector3 tint)
    {
        if (size > 0)
        {
            if (mod.KeepEffect(system, Anchor(id, system, pipe, at, turn).Sized(size).Lit(), Renewal, tint)) kept.Add((system, pipe));
        }
        else if (kept.Remove((system, pipe)))
        {
            mod.StopEffect(system, Anchor(id, system, pipe, at, turn));
        }
    }

    /// <summary>
    /// The turn from the systems' +Y (the way they emit) to <paramref name="direction"/>.
    /// </summary>
    static Quaternion Facing(Vector3 direction)
    {
        var d = Vector3.Normalize(direction);
        float dot = Vector3.Dot(Vector3.UnitY, d);
        if (dot > ParallelDot) return Quaternion.Identity;
        if (dot < -ParallelDot) return Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI);

        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(Vector3.UnitY, d)), MathF.Acos(dot));
    }

    static EffectAnchor Anchor(VehicleId id, string system, int pipe, Vector3 at, Quaternion turn) =>
        EffectAnchor.Tracked(string.Create(CultureInfo.InvariantCulture, $"exhaust {system} {id.Value} {pipe}"), at, turn);
}
