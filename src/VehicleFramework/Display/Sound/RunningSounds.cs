using System.Numerics;
using Meitou.Game.Audio;
using Meitou.Modding;

namespace VehicleFramework.Audio;

/// <summary>
/// The sounds of one kind that run on for as long as there is something to hear, each on a sound object of its own by what it is of: kept every frame
/// for those still wanted, faded out over <paramref name="fade"/> seconds for the rest. Whoever keeps them stops them when another world is shown.
/// </summary>
sealed class RunningSounds<TKey, TVoice>(ModContext mod, SoundGroup sounds, int rate, float fade) where TKey : notnull where TVoice : class, ISampleStream
{
    readonly Dictionary<TKey, (ModStream Stream, GuardedStream<TVoice> Voice)> _running = [];

    /// <summary>
    /// Fades out those no longer <paramref name="wanted"/>, and forgets those whose sound object is gone.
    /// </summary>
    internal void Keep(Func<TKey, bool> wanted)
    {
        foreach (var key in _running.Keys.ToArray())
        {
            if (_running[key].Stream.Alive && wanted(key)) continue;

            sounds.Stop(_running[key].Stream, fade);
            _running.Remove(key);
        }
    }

    /// <summary>
    /// The sound of <paramref name="key"/> at <paramref name="at"/> this frame: started with what <paramref name="make"/> gives when it doesn't run yet,
    /// moved there and told its state (<paramref name="set"/>).
    /// </summary>
    internal void Follow(TKey key, Vector3 at, float volumeDb, float reach, Func<GuardedStream<TVoice>> make, Action<TVoice> set)
    {
        if (!_running.TryGetValue(key, out var r))
        {
            var voice = make();
            if (sounds.Play(voice, rate, at, volumeDb, reach) is not { } stream) return;

            _running[key] = r = (stream, voice);
        }

        sounds.Move(r.Stream, at);
        r.Voice.Set(set);
        r.Voice.Report(mod);
    }

    internal void Stop()
    {
        foreach (var r in _running.Values) sounds.Stop(r.Stream, 0);
        _running.Clear();
    }
}
