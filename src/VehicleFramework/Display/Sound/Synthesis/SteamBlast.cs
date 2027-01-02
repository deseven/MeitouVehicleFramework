using static VehicleFramework.Audio.SoundMaths;

namespace VehicleFramework.Audio;

/// <summary>
/// The exhaust of a <see cref="SteamVoice"/>. Each beat lets a cylinder's steam through the valve and the passage into the blast pipe, which empties up
/// the chimney: noise as strong and as bright as the pressure left, through the chimney's broad notes, with a low push of air under it and an edge on a
/// hard one. Where the beats come faster than they die away they run together into a roar that still pulses.
/// </summary>
sealed class SteamBlast
{
    /// <summary>
    /// The level of a full beat (rms at its top) and the levels in it: the chimney's three notes, what passes the chimney by, the push of air and the edge.
    /// </summary>
    const float BeatLevel = 0.2f, FirstNote = 0.75f, SecondNote = 0.5f, ThirdNote = 0.26f, Open = 0.6f, Push = 0.6f, Edge = 0.24f;
    /// <summary>
    /// The chimney's upper notes over its lowest and how narrow they all are: broad, or the steam would sing. The push's pitch (Hz), its width, and how
    /// much more the swell of the pressure does to it than the noise.
    /// </summary>
    const float SecondOver = 2.36f, ThirdOver = 4.2f, ChimneyNarrow = 1.2f, PushHertz = 85, PushNarrow = 0.8f, Swell = 6;
    /// <summary>
    /// Where the noise of a beat falls off (Hz): once the steam is gone, and how much higher at full pressure; and the share of that without a load.
    /// </summary>
    const float Dull = 800, Bright = 4200, LightBright = 0.3f;
    /// <summary>
    /// How strong a beat is without a load, and the power its strength goes up with the load by.
    /// </summary>
    const float Wisp = 0.05f, LoadPower = 0.7f;
    /// <summary>
    /// The mean pressure in the blast pipe the boiler keeps up: beats that come faster share it. And the beats a second that die away in half the time slow
    /// ones take, for there is less steam in each and the next one is due.
    /// </summary>
    const float Steaming = 0.52f, Hurried = 5;
    /// <summary>
    /// The share of a turn a valve takes to open, and how much longer a beat takes to come without a load (times as long again).
    /// </summary>
    const float ValveTurn = 0.003f, LightAttack = 1.5f;
    /// <summary>
    /// The breath of steam the pistons push out between the beats, and how ragged the jet is (rms) and how fast that changes (Hz).
    /// </summary>
    const float Breath = 0.05f, Ragged = 0.28f, RaggedHertz = 35;
    /// <summary>
    /// How much each beat is off the last of its kind: its strength and its length, and its tone (shares).
    /// </summary>
    const float StrengthVaries = 0.08f, ToneVaries = 0.03f;

    /// <summary>
    /// One of the beats of a turn: its strength and its tone (factors) and how late it comes (a share of the way to the next).
    /// </summary>
    readonly record struct Beat(float Strength, float Tone, float Late);

    readonly int _rate;
    readonly Beat[] _beats;
    /// <summary>
    /// The seconds a beat takes to come and to die away, the chimney's lowest note (Hz), how far the brightness goes down with the size (a factor), the
    /// levels of what goes by the size, and the tone's.
    /// </summary>
    readonly float _attack, _decay, _note, _dark, _open, _push, _edge, _level, _uneven;

    /// <summary>
    /// The beat that is due, and the samples until then (0: none).
    /// </summary>
    int _due, _wait;
    /// <summary>
    /// The crank's speed and the load, as they were at the last look.
    /// </summary>
    float _turns, _pull;
    /// <summary>
    /// The steam in the valve, in the passage and in the blast pipe (1: a full beat's), and the shares of it that go on in a sample.
    /// </summary>
    float _valve, _passage, _steam, _opens, _empties;
    /// <summary>
    /// The jet's strength, the share its two low-passes move by, their states, and that of the edge's.
    /// </summary>
    float _blast, _bright, _jet, _jetAgain, _blunt;
    NoiseFilter _first, _second, _third, _air;
    WhiteNoise _white, _low;
    Wander _ragged;

