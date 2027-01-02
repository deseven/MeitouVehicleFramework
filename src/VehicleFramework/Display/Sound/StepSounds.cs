using System.Numerics;
using Meitou.Game.Audio;
using Meitou.Modding;
using VehicleFramework.Audio;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A walker's steps as heard: whenever one of its feet comes down (its <see cref="LegView.Planted"/> turns on), a
/// <see cref="StepSynth"/> at the foot, lower for a heavier machine, louder and harder the faster it goes. The sounds are made
/// once for each size and hardness, in a few variants, and played again. Display only, by the frame.
/// </summary>
sealed class StepSounds(ModContext mod, SoundGroup sounds)
{
    const int Rate = 48000, Variants = 5, Hardnesses = 3;
    const float Tail = 0.1f;
    /// <summary>
    /// A step's level at its top speed (dB) and how much quieter one on the spot is, how far it is heard (units), and its size by
    /// the machine's mass: 1 at <see cref="CarMass"/> (kg), <see cref="PerDecade"/> more for each ten times that.
    /// </summary>
    const float StepDb = -4, SlowDb = 12, StepReach = 1800, CarMass = 1500, PerDecade = 0.42f;

    sealed class Played(float[] samples) : ISampleStream
    {
        int _read;

        public void Read(Span<float> buffer)
        {
            int count = Math.Min(buffer.Length, samples.Length - _read);
            samples.AsSpan(_read, count).CopyTo(buffer);
            buffer[count..].Clear();
            _read += count;
        }
    }

    sealed class VoiceStream(IOneShot voice) : ISampleStream
    {
        public void Read(Span<float> buffer) => voice.Read(buffer);
    }

    readonly Dictionary<VehicleId, bool[]> _planted = [];
    readonly Dictionary<(int Size, int Hard, int Variant), float[]> _made = [];
    readonly OneShots _sounding = new(mod, Tail);
    int _world = -1, _count;

    internal void Update(ModFrame frame)
    {
        if (_world != frame.WorldNumber)
        {
            _sounding.Stop();
            _planted.Clear();
            _world = frame.WorldNumber;
        }

        foreach (var v in frame.Snapshot.Vehicles)
        {
            if (v.Legs.Length == 0 || v.Definition.Walker is not { } walker)
            {
                _planted.Remove(v.Id);
                continue;
            }

            bool known = _planted.TryGetValue(v.Id, out var last) && last!.Length == v.Legs.Length;
            if (!known) _planted[v.Id] = last = new bool[v.Legs.Length];
            for (int i = 0; i < v.Legs.Length; i++)
            {
                bool down = v.Legs[i].Planted;
                // A walker first seen is standing, not stepping; one down or wrecked makes no steps.
                if (known && down && !last![i] && !v.Destroyed && frame.Speed > 0) Step(v, walker, v.Legs[i].Foot);
                last![i] = down;
            }
        }

        _sounding.Update(frame.Seconds);
    }

    void Step(VehicleSnapshot v, WalkerDefinition walker, Vector3 at)
    {
        if (sounds.HeardDistanceSquared(at) > StepReach * StepReach) return;

        var d = v.Definition;
        float going = Math.Clamp(MathF.Abs(v.Speed) / MathF.Max(d.TopSpeed, 1), 0, 1);
        float size = Math.Clamp(1 + PerDecade * MathF.Log10(MathF.Max(d.Mass, 1) / CarMass), 0.7f, 1.9f);
        var key = ((int)MathF.Round(size * 10), (int)MathF.Round(going * (Hardnesses - 1)), _count++ % Variants);
        float seconds = StepSynth.Seconds;
        var guard = new GuardedStream<ISampleStream>(() =>
        {
            if (walker.StepVoice is { } voice) return new VoiceStream(voice(Rate));
            if (!_made.TryGetValue(key, out var samples))
                _made[key] = samples = new StepSynth(Rate, key.GetHashCode(), key.Item1 / 10f, key.Item2 / (float)(Hardnesses - 1)).Whole;
            return new Played(samples);
        }, $"the step sound of {d.Id}");
        _sounding.Play(sounds, guard, Rate, at, StepDb - SlowDb * (1 - going), StepReach, seconds);
    }
}
