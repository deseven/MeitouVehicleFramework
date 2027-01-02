using static VehicleFramework.Audio.SoundParts;

namespace VehicleFramework.Audio;

/// <summary>
/// A rocket leaving its tube (Meitou's, by the numbers; <see cref="Vehicles.ShotKind.Rocket"/>): a pop as its motor lights, then a hiss of
/// noise that comes in fast and fades as it goes, its brightness falling as it leaves, over a low roar. <paramref name="seed"/> makes each one
/// a little its own; <paramref name="calibre"/> makes it deeper and longer for a bigger rocket (1: a light artillery rocket). Uses nothing of
/// the game (tools/EngineSound renders it).
/// </summary>
sealed class WhooshSynth : OneShot
{
    /// <summary>
    /// The longest one lasts (a calibre of <see cref="Biggest"/>); <see cref="Lasts"/> is one's own.
    /// </summary>
    public const float Seconds = 2;
    const float Smallest = 0.4f, Biggest = 3;

    /// <summary>
    /// The seconds a launch of <paramref name="calibre"/> lasts.
    /// </summary>
    public static float Lasts(float calibre) => MathF.Min(Seconds, 0.7f + 0.4f * Math.Clamp(calibre, Smallest, Biggest));

    public WhooshSynth(int rate, int seed, float calibre = 1)
    {
        var rng = new Random(seed);
        calibre = Math.Clamp(calibre, Smallest, Biggest);
        float seconds = Lasts(calibre), pitch = (0.92f + 0.16f * (float)rng.NextDouble()) / MathF.Sqrt(calibre);
        int length = (int)(seconds * rate);

        var pop = new float[length];
        var hiss = new float[length];
        var roar = new float[length];
        for (int i = 0; i < length; i++)
        {
            float t = i / (float)rate, fade = MathF.Min(1, (seconds - t) / 0.15f);
            pop[i] = Noise(rng) * MathF.Exp(-t / 0.008f);
            hiss[i] = Noise(rng) * (1 - MathF.Exp(-t / 0.03f)) * MathF.Exp(-t / (0.35f * calibre)) * fade;
            roar[i] = Noise(rng) * (1 - MathF.Exp(-t / 0.02f)) * MathF.Exp(-t / (0.5f * calibre)) * fade;
        }

        HighPass(pop, rate, 900 * pitch);
        // The hiss darkens as the rocket leaves.
        LowPass(hiss, rate, t => (900 + 5200 * MathF.Exp(-t / 0.25f)) * pitch);
        HighPass(hiss, rate, 300 * pitch);
        LowPass(roar, rate, _ => 220 * pitch);

        Samples = new float[length];
        Add(Samples, Normalise(pop), 0.5f);
        Add(Samples, Normalise(hiss), 0.9f);
        Add(Samples, Normalise(roar), 0.6f);
        Normalise(Samples, 0.8f);
    }
}
