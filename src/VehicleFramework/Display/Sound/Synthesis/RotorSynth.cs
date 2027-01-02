namespace VehicleFramework.Audio;

/// <summary>
/// What a rotor's beat is made of: the defaults are a light machine's soft beat; a heavy two-blader's
/// whop is a lower thump that kicks (<see cref="Punch"/>), a brighter, louder slap and some <see cref="Drive"/>. The
/// defaults are settled by ear: every try at a heavier, punchier one was rejected.
/// </summary>
public sealed record RotorTone
{
    /// <summary>
    /// The thump's tone at no and at full lift (Hz).
    /// </summary>
    public float ThumpLow { get; init; } = 46;
    public float ThumpHigh { get; init; } = 62;
    /// <summary>
    /// The shares of the thump, the slap (the blade's crack of noise) and the rush of air.
    /// </summary>
    public float Thump { get; init; } = 0.9f;
    public float Slap { get; init; } = 0.5f;
    public float Rush { get; init; } = 0.12f;
    /// <summary>
    /// Up to where the slap's noise reaches (Hz): higher is a sharper crack.
    /// </summary>
    public float SlapHz { get; init; } = 720.5f;
    /// <summary>
    /// How fast a pass dies away (per second, at no lift; under full lift 8 slower): lower rings longer into the next pass.
    /// </summary>
    public float Decay { get; init; } = 26;
    /// <summary>
    /// The seconds the thump takes to come in (0: at once, with a click's worth of rumble under it and of brightness over it).
    /// </summary>
    public float Attack { get; init; }
    /// <summary>
    /// The thump's kick: it starts this many octaves over its tone and falls to it within <see cref="PunchSeconds"/>, as a drum's
    /// does (0: a steady tone).
    /// </summary>
    public float Punch { get; init; }
    public float PunchSeconds { get; init; } = 0.02f;
    /// <summary>
    /// The punch on top of the thump (what a recorded two-blader's beat is made of): in each pass one short clean pulse, a tone
    /// of <see cref="PulseHz"/> that starts <see cref="PulseFall"/> octaves up and falls to it within <see cref="PulseSeconds"/>, comes in over
    /// <see cref="PulseAttack"/> and dies at <see cref="PulseDecay"/> a second. Its share; 0: none.
    /// </summary>
    public float Pulse { get; init; }
    public float PulseHz { get; init; } = 70;
    public float PulseDecay { get; init; } = 180;
    public float PulseAttack { get; init; } = 0.0028f;
    public float PulseSeconds { get; init; } = 0.0045f;
    /// <summary>
    /// The octaves the pulse starts over its tone.
    /// </summary>
    public float PulseFall { get; init; } = 1;
    /// <summary>
    /// A second, higher note in each pass (its share, its tone in Hz and how fast it dies away a second): the blade's crack as a
    /// note instead of noise. 0: none.
    /// </summary>
    public float Knock { get; init; }
    public float KnockHz { get; init; } = 160;
    public float KnockDecay { get; init; } = 60;
    /// <summary>
    /// A steady low rumble under the beat (its share): tones at twice and three times the beat. 0: none.
    /// </summary>
    public float Rumble { get; init; }
    /// <summary>
    /// The tail rotor's whine (its share, and its blades' passes a second at speed): steady notes at 6 to 11 times that, as a
    /// recorded two-blader's has them. 0: none.
    /// </summary>
    public float Tail { get; init; }
    public float TailHz { get; init; } = 55;
    /// <summary>
    /// How hard the beat is driven into a soft limit (0: not at all): fuller and louder at the same peak, the bass with overtones a
    /// small speaker still gives.
    /// </summary>
    public float Drive { get; init; }
}

