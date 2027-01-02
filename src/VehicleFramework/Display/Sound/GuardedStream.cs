using Meitou.Game.Audio;
using Meitou.Modding;

namespace VehicleFramework.Audio;

/// <summary>
/// A mod's own voice as the game's audio reads it. A voice that throws, when made, read or set, or gives a sample that is no finite number, goes silent from then on instead of taking the
/// audio thread down; the failure is logged once, by <see cref="Report"/> from the host thread.
/// </summary>
sealed class GuardedStream<T> : ISampleStream where T : class, ISampleStream
{
    readonly string _what;
    Exception? _failure;
    bool _reported;

    /// <summary>
    /// The voice, null when it could not be made.
    /// </summary>
    public T? Voice { get; }

    public GuardedStream(Func<T> make, string what)
    {
        _what = what;
        try
        {
            Voice = make();
        }
        catch (Exception e)
        {
            _failure = e;
        }
    }

    public void Read(Span<float> buffer)
    {
        if (Voice is null || Volatile.Read(ref _failure) is not null)
        {
            buffer.Clear();
            return;
        }

        try
        {
            Voice.Read(buffer);
            // A sample that is not a number spoils the whole mix it goes into, every other sound's too.
            foreach (float sample in buffer)
                if (!float.IsFinite(sample)) throw new ArithmeticException($"the voice gave {sample}");
        }
        catch (Exception e)
        {
            Volatile.Write(ref _failure, e);
            buffer.Clear();
        }
    }

    /// <summary>
    /// How long a one-shot voice says it lasts (seconds), else <paramref name="builtIn"/>: the synthesizer's own length.
    /// </summary>
    public float Seconds(float builtIn)
    {
        if (Voice is not IOneShot shot || Volatile.Read(ref _failure) is not null) return builtIn;

        try
        {
            float seconds = shot.Seconds;
            return float.IsFinite(seconds) && seconds > 0 ? seconds : builtIn;
        }
        catch (Exception e)
        {
            Volatile.Write(ref _failure, e);
            return builtIn;
        }
    }

    /// <summary>
    /// What the host tells the voice (its speed and load), guarded as the reading is.
    /// </summary>
    public void Set(Action<T> apply)
    {
        if (Voice is null || Volatile.Read(ref _failure) is not null) return;

        try
        {
            apply(Voice);
        }
        catch (Exception e)
        {
            Volatile.Write(ref _failure, e);
        }
    }

    /// <summary>
    /// Logs the failure, once. Call from the host thread.
    /// </summary>
    public void Report(ModContext mod)
    {
        if (_reported || Volatile.Read(ref _failure) is not { } e) return;

        _reported = true;
        mod.LogError($"{_what} failed and is silent from now on: {e.GetType().Name}: {e.Message}");
    }
}
