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

/// <summary>
/// What a <see cref="SteamVoice"/> sounds like at rest, one thing after the other as it heats up, so that one hears how far it is: the crackle of the fire
/// under its boiler, the bubbles of its water, and the hiss of its pressure (the order is the user's).
/// </summary>
/// <remarks>
/// The crackle is settled by ear (user): a few sharp ticks close together, then a pause. Duller ones over a roar with much middle to it sounded like somebody
/// walking in a nylon jacket, and thirty small ones a second, as measured on a recorded campfire, like foil being crumpled. The deep roar that real fires have
/// too was heard as wind: nothing here goes on without a break but the hiss.
/// </remarks>
sealed class SteamBoiler
{
    /// <summary>
    /// The levels: the strongest crackle's and the faintest bubble's (peaks), how far the strongest bubble is over that, and the hiss's with the boiler hot
    /// (rms).
    /// </summary>
    const float CrackleLevel = 0.19f, BubbleLevel = 0.0145f, MostBubble = 5, HissLevel = 0.01f;
    /// <summary>
    /// How often a second the fire crackles under a hot boiler and how much more under a cold one, burning with all it can, and the share of that when it
    /// hardly burns.
    /// </summary>
    const float Crackles = 0.5f, ColdCrackles = 3.2f, FewShare = 0.5f;
    /// <summary>
    /// How unequal the bubbles are (the power of an even chance): a few far over the rest.
    /// </summary>
    const float BubblesDiffer = 0.35f;
    /// <summary>
    /// The heat from which bubbles break and that from which it boils, and the bubbles a second then and at first.
    /// </summary>
    const float Simmers = 0.25f, Boiling = 0.8f, FewBubbles = 3, ManyBubbles = 24;
    /// <summary>
    /// The heat from which there is pressure to hiss, the hiss's pitch (Hz) and width, the share of its pitch it begins at, and how much more it hisses with
    /// the engine pulling.
    /// </summary>
    const float Hisses = 0.55f, HissHertz = 4300, HissNarrow = 0.6f, FirstHiss = 0.5f, PullHiss = 0.9f;

    /// <summary>
    /// A note that dies away: where it is in its wave, its way in a sample (turns) and how that grows, its level and how that fades.
    /// </summary>
    struct Note
    {
        public float At, Step, Grows, Level, Fades;
    }

    readonly int _rate;
    readonly float _crackleLevel, _hissLevel, _bubbleLevel, _low, _hissHertz;
    /// <summary>
    /// The hiss's level now, and the samples until the next crackle and the next bubble.
    /// </summary>
    float _hiss, _untilCrackle, _untilBubble;
    /// <summary>
    /// The crackle: how strong the tick sounding is and how it fades, how strong they all are, how many more come and when (samples).
    /// </summary>
    float _tick, _tickFades, _strength;
    int _ticks, _untilTick;
    readonly Note[] _notes = new Note[6];
    int _note;
    NoiseFilter _snap, _leak;
    WhiteNoise _white, _chance;
    Wander _unrest;

    public SteamBoiler(int rate, SteamTone tone, int seed)
    {
        _rate = rate;
        (_crackleLevel, _bubbleLevel, _hissLevel) = (CrackleLevel * tone.Fire, BubbleLevel * tone.Boil, HissLevel * tone.Hiss);
        (_white, _chance, _unrest) = (new WhiteNoise(seed), new WhiteNoise(seed + 1), new Wander(0.7f, rate / Look, seed + 2));
        float size = MathF.Max(tone.Size, 0.1f);
        (_low, _hissHertz) = (MathF.Pow(size, -0.35f), HissHertz * MathF.Pow(size, -0.35f));
    }

