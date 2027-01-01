using static VehicleFramework.Audio.SoundMaths;

namespace VehicleFramework.Audio;

/// <summary>
/// What makes a <see cref="MotorVoice"/> one electric motor or another. The defaults are a light one's, which turns some 4,000 to 6,000 rpm flat out. The
/// levels are factors on what it has of each sound by itself (0: none of it).
/// </summary>
public sealed record MotorTone
{
    /// <summary>
    /// How big it is: 1 a light one, 1.6 a medium, 2.4 a heavy one. A bigger one is lower and duller.
    /// </summary>
    public float Size { get; init; } = 1;
    /// <summary>
    /// How many run together (1 to 4), each a little apart from the others.
    /// </summary>
    public int Motors { get; init; } = 1;
    /// <summary>
    /// The teeth of its pinion, which its gear whines by: that many times as high as the motor turns (at size 1; a bigger one's gear whines as much lower).
    /// </summary>
    public float Teeth { get; init; } = 13;
    /// <summary>
    /// The levels of the gear's whine and of the motor's own note over it.
    /// </summary>
    public float Whine { get; init; } = 1;
    public float Core { get; init; } = 1;
    /// <summary>
    /// The levels of the hum of a motor that pulls and hardly turns, of the rasp of its brushes and of the rush of its fan.
    /// </summary>
    public float Hum { get; init; } = 1;
    public float Brushes { get; init; } = 1;
    public float Fan { get; init; } = 1;
    /// <summary>
    /// How far apart several motors run (a share of their speed): so little that they swell slowly against each other and don't throb.
    /// </summary>
    public float Apart { get; init; } = 0.001f;
    /// <summary>
    /// The level of it all.
    /// </summary>
    public float Gain { get; init; } = 1;
}

/// <summary>
/// An electric motor on one gear (Meitou's, by the numbers; its make is a <see cref="MotorTone"/>). The gear whines by its teeth and the motor has a note
/// of its own over that, both as high as it turns. The casing gives out those about its own note best, so a whine that climbs changes instead of only going
/// up. Before it turns fast enough for that, a motor that pulls hums; the rasp of its brushes and the rush of its fan keep it from being nothing but
/// notes. Silent at rest without a load. Uses nothing of the game (tools/EngineSound renders it).
/// </summary>
/// <remarks>
/// Nothing in it beats as often as the shaft turns but a faint shake of the notes: a growl of the poles and a shaft that throbbed were heard as a combustion
/// engine running under the motor (user).
/// </remarks>
public sealed class MotorVoice : IEngineVoice
{
    /// <summary>
    /// The levels at full load: the whine at the casing's own note and its overtones and the motor's note in it, and the hum at rest (peaks).
    /// </summary>
    const float WhineLevel = 0.1f, SecondLevel = 0.35f, ThirdLevel = 0.15f, CoreLevel = 0.4f, HumLevel = 0.014f;
    /// <summary>
    /// The levels at full load of the brushes and at <see cref="Brisk"/> of the fan (rms), and the share of the whine and the brushes that is left without
    /// a load.
    /// </summary>
    const float BrushLevel = 0.008f, FanLevel = 0.01f, LightShare = 0.3f;
    /// <summary>
    /// The motor's note over the gear's (off any whole number, so the two never lock), and the turns of the motor for one of the big wheel.
    /// </summary>
    const float CoreOver = 1.87f, Gearing = 8;
    /// <summary>
    /// The casing's own note, the hum's, the brushes' and the fan's pitch, and above which it all falls off (Hz, at size 1).
    /// </summary>
    const float CasingHertz = 620, HumHertz = 120, BrushHertz = 2400, FanHertz = 520, DullHertz = 4000;
    /// <summary>
    /// The turns a second by which it whines in full, at which the hum has half gone, those of the fan's level, and the most it turns.
    /// </summary>
    const float Whines = 14, HumsTo = 14, Brisk = 70, Fastest = 400;
    /// <summary>
    /// How much the shaft's turn and the big wheel's shake the level of a note, and how far its place (a share of its wave).
    /// </summary>
    const float ShaftLevel = 0.04f, WheelLevel = 0.08f, ShaftPlace = 0.015f, WheelPlace = 0.03f;
    /// <summary>
    /// The level of every further motor against the first: two alike would swell and vanish as they drift past each other.
    /// </summary>
    const float Further = 0.4f;
    /// <summary>
    /// The seconds its speed and its load take to be heard (time constants).
    /// </summary>
    const float SpeedSeconds = 0.08f, LoadSeconds = 0.1f;

