namespace VehicleFramework.Audio;

/// <summary>
/// What the voices made of partials and noise (<see cref="SteamVoice"/>, <see cref="MotorVoice"/>, <see cref="ChargeHum"/>) share.
/// </summary>
static class SoundMaths
{
    /// <summary>
    /// The samples between two looks at what changes slowly.
    /// </summary>
    public const int Look = 16;
    /// <summary>
    /// A level nobody hears (-120 dB).
    /// </summary>
    public const float Inaudible = 1e-6f;

    /// <summary>
    /// The sine of an angle in turns (a parabola bent into shape: right to a thousandth, several times as fast as the exact one).
    /// </summary>
    public static float Sine(float turns)
    {
        float x = turns - MathF.Round(turns), y = 8 * x - 16 * x * MathF.Abs(x);
        return 0.775f * y + 0.225f * y * MathF.Abs(y);
    }

    /// <summary>
    /// The share of its way a one-pole filter goes in a step for a time constant of <paramref name="seconds"/>, at <paramref name="rate"/> steps a second.
    /// </summary>
    public static float Share(float seconds, float rate) => 1 - MathF.Exp(-1 / (MathF.Max(seconds, 1e-5f) * rate));

    /// <summary>
    /// The same for a low-pass at <paramref name="hertz"/>.
    /// </summary>
    public static float LowPassShare(float hertz, float rate) => Share(1 / (MathF.Tau * hertz), rate);

    /// <summary>
    /// Takes <paramref name="value"/> a share of the way to <paramref name="to"/>, and there at last: what only ever came closer to 0 would end among numbers
    /// so small that some processors take a hundred times as long over them.
    /// </summary>
    public static void Follow(ref float value, float to, float share)
    {
        value += (to - value) * MathF.Min(1, share);
        if (MathF.Abs(to - value) < Inaudible) value = to;
    }

    /// <summary>
    /// What the host told, as a number from 0 to <paramref name="most"/> (NaN: 0).
    /// </summary>
    public static float Known(float told, float most) => float.IsNaN(told) ? 0 : Math.Clamp(told, 0, most);

    /// <summary>
    /// A soft limit: nearly straight for what is quiet, never over 0.9.
    /// </summary>
    public static float Limit(float x)
    {
        const float Most = 0.9f;
        x = Math.Clamp(x / Most, -3, 3);
        return Most * x * (27 + x * x) / (27 + 9 * x * x);
    }
}

/// <summary>
/// White noise, -1 to 1, the same again for the same seed (xorshift).
/// </summary>
struct WhiteNoise(int seed)
{
    static int _seeds;

    /// <summary>
    /// Seeds next to each other start far apart, and none at 0, where the generator would stay.
    /// </summary>
    uint _state = unchecked((uint)seed * 2654435769u ^ 0x9E3779B9u) | 1;

    public float Next()
    {
        _state ^= _state << 13;
        _state ^= _state >> 17;
        _state ^= _state << 5;
        return _state * (2f / uint.MaxValue) - 1;
    }

    /// <summary>
    /// The next one from 0 to 1.
    /// </summary>
    public float Chance() => Next() / 2 + 0.5f;

    /// <summary>
    /// A seed for a voice that was given none, with a hundred to itself. Each gets another, so two of a kind beside each other are not heard as one twice
    /// as loud.
    /// </summary>
    public static int NewSeed() => 100 * Interlocked.Increment(ref _seeds);
}

/// <summary>
/// A filter of second order that may be moved while it sounds and stays steady at any pitch (a state-variable filter with trapezoidal
/// integrators). White noise comes out of it with an rms of 1 whatever its pitch, its width and the sample rate, so what is made of it is levelled
/// by its loudness.
/// </summary>
struct NoiseFilter
{
    /// <summary>
    /// The highest pitch as a share of the sample rate.
    /// </summary>
    const float Highest = 0.45f;

    float _a1, _a2, _a3, _gain, _first, _second;

    public NoiseFilter(float hertz, float narrow, int rate) => Tune(hertz, narrow, rate);

    /// <summary>
    /// Moves it to <paramref name="hertz"/>, as narrow as <paramref name="narrow"/> says (its Q: 0.5 broad, 10 and more rings as a note).
    /// </summary>
    public void Tune(float hertz, float narrow, int rate)
    {
        hertz = Math.Min(hertz, Highest * rate);
        float g = MathF.Tan(MathF.PI * hertz / rate);
        _a1 = 1 / (1 + g * (g + 1 / narrow));
        _a2 = g * _a1;
        _a3 = g * _a2;
        // The noise (a power of 1/3 over half the rate) that both curves let through.
        _gain = MathF.Sqrt(3 * rate / (MathF.PI * narrow * hertz));
    }

    /// <summary>
    /// The next sample of what lies round its pitch.
    /// </summary>
    public float Band(float x) => Step(x).Band * _gain;

    /// <summary>
    /// The next sample of what lies under its pitch.
    /// </summary>
    public float Low(float x) => Step(x).Low * _gain;

    (float Band, float Low) Step(float x)
    {
        float v = x - _second, band = _a1 * _first + _a2 * v, low = _second + _a2 * _first + _a3 * v;
        _first = 2 * band - _first;
        _second = 2 * low - _second;
        return (band, low);
    }
}

/// <summary>
/// A value that wanders about 0 with an rms of 1, no faster than <paramref name="hertz"/>, asked <paramref name="rate"/> times a second: what keeps
/// a steady sound from standing still.
/// </summary>
struct Wander(float hertz, int rate, int seed)
{
    NoiseFilter _slow = new(hertz, 0.6f, rate);
    WhiteNoise _noise = new(seed);

    public float Next() => _slow.Low(_noise.Next());

    /// <summary>
    /// The next one as a factor, 1 give or take <paramref name="by"/>. It never goes far under that: a dip would be heard as a gap.
    /// </summary>
    public float About(float by) => 1 + by * MathF.Max(-1.6f, Next());
}