    /// <summary>
    /// Every <see cref="Look"/> samples: how hot it is, how hard its fire burns and how hard the engine pulls.
    /// </summary>
    public void Settle(float warm, float fire, float pull)
    {
        float cold = 1 - warm;
        _untilCrackle -= Look;
        if (fire > 0 && _untilCrackle <= 0 && _ticks == 0) Crackle((Crackles + ColdCrackles * cold * cold) * float.Lerp(FewShare, 1, fire), 0.5f + 0.5f * cold);

        float boils = Math.Clamp((warm - Simmers) / (Boiling - Simmers), 0, 1), steam = MathF.Max(0, (warm - Hisses) / (1 - Hisses));
        _untilBubble -= Look;
        if (boils > 0 && _untilBubble <= 0) Break(float.Lerp(FewBubbles, ManyBubbles, boils));

        _hiss = _hissLevel * steam * steam * (1 + PullHiss * pull) * _unrest.About(0.12f);
        // It starts low, as a kettle's.
        if (steam > 0) _leak.Tune(_hissHertz * (FirstHiss + (1 - FirstHiss) * steam), HissNarrow, _rate);
    }

    public float Next()
    {
        float white = _white.Next(), made = _hiss * _leak.Band(white);
        if (_ticks > 0 && --_untilTick <= 0) Tick();
        if (_tick > Inaudible)
        {
            _tick -= _tick * _tickFades;
            made += _snap.Band(white * _tick);
        }

        for (int i = 0; i < _notes.Length; i++)
        {
            ref var n = ref _notes[i];
            if (n.Level < Inaudible) continue;

            n.At += n.Step;
            n.At -= MathF.Floor(n.At);
            n.Step *= n.Grows;
            made += n.Level * Sine(n.At);
            n.Level *= n.Fades;
        }

        return made;
    }

    /// <summary>
    /// The fire crackles, a few ticks close together, and will again at random, <paramref name="often"/> times a second: most are faint and a few loud.
    /// </summary>
    void Crackle(float often, float strong)
    {
        _untilCrackle = Wait(often);
        float a = _chance.Chance(), b = _chance.Chance();
        _strength = _crackleLevel * (0.1f + 0.9f * a * a * a) * strong;
        (_ticks, _untilTick) = (1 + (int)(4 * b * b), 1);
    }

    void Tick()
    {
        float a = _chance.Chance(), b = _chance.Chance();
        _tick = _strength * (0.35f + 0.65f * a);
        _tickFades = Share(0.0006f + 0.0035f * b * b, _rate);
        _snap.Tune(3000 + 5000 * _chance.Chance(), 0.5f, _rate);
        _untilTick = --_ticks > 0 ? (int)((0.004f + 0.05f * a * b) * _rate) : 0;
    }

    /// <summary>
    /// A bubble breaks, a round note that goes up a little: the big ones low and long.
    /// </summary>
    void Break(float often)
    {
        _untilBubble = Wait(often);
        float a = _chance.Chance();
        Sound((210 + 420 * a) * _low, 1.3f, _bubbleLevel * Unequal(BubblesDiffer, MostBubble), 0.034f - 0.02f * a);
    }

    /// <summary>
    /// A note of <paramref name="hertz"/> that dies away over <paramref name="seconds"/> (a time constant), its pitch <paramref name="bends"/> times as high
    /// by then.
    /// </summary>
    void Sound(float hertz, float bends, float level, float seconds) => _notes[_note++ % _notes.Length] = new Note
    {
        Step = hertz / _rate, Grows = MathF.Pow(bends, 1 / (seconds * _rate)), Level = level, Fades = 1 - Share(seconds, _rate),
    };

    /// <summary>
    /// The samples until the next of what comes at random, <paramref name="often"/> times a second.
    /// </summary>
    float Wait(float often) => -MathF.Log(MathF.Max(_chance.Chance(), 1e-4f)) / often * _rate;

    /// <summary>
    /// 1 for most, up to <paramref name="most"/> for a few.
    /// </summary>
    float Unequal(float power, float most) => MathF.Min(most, MathF.Pow(MathF.Max(_chance.Chance(), 1e-4f), -power));
}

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
