namespace VehicleFramework.Audio;

/// <summary>
/// What the one-shot sounds (<see cref="BreakSynth"/>, <see cref="ExplosionSynth"/>) are built of. Uses nothing of the game.
/// </summary>
static class SoundParts
{
    /// <summary>
    /// A random sample in -1..1.
    /// </summary>
    public static float Noise(Random rng) => (float)(rng.NextDouble() * 2 - 1);

    /// <summary>
    /// <paramref name="samples"/> low-passed in place by <paramref name="poles"/> one-pole filters whose cutoff at each sample is
    /// <paramref name="hz"/> of its time in seconds.
    /// </summary>
    public static void LowPass(float[] samples, int rate, Func<float, float> hz, int poles = 2)
    {
        Span<float> state = stackalloc float[poles];
        for (int i = 0; i < samples.Length; i++)
        {
            float a = 1 - MathF.Exp(-2 * MathF.PI * hz(i / (float)rate) / rate), x = samples[i];
            for (int p = 0; p < poles; p++) x = state[p] += a * (x - state[p]);
            samples[i] = x;
        }
    }

    /// <summary>
    /// <paramref name="samples"/> without what is under <paramref name="hz"/>, in place.
    /// </summary>
    public static void HighPass(float[] samples, int rate, float hz)
    {
        float a = 1 - MathF.Exp(-2 * MathF.PI * hz / rate), low = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            low += a * (samples[i] - low);
            samples[i] -= low;
        }
    }

    /// <summary>
    /// Scales <paramref name="samples"/> so that its loudest one is <paramref name="peak"/>.
    /// </summary>
    public static float[] Normalise(float[] samples, float peak = 1)
    {
        float max = 0;
        foreach (float s in samples) max = MathF.Max(max, MathF.Abs(s));
        if (max > 0)
            for (int i = 0; i < samples.Length; i++) samples[i] *= peak / max;

        return samples;
    }

    /// <summary>
    /// <paramref name="layer"/> added to <paramref name="mix"/> at <paramref name="level"/>.
    /// </summary>
    public static void Add(float[] mix, float[] layer, float level)
    {
        for (int i = 0; i < mix.Length; i++) mix[i] += layer[i] * level;
    }
}

/// <summary>
/// A sound made whole when it is created and then read out, silence after it.
/// </summary>
abstract class OneShot
{
    /// <summary>
    /// The whole sound.
    /// </summary>
    protected float[] Samples = [];
    /// <summary>
    /// The samples read so far.
    /// </summary>
    int _read;

    /// <summary>
    /// Fills <paramref name="buffer"/> with the next samples.
    /// </summary>
    public void Read(Span<float> buffer)
    {
        int count = Math.Min(buffer.Length, Samples.Length - _read);
        Samples.AsSpan(_read, count).CopyTo(buffer);
        buffer[count..].Clear();
        _read += count;
    }
}
