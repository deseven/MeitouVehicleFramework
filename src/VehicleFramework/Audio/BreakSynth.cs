using static VehicleFramework.Audio.SoundParts;

namespace VehicleFramework.Audio;

/// <summary>
/// A vehicle breaking down (Meitou's, by ear): one soft thud (a low note falling from 70 to 42 Hz with a dull knock of noise) and
/// pressure hissing away after it. Crunches, knocks, ringing metal and rows of small blasts were tried and dropped.
/// <paramref name="seed"/> makes each one its own; <paramref name="size"/> lowers the thud for a bigger vehicle (1: a car). Uses nothing
/// of the game (tools/EngineSound renders it).
/// </summary>
sealed class BreakSynth : OneShot
{
    /// <summary>
    /// The sound's length in seconds.
    /// </summary>
    public const float Seconds = 2.8f;
    /// <summary>
    /// The seconds from the thud to the hiss.
    /// </summary>
    const float Delay = 0.06f;

    public BreakSynth(int rate, int seed, float size = 1)
    {
        var rng = new Random(seed);
        int length = (int)(Seconds * rate);
        float pitch = (0.92f + 0.16f * (float)rng.NextDouble()) / size, fade = 0.5f + 0.3f * (float)rng.NextDouble();

        var thud = new float[length];
        var knock = new float[length];
        var hiss = new float[length];
        double phase = 0;
        for (int i = 0; i < length; i++)
        {
            float t = i / (float)rate, after = t - Delay;
            phase += 2 * Math.PI * (42 + 28 * MathF.Exp(-t / 0.05f)) * pitch / rate;
            thud[i] = (float)Math.Sin(phase) * MathF.Min(1, t / 0.003f) * MathF.Exp(-t / 0.17f);
            knock[i] = Noise(rng) * MathF.Min(1, t / 0.002f) * MathF.Exp(-t / 0.06f);
            if (after > 0) hiss[i] = Noise(rng) * (1 - MathF.Exp(-after / 0.03f)) * MathF.Exp(-after / fade) * MathF.Min(1, (Seconds - t) / 0.3f);
        }

        LowPass(knock, rate, _ => 520 * pitch);
        // The hiss grows duller as it weakens.
        HighPass(hiss, rate, 2200);
        LowPass(hiss, rate, t => 4000 + 7000 * MathF.Exp(-t / 0.8f), 1);

        Samples = new float[length];
        Add(Samples, Normalise(thud), 1);
        Add(Samples, Normalise(knock), 0.8f);
        Add(Samples, Normalise(hiss), 0.13f);
        Normalise(Samples, 0.7f);
    }
}
