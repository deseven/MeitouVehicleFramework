namespace VehicleFramework.Audio;

/// <summary>
/// A vehicle's horn (README.md "Hitting characters", Dodging; Meitou's, by ear): one beep of <see cref="Seconds"/>, two buzzing notes,
/// <paramref name="pitch"/> and <paramref name="pitch"/> x <paramref name="interval"/> Hz, each of <paramref name="harmonics"/> harmonics
/// (those past the rate's limit left out), with a short fade at both ends; silence after it. Uses nothing of the game (tools/EngineSound
/// renders it).
/// </summary>
sealed class HornSynth(int rate, double pitch = 420, double interval = 1.25, int harmonics = 8)
{
    /// <summary>
    /// The beep's length in seconds.
    /// </summary>
    public const float Seconds = 1;
    /// <summary>
    /// The seconds of the fades and the beep's level.
    /// </summary>
    const float Fade = 0.02f, Level = 0.16f;

    /// <summary>
    /// The samples made so far.
    /// </summary>
    int _made;

    /// <summary>
    /// Fills <paramref name="buffer"/> with the next samples.
    /// </summary>
    public void Read(Span<float> buffer)
    {
        int length = (int)(Seconds * rate), fade = Math.Max(1, (int)(Fade * rate));
        for (int i = 0; i < buffer.Length; i++, _made++)
        {
            if (_made >= length)
            {
                buffer[i] = 0;
                continue;
            }

            double t = _made / (double)rate;
            float envelope = MathF.Min(1, MathF.Min(_made, length - 1 - _made) / (float)fade);
            buffer[i] = (Note(pitch, t) + Note(pitch * interval, t)) * Level * envelope;
        }
    }

    /// <summary>
    /// A note of <paramref name="hz"/> at <paramref name="t"/> seconds.
    /// </summary>
    float Note(double hz, double t)
    {
        double sum = 0;
        for (int k = 1; k <= harmonics && k * hz < rate * 0.45; k++) sum += Math.Sin(2 * Math.PI * k * hz * t) / k;

        return (float)sum;
    }
}
