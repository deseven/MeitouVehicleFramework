namespace VehicleFramework.Tests.Audio;

/// <summary>
/// Reading and measuring sound for the audio tests.
/// </summary>
static class Sound
{
    public const int Rate = 48000;

    public static float[] Render(Action<Span<float>> read, float seconds, int block = Rate / 60)
    {
        var samples = new float[(int)(seconds * Rate)];
        for (int at = 0; at < samples.Length; at += block) read(samples.AsSpan(at, Math.Min(block, samples.Length - at)));
        return samples;
    }

    public static float Peak(ReadOnlySpan<float> samples)
    {
        float peak = 0;
        foreach (float s in samples) peak = MathF.Max(peak, MathF.Abs(s));
        return peak;
    }

    public static float Rms(ReadOnlySpan<float> samples)
    {
        double sum = 0;
        foreach (float s in samples) sum += s * s;
        return (float)Math.Sqrt(sum / Math.Max(1, samples.Length));
    }

    public static bool AllFinite(ReadOnlySpan<float> samples)
    {
        foreach (float s in samples)
            if (!float.IsFinite(s)) return false;

        return true;
    }

    /// <summary>
    /// The pitch of a clean tone, by its upward zero crossings.
    /// </summary>
    public static float ToneHz(ReadOnlySpan<float> samples)
    {
        int first = -1, last = -1, count = 0;
        for (int i = 1; i < samples.Length; i++)
        {
            if (samples[i - 1] >= 0 || samples[i] < 0) continue;

            if (first < 0) first = i;
            last = i;
            count++;
        }

        return count < 2 ? 0 : (count - 1) * Rate / (float)(last - first);
    }

    /// <summary>
    /// How much of the signal is at <paramref name="hz"/> (the magnitude of its Fourier component).
    /// </summary>
    public static double Power(ReadOnlySpan<float> samples, float hz)
    {
        double re = 0, im = 0, step = 2 * Math.PI * hz / Rate;
        for (int i = 0; i < samples.Length; i++)
        {
            re += samples[i] * Math.Cos(step * i);
            im += samples[i] * Math.Sin(step * i);
        }

        return Math.Sqrt(re * re + im * im) / samples.Length;
    }
}