    /// <summary>
    /// One of the motors: where its shaft, its gear's teeth, its own note and the big wheel stand (turns), its share of the level, how far apart it
    /// runs, its way in a sample, its level and how that changes, and how the big wheel shakes it now.
    /// </summary>
    sealed class Motor(int looks, int seed)
    {
        public float Shaft, Gear, Core, Wheel, Share, Apart, Step, Level, LevelBy, Shaken;
        /// <summary>
        /// How its speed drifts and its level shakes.
        /// </summary>
        public Wander Drift = new(0.3f, looks, seed), Shake = new(7, looks, seed + 1);
    }

    readonly int _rate;
    readonly MotorTone _tone;
    readonly Motor[] _motors;
    /// <summary>
    /// How many times as high as the motor turns its gear whines, and the casing's note and the hum's (Hz).
    /// </summary>
    readonly float _teeth, _casing, _humHertz;
    /// <summary>
    /// What the host tells.
    /// </summary>
    float _rpm, _load;
    /// <summary>
    /// The speed asked for and how that changes a look (turns a second), the speed and the load as heard, and whether anything was yet.
    /// </summary>
    float _asked, _askedBy, _turns, _pull;
    bool _started;
    /// <summary>
    /// The levels now: the whine and its overtones, the motor's note, the hum, the brushes and the fan.
    /// </summary>
    float _first, _second, _third, _core, _humming, _rasp, _rush;
    /// <summary>
    /// The hum's place in its wave, and the low-pass over it all with the share it moves by.
    /// </summary>
    float _hum, _dull;
    readonly float _dullShare;
    NoiseFilter _brushes, _fan;
    WhiteNoise _white;

    /// <summary>
    /// A voice for <paramref name="rate"/> samples a second. The same <paramref name="seed"/> gives the same motor; without one each voice made is
    /// another.
    /// </summary>
    public MotorVoice(int rate, MotorTone? tone = null, int? seed = null)
    {
        _rate = rate;
        _tone = tone ?? new MotorTone();
        int own = seed ?? WhiteNoise.NewSeed(), count = Math.Clamp(_tone.Motors, 1, 4);
        float level = 1 / MathF.Sqrt(1 + Further * Further * (count - 1));
        _motors = [.. Enumerable.Range(0, count).Select(k => new Motor(rate / Look, own + 10 * k)
        {
            Share = k == 0 ? level : Further * level, Apart = k * _tone.Apart, Gear = 0.37f * k, Core = 0.61f * k,
        })];

        float size = MathF.Max(_tone.Size, 0.1f), low = 1 / MathF.Sqrt(size);
        (_teeth, _casing, _humHertz) = (_tone.Teeth / size, CasingHertz * MathF.Pow(size, -0.7f), HumHertz * low);
        _brushes.Tune(BrushHertz * low, 0.8f, rate);
        _fan.Tune(FanHertz * low, 0.6f, rate);
        _dullShare = LowPassShare(DullHertz * MathF.Pow(size, -1.1f), rate);
        _white = new WhiteNoise(own + 50);
    }

    public float Rpm { set => Volatile.Write(ref _rpm, value); }
    public float Load { set => Volatile.Write(ref _load, value); }

    public void Read(Span<float> buffer)
    {
        if (buffer.IsEmpty) return;

        float turns = Known(MathF.Abs(Volatile.Read(ref _rpm)) / 60, Fastest), load = Known(Volatile.Read(ref _load), 1);
        if (!_started) (_started, _asked, _turns) = (true, turns, turns);
        if (turns + load + _asked + _turns + _pull == 0)
        {
            _dull = 0;
            buffer.Clear();
            return;
        }

        _askedBy = (turns - _asked) * Look / buffer.Length;
        for (int at = 0; at < buffer.Length; at += Look)
        {
            Settle(load);
            foreach (ref float sample in buffer.Slice(at, Math.Min(Look, buffer.Length - at))) sample = Limit(Next() * _tone.Gain);
        }

        _asked = turns;
    }

