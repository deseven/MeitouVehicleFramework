using Meitou.Game.Audio;
using Meitou.Modding;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Audio;

/// <summary>
/// The vehicles' engine sounds a vehicle whose definition has an <see cref="EngineSoundDefinition"/>
/// runs an <see cref="EngineSynth"/> of its kind on a sound object of its own at its origin while it has a driver and is not broken, the
/// <see cref="MaxEngines"/> nearest to the ears within its reach, its speed and load the running engine's (<see cref="EngineRevs"/>). It
/// starts and stops with a short fade. Display only, by the frame (<see cref="ModContext.Streams"/>).
/// </summary>
sealed class VehicleEngineAudio(ModContext mod, EngineRevs revs)
{
    const int Rate = 48000;
    const int MaxEngines = 6;
    /// <summary>
    /// How much farther than its reach (<see cref="EngineSoundDefinition.Reach"/>, as the Sound range setting stretches it) an engine still runs.
    /// </summary>
    const float RadiusMargin = 1.1f;
    const float FadeSeconds = 0.4f;

    sealed class SynthVoice(EngineSynth synth) : IEngineVoice
    {
        public float Rpm { set => synth.Rpm = value; }
        public float Load { set => synth.Load = value; }
        public void Read(Span<float> buffer) => synth.Read(buffer);
    }

    sealed class Running(ModStream stream, GuardedStream<IEngineVoice> voice, EngineSoundDefinition sound)
    {
        public readonly ModStream Stream = stream;
        public readonly GuardedStream<IEngineVoice> Voice = voice;
        public readonly EngineSoundDefinition Sound = sound;
    }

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
            var voice = new GuardedStream<IEngineVoice>(() => engine.Voice is { } make
                ? make(Rate)
                : new SynthVoice(new EngineSynth(Rate, engine.Tone ?? EngineTone.For(engine.Kind), engine.IdleRpm, engine.MaxRpm, engine.Turbo)),
                $"the engine sound of {v.Definition.Id}");
            if (mod.Streams.Play(voice, Rate, v.Position, engine.VolumeDb, engine.Reach) is not { } stream) return;

            _running[v.Id] = r = new Running(stream, voice, engine);
        }

        mod.Streams.Move(r.Stream, v.Position);
        r.Voice.Set(voice => (voice.Rpm, voice.Load) = (running.Rpm, running.Load));
        r.Voice.Report(mod);
    }
}
