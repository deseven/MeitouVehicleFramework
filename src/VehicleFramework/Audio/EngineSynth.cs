namespace VehicleFramework.Audio;

/// <summary>
/// An engine's sound made as it plays (README.md "Engine sound"; a port of DasEtwas' enginesound generator, MIT, THIRD_PARTY_NOTICES.md, after
/// Baldan, Lachambre, Delle Monache and Boussard 2015, "Physically informed car engine sound synthesis for virtual and augmented
/// environments"): cylinders whose pistons and combustions push into waveguide pipes, intake and exhaust valves opening their ends in the
/// cycle, the exhausts of each bank joined in a collector into a straight pipe, the pipes into a muffler; the mix is the intake, the exhaust
/// and the block's vibration. An <see cref="EngineTone"/> says which engine it is; a turbocharger may sound over it
/// (<see cref="EngineTurbo"/>). The host sets <see cref="Rpm"/> and <see cref="Load"/> (any thread); the audio thread reads the samples
/// (<see cref="Read"/>).
/// </summary>
sealed class EngineSynth
{
    /// <summary>
    /// The valves' timing shifts (share of a cycle; enginesound's default preset).
    /// </summary>
    const float IntakeShift = -0.042887926f, ExhaustShift = -0.0035128295f;
    /// <summary>
    /// The crank wander's cutoff (Hz) and the one of the filter taken off the output against a DC offset.
    /// </summary>
    const float CrankCutoff = 57.236862f, DcCutoff = 0.5f;
    /// <summary>
    /// The master level (enginesound's 0.1, times 4, Meitou's: its loudness at a buggy's speeds is about the game's effects'; the first try at 2.5
    /// was heard too quiet).
    /// </summary>
    const float MasterVolume = 0.4f;
    /// <summary>
    /// How fast the loudness follows the load (share of the way per sample).
    /// </summary>
    const float LoudnessGlide = 0.0005f;

    /// <summary>
    /// The sample rate it makes.
    /// </summary>
    readonly int _rate;
    /// <summary>
    /// The engine it sounds like.
    /// </summary>
    readonly EngineTone _tone;
    /// <summary>
    /// The engine's speeds at idle and flat out (rpm), which the turbocharger goes by.
    /// </summary>
    readonly float _idleRpm, _maxRpm;
    /// <summary>
    /// The cylinders.
    /// </summary>
    readonly EngineCylinder[] _cylinders;
    /// <summary>
    /// The pipe from each bank's collector to the muffler.
    /// </summary>
    readonly EngineWaveGuide[] _straightPipes;
    /// <summary>
    /// The muffler's chambers, side by side.
    /// </summary>
    readonly EngineWaveGuide[] _muffler;
    /// <summary>
    /// Each bank's exhaust collector's pressure, its pressure at the last sample shared between its cylinders, how many cylinders it has, and
    /// what its straight pipe handed out this sample.
    /// </summary>
    readonly float[] _exhaustCollectors, _lastExhaust, _bankCylinders;
    readonly (float X0, float X1)[] _straight;
    /// <summary>
    /// The turbocharger (null: none).
    /// </summary>
    readonly EngineTurbo? _turbo;
    /// <summary>
    /// The filters: the intake noise's, the block vibration's, the crank wander's and the one taken off the output against a DC offset.
    /// </summary>
    readonly EngineLowPass _intakeNoiseLp, _vibrationLp, _crankLp, _dcLp;
    /// <summary>
    /// The tone's low-pass over the mix, two poles (null: none).
    /// </summary>
    readonly EngineLowPass? _toneLp, _toneLp2;
    /// <summary>
    /// The noise source.
    /// </summary>
    readonly Random _random = new(0x5EED);
    /// <summary>
    /// The source of the weak combustions (<see cref="EngineTone.Misfire"/>).
    /// </summary>
    readonly Random _misfire = new(0xF1BE);
    /// <summary>
    /// The crank's place in the cycle (0..1), the intake collector's pressure, the current loudness and this block's chance of a weak combustion.
    /// </summary>
    float _crank, _intakeCollector, _loudness, _weakChance;
    /// <summary>
    /// The engine's speed (rpm) as last set.
    /// </summary>
    float _rpm;
    /// <summary>
    /// The load as last set (0 idle .. 1 full).
    /// </summary>
    float _load;

