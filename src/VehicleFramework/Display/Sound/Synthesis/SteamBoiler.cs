using static VehicleFramework.Audio.SoundMaths;

namespace VehicleFramework.Audio;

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
