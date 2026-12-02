namespace VehicleFramework.Audio;

/// <summary>
/// A band-pass of noise around a centre that may move each sample (<see cref="EngineTurbo"/>; a state-variable filter).
/// </summary>
sealed class EngineBandPass(int rate, float damping)
{
    /// <summary>
    /// The filter's low and band states.
    /// </summary>
    float _low, _band;

    /// <summary>
    /// The next output for <paramref name="x"/> around <paramref name="hertz"/> (under a sixth of the rate, where the filter is stable).
    /// </summary>
    public float Filter(float x, float hertz)
    {
        float f = 2 * MathF.Sin(MathF.PI * hertz / rate);
        _low += f * _band;
        _band += f * (x - _low - damping * _band);
        return _band;
    }
}

/// <summary>
/// A turbocharger over an <see cref="EngineSynth"/> (README.md "Engine sound"; Meitou's, not of enginesound's model): a turbine whose speed
/// lags behind the engine's, heard as a whistle and a rush of air that rise in pitch and level with it, loudest at the top of the engine's
/// speed under load, and a hiss of let-off air when the throttle closes on a fast turbine.
/// </summary>
sealed class EngineTurbo(int rate)
{
    /// <summary>
    /// The seconds the turbine takes to follow the engine up and down (a time constant).
    /// </summary>
    const float SpoolUpSeconds = 0.6f, SpoolDownSeconds = 1.1f;
    /// <summary>
    /// How much of its speed the turbine keeps with the engine at speed but the throttle closed.
    /// </summary>
    const float CoastShare = 0.3f;
    /// <summary>
    /// The whistle's pitch with the turbine still and at full speed (Hz), and its level at full speed.
    /// </summary>
    const float WhistleLow = 1800, WhistleHigh = 7000, WhistleLevel = 0.04f;
    /// <summary>
    /// The air rush's level at full speed, and its centre as a share of the whistle's pitch.
    /// </summary>
    const float RushLevel = 0.115f, RushPitch = 0.5f;
    /// <summary>
    /// The let-off: how far the throttle must close within <see cref="LetOffWindow"/> seconds, on a turbine at least this fast, its hiss's
    /// centre (Hz), level and the seconds it fades in.
    /// </summary>
    const float LetOffDrop = 0.5f, LetOffWindow = 0.3f, LetOffSpool = 0.45f, LetOffHertz = 3200, LetOffLevel = 0.2f, LetOffSeconds = 0.12f;

    /// <summary>
    /// The filters of the air rush and of the let-off's hiss.
    /// </summary>
    readonly EngineBandPass _rush = new(rate, 0.5f), _hiss = new(rate, 0.7f);
    /// <summary>
    /// The noise source.
    /// </summary>
    readonly Random _random = new(0x7B0);
    /// <summary>
    /// The turbine's speed (0..1) and the speed it heads for, the whistle's phase, and the let-off's level now.
    /// </summary>
    float _spool, _target, _phase, _letOff;
    /// <summary>
    /// The load lately (falling over <see cref="LetOffWindow"/>), and whether the throttle was opened since the last let-off.
    /// </summary>
    float _heldLoad;
    bool _armed;

    /// <summary>
    /// Before a block of <paramref name="samples"/>: the engine's speed as a share of its span and its load, as they are now.
    /// </summary>
    public void Begin(float rpmShare, float load, int samples)
    {
        _target = Math.Clamp(rpmShare, 0, 1) * (CoastShare + (1 - CoastShare) * load);
        _heldLoad = MathF.Max(load, _heldLoad - samples / (rate * LetOffWindow));
        if (load > LetOffDrop) _armed = true;
        if (_armed && _heldLoad - load > LetOffDrop && _spool > LetOffSpool)
        {
            _letOff = _spool;
            _armed = false;
        }
    }

    /// <summary>
    /// The next sample.
    /// </summary>
    public float Next()
    {
        _spool += (_target - _spool) / (rate * (_target > _spool ? SpoolUpSeconds : SpoolDownSeconds));
        float pitch = WhistleLow + (WhistleHigh - WhistleLow) * _spool;
        _phase = EngineCylinder.Frac(_phase + pitch / rate);
        float noise = (float)(_random.NextDouble() * 2 - 1);
        float level = _spool * _spool;
        float sound = level * (WhistleLevel * MathF.Sin(2 * MathF.PI * _phase) + RushLevel * _rush.Filter(noise, pitch * RushPitch));
        if (_letOff > 0.001f)
        {
            sound += _letOff * LetOffLevel * _hiss.Filter(noise, LetOffHertz);
            _letOff -= _letOff / (rate * LetOffSeconds);
        }

        return sound;
    }
}