    /// <summary>
    /// An engine of <paramref name="tone"/> at <paramref name="rate"/> samples a second, its pipes sized for it, running between
    /// <paramref name="idleRpm"/> and <paramref name="maxRpm"/>, with a turbocharger or not.
    /// </summary>
    public EngineSynth(int rate, EngineTone tone, float idleRpm, float maxRpm, bool turbo)
    {
        _rate = rate;
        _tone = tone;
        (_idleRpm, _maxRpm, _rpm) = (idleRpm, maxRpm, idleRpm);
        _cylinders = [.. tone.Cylinders.Select(Cylinder)];
        _straightPipes = [.. tone.BankPipes.Select(d => new EngineWaveGuide(Samples(d), 0.061727524f, 0.0016502142f))];
        _muffler = [.. tone.Muffler.Select(d => new EngineWaveGuide(Samples(d), 0, -0.14208126f))];
        int banks = _straightPipes.Length;
        (_exhaustCollectors, _lastExhaust, _straight) = (new float[banks], new float[banks], new (float, float)[banks]);
        _bankCylinders = [.. Enumerable.Range(0, banks).Select(b => (float)_cylinders.Count(c => c.Bank == b))];
        _intakeNoiseLp = new EngineLowPass(10937.52f, rate);
        _vibrationLp = new EngineLowPass(tone.VibrationCutoff, rate);
        _crankLp = new EngineLowPass(CrankCutoff, rate);
        _dcLp = new EngineLowPass(DcCutoff, rate);
        if (tone.Cutoff.Idle > 0) (_toneLp, _toneLp2) = (new EngineLowPass(tone.Cutoff.Idle, rate), new EngineLowPass(tone.Cutoff.Idle, rate));
        _turbo = turbo ? new EngineTurbo(rate) : null;
    }

    /// <summary>
    /// The engine's speed (rpm), read by the audio thread at its next block.
    /// </summary>
    public float Rpm
    {
        get => Volatile.Read(ref _rpm);
        set => Volatile.Write(ref _rpm, value);
    }

    /// <summary>
    /// The load (0 idle .. 1 full throttle): the loudness follows it, gliding.
    /// </summary>
    public float Load
    {
        get => Volatile.Read(ref _load);
        set => Volatile.Write(ref _load, Math.Clamp(value, 0, 1));
    }

    /// <summary>
    /// The next samples (mono), the crank turning at the current speed.
    /// </summary>
    public void Read(Span<float> buffer)
    {
        float rpm = Rpm, load = Load;
        if (_toneLp is not null)
        {
            // Evenly in pitch, from the idle's cutoff to the top's.
            var (idle, top) = _tone.Cutoff;
            float cutoff = idle * MathF.Pow(top / idle, Math.Clamp((rpm - _idleRpm) / (_maxRpm - _idleRpm), 0, 1));
            _toneLp.Tune(cutoff);
            _toneLp2!.Tune(cutoff);
        }

        float step = rpm / (_rate * 60f * _tone.Cycle.Turns);
        float loud = _tone.IdleLoudness + (1 - _tone.IdleLoudness) * load;
        var (intakeMix, exhaustMix, vibrationMix) = _tone.Mix;
        _weakChance = _tone.Misfire * (1 - load);
        _turbo?.Begin((rpm - _idleRpm) / (_maxRpm - _idleRpm), load, buffer.Length);
        for (int i = 0; i < buffer.Length; i++)
        {
            _crank = EngineCylinder.Frac(_crank + step);
            _loudness += (loud - _loudness) * LoudnessGlide;
            var (intake, vibration, exhaust) = Step();
            float mixed = (intake * intakeMix + vibration * vibrationMix + exhaust * exhaustMix) * MasterVolume * _loudness * _tone.Gain;
            if (_toneLp is not null) mixed = _toneLp2!.Filter(_toneLp.Filter(mixed));
            buffer[i] = mixed - _dcLp.Filter(mixed);
            if (_turbo is not null) buffer[i] += _turbo.Next() * MasterVolume;
        }
    }

