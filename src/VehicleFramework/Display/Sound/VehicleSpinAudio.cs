using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Audio;

/// <summary>
/// The spinning weapons heard (display only): one whose definition has a <see cref="SpinSoundDefinition"/> runs a <see cref="SpinGunSynth"/>
/// (or the mod's voice) on a sound object of its own at its muzzle while it spins or fires (<see cref="StationView.Looks"/>), the
/// <see cref="MostHeard"/> nearest within their reach, and stops with a short fade once it stands. One stream instead of a sound a shot: a
/// rotary gun's twenty shots a second would flood the mixer.
/// </summary>
sealed class VehicleSpinAudio(ModContext mod, SoundGroup sounds)
{
    const int Rate = 48000, MostHeard = 6;
    /// <summary>
    /// The spin from which it is heard, how much farther than its reach it still runs, and the seconds of its fade out.
    /// </summary>
    const float Heard = 0.01f, RadiusMargin = 1.1f, FadeSeconds = 0.3f;

    sealed class SynthVoice(SpinGunSynth synth) : ISpinVoice
    {
        public float Spin { set => synth.Spin = value; }
        public float Rate { set => synth.Rate = value; }
        public void Read(Span<float> buffer) => synth.Read(buffer);
    }

    readonly RunningSounds<(VehicleId, int, int), ISpinVoice> _running = new(mod, sounds, Rate, FadeSeconds);
    readonly List<(VehicleSnapshot Vehicle, int Station, int Weapon, Vector3 At, float Distance)> _wanted = [];
    int _world = -1;

    /// <summary>
    /// Once a frame: the spinning weapons near enough start, the others stop, and each follows its muzzle, its spin and its rate.
    /// </summary>
    internal void Update(ModFrame frame)
    {
        if (_world != frame.WorldNumber)
        {
            _running.Stop();
            _world = frame.WorldNumber;
        }

        Want(frame.Snapshot.Vehicles);
        _running.Keep(key => _wanted.Exists(w => (w.Vehicle.Id, w.Station, w.Weapon) == key));
        foreach (var (v, i, k, at, _) in _wanted) Sound(v, i, k, at);
    }

    /// <summary>
    /// The weapons that spin or fire within their reach, the nearest first.
    /// </summary>
    void Want(IReadOnlyList<VehicleSnapshot> vehicles)
    {
        _wanted.Clear();
        foreach (var v in vehicles)
        {
            var stations = v.Definition.Stations;
            if (v.Destroyed || v.Stations.Length != stations.Count) continue;

            for (int i = 0; i < stations.Count; i++)
                for (int k = 0; k < stations[i].Weapons.Count && k < v.Stations[i].Looks.Length; k++)
                {
                    var look = v.Stations[i].Looks[k];
                    if (stations[i].Weapons[k].Weapon.SpinSound is not { } sound || look.Spin <= Heard && !look.Firing) continue;

                    var at = WeaponEffects.MuzzleOf(v, stations[i], i, k);
                    float d2 = sounds.HeardDistanceSquared(at), radius = sound.Reach * RadiusMargin;
                    if (d2 <= radius * radius) _wanted.Add((v, i, k, at, d2 / (radius * radius)));
                }
        }

        _wanted.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        if (_wanted.Count > MostHeard) _wanted.RemoveRange(MostHeard, _wanted.Count - MostHeard);
    }

    void Sound(VehicleSnapshot v, int station, int weapon, Vector3 at)
    {
        var definition = v.Definition.Stations[station].Weapons[weapon].Weapon;
        var sound = definition.SpinSound!;
        int seed = unchecked(v.Id.Value * 7919 + station * 131 + weapon * 17);
        var look = v.Stations[station].Looks[weapon];
        _running.Follow((v.Id, station, weapon), at, sound.VolumeDb, sound.Reach,
            () => new GuardedStream<ISpinVoice>(() => sound.Voice is { } make ? make(Rate) : new SynthVoice(new SpinGunSynth(Rate, sound.MotorHz, sound.Calibre, seed)),
                $"the spin sound of {v.Definition.Stations[station].Id} on {v.Definition.Id}"),
            voice => (voice.Spin, voice.Rate) = (look.Spin, look.Rate));
    }
}
