using System.Numerics;
using Meitou.Game.Audio;
using Meitou.Modding;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Audio;

/// <summary>
/// The weapons' mechanisms heard (display only; <see cref="MechanismSoundDefinition"/>): a <see cref="LoadSynth"/> each time a weapon's
/// <see cref="WeaponLook.Loads"/> rises, and a <see cref="ServoSynth"/> on a sound object of its own while its <see cref="WeaponLook.Pose"/>
/// moves between two snapshots, faded out once it rests.
/// </summary>
sealed class VehicleMechanismAudio(SoundGroup sounds)
{
    const int Rate = 48000;
    const float Tail = 0.2f, FadeSeconds = 0.25f, Moves = 1e-5f;

    sealed class Stream(Action<Span<float>> read) : ISampleStream
    {
        public void Read(Span<float> buffer) => read(buffer);
    }

    readonly Dictionary<(VehicleId, int, int), (int Loads, float Pose)> _seen = [];
    readonly Dictionary<(VehicleId, int, int), (ModStream Stream, ServoSynth Synth)> _motors = [];
    readonly List<(ModStream Stream, double Left)> _loading = [];
    readonly HashSet<(VehicleId, int, int)> _moving = [];
    int _world = -1;
    long _tick = -1;

    internal void Update(ModFrame frame)
    {
        if (_world != frame.WorldNumber)
        {
            foreach (var m in _motors.Values) sounds.Stop(m.Stream, 0);
            foreach (var (stream, _) in _loading) sounds.Stop(stream, 0);
            _motors.Clear();
            _loading.Clear();
            _seen.Clear();
            (_world, _tick) = (frame.WorldNumber, -1);
        }

        // A weapon's look changes by the tick: one look at each snapshot.
        if (frame.Snapshot.Tick != _tick)
        {
            _tick = frame.Snapshot.Tick;
            _moving.Clear();
            foreach (var v in frame.Snapshot.Vehicles) Look(v);
        }

        foreach (var key in _motors.Keys.ToArray())
        {
            if (_moving.Contains(key) && _motors[key].Stream.Alive) continue;

            sounds.Stop(_motors[key].Stream, FadeSeconds);
            _motors.Remove(key);
        }

        for (int k = _loading.Count - 1; k >= 0; k--)
        {
            var (stream, left) = _loading[k];
            if (stream.Alive && left > frame.Seconds) _loading[k] = (stream, left - frame.Seconds);
            else
            {
                sounds.Stop(stream, 0);
                _loading.RemoveAt(k);
            }
        }
    }

    void Look(VehicleSnapshot v)
    {
        var stations = v.Definition.Stations;
        if (v.Destroyed || v.Stations.Length != stations.Count) return;

        for (int i = 0; i < stations.Count; i++)
            for (int k = 0; k < stations[i].Weapons.Count && k < v.Stations[i].Looks.Length; k++)
            {
                if (stations[i].Weapons[k].Weapon.Mechanism is not { } sound) continue;

                var key = (v.Id, i, k);
                var look = v.Stations[i].Looks[k];
                bool known = _seen.TryGetValue(key, out var last);
                _seen[key] = (look.Loads, look.Pose);
                if (!known) continue;

                var at = WeaponEffects.MuzzleOf(v, stations[i], i, k);
                bool heard = sounds.HeardDistanceSquared(at) <= sound.Reach * sound.Reach;
                if (look.Loads > last.Loads && heard) Load(sound, at, unchecked(v.Id.Value * 7919 + i * 131 + k * 17 + look.Loads));
                if (MathF.Abs(look.Pose - last.Pose) > Moves && heard) Motor(key, sound, at);
            }
    }

    void Load(MechanismSoundDefinition sound, Vector3 at, int seed)
    {
        var synth = new LoadSynth(Rate, seed, sound.Size);
        if (sounds.Play(new Stream(synth.Read), Rate, at, sound.VolumeDb, sound.Reach) is { } stream)
            _loading.Add((stream, LoadSynth.Lasts(sound.Size) + Tail));
    }

    void Motor((VehicleId, int, int) key, MechanismSoundDefinition sound, Vector3 at)
    {
        _moving.Add(key);
        if (!_motors.TryGetValue(key, out var motor))
        {
            var synth = new ServoSynth(Rate, sound.MotorHz, key.GetHashCode()) { Run = 1 };
            if (sounds.Play(new Stream(synth.Read), Rate, at, sound.VolumeDb, sound.Reach) is not { } stream) return;

            _motors[key] = motor = (stream, synth);
        }

        sounds.Move(motor.Stream, at);
    }
}
