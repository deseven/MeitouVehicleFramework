using System.Numerics;
using Meitou.Game.Audio;
using Meitou.Modding;
using VehicleFramework.Audio;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The shots of the vehicles' weapons, as heard and seen: when a weapon's <see cref="StationView.Fired"/> tick moves on, its
/// <see cref="WeaponDefinition.Sound"/> (a gun's report or a rocket's whoosh; none for a weapon with a continuous
/// <see cref="WeaponDefinition.SpinSound"/>, <see cref="VehicleSpinAudio"/>) and its <see cref="WeaponDefinition.Flash"/> at its muzzle, at most
/// one every <see cref="WeaponDefinition.FlashGap"/>, the flash at the muzzle as drawn (<see cref="DrawnMuzzles"/>). One of the game's turrets is the
/// game's to sound. Display only, by the frame.
/// </summary>
sealed class WeaponEffects(ModContext mod, SoundGroup sounds, DrawnMuzzles muzzles)
{
    /// <summary>
    /// The sample rate the sounds are made at, and the real seconds a sound's object is kept after its end.
    /// </summary>
    const int Rate = 48000;
    const float Tail = 0.2f;

    /// <summary>
    /// The last shot seen of each weapon (its tick), by vehicle, station and weapon.
    /// </summary>
    readonly Dictionary<(VehicleId, int, int), long> _seen = [];
    /// <summary>
    /// The real seconds this has run, and when each weapon last flashed.
    /// </summary>
    double _clock;
    readonly Dictionary<(VehicleId, int, int), double> _flashed = [];
    readonly OneShots _sounding = new(mod, Tail);
    /// <summary>
    /// The world they were seen in (<see cref="ModFrame.WorldNumber"/>); another one stops the sounds.
    /// </summary>
    int _world = -1;

    internal void Update(ModFrame frame)
    {
        if (_world != frame.WorldNumber)
        {
            _sounding.Stop();
            _seen.Clear();
            _flashed.Clear();
            _world = frame.WorldNumber;
        }

        _clock += frame.Seconds;
        foreach (var v in frame.Snapshot.Vehicles) Shots(v);
        _sounding.Update(frame.Seconds);
    }

    void Shots(VehicleSnapshot v)
    {
        var stations = v.Definition.Stations;
        if (v.Stations.Length != stations.Count) return;

        for (int i = 0; i < stations.Count; i++)
        {
            var fired = v.Stations[i].Fired;
            if (stations[i].Building is not null || fired.Length != stations[i].Weapons.Count) continue;

            for (int k = 0; k < fired.Length; k++)
            {
                // A weapon first seen (a load, a vehicle come into view) has fired nothing new.
                bool known = _seen.TryGetValue((v.Id, i, k), out long last);
                _seen[(v.Id, i, k)] = fired[k];
                if (known && fired[k] > last) Shot(v, stations[i], i, k, fired[k]);
            }
        }
    }

    /// <summary>
    /// Where weapon <paramref name="which"/> of station <paramref name="index"/> (<paramref name="station"/>) of <paramref name="v"/> has its
    /// muzzle as the snapshot has it.
    /// </summary>
    internal static Vector3 MuzzleOf(VehicleSnapshot v, WeaponStation station, int index, int which)
    {
        var body = Matrix4x4.CreateFromQuaternion(v.Rotation) * Matrix4x4.CreateTranslation(v.Position);
        var frame = WeaponAiming.Weapon(station, which, v.Stations[index].Angles, WeaponAiming.Station(station.Definition) * body);
        return Vector3.Transform(station.Weapons[which].Weapon.Muzzle, frame);
    }

    void Shot(VehicleSnapshot v, WeaponStation station, int index, int which, long tick)
    {
        var weapon = station.Weapons[which].Weapon;
        var at = MuzzleOf(v, station, index, which);

        Flash(v.Id, index, which, weapon, muzzles.Of(v.Id, index, which) ?? at);
        if (weapon.SpinSound is not null || weapon.Sound is not { } sound || sounds.HeardDistanceSquared(at) > sound.Reach * sound.Reach) return;

        int seed = unchecked(v.Id.Value * 7919 + index * 131 + which * 17 + (int)tick);
        bool rocket = sound.Kind == ShotKind.Rocket;
        var guard = new GuardedStream<ISampleStream>(() => sound.Voice is { } voice ? voice(Rate) : new SynthStream(Synth(sound, seed, rocket)),
            $"the shot sound of {station.Id} on {v.Definition.Id}");
        float seconds = rocket ? WhooshSynth.Lasts(sound.Calibre) : GunShotSynth.Lasts(sound.Calibre);
        _sounding.Play(sounds, guard, Rate, at, sound.VolumeDb, sound.Reach, seconds);
    }

    static OneShot Synth(ShotSoundDefinition sound, int seed, bool rocket) =>
        rocket ? new WhooshSynth(Rate, seed, sound.Calibre) : new GunShotSynth(Rate, seed, sound.Calibre);

    /// <summary>
    /// The weapon's flash at <paramref name="at"/>, unless it flashed within its <see cref="WeaponDefinition.FlashGap"/>.
    /// </summary>
    void Flash(VehicleId vehicle, int index, int which, WeaponDefinition weapon, Vector3 at)
    {
        if (weapon.Flash is not { } flash) return;
        if (weapon.FlashGap > 0 && _flashed.TryGetValue((vehicle, index, which), out double last) && _clock - last < weapon.FlashGap) return;

        _flashed[(vehicle, index, which)] = _clock;
        mod.PlayEffect(flash, EffectAnchor.At(at), weapon.FlashSeconds);
    }
}