/// <summary>
/// A helicopter rotor's sound (Meitou's, by the numbers): the blades' beat. Each blade passing gives a low
/// thump (a damped tone, lower and longer under more lift) and a slap of low-passed noise, over a steady rush of air that swells with
/// each pass; all of it grows with the rotor's speed, which also sets the beat. Its make is a <see cref="RotorTone"/>. Uses nothing
/// of the game (tools/EngineSound renders it).
/// </summary>
sealed class RotorSynth(int rate, int blades, float rpm, RotorTone? tone = null)
{
    const float Level = 0.5f;
    const float DefaultSlapHz = 720.5f;
    const float RushShare = 0.3f;
    const float RushSlowShare = 0.03f;
    /// <summary>
    /// How much faster a pass dies away under full lift (per second).
    /// </summary>
    const float LiftDecay = 8;
    const int TailFirstPartial = 6;
    const int TailLastPartial = 11;
    readonly RotorTone _tone = tone ?? new RotorTone();
    /// <summary>
    /// The slap's low-pass share a sample for its cutoff, and for the default one.
    /// </summary>
    readonly float _slapDefault = 1 - MathF.Exp(-MathF.Tau * DefaultSlapHz / rate);
    readonly float _slapShare = 1 - MathF.Exp(-MathF.Tau * (tone?.SlapHz ?? DefaultSlapHz) / rate);
    /// <summary>
    /// The seconds over which the speed and the lift heard follow the ones set.
    /// </summary>
    const float Follow = 0.6f;

    /// <summary>
    /// The rotor's speed (0 standing to 1 up to speed) and the share of its most lift it gives (0 to 1), set by the host.
    /// </summary>
    public float Speed, Lift;

    float _speed, _lift;
    /// <summary>
    /// Where in the beat it is (0 to 1), the seconds since the last blade passed, and the noise's state.
    /// </summary>
    double _beat, _since, _tail;
    float _slap, _rush, _rushSlow;
    uint _noise = 0x9E3779B9;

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
            // The slap: noise under its cutoff; the rush: noise between about 250 Hz and 2.5 kHz.
            _slap += (white - _slap) * _slapShare;
            _rush += (white - _rush) * RushShare;
            _rushSlow += (_rush - _rushSlow) * RushSlowShare;

            float since = (float)_since;
            float pass = MathF.Exp(-since * (_tone.Decay - LiftDecay * _lift));
            float sharp = pass * pass;
            // The tone's phase with its kick: the integral of a pitch falling from 2^Punch times the tone to the tone.
            float hz = float.Lerp(_tone.ThumpLow, _tone.ThumpHigh, _lift);
            float kick = _tone.Punch > 0 ? (MathF.Pow(2, _tone.Punch) - 1) * _tone.PunchSeconds * (1 - MathF.Exp(-since / _tone.PunchSeconds)) : 0;
            float thump = MathF.Sin(MathF.Tau * hz * (since + kick));
            // The slap's level is kept as its cutoff moves.
            float slap = _slap * MathF.Sqrt(_slapDefault / _slapShare);
            float rise = _tone.Attack > 0 ? 1 - MathF.Exp(-since / _tone.Attack) : 1;
            float sample = _tone.Thump * thump * pass * rise + _tone.Slap * slap * sharp * 3 + _tone.Rush * (_rush - _rushSlow) * (0.3f + 0.7f * pass) * 3;
            if (_tone.Pulse > 0)
            {
                float fall = (MathF.Pow(2, _tone.PulseFall) - 1) * _tone.PulseSeconds * (1 - MathF.Exp(-since / _tone.PulseSeconds));
                sample += _tone.Pulse * MathF.Sin(MathF.Tau * _tone.PulseHz * (since + fall)) * MathF.Exp(-since * _tone.PulseDecay)
                    * (1 - MathF.Exp(-since / _tone.PulseAttack));
            }

            if (_tone.Knock > 0) sample += _tone.Knock * MathF.Sin(MathF.Tau * _tone.KnockHz * since) * MathF.Exp(-since * _tone.KnockDecay) * (1 - MathF.Exp(-since / _tone.PulseAttack));
            if (_tone.Rumble > 0)
                sample += _tone.Rumble * (MathF.Sin(MathF.Tau * 2 * (float)_beat) + 0.6f * MathF.Sin(MathF.Tau * 3 * (float)_beat + 1));
            if (_tone.Tail > 0)
            {
                _tail += _tone.TailHz * _speed / rate;
                if (_tail >= 1) _tail -= 1;
                float whine = 0;
                for (int k = TailFirstPartial; k <= TailLastPartial; k++) whine += MathF.Sin(MathF.Tau * k * (float)_tail + k);
                sample += _tone.Tail * whine;
            }

            if (_tone.Drive > 0) sample = MathF.Tanh(sample * (1 + _tone.Drive)) / MathF.Tanh(1 + _tone.Drive);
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
