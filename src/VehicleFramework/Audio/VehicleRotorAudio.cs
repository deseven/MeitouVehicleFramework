using Meitou.Game.Audio;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Audio;

/// <summary>
/// The air vehicles' rotors heard (README.md "Flight", sound; display only): one whose definition has a
/// <see cref="RotorSoundDefinition"/> runs a <see cref="RotorSynth"/> on a sound object of its own at its place while its rotor turns,
/// the <see cref="MaxRotors"/> nearest within their reach, on top of its engine's sound.
/// </summary>
sealed class VehicleRotorAudio(ModContext mod)
{
    const int Rate = 48000, MaxRotors = 4;
    /// <summary>
    /// The rotor speed from which it is heard, how much farther than its reach it still runs, and the seconds of its fade out.
    /// </summary>
    const float Heard = 0.02f, RadiusMargin = 1.1f, FadeSeconds = 0.4f;

    sealed class SynthStream(RotorSynth synth) : ISampleStream
    {
        public void Read(Span<float> buffer) => synth.Read(buffer);
    }

    readonly Dictionary<VehicleId, (ModStream Stream, RotorSynth Synth)> _running = [];
    readonly List<(VehicleSnapshot Vehicle, float Distance)> _wanted = [];
    int _world = -1;

    /// <summary>
    /// Once a frame: the rotors that turn near enough start, the others stop, and each follows its vehicle.
    /// </summary>
    internal void Update(ModFrame frame)
    {
        if (_world != frame.WorldNumber)
        {
            foreach (var r in _running.Values) mod.Streams.Stop(r.Stream, 0);
            _running.Clear();
            _world = frame.WorldNumber;
        }

        _wanted.Clear();
        foreach (var v in frame.Snapshot.Vehicles)
        {
            // A wreck's rotors are off it: nothing beats, though the simulation still runs its rotor down.
            if (v.Destroyed || v.Flight is not { Rotor: > Heard } || v.Definition.Flight?.Sound is not { } sound) continue;

            float d2 = mod.Streams.HeardDistanceSquared(v.Position), radius = sound.Reach * RadiusMargin;
            if (d2 <= radius * radius) _wanted.Add((v, d2 / (radius * radius)));
        }

        _wanted.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        if (_wanted.Count > MaxRotors) _wanted.RemoveRange(MaxRotors, _wanted.Count - MaxRotors);

        foreach (var id in _running.Keys.ToArray())
        {
            if (_running[id].Stream.Alive && _wanted.Exists(w => w.Vehicle.Id == id)) continue;

            mod.Streams.Stop(_running[id].Stream, FadeSeconds);
            _running.Remove(id);
        }

        foreach (var (v, _) in _wanted)
        {
            var sound = v.Definition.Flight!.Sound!;
            if (!_running.TryGetValue(v.Id, out var r))
            {
                var synth = new RotorSynth(Rate, sound.Blades, sound.Rpm, sound.Tone);
                if (mod.Streams.Play(new SynthStream(synth), Rate, v.Position, sound.VolumeDb, sound.Reach) is not { } stream) continue;

                _running[v.Id] = r = (stream, synth);
            }

            mod.Streams.Move(r.Stream, v.Position);
            (r.Synth.Speed, r.Synth.Lift) = (v.Flight!.Rotor, v.Flight.Lift);
        }
    }
}
