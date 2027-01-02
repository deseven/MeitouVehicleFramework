using static VehicleFramework.Audio.SoundParts;

namespace VehicleFramework.Audio;

/// <summary>
/// A gun's shot: a sharp crack of noise, the muzzle's thump (a low note falling fast) and the report rolling away after it.
/// <paramref name="seed"/> makes each one a little its own; <paramref name="calibre"/> is the gun's size as heard (1: a heavy machine
/// gun; less is lighter and sharper, more a cannon's deeper and longer shot). Uses nothing of the game (tools/EngineSound renders it).
/// </summary>
sealed class GunShotSynth : OneShot
{
    /// <summary>
    /// The longest a shot lasts (a calibre of <see cref="Biggest"/>); <see cref="Lasts"/> is one's own.
    /// </summary>
    public const float Seconds = 1.6f;
    const float Smallest = 0.4f, Biggest = 3;

    /// <summary>
    /// The seconds a shot of <paramref name="calibre"/> lasts.
    /// </summary>
    public static float Lasts(float calibre) => MathF.Min(Seconds, 0.45f + 0.4f * Math.Clamp(calibre, Smallest, Biggest));

    public GunShotSynth(int rate, int seed, float calibre = 1)
    {
        var rng = new Random(seed);
        calibre = Math.Clamp(calibre, Smallest, Biggest);
        float seconds = Lasts(calibre);
        int length = (int)(seconds * rate);
        float pitch = (0.94f + 0.12f * (float)rng.NextDouble()) / MathF.Sqrt(calibre), roll = 0.09f + 0.11f * calibre;

        var crack = new float[length];
        var thump = new float[length];
        var report = new float[length];
        double phase = 0;
        for (int i = 0; i < length; i++)
        {
            float t = i / (float)rate;
            phase += 2 * Math.PI * (70 + 190 * MathF.Exp(-t / 0.018f)) * pitch / rate;
            crack[i] = Noise(rng) * MathF.Exp(-t / (0.006f * calibre));
            thump[i] = (float)Math.Sin(phase) * MathF.Min(1, t / 0.001f) * MathF.Exp(-t / (0.05f * calibre));
            report[i] = Noise(rng) * (1 - MathF.Exp(-t / 0.004f)) * MathF.Exp(-t / roll) * MathF.Min(1, (seconds - t) / 0.1f);
        }

        HighPass(crack, rate, 1800 * pitch);
        // The report grows duller as it rolls away.
        LowPass(report, rate, t => (700 + 3800 * MathF.Exp(-t / 0.07f)) * pitch);

        Samples = new float[length];
        Add(Samples, Normalise(crack), 0.75f);
        Add(Samples, Normalise(thump), 0.9f);
        Add(Samples, Normalise(report), 0.6f);
        Normalise(Samples, 0.8f);
    }
}
