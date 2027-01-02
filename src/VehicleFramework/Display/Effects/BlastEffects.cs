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
/// by the vehicle (mod/vehicle_blast.pu); and when a shell bursts (<see cref="VehicleSnapshots"/>' <c>Bursts</c>), the same at its point, sized
/// by its definition (<see cref="ShellDefinition.FireSize"/>, <see cref="ShellDefinition.SoundSize"/>). Display only, by the frame.
/// </summary>
sealed class BlastEffects(ModContext mod, SoundGroup explosions, SoundGroup others, IReadOnlyList<Func<BlastEffect, bool>> handlers)
{
    /// <summary>
    /// How far over the water's level a blast's water is read (units).
    /// </summary>
    const float WaterReach = 200;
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
    /// The fireball, the smoke and the sparks, and how long each is kept, which is as long as its particles live: its emitter stops by
    /// itself after one burst (the game's own kenshi_explosion1 showed as a small glow only).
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
    /// The last break and blast seen of each vehicle (their ticks).
    /// </summary>
    readonly Dictionary<VehicleId, (long Broke, long Blast)> _seen = [];
    /// <summary>
    /// The shells' bursts already shown, by the shell's number.
    /// </summary>
    readonly HashSet<int> _burst = [];
    readonly OneShots _sounding = new(mod, Tail);
    /// <summary>
    /// The world they were seen in (<see cref="ModFrame.WorldNumber"/>); another one stops the sounds.
    /// </summary>
    int _world = -1;
    readonly BlastDebris _debris = new(mod);
    readonly HashSet<Func<BlastEffect, bool>> _failed = new(ReferenceEqualityComparer.Instance);

    internal void Update(ModFrame frame)
    {
        if (_world != frame.WorldNumber)
        {
            _sounding.Stop();
            _seen.Clear();
            _burst.Clear();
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
                Play(others, v.Definition.BreakVoice, () => new BreakSynth(Rate, Seed(v, v.BrokeTick)), BreakSynth.Seconds, v.Position, BreakDb, BreakReach,
                    $"the break sound of {v.Definition.Id}");
        }

        Bursts(frame.Snapshot.Bursts);
        _sounding.Update(frame.Seconds);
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

        // By the body's width: a car's fireball swallows it, a big hull's is a part of it (it has several).
        float size = Math.Clamp(MathF.Min(d.Size.X, d.Size.Z) / UnitsPerFireSize, SmallestFire, BiggestFire);
        var point = v.BlastPoint;
        var effect = new BlastEffect(point, size, seed, blast, First: v.BlastTick == v.WreckedTick, Vehicle: v) { Surface = SurfaceAt(point) };
        Explode(effect, sound, db, $"the explosion sound of {d.Id}");
    }

    /// <summary>
    /// The shells' bursts not shown yet: each an explosion at its point.
    /// </summary>
    void Bursts(IReadOnlyList<BurstView> bursts)
    {
        _burst.RemoveWhere(id => !bursts.Any(b => b.Id == id));
        foreach (var b in bursts)
        {
            if (!_burst.Add(b.Id)) continue;

            var shell = b.Definition;
            int seed = unchecked(b.Id * 7919 + (int)b.Tick);
            // A burst on the water is on the water as drawn now (the simulation read it a frame or two before, or flat).
            float surface = SurfaceAt(b.Point);
            var point = b.Water ? b.Point with { Y = surface } : b.Point;
            var effect = new BlastEffect(point, shell.FireSize, seed, shell.Blast, First: true, Shell: shell) { Surface = surface };
            Explode(effect, shell.SoundSize, shell.Blast.VolumeDb, $"the burst sound of {shell.Id}");
        }
    }

    /// <summary>
    /// An explosion at <paramref name="effect"/>'s point: its sound (the blast's voice, else the synthesizer at <paramref name="sound"/>'s size),
    /// any registered display hooks (<see cref="VehicleFrameworkMod.AddBlastEffect"/>), and — unless a hook replaced them — its stock fireball,
    /// smoke and sparks above the water.
    /// </summary>
    void Explode(BlastEffect effect, float sound, float db, string what)
    {
        Play(explosions, effect.Blast.Voice, () => new ExplosionSynth(Rate, effect.Seed, sound), ExplosionSynth.Seconds, effect.Point, db, effect.Blast.HeardTo, what);

        if (Notify(handlers, _failed, effect, mod.LogError)) return;

        // A blast under the water is heard only.
        if (effect.Underwater || !(effect.Size > 0)) return;

        mod.PlayEffect(FireSystem, EffectAnchor.At(effect.Point).Sized(effect.Size), FireSeconds);
        mod.PlayEffect(SmokeSystem, EffectAnchor.At(effect.Point).Sized(effect.Size).Lit(), SmokeSeconds);
        mod.PlayEffect(SparkSystem, EffectAnchor.At(effect.Point).Sized(effect.Size), SparkSeconds);
    }

    /// <summary>
    /// Calls each registered blast effect hook in order; returns <c>true</c> if any hook handled and replaced the stock particles.
    /// A hook that throws is logged through <paramref name="log"/> and called no more; the other hooks and the frame go on.
    /// </summary>
    internal static bool Notify(IReadOnlyList<Func<BlastEffect, bool>> handlers, HashSet<Func<BlastEffect, bool>> failed, BlastEffect effect,
        Action<string> log)
    {
        bool replaced = false;
        for (int i = 0; i < handlers.Count; i++)
        {
            var handler = handlers[i];
            if (failed.Contains(handler)) continue;
            try
            {
                if (handler(effect)) replaced = true;
            }
            catch (Exception e)
            {
                failed.Add(handler);
                log($"a blast effect hook failed and is off from now on: {e.GetType().Name}: {e.Message}");
            }
        }

        return replaced;
    }

    /// <summary>
    /// A sound of <paramref name="sounds"/> played at <paramref name="at"/>: the mod's <paramref name="voice"/> when it has one, else the synthesizer <paramref name="synth"/> makes.
    /// It is kept for as long as it lasts: a mod's voice by what it says, the synthesizer's <paramref name="seconds"/>.
    /// </summary>
    void Play(SoundGroup sounds, Func<int, IOneShot>? voice, Func<OneShot> synth, float seconds, Vector3 at, float volumeDb, float reach, string what)
    {
        if (sounds.HeardDistanceSquared(at) > reach * reach) return;

        var guard = new GuardedStream<ISampleStream>(() => voice is not null ? voice(Rate) : new SynthStream(synth()), what);
        _sounding.Play(sounds, guard, Rate, at, volumeDb, reach, seconds);
    }

    /// <summary>
    /// The drawn water's height over <paramref name="point"/> (the level for a point far over it).
    /// </summary>
    float SurfaceAt(Vector3 point) => point.Y < WorldWater.Height + WaterReach ? mod.WaterSurface(point) : WorldWater.Height;

    /// <summary>
    /// The seed of <paramref name="v"/>'s sound at <paramref name="tick"/>: each one its own.
    /// </summary>
    static int Seed(VehicleSnapshot v, long tick) => unchecked(v.Id.Value * 7919 + (int)tick);
}
