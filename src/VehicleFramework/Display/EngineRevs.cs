using Meitou.Modding;
using VehicleFramework.Audio;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The running engines' speed and load (README.md "Engine sound", "Exhaust"), what the sound and the exhaust both follow: an engine runs while its
/// vehicle has an engine sound, a driver and is not broken. Its speed heads for <see cref="TargetRpm"/> at its kind's pace; its load is the
/// throttle; its surge is how far the load is above its recent average (a throttle just opened). Display only, by the frame.
/// </summary>
sealed class EngineRevs
{
    /// <summary>
    /// The seconds the load's average follows it over (how long a surge lasts).
    /// </summary>
    const float SurgeSeconds = 0.6f;

    /// <summary>
    /// An air vehicle's engine: the share of its span it runs at with its rotor up to speed, and the seconds its load follows the
    /// lift over.
    /// </summary>
    const float RotorShare = 0.85f, FlightLoadSeconds = 1.2f;

    /// <summary>
    /// A running engine: the sound it runs as, its speed (rpm), load (0 to 1), average load and surge (0 to 1).
    /// </summary>
    internal sealed class Engine(EngineSoundDefinition sound)
    {
        public EngineSoundDefinition Sound = sound;
        public float Rpm = sound.IdleRpm, Load, AverageLoad, Surge;

        /// <summary>
        /// Its speed as a share of its span, idle 0 to flat out 1.
        /// </summary>
        public float RpmShare => Math.Clamp((Rpm - Sound.IdleRpm) / (Sound.MaxRpm - Sound.IdleRpm), 0, 1);
    }

    /// <summary>
    /// The running engines by vehicle.
    /// </summary>
    readonly Dictionary<VehicleId, Engine> _engines = [];
    /// <summary>
    /// The vehicles seen running this frame (reused).
    /// </summary>
    readonly HashSet<VehicleId> _seen = [];
    /// <summary>
    /// The kinds' rev pace (seconds over the span up and down), read once.
    /// </summary>
    readonly Dictionary<EngineKind, (float Up, float Down)> _pace = [];
    /// <summary>
    /// The world the engines run in (<see cref="ModFrame.WorldNumber"/>).
    /// </summary>
    int _world = -1;

    /// <summary>
    /// The vehicle's running engine, or null.
    /// </summary>
    internal Engine? Of(VehicleId id) => _engines.GetValueOrDefault(id);

    /// <summary>
    /// Once a frame: the engines that run start (at idle) or follow their vehicle by the frame's game time; the others stop.
    /// </summary>
    internal void Update(ModFrame frame)
    {
        if (_world != frame.WorldNumber)
        {
            _engines.Clear();
            _world = frame.WorldNumber;
        }

        float seconds = (float)(frame.Seconds * frame.Speed);
        _seen.Clear();
        foreach (var v in frame.Snapshot.Vehicles)
        {
            if (v.Definition.EngineSound is not { } sound || v.Broken || !HasDriver(v)) continue;

            if (!_engines.TryGetValue(v.Id, out var e) || !SameEngine(e.Sound, sound)) _engines[v.Id] = e = new Engine(sound);
            e.Sound = sound;
            Follow(e, v, seconds);
            _seen.Add(v.Id);
        }

        if (_seen.Count != _engines.Count)
            foreach (var id in _engines.Keys.Where(id => !_seen.Contains(id)).ToArray()) _engines.Remove(id);
    }

    /// <summary>
    /// Whether two sounds are the same engine (the loudness and the reach apart).
    /// </summary>
    internal static bool SameEngine(EngineSoundDefinition a, EngineSoundDefinition b) =>
        a.Kind == b.Kind && a.Turbo == b.Turbo && a.IdleRpm == b.IdleRpm && a.MaxRpm == b.MaxRpm;

    /// <summary>
    /// The engine's speed moved toward its target by <paramref name="seconds"/> of game time at its kind's pace; its load, average and surge.
    /// </summary>
    void Follow(Engine e, VehicleSnapshot v, float seconds)
    {
        var sound = e.Sound;
        if (!_pace.TryGetValue(sound.Kind, out var pace)) _pace[sound.Kind] = pace = EngineTone.For(sound.Kind).RevSeconds;

        float span = sound.MaxRpm - sound.IdleRpm;
        float target = TargetRpm(v, sound);
        float step = span * seconds / (target > e.Rpm ? pace.Up : pace.Down);
        e.Rpm = target > e.Rpm ? MathF.Min(target, e.Rpm + step) : MathF.Max(target, e.Rpm - step);

        // A pilot moves the lift lever smoothly, and the engine's load follows it: heard as it was asked, tick by tick, the engine
        // dropped and picked up in jumps.
        float load = Math.Clamp(MathF.Abs(v.Throttle), 0, 1);
        e.Load = v.Flight is null ? load : e.Load + (load - e.Load) * MathF.Min(1, seconds / FlightLoadSeconds);
        e.AverageLoad += (e.Load - e.AverageLoad) * MathF.Min(1, seconds / SurgeSeconds);
        e.Surge = MathF.Max(0, e.Load - e.AverageLoad);
    }

    /// <summary>
    /// The speed an engine heads for: its idle, plus its span times the larger of the vehicle's share of its top speed and 0.4 of the throttle,
    /// and 0.1 of the throttle on top (it revs above the road speed while pulling).
    /// </summary>
    static float TargetRpm(VehicleSnapshot v, EngineSoundDefinition engine)
    {
        // An air vehicle's engine is governed to its rotor: its speed is the rotor's, whatever the lift asked of it.
        if (v.Flight is { } flight) return engine.IdleRpm + (engine.MaxRpm - engine.IdleRpm) * Math.Clamp(RotorShare * flight.Rotor, 0, 1);

        float throttle = Math.Clamp(MathF.Abs(v.Throttle), 0, 1);
        float speed = v.Definition.TopSpeed > 0 ? Math.Clamp(MathF.Abs(v.Speed) / v.Definition.TopSpeed, 0, 1) : 0;
        float share = Math.Clamp(MathF.Max(speed, 0.4f * throttle) + 0.1f * throttle, 0, 1);
        return engine.IdleRpm + (engine.MaxRpm - engine.IdleRpm) * share;
    }

    /// <summary>
    /// Whether someone sits in the vehicle's driver's seat.
    /// </summary>
    static bool HasDriver(VehicleSnapshot v) => v.Definition.DriverSeat is >= 0 and var seat && seat < v.Riders.Length && !v.Riders[seat].IsNone;
}
