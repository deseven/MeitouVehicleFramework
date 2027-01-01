using Meitou.Game.Audio;
using Meitou.Modding;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Audio;

/// <summary>
/// The vehicles' engine sounds a vehicle whose definition has an <see cref="EngineSoundDefinition"/>
/// runs an <see cref="EngineSynth"/> of its kind on a sound object of its own at its origin while it has a driver and is not broken, the
/// <see cref="MaxEngines"/> nearest to the ears within its reach, its speed and load the running engine's (<see cref="EngineRevs"/>). It
/// starts and stops with a short fade. One that turns only with its wheels plays while there is something of it to hear (<see cref="Heard"/>). Beside them
/// the vehicles that charge (<see cref="VehicleChargeAudio"/>). Display only, by the frame (<see cref="ModContext.Streams"/>).
/// </summary>
sealed class VehicleEngineAudio(ModContext mod, SoundGroup sounds, EngineRevs revs)
{
    const int Rate = 48000;
    const int MaxEngines = 6;
    /// <summary>
    /// How much farther than its reach (<see cref="EngineSoundDefinition.Reach"/>, as the Sound range setting stretches it) an engine still runs.
    /// </summary>
    const float RadiusMargin = 1.1f;
    const float FadeSeconds = 0.4f;
    /// <summary>
    /// A direct engine that turns slower than this (rpm) stands, and how hot (<see cref="SteamExhaust.Heat"/>) a boiler whose fire is out is still heard:
    /// until its water stops bubbling (<see cref="SteamVoice"/>).
    /// </summary>
    const float StandingRpm = 1, Bubbles = 0.25f;

    readonly VehicleChargeAudio _charging = new(mod, sounds);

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
        _charging.Update(frame);
    }

    /// <summary>
    /// Whether <paramref name="engine"/> is to be heard of <paramref name="v"/>, which turns only with its wheels (<see cref="EngineRevs.Direct"/>):
    /// it turns or pulls, or its boiler has a fire or is hot. Else it is silent, and leaves its place to another that isn't.
    /// </summary>
    internal static bool Heard(VehicleSnapshot v, EngineRevs.Engine engine) =>
        engine.Rpm >= StandingRpm || engine.Load > 0 || v.Boiler is { } boiler && (boiler.Fire > 0 || SteamExhaust.Heat(boiler) >= Bubbles);

    void Reset()
    {
        foreach (var r in _running.Values) sounds.Stop(r.Stream, 0);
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
            if (v.Definition.EngineSound is not { } engine || !(revs.Direct(v.Id) is { } direct ? Heard(v, direct) : revs.Of(v.Id) is not null)) continue;

            float d2 = sounds.HeardDistanceSquared(v.Position);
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

            sounds.Stop(r.Stream, FadeSeconds);
            _running.Remove(id);
        }
    }

    /// <summary>
    /// <paramref name="v"/>'s engine started when it is not running, placed at the vehicle, its speed and load the running engine's.
    /// </summary>
    void Follow(VehicleSnapshot v)
    {
        var engine = v.Definition.EngineSound!;
        if ((revs.Direct(v.Id) ?? revs.Of(v.Id)) is not { } running) return;

        _running.TryGetValue(v.Id, out var r);
        var voice = r?.Voice ?? new GuardedStream<IEngineVoice>(() => engine.Voice is { } make
            ? make(Rate)
            : new SynthVoice(new EngineSynth(Rate, engine.Tone ?? EngineTone.For(engine.Kind), engine.IdleRpm, engine.MaxRpm, engine.Turbo)),
            $"the engine sound of {v.Definition.Id}");
        // A new one before it plays: a boiler is heard as hot as it is from the start, not hissing like a ready one first.
        voice.Set(told =>
        {
            (told.Rpm, told.Load) = (running.Rpm, running.Load);
            if (running.Crank is { } crank) told.Crank = crank.Place;
            told.Heat = v.Boiler is { } boiler ? SteamExhaust.Heat(boiler) : 1;
            if (v.Boiler is { Fire: var fire }) told.Fire = fire;
        });
        if (r is null)
        {
            if (sounds.Play(voice, Rate, v.Position, engine.VolumeDb, engine.Reach) is not { } stream) return;

            _running[v.Id] = r = new Running(stream, voice, engine);
        }

        sounds.Move(r.Stream, v.Position);
        voice.Report(mod);
    }
}
