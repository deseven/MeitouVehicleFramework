using static VehicleFramework.Audio.SoundMaths;

namespace VehicleFramework.Audio;

/// <summary>
/// The running gear of a <see cref="SteamVoice"/>: a light clank of the rods as the thrust turns round after each beat, one bearing of them worn and the
/// others hardly heard, and the rub of the slides. Nothing at rest; all that is left when the engine coasts.
/// </summary>
sealed class SteamRods
{
    /// <summary>
    /// The levels of the worn bearing's clank (its peak) and of the slides (rms, a turn a second and more), and the clank of the other bearings (a share).
    /// </summary>
    const float ClankLevel = 0.15f, RubLevel = 0.008f, OtherBearings = 0.3f;
    /// <summary>
    /// How long after a beat the rods knock (a share of the way to the next), and the slides' pitch (Hz) and width.
    /// </summary>
    const float KnocksAfter = 0.35f, RubHertz = 900, RubNarrow = 0.7f;

    readonly int _rate;
    readonly float _clankLevel, _rubLevel;
    /// <summary>
    /// Each bearing's clank and how hard it knocks.
    /// </summary>
    readonly (float[] Clank, float Hard)[] _bearings;
    /// <summary>
    /// The bearing that knocks next, and the samples until then (0: none).
    /// </summary>
    int _next, _wait;
    /// <summary>
    /// The clank sounding, what of it was heard, its level, the crank's speed and the rub's level.
    /// </summary>
    float[] _clank = [];
    int _at;
    float _knock, _turns, _rub;
    NoiseFilter _slides;
    WhiteNoise _white;

    public SteamRods(int rate, SteamTone tone, int beats, int seed)
    {
        _rate = rate;
        (_clankLevel, _rubLevel) = (ClankLevel * tone.Gear, RubLevel * tone.Gear);
        _white = new WhiteNoise(seed);
        float size = MathF.Max(tone.Size, 0.1f);
        _slides.Tune(RubHertz / MathF.Sqrt(size), RubNarrow, rate);
        _bearings = [.. Enumerable.Range(0, beats).Select(k => (Clank(size), k == 0 ? 1 : OtherBearings * (1 + 0.4f * _white.Next())))];
    }

    /// <summary>
    /// What a bearing sounds like when its rod knocks: iron struck, many notes that die at once. Each has its own and keeps it.
    /// </summary>
    float[] Clank(float size)
    {
        const int Notes = 10;
        const float Seconds = 0.06f, Lowest = 430, Step = 1.27f, Rings = 0.011f, RingsLess = 0.87f, Soft = 0.0005f;
        var clank = new float[(int)(Seconds * _rate)];
        float hertz = Lowest / MathF.Sqrt(size), rings = Rings * MathF.Pow(size, 0.35f);
        for (int n = 0; n < Notes; n++, hertz *= Step, rings *= RingsLess)
        {
            float strength = (0.55f + 0.45f * _white.Next()) / (1 + n * n / 25f), turn = MathF.Tau * hertz * (1 + 0.09f * _white.Next()) / _rate;
            float fades = MathF.Exp(-1 / (rings * (1 + 0.5f * _white.Next()) * _rate));
            for (int i = 0; i < clank.Length; i++, strength *= fades) clank[i] += strength * MathF.Sin(turn * i);
        }

        // It comes within half a millisecond, not at once: no click.
        for (int i = 0; i < clank.Length; i++) clank[i] *= 1 - MathF.Exp(-i / (Soft * _rate));
        return SoundParts.Normalise(clank);
    }

    /// <summary>
    /// The crank passed the place of <paramref name="beat"/>, the next one being <paramref name="spacing"/> samples off.
    /// </summary>
    public void Pass(int beat, float spacing) => (_next, _wait) = (beat, 1 + (int)(KnocksAfter * spacing));

    /// <summary>
    /// Every <see cref="Look"/> samples: its speed (turns a second), how far it is from one beat to the next, and how far it moves at all (0 to 1).
    /// </summary>
    public void Settle(float turns, float between, float moves)
    {
        _turns = turns;
        // The slides are fastest half way.
        _rub = _rubLevel * moves * MathF.Min(1.5f, 0.4f + 0.3f * turns) * (0.4f + 2.4f * between * (1 - between));
    }

    public float Next()
    {
        if (_wait > 0 && --_wait == 0)
        {
            (_clank, _at) = (_bearings[_next].Clank, 0);
            _knock = _clankLevel * _bearings[_next].Hard * MathF.Min(1, 0.2f + 0.4f * _turns) * (1 + 0.25f * _white.Next());
        }

        float rub = _rub * _slides.Band(_white.Next());
        return _at < _clank.Length ? rub + _knock * _clank[_at++] : rub;
    }
}
