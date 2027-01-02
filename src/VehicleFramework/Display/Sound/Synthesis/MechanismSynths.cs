using static VehicleFramework.Audio.SoundParts;

namespace VehicleFramework.Audio;

/// <summary>
/// A round loaded (Meitou's, by the numbers; <see cref="Vehicles.MechanismSoundDefinition"/>): a short slide of metal on metal, then the
/// thud of it coming home and the click of its latch. <paramref name="size"/> makes it deeper and slower. Uses nothing of the game
/// (tools/EngineSound renders it).
/// </summary>
sealed class LoadSynth : OneShot
{
    const float Smallest = 0.4f, Biggest = 3;

    /// <summary>
    /// The seconds one of <paramref name="size"/> lasts.
    /// </summary>
    public static float Lasts(float size) => 0.3f + 0.25f * Math.Clamp(size, Smallest, Biggest);

    public LoadSynth(int rate, int seed, float size = 1)
    {
        var rng = new Random(seed);
        size = Math.Clamp(size, Smallest, Biggest);
        float seconds = Lasts(size), pitch = (0.93f + 0.14f * (float)rng.NextDouble()) / MathF.Sqrt(size), home = 0.22f * size;
        int length = (int)(seconds * rate);

        var slide = new float[length];
        var thud = new float[length];
        var click = new float[length];
        for (int i = 0; i < length; i++)
        {
            float t = i / (float)rate, after = t - home, late = after - 0.05f * size;
            if (t < home) slide[i] = Noise(rng) * MathF.Min(1, t / 0.02f) * (0.5f + 0.5f * t / home);
            if (after >= 0) thud[i] = MathF.Sin(MathF.Tau * (70 + 60 * MathF.Exp(-after / 0.015f)) * pitch * after) * MathF.Exp(-after / (0.05f * size));
            if (late >= 0) click[i] = Noise(rng) * MathF.Exp(-late / 0.006f);
        }

        LowPass(slide, rate, _ => 1800 * pitch);
        HighPass(slide, rate, 500 * pitch);
        HighPass(click, rate, 2200 * pitch);

        Samples = new float[length];
        Add(Samples, Normalise(slide), 0.25f);
        Add(Samples, Normalise(thud), 0.9f);
        Add(Samples, Normalise(click), 0.4f);
        Normalise(Samples, 0.7f);
    }
}

/// <summary>
/// An electric motor driving a mechanism (Meitou's, by the numbers; <see cref="Vehicles.MechanismSoundDefinition.MotorHz"/>): a hum with its
/// gears' whine over it, running up as it starts and down as its host lets <see cref="Run"/> go. Uses nothing of the game.
/// </summary>
sealed class ServoSynth(int rate, float hz, int seed = 1)
{
    const float Follow = 0.08f, Level = 0.32f;

    double _phase;
    float _run, _rough;
    uint _noise = (uint)seed | 1;

    /// <summary>
    /// Whether it runs (1) or stands (0), set by the host.
    /// </summary>
    public float Run;

    public void Read(Span<float> buffer)
    {
        float follow = 1 / (Follow * rate), run = Math.Clamp(Run, 0, 1);
        for (int i = 0; i < buffer.Length; i++)
        {
            _run += (run - _run) * follow;
            _phase += hz * (0.6f + 0.4f * _run) / rate;
            if (_phase >= 1) _phase -= 1;

            float phase = (float)_phase * MathF.Tau;
            _noise ^= _noise << 13;
            _noise ^= _noise >> 17;
            _noise ^= _noise << 5;
            _rough += (_noise * (2f / uint.MaxValue) - 1 - _rough) * 0.05f;
            float hum = MathF.Sin(phase) + 0.5f * MathF.Sin(2 * phase) + 0.25f * MathF.Sin(3 * phase);
            float whine = 0.18f * MathF.Sin(phase * 7.03f) * (1 + _rough);
            buffer[i] = Level * _run * (hum * 0.55f + whine + 0.6f * _rough);
        }
    }
}
