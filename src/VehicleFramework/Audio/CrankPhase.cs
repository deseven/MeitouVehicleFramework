namespace VehicleFramework.Audio;

/// <summary>
/// The crank of a voice that beats in step with a drawn one (<see cref="IEngineVoice.Crank"/>). It runs by its rpm, sample by sample, and is steered
/// to the place it is told so gently that no beat is heard to hurry. What it gives is heard <see cref="Ahead"/> seconds later, so it runs to where the
/// drawn crank will be by then. It is steered to the nearest beat, not to the same turn: which beat of a turn is which, nobody can see.
/// <see cref="Tell"/> is the host's, everything else the audio thread's.
/// </summary>
/// <remarks>
/// A game that runs faster or slower turns the drawn crank faster or slower than the rpm, which is of game time: the crank's own pace is followed then. The
/// crank is believed only once it has moved, so a host that never tells it, or always the same, gets its beats by the rpm alone.
/// </remarks>
sealed class CrankPhase(int rate, int beats)
{
    /// <summary>
    /// The seconds from making a sample to hearing it: what the game's audio has queued.
    /// </summary>
    public const float Ahead = 0.09f;
    /// <summary>
    /// The fastest it turns (turns a second): the beats have long run together there.
    /// </summary>
    const float Fastest = 40;
    /// <summary>
    /// Slower than this (turns a second) it stands: it is put where the crank is, without a beat.
    /// </summary>
    const float Standing = 0.02f;
    /// <summary>
    /// The seconds over which an error is steered away, and the most that may change the speed (a share of it).
    /// </summary>
    const float Settle = 0.4f, MostSteer = 0.15f;
    /// <summary>
    /// The most the speed may gain by looking ahead, over doubling it (turns a second): what a start needs.
    /// </summary>
    const float Start = 0.2f;
    /// <summary>
    /// The slowest (turns a second) that says something about the crank's pace, and the speed under which it may have turned round since the last block.
    /// </summary>
    const float Measurable = 0.1f, TurnsRound = 1;
    /// <summary>
    /// How far off the rpm's the crank's pace must be to be one of its own and not just unsteady. How big a change of it is followed at once (a share
    /// of it), and the share of a smaller one that is taken each time.
    /// </summary>
    const float SlowerPace = 0.7f, FasterPace = 1.4f, PaceChange = 0.3f, PaceShare = 0.1f;
    /// <summary>
    /// The fastest the game runs (times real time), and the turns a second up to which the crank is followed then: more than any engine makes would buzz.
    /// </summary>
    const float FastestGame = 5, MostPaced = 8;
    /// <summary>
    /// The most of a turn from one frame to the next that still tells how far it went and which way.
    /// </summary>
    const float MostStep = 0.45f;
    /// <summary>
    /// How many measurements of the crank's pace are kept. A frame that takes long spoils two.
    /// </summary>
    const int Kept = 5;

    /// <summary>
    /// What the host told: the last place (0 to 1), the turns in all, and how many times it told.
    /// </summary>
    float _told;
    double _turned;
    int _tellings;

    /// <summary>
    /// The telling heard last, its turns and the speed asked then, the seconds since, those from one telling to the next, and whether the crank ever moved.
    /// </summary>
    int _heard;
    double _from;
    float _askedThen, _since, _frame;
    bool _moves;
    /// <summary>
    /// Which way it turns (1 or -1), how the speed asked rises (turns a second, a second), and the crank's pace: its turns over those the rpm makes
    /// meanwhile.
    /// </summary>
    float _way = 1, _rises, _pace = 1;
    /// <summary>
    /// The pace as it was measured last, and how often it was.
    /// </summary>
    readonly float[] _paces = [.. Enumerable.Repeat(1f, Kept)];
    int _measured;
    /// <summary>
    /// Its place counted in beats, the beat it is in, and its way in a sample now and how that changes (beats, signed).
    /// </summary>
    double _place, _step, _stepBy;
    long _beat;
    /// <summary>
    /// The speed it has at the block's end (turns a second, signed), and whether it has run at all.
    /// </summary>
    float _speed;
    bool _runs;

    /// <summary>
    /// How fast it turns (turns a second, either way).
    /// </summary>
    public float Speed => MathF.Abs(_speed);

    /// <summary>
    /// How far it is from one beat to the next, 0 to 1.
    /// </summary>
    public float Between => (float)(_place - _beat);

    /// <summary>
    /// The drawn crank stands <paramref name="crank"/> of a turn round now. Once a frame, from the host's thread.
    /// </summary>
    public void Tell(float crank)
    {
        if (!float.IsFinite(crank)) return;

        crank -= MathF.Floor(crank);
        float moved = crank - _told;
        Volatile.Write(ref _turned, _tellings == 0 ? crank : _turned + moved - MathF.Round(moved));
        _told = crank;
        Volatile.Write(ref _tellings, _tellings + 1);
    }

