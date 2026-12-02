using Meitou.Game.Audio;
using Meitou.Modding;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Audio;

/// <summary>
/// The vehicles' engine sounds (README.md "Engine sound", engine choice): a vehicle whose definition has an <see cref="EngineSoundDefinition"/>
/// runs an <see cref="EngineSynth"/> of its kind on a sound object of its own at its origin while it has a driver and is not broken, the
/// <see cref="MaxEngines"/> nearest to the ears within its reach, its speed and load the running engine's (<see cref="EngineRevs"/>). It
/// starts and stops with a short fade. Display only, by the frame (<see cref="ModContext.Streams"/>).
/// </summary>
sealed class VehicleEngineAudio(ModContext mod, EngineRevs revs)
{
    /// <summary>
    /// The sample rate the engines are made at.
    /// </summary>
    const int Rate = 48000;
    /// <summary>
    /// How many engines run at once, the nearest.
    /// </summary>
    const int MaxEngines = 6;
    /// <summary>
    /// How much farther than its reach (<see cref="EngineSoundDefinition.Reach"/>, as the Sound range setting stretches it) an engine still runs.
    /// </summary>
    const float RadiusMargin = 1.1f;
    /// <summary>
    /// The seconds of an engine's fade in and out.
    /// </summary>
    const float FadeSeconds = 0.4f;

    /// <summary>
    /// The synthesizer as the game's audio reads it.
    /// </summary>
    sealed class SynthStream(EngineSynth synth) : ISampleStream
    {
        public void Read(Span<float> buffer) => synth.Read(buffer);
    }

    /// <summary>
    /// A running engine: its stream, synthesizer and the sound it was made for.
    /// </summary>
    sealed class Running(ModStream stream, EngineSynth synth, EngineSoundDefinition sound)
    {
        /// <summary>
        /// Its stream.
        /// </summary>
        public readonly ModStream Stream = stream;
        /// <summary>
        /// Its synthesizer.
        /// </summary>
        public readonly EngineSynth Synth = synth;
        /// <summary>
        /// The sound it was made for.
        /// </summary>
        public readonly EngineSoundDefinition Sound = sound;
    }

    /// <summary>
    /// The running engines by vehicle.
    /// </summary>
    readonly Dictionary<VehicleId, Running> _running = [];
    /// <summary>
    /// This frame's engines that may run, the nearest by their reach first (its distance's square over the reach's, reused).
    /// </summary>
    readonly List<(VehicleSnapshot Vehicle, float Distance)> _wanted = [];
    /// <summary>
    /// The world the engines were started in (<see cref="ModFrame.WorldNumber"/>); another one stops them.
    /// </summary>
    int _world = -1;

    /// <summary>
    /// Once a frame: the engines that may run start, those that may not stop, and each running one follows its vehicle.
    /// </summary>
    internal void Update(ModFrame frame)
    {
        if (_world != frame.WorldNumber)
        {
            Reset();
            _world = frame.WorldNumber;
        }

        Gather(frame.Snapshot);
        StopUnwanted();
        foreach (var (v, _) in _wanted) Follow(v);
    }

    /// <summary>
    /// Another world: every engine stops.
    /// </summary>
    void Reset()
    {
        foreach (var r in _running.Values) mod.Streams.Stop(r.Stream, 0);
        _running.Clear();
    }

    /// <summary>
    /// The vehicles whose engines may run: with an engine sound, a driver and not broken, within their reach, the
    /// <see cref="MaxEngines"/> nearest.
    /// </summary>
    void Gather(WorldSnapshot snapshot)
    {
        _wanted.Clear();
        foreach (var v in snapshot.Vehicles)
        {
            if (v.Definition.EngineSound is not { } engine || revs.Of(v.Id) is null) continue;

            float d2 = mod.Streams.HeardDistanceSquared(v.Position);
            float radius = engine.Reach * RadiusMargin;
            if (d2 <= radius * radius) _wanted.Add((v, d2 / (radius * radius)));
        }

        _wanted.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        if (_wanted.Count > MaxEngines) _wanted.RemoveRange(MaxEngines, _wanted.Count - MaxEngines);
    }

    /// <summary>
    /// The running engines no longer wanted fade out, as do those whose vehicle's sound changed (another engine fitted: it starts anew);
    /// their objects are forgotten after the fade.
    /// </summary>
    void StopUnwanted()
    {
        foreach (var id in _running.Keys.ToArray())
        {
            var r = _running[id];
            if (r.Stream.Alive && _wanted.Exists(w => w.Vehicle.Id == id && EngineRevs.SameEngine(w.Vehicle.Definition.EngineSound!, r.Sound))) continue;

            mod.Streams.Stop(r.Stream, FadeSeconds);
            _running.Remove(id);
        }
    }

    /// <summary>
    /// <paramref name="v"/>'s engine started when it is not running, placed at the vehicle, its speed and load the running engine's.
    /// </summary>
    void Follow(VehicleSnapshot v)
    {
        var engine = v.Definition.EngineSound!;
        if (revs.Of(v.Id) is not { } running) return;
        if (!_running.TryGetValue(v.Id, out var r))
        {
            var synth = new EngineSynth(Rate, EngineTone.For(engine.Kind), engine.IdleRpm, engine.MaxRpm, engine.Turbo);
            if (mod.Streams.Play(new SynthStream(synth), Rate, v.Position, engine.VolumeDb, engine.Reach) is not { } stream) return;

            _running[v.Id] = r = new Running(stream, synth, engine);
        }

        mod.Streams.Move(r.Stream, v.Position);
        r.Synth.Rpm = running.Rpm;
        r.Synth.Load = running.Load;
    }
}