    /// <summary>
    /// One sample of the model: every cylinder's pipes popped against its bank's collector, the straight pipes and the muffler popped, then all
    /// pushed; the intake collector, the block's vibration and the muffler's outlet.
    /// </summary>
    (float Intake, float Vibration, float Exhaust) Step()
    {
        float intakeNoise = _intakeNoiseLp.Filter(Noise()) * _tone.IntakeNoise;
        float crank = _crank + _tone.CrankFluctuation * _crankLp.Filter(Noise());
        float vibration = 0;
        _intakeCollector = 0;
        for (int b = 0; b < _exhaustCollectors.Length; b++)
        {
            _lastExhaust[b] = _exhaustCollectors[b] / _bankCylinders[b];
            _exhaustCollectors[b] = 0;
        }

        foreach (var c in _cylinders)
        {
            var (intake, exhaust, shake) = c.Pop(crank, _crank, _lastExhaust[c.Bank], IntakeShift, ExhaustShift, _weakChance, _misfire);
            _intakeCollector += intake;
            _exhaustCollectors[c.Bank] += exhaust;
            vibration += shake;
        }

        for (int b = 0; b < _straightPipes.Length; b++) _straight[b] = _straightPipes[b].Pop();
        float mufflerIn = 0, mufflerOut = 0;
        foreach (var m in _muffler)
        {
            var (x0, x1) = m.Pop();
            mufflerIn += x0;
            mufflerOut += x1;
        }

        Push(intakeNoise, mufflerIn);
        return (_intakeCollector, _vibrationLp.Filter(vibration), mufflerOut);
    }

    /// <summary>
    /// The second half of a sample: the intakes take the collector's wave and the noise through their valves, each straight pipe its bank's
    /// exhausts and its share of the muffler's return, the muffler the straight pipes' outlets shared between its chambers.
    /// </summary>
    void Push(float intakeNoise, float mufflerIn)
    {
        float count = _cylinders.Length;
        foreach (var c in _cylinders)
        {
            float valve = EngineCylinder.Open(EngineCylinder.Frac(_crank + c.CrankOffset), _tone.Cycle.IntakeOpen);
            c.Push(_intakeCollector / count + intakeNoise * valve);
        }

        float outlet = 0;
        for (int b = 0; b < _straightPipes.Length; b++)
        {
            _straightPipes[b].Push(_exhaustCollectors[b], mufflerIn / _straightPipes.Length);
            _exhaustCollectors[b] += _straight[b].X0;
            outlet += _straight[b].X1;
        }

        foreach (var m in _muffler) m.Push(outlet / _muffler.Length, 0);
    }

    /// <summary>
    /// A cylinder of the tone, with enginesound's default preset's reflections.
    /// </summary>
    EngineCylinder Cylinder(EngineCylinderTone c) => new()
    {
        Cycle = _tone.Cycle,
        CrankOffset = c.Offset,
        Bank = c.Bank,
        Exhaust = new EngineWaveGuide(Samples(c.Exhaust), 0.7145016f, _tone.ExhaustEnd),
        Intake = new EngineWaveGuide(Samples(c.Intake), 1, -0.7575827f),
        Extractor = new EngineWaveGuide(Samples(c.Extractor), 0, -0.00081294775f),
        IntakeReflection = (0.00607419f, 1),
        ExhaustReflection = (-0.00070154667f, 0.7145016f),
        Drive = _tone.Drive,
    };

    /// <summary>
    /// A length in seconds as samples at the rate.
    /// </summary>
    int Samples(float seconds) => (int)(seconds * _rate);

    /// <summary>
    /// A noise sample in -1..1.
    /// </summary>
    float Noise() => (float)(_random.NextDouble() * 2 - 1);
}