    public SteamBlast(int rate, SteamTone tone, int beats, int seed)
    {
        _rate = rate;
        (_white, _low, _ragged) = (new WhiteNoise(seed), new WhiteNoise(seed + 1), new Wander(RaggedHertz, rate / Look, seed + 2));
        _uneven = tone.Unevenness;
        _beats = [.. Enumerable.Range(0, beats).Select(Make)];

        // A bigger engine's pipes are longer and wider and its cylinders hold more: lower and duller, with more body, and its beats take longer.
        float size = MathF.Max(tone.Size, 0.1f), slow = MathF.Pow(size, 0.35f);
        (_attack, _decay) = (tone.Attack * slow, tone.Decay * slow);
        (_note, _dark) = (tone.Chimney * MathF.Pow(size, -0.7f), MathF.Pow(size, -0.8f));
        (_open, _push) = (Open * MathF.Pow(size, -0.3f), Push * tone.Body * MathF.Sqrt(size));
        (_level, _edge) = (BeatLevel * tone.Chuff, Edge * tone.Edge);
        Chimney(1);
        _air.Tune(PushHertz / MathF.Sqrt(size), PushNarrow, rate);
    }

    /// <summary>
    /// One of a turn's beats: the two cylinders are never set quite alike, nor the two ends of one.
    /// </summary>
    Beat Make(int k)
    {
        float cylinder = k % 2 == 0 ? 1 : -1, end = k % 4 < 2 ? 1 : -1;
        return new Beat(1 + _uneven * (0.11f * cylinder + 0.07f * end + 0.05f * _low.Next()), 1 + _uneven * (0.03f * end + 0.03f * _low.Next()),
            MathF.Max(0, _uneven * (0.05f + 0.03f * cylinder + 0.02f * _low.Next())));
    }

    /// <summary>
    /// The crank passed the place of <paramref name="beat"/>, the next one being <paramref name="spacing"/> samples off.
    /// </summary>
    public void Pass(int beat, float spacing) => (_due, _wait) = (beat, 1 + (int)(_beats[beat].Late * spacing));

    /// <summary>
    /// Every <see cref="Look"/> samples: how hard the engine pulls, its speed (turns a second), how far it is from one beat to the next, and how far it
    /// moves at all (0 to 1).
    /// </summary>
    public void Settle(float pull, float turns, float between, float moves)
    {
        (_pull, _turns) = (pull, turns);
        // As in Follow, what hardly is there goes at last; at rest there is nothing to work out then.
        if (_valve + _passage + _steam < Inaudible) (_valve, _passage, _steam) = (0, 0, 0);
        float breath = 4 * between * (1 - between) * moves * pull * Breath;
        // Noise grows faster than the pressure behind it.
        _blast = (_steam * (0.5f + 0.5f * _steam) + breath) * _ragged.About(Ragged);
        _bright = LowPassShare((Dull + Bright * MathF.Min(1, _steam) * (LightBright + (1 - LightBright) * pull)) * _dark, _rate);
    }

    public float Next()
    {
        if (_wait > 0 && --_wait == 0) Blow();
        if (_valve + _blast == 0) return 0;

        float opened = _valve * _opens, flows = _passage * _opens, leaves = _steam * _empties;
        _valve -= opened;
        _passage += opened - flows;
        _steam += flows - leaves;

        float white = _white.Next();
        _jet += (white * _blast - _jet) * _bright;
        _jetAgain += (_jet - _jetAgain) * _bright;
        _blunt += (white - _blunt) * 0.35f;
        float chimney = FirstNote * _first.Band(_jetAgain) + SecondNote * _second.Band(_jetAgain) + ThirdNote * _third.Band(_jetAgain);
        float push = _air.Band(_low.Next() * _blast + (flows - leaves) * Swell);
        return _level * (chimney + _open * _jetAgain + _push * push + _edge * _pull * _steam * _steam * (white - _blunt));
    }

    /// <summary>
    /// The beat that was due: its steam into the valve, as much as the load asks for, and its tone.
    /// </summary>
    void Blow()
    {
        var b = _beats[_due];
        float turns = MathF.Max(_turns, 0.25f), perSecond = turns * _beats.Length;
        float decay = _decay * (0.8f + 0.2f * _pull) / (1 + perSecond / Hurried) * Varied(StrengthVaries);
        _empties = Share(decay, _rate);
        _opens = Share(_attack * (1 + LightAttack * (1 - _pull)) + ValveTurn / turns, _rate);
        _valve += (Wisp + (1 - Wisp) * MathF.Pow(_pull, LoadPower)) * b.Strength * Varied(StrengthVaries) * MathF.Min(1, Steaming / (decay * perSecond));
        Chimney(b.Tone * Varied(ToneVaries));
    }

    float Varied(float by) => 1 + by * _uneven * _white.Next();

    void Chimney(float tone)
    {
        _first.Tune(_note * tone, ChimneyNarrow, _rate);
        _second.Tune(_note * SecondOver * tone, ChimneyNarrow, _rate);
        _third.Tune(_note * ThirdOver * tone, ChimneyNarrow, _rate);
    }
}
