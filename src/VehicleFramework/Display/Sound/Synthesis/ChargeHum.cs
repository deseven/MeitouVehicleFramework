using Meitou.Game.Audio;
using static VehicleFramework.Audio.SoundMaths;

namespace VehicleFramework.Audio;

/// <summary>
/// What a <see cref="ChargeHum"/> is made of: the pitch of its hum (Hz) and the levels (factors on what it has of each by itself).
/// </summary>
sealed record ChargeTone
{
    public float Hertz { get; init; } = 100;
    public float Hum { get; init; } = 1;
    public float Sizzle { get; init; } = 1;
    public float Gain { get; init; } = 1;
}

/// <summary>
/// A vehicle that charges (Meitou's, by the numbers): a transformer's hum, which gets edgier the more goes through it, and the faint sizzle of its
/// contacts at the top of each wave. It goes on for hours, so it is only just there (user). It comes and goes softly with its level. Uses nothing of the
/// game (tools/EngineSound renders it).
/// </summary>
sealed class ChargeHum : ISampleStream
{
    /// <summary>
    /// The levels at full charge: the hum (the peak of its lowest note) and the sizzle (rms).
    /// </summary>
    const float HumLevel = 0.01f, SizzleLevel = 0.0012f;
    /// <summary>
    /// The sizzle's pitch (Hz) and the seconds the hum takes to follow its level (a time constant).
    /// </summary>
    const float SizzleHertz = 5200, FollowSeconds = 0.25f;
    /// <summary>
    /// The level under which it is off.
    /// </summary>
    const float Silence = 1e-4f;

    readonly int _rate;
    readonly ChargeTone _tone;
    /// <summary>
    /// The level told, the one heard and its change a sample, and the hum's place in its wave.
    /// </summary>
    float _level, _heard, _by, _wave;
    /// <summary>
    /// How edgy the hum is and how much the contacts sizzle now.
    /// </summary>
    float _edge, _spit;
    NoiseFilter _sizzle;
    WhiteNoise _white;
    Wander _breath, _flicker;

    /// <summary>
    /// A hum for <paramref name="rate"/> samples a second; seeds as <see cref="MotorVoice"/>'s.
    /// </summary>
    public ChargeHum(int rate, ChargeTone? tone = null, int? seed = null)
    {
        (_rate, _tone) = (rate, tone ?? new ChargeTone());
        int own = seed ?? WhiteNoise.NewSeed();
        (_white, _breath, _flicker) = (new WhiteNoise(own), new Wander(0.5f, rate / Look, own + 1), new Wander(6, rate / Look, own + 2));
        _sizzle.Tune(SizzleHertz, 0.7f, rate);
    }

    /// <summary>
    /// How much goes into the battery now: 0 (nothing: silence) to 1 (all the charger has).
    /// </summary>
    public float Level { set => Volatile.Write(ref _level, value); }

    public void Read(Span<float> buffer)
    {
        float level = Known(Volatile.Read(ref _level), 1);
        if (level == 0 && _heard < Silence)
        {
            _heard = 0;
            buffer.Clear();
            return;
        }

        for (int at = 0; at < buffer.Length; at += Look)
        {
            Settle(level);
            foreach (ref float sample in buffer.Slice(at, Math.Min(Look, buffer.Length - at))) sample = Next() * _tone.Gain;
        }
    }

    void Settle(float level)
    {
        _by = (level - _heard) * Share(FollowSeconds, _rate);
        _edge = (0.35f + 0.65f * _heard) * _breath.About(0.15f);
        _spit = SizzleLevel * _tone.Sizzle * MathF.Max(0, 0.7f + 0.5f * _flicker.Next());
    }

    float Next()
    {
        _heard += _by;
        _wave += _tone.Hertz / _rate;
        _wave -= MathF.Floor(_wave);
        float hum = Sine(_wave) + _edge * (0.5f * Sine(2 * _wave + 0.16f) + 0.2f * Sine(3 * _wave + 0.32f) + 0.1f * Sine(4 * _wave));
        float top = MathF.Max(0, Sine(_wave));
        return _heard * (HumLevel * _tone.Hum * hum + _spit * (0.3f + 2 * top * top * top) * _sizzle.Band(_white.Next()));
    }
}
