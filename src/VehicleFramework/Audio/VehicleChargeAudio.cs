using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Audio;

/// <summary>
/// The vehicles that charge heard (display only): one plugged in hums (<see cref="ChargeHum"/>) at its place while its batteries get something, as loud as
/// that is a share of what they ask for, the <see cref="MostHums"/> nearest within <see cref="Reach"/>.
/// </summary>
sealed class VehicleChargeAudio(ModContext mod, SoundGroup sounds)
{
    const int Rate = 48000, MostHums = 4;
    /// <summary>
    /// How far it is heard (units), how much farther than that it still runs, and the seconds of its fade out.
    /// </summary>
    const float Reach = 600, RadiusMargin = 1.1f, FadeSeconds = 0.4f;

    readonly Dictionary<VehicleId, (ModStream Stream, GuardedStream<ChargeHum> Hum)> _running = [];
    readonly List<(VehicleSnapshot Vehicle, float Distance)> _wanted = [];
    int _world = -1;

    /// <summary>
    /// How much of what its batteries ask for <paramref name="v"/> gets where it is plugged in (0 to 1; 0: it doesn't charge, or that isn't known yet).
    /// </summary>
    internal static float Level(VehicleSnapshot v) =>
        v.Charging is { Plugged: true, Got: > 0 and var got, Asked: > 0 and var asked } ? MathF.Min(1, got / asked) : 0;

    /// <summary>
    /// Once a frame: those that charge near enough start to hum, the others stop, and each follows its vehicle.
    /// </summary>
    internal void Update(ModFrame frame)
    {
        if (_world != frame.WorldNumber)
        {
            foreach (var r in _running.Values) sounds.Stop(r.Stream, 0);
            _running.Clear();
            _world = frame.WorldNumber;
        }

        _wanted.Clear();
        foreach (var v in frame.Snapshot.Vehicles)
        {
            if (!(Level(v) > 0)) continue;

            float d2 = sounds.HeardDistanceSquared(v.Position);
            if (d2 <= Reach * Reach * RadiusMargin * RadiusMargin) _wanted.Add((v, d2));
        }

        _wanted.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        if (_wanted.Count > MostHums) _wanted.RemoveRange(MostHums, _wanted.Count - MostHums);

        foreach (var id in _running.Keys.ToArray())
        {
            if (_running[id].Stream.Alive && _wanted.Exists(w => w.Vehicle.Id == id)) continue;

            sounds.Stop(_running[id].Stream, FadeSeconds);
            _running.Remove(id);
        }

        foreach (var (v, _) in _wanted)
        {
            if (!_running.TryGetValue(v.Id, out var r))
            {
                var hum = new GuardedStream<ChargeHum>(() => new ChargeHum(Rate), "the sound of charging");
                if (sounds.Play(hum, Rate, v.Position, 0, Reach) is not { } stream) continue;

                _running[v.Id] = r = (stream, hum);
            }

            sounds.Move(r.Stream, v.Position);
            r.Hum.Set(hum => hum.Level = Level(v));
            r.Hum.Report(mod);
        }
    }
}
