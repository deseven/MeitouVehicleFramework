namespace VehicleFramework.Audio;

/// <summary>
/// A rotary gun's continuous sound (Meitou's, by the numbers; <see cref="Vehicles.SpinSoundDefinition"/>): its motor's whine, a growl at
/// rest rising to <paramref name="motorHz"/> at full spin with the barrels' whirr over it, and while it fires its shots as one buzz, each a
/// short crack and thump at the rate it fires, smaller and quicker for a smaller <paramref name="calibre"/>. The host sets its spin and its
/// rate; it follows them smoothly and winds down as the spin falls. <paramref name="seed"/> makes each gun's shots a little its own. Uses
/// nothing of the game (tools/EngineSound renders it).
/// </summary>
sealed class SpinGunSynth(int rate, float motorHz, float calibre, int seed = 1)
{
    /// <summary>
    /// The seconds over which the spin heard follows the one set; the motor's lowest share of its full pitch.
    /// </summary>
    const float Follow = 0.12f, Growl = 0.18f;
    /// <summary>
    /// The levels of the motor, the whirr and the shots, and the soft limit's drive and its ceiling.
    /// </summary>
    const float MotorLevel = 0.07f, WhirrLevel = 0.035f, ShotLevel = 0.75f, Drive = 1.4f, Peak = 0.85f;
    /// <summary>
    /// The calibre's bounds, as a gunshot's.
    /// </summary>
    const float Smallest = 0.3f, Biggest = 2;

    readonly float _calibre = Math.Clamp(calibre, Smallest, Biggest);
    float _spin, _whirr, _body;
    double _motor, _shot, _since = 1;
    float _pitch = 1;
    uint _noise = (uint)seed | 1;

    /// <summary>
    /// Its spin (0 to 1) and the shots a second it fires (0: none), set by the host.
    /// </summary>
    public float Spin, Rate;

    public void Read(Span<float> buffer)
    {
        float follow = 1 / (Follow * rate), spin = Math.Clamp(Spin, 0, 1), shots = float.IsFinite(Rate) ? Math.Max(0, Rate) : 0;
        for (int i = 0; i < buffer.Length; i++)
        {
            _spin += (spin - _spin) * follow;
            float sample = Motor() + Shots(shots);
            buffer[i] = Peak * MathF.Tanh(sample * Drive);
        }
    }

    /// <summary>
    /// The motor's whine and the barrels' whirr at the spin heard.
    /// </summary>
    float Motor()
    {
        float hz = motorHz * (Growl + (1 - Growl) * _spin);
        _motor += hz / rate;
        if (_motor >= 1) _motor -= 1;

        float phase = (float)_motor * MathF.Tau;
        float whine = MathF.Sin(phase) + 0.3f * MathF.Sin(2 * phase) + 0.08f * MathF.Sin(3 * phase);
        _whirr += (Noise() - _whirr) * 0.2f;
        // The whirr beats with the barrels passing: four a turn of the motor's note.
        float beat = 0.6f + 0.4f * MathF.Sin(phase * 4);
        return _spin * (MotorLevel * whine + WhirrLevel * _whirr * beat * 3);
    }

    /// <summary>
    /// The shots at <paramref name="perSecond"/>: each one a crack of noise and a falling thump, a little its own.
    /// </summary>
    float Shots(float perSecond)
    {
        _since += 1.0 / rate;
        if (perSecond > 0)
        {
            _shot += perSecond / rate;
            if (_shot >= 1)
            {
                _shot -= Math.Floor(_shot);
                _since = 0;
                _pitch = 0.9f + 0.2f * (Noise() * 0.5f + 0.5f);
            }
        }

        float t = (float)_since, white = Noise();
        if (t > 0.25f) return 0;

        _body += (white - _body) * 0.15f;
        float crack = white * MathF.Exp(-t / (0.0035f * _calibre));
        float thump = MathF.Sin(MathF.Tau * (110 + 160 * MathF.Exp(-t / 0.01f)) * _pitch / MathF.Sqrt(_calibre) * t) * MathF.Exp(-t / (0.018f * _calibre));
        float body = _body * MathF.Exp(-t / (0.03f * _calibre)) * 2;
        return ShotLevel * (0.5f * crack + 0.8f * thump + 0.5f * body);
    }

    float Noise()
    {
        _noise ^= _noise << 13;
        _noise ^= _noise >> 17;
        _noise ^= _noise << 5;
        return _noise * (2f / uint.MaxValue) - 1;
    }
}
