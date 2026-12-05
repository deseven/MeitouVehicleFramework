using static VehicleFramework.Audio.SoundParts;

namespace VehicleFramework.Audio;

/// <summary>
/// A vehicle blowing up (Meitou's, by ear): a sharp crack, a roar of noise that darkens as it fades, a boom falling to 38 Hz, a rumble
/// after them and two faint echoes. <paramref name="seed"/> makes each one its own (its pitch, the layers' levels and lengths, the echoes' times); <paramref name="size"/>
/// makes it lower and longer for a bigger vehicle (1: a car). Uses nothing of the game (tools/EngineSound renders it).
/// </summary>
sealed class ExplosionSynth : OneShot
{
    /// <summary>
    /// The sound's length in seconds.
    /// </summary>
    public const float Seconds = 4.5f;

    public ExplosionSynth(int rate, int seed, float size = 1)
    {
        var rng = new Random(seed);
        int length = (int)(Seconds * rate);
        float Vary(float around, float by) => around * (1 + by * (float)(rng.NextDouble() * 2 - 1));
        float pitch = Vary(1, 0.1f) / size, slow = MathF.Sqrt(size);
        // Each blast's own character: how sharp, how long it roars, how deep it thumps, how it rolls on and echoes.
        float crackLevel = Vary(0.65f, 0.45f), roarTime = Vary(0.32f, 0.3f), roarDark = Vary(0.11f, 0.35f), boomLevel = Vary(0.85f, 0.2f);
        float boomTime = Vary(0.45f, 0.3f), rumbleLevel = Vary(0.55f, 0.4f), rumbleTime = Vary(0.95f, 0.3f);
        float near = Vary(0.17f, 0.4f), far = Vary(0.41f, 0.3f), nearLevel = Vary(0.2f, 0.5f), farLevel = Vary(0.12f, 0.5f);

        var crack = new float[length];
        var roar = new float[length];
        var boom = new float[length];
        var rumble = new float[length];
        var swell = new float[length];
        double phase = 0;
        for (int i = 0; i < length; i++)
        {
            float t = i / (float)rate;
            crack[i] = Noise(rng) * MathF.Exp(-t / 0.012f);
            roar[i] = Noise(rng) * MathF.Exp(-t / (roarTime * slow));
            phase += 2 * Math.PI * (38 + 75 * MathF.Exp(-t / (0.07f * slow))) * pitch / rate;
            boom[i] = (float)Math.Sin(phase) * MathF.Min(1, t / 0.004f) * MathF.Exp(-t / (boomTime * slow));
            rumble[i] = Noise(rng);
            swell[i] = Noise(rng);
        }

        HighPass(crack, rate, 1200);
        LowPass(roar, rate, t => (140 + 5500 * MathF.Exp(-t / (roarDark * slow))) * pitch);
        for (int i = 0; i < length; i++) roar[i] = MathF.Tanh(roar[i] * 4);

        // The rumble rolls: its level wanders slowly on top of its fade.
        LowPass(rumble, rate, _ => 160 * pitch);
        LowPass(swell, rate, _ => 7);
        Normalise(swell);
        for (int i = 0; i < length; i++)
        {
            float t = i / (float)rate;
            rumble[i] *= (1 + 0.6f * swell[i]) * (1 - MathF.Exp(-t / 0.06f)) * MathF.Exp(-t / (rumbleTime * slow));
        }

        var mix = new float[length];
        Add(mix, Normalise(crack), crackLevel);
        Add(mix, Normalise(roar), 1);
        Add(mix, Normalise(boom), boomLevel);
        Add(mix, Normalise(rumble), rumbleLevel);

        // Two echoes off the land around, duller than the blast.
        var dull = (float[])mix.Clone();
        LowPass(dull, rate, _ => 900);
        foreach (var (delay, level) in new[] { (near, nearLevel), (far, farLevel) })
        {
            int shift = (int)(delay * rate);
            for (int i = length - 1; i >= shift; i--) mix[i] += dull[i - shift] * level;
        }

        for (int i = 0; i < length; i++) mix[i] = MathF.Tanh(mix[i] * 1.3f) * MathF.Min(1, (Seconds - i / (float)rate) / 0.3f);
        Samples = Normalise(mix, 0.9f);
    }
}