    /// <summary>
    /// Before a block of <paramref name="samples"/> (at least one), with the engine at <paramref name="rpm"/> now.
    /// </summary>
    public void Begin(float rpm, int samples)
    {
        float seconds = samples / (float)rate, asked = Math.Clamp(rpm / 60, 0, Fastest);
        bool news = Listen(asked);
        var (pace, inStep) = Pace(asked);
        float turning = pace * _way, rises = news ? _rises : 0;

        // By the block's end it turns as fast as the drawn crank will when that end is heard, if it goes on speeding up or slowing down.
        float speed = Later(asked, rises * (Ahead + seconds)) * turning, from = _runs ? _speed : asked * turning;
        (_runs, _speed) = (true, speed);
        _since += seconds;
        if (MathF.Abs(speed) < Standing && MathF.Abs(from) < Standing)
        {
            (_step, _stepBy) = (0, 0);
            if (_moves) Put(_from);
            return;
        }

        double heard = _from + (asked + Later(asked, rises * Ahead)) / 2 * Ahead * turning;
        float steer = news && inStep ? Steer(heard, (from + speed) / 2, seconds) : 1;
        _step = from * steer * beats / rate;
        _stepBy = (speed - from) * steer * beats / ((double)rate * samples);
    }

    /// <summary>
    /// One sample on: the beat (0 to beats - 1) whose place it passes, else -1.
    /// </summary>
    public int Next()
    {
        _step += _stepBy;
        _place += _step;
        long beat = (long)Math.Floor(_place);
        if (beat == _beat) return -1;

        // Backwards it passes the place of the beat it leaves.
        long passed = Math.Max(beat, _beat);
        _beat = beat;
        return (int)((passed % beats + beats) % beats);
    }

    /// <summary>
    /// Whether the host told something since the last block; what the crank did meanwhile is measured then.
    /// </summary>
    bool Listen(float asked)
    {
        int tellings = Volatile.Read(ref _tellings);
        if (tellings == _heard) return false;

        double turned = Volatile.Read(ref _turned);
        if (_heard == 0) Put(turned + asked * Ahead);
        else
        {
            float rolled = (float)(turned - _from) / _since, meant = (_askedThen + asked) / 2;
            _moves |= rolled != 0;
            _frame = _since / (tellings - _heard);
            _rises += ((asked - _askedThen) / _since - _rises) / 2;
            if (rolled * _way < 0 && asked < TurnsRound) _way = -_way;
            if (meant > Measurable) Believe(rolled * _way / meant);
        }

        (_heard, _from, _askedThen, _since) = (tellings, turned, asked, 0);
        return true;
    }

    /// <summary>
    /// Another measurement of the crank's pace (under 0: it went the other way round). The middle one of those kept says whether it clearly changed, so a
    /// frame that takes long changes nothing; else it is their running mean, as the blocks are asked for unevenly.
    /// </summary>
    void Believe(float pace)
    {
        _paces[_measured++ % Kept] = pace;
        Span<float> sorted = stackalloc float[Kept];
        _paces.CopyTo(sorted);
        sorted.Sort();
        float middle = sorted[Kept / 2];
        if (middle < 0)
        {
            _way = -_way;
            for (int i = 0; i < Kept; i++) _paces[i] = -_paces[i];
            (middle, pace) = (-middle, -pace);
        }

        if (MathF.Abs(middle - _pace) > PaceChange * _pace) _pace = middle;
        else if (MathF.Abs(pace - _pace) <= PaceChange * _pace) _pace += (pace - _pace) * PaceShare;
    }

    /// <summary>
    /// How many times as fast as asked it turns, and whether it can be in step with the drawn crank then. As fast as asked, unless the crank clearly has
    /// a pace of its own, and turns so slowly that it could be told from frame to frame at any pace of the game.
    /// </summary>
    (float Pace, bool InStep) Pace(float asked)
    {
        if (!_moves) return (1, false);
        if (_pace is > SlowerPace and < FasterPace) return (1, true);
        if (asked * FastestGame * _frame > MostStep) return (1, false);

        float most = MathF.Max(1, MostPaced / MathF.Max(asked, Measurable));
        return (MathF.Min(_pace, most), _pace <= most);
    }

    /// <summary>
    /// The speed asked once it has changed by <paramref name="by"/>, which may stop it but not turn it round, nor more than double it (but for a start).
    /// </summary>
    static float Later(float asked, float by) => Math.Clamp(asked + by, 0, 2 * asked + Start);

    /// <summary>
    /// The factor on a block's speed (its <paramref name="mean"/>) that takes its share of the way to where it should be now, at
    /// <paramref name="turned"/> turns or as many beats off.
    /// </summary>
    float Steer(double turned, float mean, float seconds)
    {
        double error = turned * beats - _place, whole = Math.Round(error);
        _place += whole;
        _beat += (long)whole;
        if (MathF.Abs(mean) < Standing) return 1;

        float way = (float)(error - whole) / beats * (1 - MathF.Exp(-seconds / Settle));
        return 1 + Math.Clamp(way / (mean * seconds), -MostSteer, MostSteer);
    }

    /// <summary>
    /// Puts it at <paramref name="turned"/> turns, without a beat.
    /// </summary>
    void Put(double turned)
    {
        _place = turned * beats;
        _beat = (long)Math.Floor(_place);
    }
}
