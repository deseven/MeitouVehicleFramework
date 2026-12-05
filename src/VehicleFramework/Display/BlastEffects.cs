using System.Numerics;
using Meitou.Data.World;
using Meitou.Game.Audio;
using Meitou.Modding;
using VehicleFramework.Audio;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A vehicle breaking and blowing up, as heard and seen: when its <see cref="VehicleSnapshot.BrokeTick"/> moves
/// on, a <see cref="BreakSynth"/> at it; when its <see cref="VehicleSnapshot.BlastTick"/> does, an <see cref="ExplosionSynth"/> at the
/// blast's point (lower and longer the heavier the vehicle, each one of its own character), a fireball there, and one burst of dark smoke and one of sparks, all sized
/// by the vehicle (mod/vehicle_blast.pu). Display only, by the frame.
/// </summary>
sealed class BlastEffects(ModContext mod)
{
    /// <summary>
    /// The sample rate the sounds are made at, and the real seconds a sound's object is kept after its end.
    /// </summary>
    const int Rate = 48000;
    const float Tail = 0.2f;
    /// <summary>
    /// The break's level (dB) and how far it is heard (units).
    /// </summary>
    const float BreakDb = 0, BreakReach = 2000;
    /// <summary>
    /// The fireball, the smoke and the sparks, and how long each is kept: its emitter stops by itself after one burst, and the
    /// effect's end takes its particles with it, so each is kept as long as its particles live (the game's own kenshi_explosion1
    /// showed as a small glow only).
    /// </summary>
    const string FireSystem = "vehicle_blast_fire", SmokeSystem = "vehicle_blast_smoke", SparkSystem = "vehicle_blast_sparks";
    const float FireSeconds = 1.2f, SmokeSeconds = 7, SparkSeconds = 2;
    /// <summary>
    /// The explosion's sound by the vehicle's mass: size 1 at <see cref="CarMass"/> (kg), <see cref="PerDecade"/> more for each ten
    /// times that, within <see cref="Smallest"/>..<see cref="Biggest"/>. The blasts after a vehicle's first are smaller by up to
    /// <see cref="LaterLess"/> and quieter by up to <see cref="LaterDb"/>.
    /// </summary>
    const float CarMass = 1500, PerDecade = 0.42f, Smallest = 0.7f, Biggest = 1.9f, LaterLess = 0.3f, LaterDb = 4;

    /// <summary>
    /// A synthesizer as the game's audio reads it.
    /// </summary>
    sealed class SynthStream(OneShot synth) : ISampleStream
    {
        public void Read(Span<float> buffer) => synth.Read(buffer);
    }

    /// <summary>
    /// The last break and blast seen of each vehicle (their ticks).
    /// </summary>
    readonly Dictionary<VehicleId, (long Broke, long Blast)> _seen = [];
    /// <summary>
    /// The sounds playing, and the real seconds each has left.
    /// </summary>
    readonly List<(ModStream Stream, double Left, GuardedStream<ISampleStream> Guard)> _sounding = [];
    /// <summary>
    /// The world they were seen in (<see cref="ModFrame.WorldNumber"/>); another one stops the sounds.
    /// </summary>
    int _world = -1;
    readonly BlastDebris _debris = new(mod);

    internal void Update(ModFrame frame)
    {
        if (_world != frame.WorldNumber)
        {
            foreach (var (stream, _, _) in _sounding) mod.Streams.Stop(stream, 0);
            _sounding.Clear();
            _seen.Clear();
            _debris.Clear();
            _world = frame.WorldNumber;
        }

        _debris.Update((float)(frame.Seconds * frame.Speed), frame.CameraTarget);

        foreach (var v in frame.Snapshot.Vehicles)
        {
            var last = _seen.GetValueOrDefault(v.Id, (-1, -1));
            _seen[v.Id] = (v.BrokeTick, v.BlastTick);
            if (v.BlastTick > last.Item2) Blast(v);
            else if (v.BrokeTick > last.Item1)
                Play(v.Definition.BreakVoice, () => new BreakSynth(Rate, Seed(v, v.BrokeTick)), BreakSynth.Seconds, v.Position, BreakDb, BreakReach,
                    $"the break sound of {v.Definition.Id}");
        }

        for (int k = _sounding.Count - 1; k >= 0; k--)
        {
            var (stream, left, guard) = _sounding[k];
            guard.Report(mod);
            if (stream.Alive && left > frame.Seconds)
            {
                _sounding[k] = (stream, left - frame.Seconds, guard);
                continue;
            }

            mod.Streams.Stop(stream, 0);
            _sounding.RemoveAt(k);
        }
    }

    /// <summary>
    /// The fireball's size: the body's narrower side over <see cref="UnitsPerFireSize"/>, within <see cref="SmallestFire"/>..<see cref="BiggestFire"/>.
    /// </summary>
    const float UnitsPerFireSize = 8, SmallestFire = 1, BiggestFire = 3.5f;

    void Blast(VehicleSnapshot v)
    {
        var d = v.Definition;
        if (d.Explosion is not { } blast) return;

        int seed = Seed(v, v.BlastTick);
        _debris.Throw(v, seed);
        float sound = Math.Clamp(1 + PerDecade * MathF.Log10(d.Mass / CarMass), Smallest, Biggest), db = blast.VolumeDb;
        if (v.BlastTick != v.WreckedTick)
        {
            float less = (float)new Random(seed).NextDouble();
            sound = MathF.Max(Smallest, sound * (1 - LaterLess * less));
            db -= LaterDb * less;
        }

        Play(blast.Voice, () => new ExplosionSynth(Rate, seed, sound), ExplosionSynth.Seconds, v.BlastPoint, db, blast.HeardTo,
            $"the explosion sound of {d.Id}");

        var at = v.BlastPoint;
        // A blast under the water is heard only.
        if (at.Y < WorldWater.Height) return;

        // By the body's width: a car's fireball swallows it, a big hull's is a part of it (it has several).
        float size = Math.Clamp(MathF.Min(d.Size.X, d.Size.Z) / UnitsPerFireSize, SmallestFire, BiggestFire);
        mod.PlayEffect(FireSystem, EffectAnchor.At(at).Sized(size), FireSeconds);
        mod.PlayEffect(SmokeSystem, EffectAnchor.At(at).Sized(size).Lit(), SmokeSeconds);
        mod.PlayEffect(SparkSystem, EffectAnchor.At(at).Sized(size), SparkSeconds);
    }

    /// <summary>
    /// A sound played at <paramref name="at"/>: the mod's <paramref name="voice"/> when it has one, else the synthesizer <paramref name="synth"/> makes.
    /// It is kept for as long as it lasts: a mod's voice by what it says, the synthesizer's <paramref name="seconds"/>.
    /// </summary>
    void Play(Func<int, IOneShot>? voice, Func<OneShot> synth, float seconds, Vector3 at, float volumeDb, float reach, string what)
    {
        if (mod.Streams.HeardDistanceSquared(at) > reach * reach) return;

        var guard = new GuardedStream<ISampleStream>(() => voice is not null ? voice(Rate) : new SynthStream(synth()), what);
        if (mod.Streams.Play(guard, Rate, at, volumeDb, reach) is { } stream) _sounding.Add((stream, guard.Seconds(seconds) + Tail, guard));
    }

    /// <summary>
    /// The seed of <paramref name="v"/>'s sound at <paramref name="tick"/>: each one its own.
    /// </summary>
    static int Seed(VehicleSnapshot v, long tick) => unchecked(v.Id.Value * 7919 + (int)tick);
}