    /// <summary>
    /// What changes slowly, every <see cref="Look"/> samples. The speed asked for goes evenly from one block's to the next, as steps would be heard.
    /// </summary>
    void Settle(float load)
    {
        float seconds = Look / (float)_rate;
        _asked += _askedBy;
        Follow(ref _turns, _asked, seconds / SpeedSeconds);
        Follow(ref _pull, load, seconds / LoadSeconds);

        float works = MathF.Min(1, _turns / Whines) * (LightShare + (1 - LightShare) * _pull), gear = _turns * _teeth, whine = WhineLevel * _tone.Whine * works;
        _first = whine * Casing(gear);
        _second = whine * SecondLevel * Casing(2 * gear);
        _third = whine * ThirdLevel * Casing(3 * gear);
        _core = whine * CoreLevel * _tone.Core * Casing(CoreOver * gear);
        _rasp = BrushLevel * _tone.Brushes * works;

        float slowed = _turns / HumsTo, blown = _turns / Brisk;
        _humming = HumLevel * _tone.Hum * _pull / (1 + slowed * slowed);
        _rush = FanLevel * _tone.Fan * MathF.Min(2, blown * MathF.Sqrt(blown));
        foreach (var m in _motors) Shake(m);
    }

    /// <summary>
    /// How much of a note of <paramref name="hertz"/> the casing gives out: most of one about its own, more of the lower ones than of the higher, and none
    /// near the end of what the samples can hold.
    /// </summary>
    float Casing(float hertz)
    {
        float up = hertz / _casing - _casing / MathF.Max(hertz, 1), off = up * (up < 0 ? 0.55f : 1.1f);
        return (0.25f + 0.75f / (1 + off * off)) * Math.Clamp(2 - hertz / (0.2f * _rate), 0, 1);
    }

    /// <summary>
    /// How fast <paramref name="m"/> runs and how loud it is until the next look.
    /// </summary>
    void Shake(Motor m)
    {
        m.Step = _turns * (1 + m.Apart * (1 + 0.8f * m.Drift.Next())) / _rate;
        m.Wheel = Turned(m.Wheel, m.Step * Look / Gearing);
        m.Shaken = Sine(m.Wheel);
        float level = m.Share * MathF.Max(0.2f, 1 + WheelLevel * m.Shaken + 0.1f * m.Shake.Next());
        m.LevelBy = (level - m.Level) / Look;
    }

    float Next()
    {
        float notes = 0, white = _white.Next();
        foreach (var m in _motors)
        {
            m.Shaft = Turned(m.Shaft, m.Step);
            m.Gear = Turned(m.Gear, m.Step * _teeth);
            m.Core = Turned(m.Core, m.Step * _teeth * CoreOver);
            m.Level += m.LevelBy;
            float shaft = Sine(m.Shaft), core = Sine(m.Core + ShaftPlace * shaft);
            float gear = Sine(m.Gear + ShaftPlace * shaft + WheelPlace * m.Shaken), twice = 1 - 2 * gear * gear, thrice = gear * (3 - 4 * gear * gear);
            float whine = _first * gear + _second * twice + _third * thrice;
            notes += m.Level * ((1 + ShaftLevel * shaft) * whine + (1 - ShaftLevel * shaft) * _core * core);
        }

        _hum = Turned(_hum, _humHertz / _rate);
        float made = notes + _humming * (Sine(_hum) + 0.3f * Sine(2 * _hum)) + _rasp * _brushes.Band(white) + _rush * _fan.Band(white);
        _dull += (made - _dull) * _dullShare;
        return _dull;
    }

    static float Turned(float at, float by) => (at += by) >= 1 ? at - MathF.Floor(at) : at;
}
