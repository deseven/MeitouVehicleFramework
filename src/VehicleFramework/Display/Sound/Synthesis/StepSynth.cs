using static VehicleFramework.Audio.SoundParts;

namespace VehicleFramework.Audio;

/// <summary>
/// A walker's foot coming down: a low thud (falling from 62 to 34 Hz, lower for a bigger machine), the dull knock of its sole on
/// the ground and a short breath of its ram. <paramref name="hard"/> (0 to 1: how fast it goes) makes the knock sharper and
/// brighter; <paramref name="seed"/> makes each one its own; <paramref name="size"/> is 1 for a car's mass. Not tuned by ear yet.
/// Uses nothing of the game (tools/EngineSound renders it).
/// </summary>
sealed class StepSynth : OneShot
{
    public const float Seconds = 0.7f;

    public StepSynth(int rate, int seed, float size = 1, float hard = 0.5f)
    {
        var rng = new Random(seed);
        int length = (int)(Seconds * rate);
        float pitch = (0.9f + 0.2f * (float)rng.NextDouble()) / size;

        var thud = new float[length];
        var knock = new float[length];
        var ram = new float[length];
        double phase = 0;
        for (int i = 0; i < length; i++)
        {
            float t = i / (float)rate, after = t - 0.05f;
            phase += 2 * Math.PI * (34 + 28 * MathF.Exp(-t / 0.04f)) * pitch / rate;
            thud[i] = (float)Math.Sin(phase) * MathF.Min(1, t / 0.004f) * MathF.Exp(-t / 0.13f);
            knock[i] = Noise(rng) * MathF.Min(1, t / 0.002f) * MathF.Exp(-t / float.Lerp(0.07f, 0.035f, hard));
            if (after > 0) ram[i] = Noise(rng) * (1 - MathF.Exp(-after / 0.02f)) * MathF.Exp(-after / 0.12f) * MathF.Min(1, (Seconds - t) / 0.1f);
        }

        LowPass(knock, rate, _ => float.Lerp(380, 1100, hard) * pitch);
        HighPass(ram, rate, 1800);
        LowPass(ram, rate, _ => 5000, 1);

        Samples = new float[length];
        Add(Samples, Normalise(thud), 1);
        Add(Samples, Normalise(knock), float.Lerp(0.5f, 0.9f, hard));
        Add(Samples, Normalise(ram), 0.06f);
        Normalise(Samples, 0.7f);
    }

    /// <summary>
    /// The whole sound, to be played more than once.
    /// </summary>
    public float[] Whole => Samples;
}
