using System.Numerics;
using Meitou.Game.Audio;
using Meitou.Modding;

namespace VehicleFramework.Audio;

/// <summary>
/// The mod's streams (<see cref="ModContext.Streams"/>) for the sounds the player sets the volume of together: played at that volume
/// (<paramref name="percent"/>, asked all the time, on the audio thread too), so that a change reaches the ones already playing. At 0 it hears
/// nothing at any distance (<see cref="HeardDistanceSquared"/>): no sound is made for nobody, and one that runs on is stopped by its owner.
/// </summary>
sealed class SoundGroup(ModContext mod, Func<int> percent)
{
    float Level() => percent() / 100f;

    internal ModStream? Play(ISampleStream stream, int rate, Vector3 at, float volumeDb, float reach) =>
        mod.Streams.Play(new LevelledStream(stream, Level), rate, at, volumeDb, reach);

    internal void Move(ModStream stream, Vector3 at) => mod.Streams.Move(stream, at);

    internal void Stop(ModStream stream, float seconds) => mod.Streams.Stop(stream, seconds);

    internal float HeardDistanceSquared(Vector3 at) => percent() > 0 ? mod.Streams.HeardDistanceSquared(at) : float.PositiveInfinity;
}

/// <summary>
/// A stream at a level that may change while it plays (1: as it is). A new level is reached over one buffer: a jump would click.
/// </summary>
sealed class LevelledStream(ISampleStream stream, Func<float> level) : ISampleStream
{
    float _level = level();

    public void Read(Span<float> buffer)
    {
        stream.Read(buffer);
        float from = _level, to = level();
        _level = to;
        if (from == 1 && to == 1) return;

        float step = (to - from) / buffer.Length;
        for (int i = 0; i < buffer.Length; i++) buffer[i] *= from + step * (i + 1);
    }
}
