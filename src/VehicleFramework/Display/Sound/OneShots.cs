using System.Numerics;
using Meitou.Game.Audio;
using Meitou.Modding;

namespace VehicleFramework.Audio;

/// <summary>
/// The sounds of one kind that play once where they started, each on a sound object of its own, which is let go of once the sound has lasted and
/// <paramref name="tail"/> (real seconds) after it. Whoever plays them steps them every frame (<see cref="Update"/>) and stops them when another
/// world is shown.
/// </summary>
sealed class OneShots(ModContext mod, float tail)
{
    readonly List<(ModStream Stream, double Left, GuardedStream<ISampleStream> Voice)> _sounding = [];

    /// <summary>
    /// Plays <paramref name="voice"/>; it lasts as long as it says, a synthesizer <paramref name="seconds"/>.
    /// </summary>
    internal void Play(SoundGroup sounds, GuardedStream<ISampleStream> voice, int rate, Vector3 at, float volumeDb, float reach, float seconds)
    {
        if (sounds.Play(voice, rate, at, volumeDb, reach) is { } stream) _sounding.Add((stream, voice.Seconds(seconds) + tail, voice));
    }

    /// <summary>
    /// Once a frame, <paramref name="seconds"/> (real) after the last: the sounds that are over are let go of, a voice's failure is logged.
    /// </summary>
    internal void Update(double seconds)
    {
        for (int k = _sounding.Count - 1; k >= 0; k--)
        {
            var (stream, left, voice) = _sounding[k];
            voice.Report(mod);
            if (stream.Alive && left > seconds)
            {
                _sounding[k] = (stream, left - seconds, voice);
                continue;
            }

            mod.Streams.Stop(stream, 0);
            _sounding.RemoveAt(k);
        }
    }

    internal void Stop()
    {
        foreach (var (stream, _, _) in _sounding) mod.Streams.Stop(stream, 0);
        _sounding.Clear();
    }
}

/// <summary>
/// A synthesizer of a sound that plays once as the game's audio reads it.
/// </summary>
sealed class SynthStream(OneShot synth) : ISampleStream
{
    public void Read(Span<float> buffer) => synth.Read(buffer);
}
