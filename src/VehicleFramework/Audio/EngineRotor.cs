namespace VehicleFramework.Audio;

/// <summary>
/// A helicopter rotor's sound (README.md "Flight", sound; Meitou's, by the numbers): the blades' beat. Each blade passing gives a low
/// thump (a damped tone, lower and longer under more lift) and a slap of low-passed noise, over a steady rush of air that swells with
/// each pass; all of it grows with the rotor's speed, which also sets the beat. Uses nothing of the game (tools/EngineSound renders it).
/// </summary>
sealed class RotorSynth(int rate, int blades, float rpm)
{
    /// <summary>
    /// The overall level, the thump's tone at no and at full lift (Hz) and the shares of the thump, the slap and the rush.
    /// </summary>
    const float Level = 0.5f, ThumpLow = 46, ThumpHigh = 62, Thump = 0.9f, Slap = 0.5f, Rush = 0.12f;
    /// <summary>
    /// The seconds over which the speed and the lift heard follow the ones set.
    /// </summary>
    const float Follow = 0.15f;

    /// <summary>
    /// The rotor's speed (0 standing to 1 up to speed) and the share of its most lift it gives (0 to 1), set by the host.
    /// </summary>
    public float Speed, Lift;

    float _speed, _lift;
    /// <summary>
    /// Where in the beat it is (0 to 1), the seconds since the last blade passed, and the noise's state.
    /// </summary>
    double _beat, _since;
    float _slap, _rush, _rushSlow;
    uint _noise = 0x9E3779B9;

    /// <summary>
    /// Fills <paramref name="buffer"/> with the next samples.
    /// </summary>
    public void Read(Span<float> buffer)
    {
        float follow = 1 / (Follow * rate);
        for (int i = 0; i < buffer.Length; i++)
        {
            _speed += (Speed - _speed) * follow;
            _lift += (Lift - _lift) * follow;
            double beat = rpm / 60.0 * blades * _speed;
            _beat += beat / rate;
            _since += 1.0 / rate;
            if (_beat >= 1)
            {
                _beat -= 1;
                _since = 0;
            }

            float white = Noise();
            // The slap: noise under about 700 Hz; the rush: noise between about 250 Hz and 2.5 kHz.
            _slap += (white - _slap) * 0.09f;
            _rush += (white - _rush) * 0.3f;
            _rushSlow += (_rush - _rushSlow) * 0.03f;

            float pass = (float)Math.Exp(-_since * (26 - 8 * _lift));
            float sharp = pass * pass;
            float tone = MathF.Sin(MathF.Tau * float.Lerp(ThumpLow, ThumpHigh, _lift) * (float)_since);
            float sample = Thump * tone * pass + Slap * _slap * sharp * 3 + Rush * (_rush - _rushSlow) * (0.3f + 0.7f * pass) * 3;
            buffer[i] = Level * sample * _speed * _speed * (0.45f + 0.55f * _lift);
        }
    }

    /// <summary>
    /// White noise, -1 to 1 (xorshift: the same every run).
    /// </summary>
    float Noise()
    {
        _noise ^= _noise << 13;
        _noise ^= _noise >> 17;
        _noise ^= _noise << 5;
        return _noise * (2f / uint.MaxValue) - 1;
    }
}
