using Meitou.Game.Audio;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Audio;

/// <summary>
/// The vehicles' horns as heard: when a vehicle's driver sounds the horn
/// (<see cref="VehicleSnapshot.HornTick"/> moves on) a <see cref="HornSynth"/> of its definition's <see cref="HornDefinition"/> plays on a
/// sound object of its own at the vehicle and follows it, one at a time for a vehicle (a fast game's horns do not pile up). Display only, by the frame (<see cref="ModContext.Streams"/>).
/// </summary>
sealed class VehicleHornAudio(ModContext mod)
{
    const int Rate = 48000;
    /// <summary>
    /// The real seconds after its beep a horn's sound object is kept.
    /// </summary>
    const float Tail = 0.2f;

    sealed class SynthStream(HornSynth synth) : ISampleStream
    {
        public void Read(Span<float> buffer) => synth.Read(buffer);
    }

    /// <summary>
    /// The guards of the horns sounding, to log a failed voice once.
    /// </summary>
    readonly Dictionary<VehicleId, GuardedStream<ISampleStream>> _guards = [];
    /// <summary>
    /// The last horn heard of each vehicle (its tick).
    /// </summary>
    readonly Dictionary<VehicleId, long> _heard = [];
    /// <summary>
    /// The horns sounding by vehicle, and the real seconds each has left.
    /// </summary>
    readonly Dictionary<VehicleId, (ModStream Stream, double Left)> _sounding = [];
    /// <summary>
    /// The world the horns were heard in (<see cref="ModFrame.WorldNumber"/>); another one stops them.
    /// </summary>
    int _world = -1;

    /// <summary>
    /// Once a frame: a horn sounded since the last frame starts, each sounding one follows its vehicle and ends after its beep.
    /// </summary>
    internal void Update(ModFrame frame)
    {
        if (_world != frame.WorldNumber)
        {
            Reset();
            _world = frame.WorldNumber;
        }

        foreach (var v in frame.Snapshot.Vehicles)
        {
            long last = _heard.GetValueOrDefault(v.Id, -1);
            _heard[v.Id] = v.HornTick;
            if (v.HornTick > last) Sound(v);
            if (_sounding.TryGetValue(v.Id, out var s)) mod.Streams.Move(s.Stream, v.Position);
        }

        End(frame.Seconds);
    }

    void Reset()
    {
        foreach (var s in _sounding.Values) mod.Streams.Stop(s.Stream, 0);
        _sounding.Clear();
        _guards.Clear();
        _heard.Clear();
    }

    /// <summary>
    /// <paramref name="v"/>'s horn starts, when it has one, is within its reach of the ears and not sounding already.
    /// </summary>
    void Sound(VehicleSnapshot v)
    {
        if (v.Definition.Horn is not { } horn || _sounding.ContainsKey(v.Id)) return;
        if (mod.Streams.HeardDistanceSquared(v.Position) > horn.Reach * horn.Reach) return;

        var guard = new GuardedStream<ISampleStream>(() => horn.Voice is { } make
            ? make(Rate)
            : new SynthStream(new HornSynth(Rate, horn.Pitch, horn.Interval, horn.Harmonics)), $"the horn of {v.Definition.Id}");
        if (mod.Streams.Play(guard, Rate, v.Position, horn.VolumeDb, horn.Reach) is not { } stream) return;

        _guards[v.Id] = guard;
        _sounding[v.Id] = (stream, guard.Seconds(HornSynth.Seconds) + Tail);
    }

    /// <summary>
    /// The horns whose beep is over, or whose stream is gone, are stopped and forgotten.
    /// </summary>
    void End(double seconds)
    {
        foreach (var id in _sounding.Keys.ToArray())
        {
            var (stream, left) = _sounding[id];
            _guards[id].Report(mod);
            if (stream.Alive && left > seconds)
            {
                _sounding[id] = (stream, left - seconds);
                continue;
            }

            mod.Streams.Stop(stream, 0);
            _sounding.Remove(id);
            _guards.Remove(id);
        }
    }
}
