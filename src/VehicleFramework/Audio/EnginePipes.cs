namespace VehicleFramework.Audio;

/// <summary>
/// A delay line of a fixed length (<see cref="EngineSynth"/>, ported from DasEtwas' enginesound, MIT, THIRD_PARTY_NOTICES.md): a push writes the
/// current slot, a pop reads the slot written its length ago.
/// </summary>
sealed class EngineDelayLine(int length)
{
    /// <summary>
    /// The samples, a ring.
    /// </summary>
    readonly float[] _data = new float[Math.Max(1, length)];
    /// <summary>
    /// The current slot (counts up; taken modulo the length).
    /// </summary>
    int _pos;

    /// <summary>
    /// The sample written a length ago.
    /// </summary>
    public float Pop() => _data[(_pos + 1) % _data.Length];

    /// <summary>
    /// Writes the current slot and moves on.
    /// </summary>
    public void PushAdvance(float value)
    {
        _data[_pos % _data.Length] = value;
        _pos = (_pos + 1) % _data.Length;
    }
}

/// <summary>
/// A one-pole low-pass at a cutoff (<see cref="EngineSynth"/>), which may be moved.
/// </summary>
sealed class EngineLowPass(float hertz, int rate)
{
    /// <summary>
    /// The smoothing factor of the cutoff at the rate.
    /// </summary>
    float _alpha = Alpha(hertz, rate);
    /// <summary>
    /// The last output.
    /// </summary>
    float _last;

    /// <summary>
    /// The next output for the input <paramref name="x"/>.
    /// </summary>
    public float Filter(float x) => _last = (x - _last) * _alpha + _last;

    /// <summary>
    /// Moves the cutoff to <paramref name="cutoff"/> (Hz).
    /// </summary>
    public void Tune(float cutoff) => _alpha = Alpha(cutoff, rate);

    /// <summary>
    /// The smoothing factor of a cutoff at a rate.
    /// </summary>
    static float Alpha(float hertz, int rate) => 2 * MathF.PI / rate * hertz / (2 * MathF.PI / rate * hertz + 1);
}

/// <summary>
/// A pipe as a digital waveguide (<see cref="EngineSynth"/>; Baldan et al. 2015): two delay lines, one each way, reflecting at its two ends by
/// <see cref="Alpha"/> (the x0 end) and <see cref="Beta"/> (the x1 end); what an end does not reflect leaves it. A wave above
/// <see cref="MaxAmplitude"/> is softly limited, against feedback.
/// </summary>
sealed class EngineWaveGuide(int delay, float alpha, float beta)
{
    /// <summary>
    /// The amplitude above which a wave is softly limited.
    /// </summary>
    const float MaxAmplitude = 20;
    /// <summary>
    /// The line from x0 to x1, and the one back.
    /// </summary>
    readonly EngineDelayLine _forth = new(delay), _back = new(delay);
    /// <summary>
    /// The reflection at the x0 end (a valve's end changes it each sample).
    /// </summary>
    public float Alpha = alpha;
    /// <summary>
    /// The reflection at the x1 end.
    /// </summary>
    public readonly float Beta = beta;
    /// <summary>
    /// The waves that reached the two ends at the last pop.
    /// </summary>
    float _forthOut, _backOut;

    /// <summary>
    /// The waves leaving the pipe at its x0 and x1 ends this sample (call before <see cref="Push"/>).
    /// </summary>
    public (float X0, float X1) Pop()
    {
        _backOut = Limit(_back.Pop());
        _forthOut = Limit(_forth.Pop());
        return (_backOut * (1 - MathF.Abs(Alpha)), _forthOut * (1 - MathF.Abs(Beta)));
    }

    /// <summary>
    /// What enters at each end this sample, with the reflections of the waves that reached them.
    /// </summary>
    public void Push(float x0In, float x1In)
    {
        _forth.PushAdvance(_backOut * Alpha + x0In);
        _back.PushAdvance(_forthOut * Beta + x1In);
    }

    /// <summary>
    /// A sample past <see cref="MaxAmplitude"/> bent back toward it.
    /// </summary>
    static float Limit(float s)
    {
        float a = MathF.Abs(s);
        return a > MaxAmplitude ? MathF.Sign(s) * (-1 / (a - MaxAmplitude + 1) + 1 + MaxAmplitude) : s;
    }
}

/// <summary>
/// One cylinder of <see cref="EngineSynth"/>: its piston and combustion, the pipes from it to the intake and the exhaust, and the extractor on to
/// its bank's exhaust collector; the valves (a two-stroke's ports) set the reflection at the cylinder's end of their pipes.
/// </summary>
sealed class EngineCylinder
{
    /// <summary>
    /// How strong a weak combustion is against a full one (<see cref="EngineTone.Misfire"/>).
    /// </summary>
    const float WeakFire = 0.15f;

    /// <summary>
    /// The cycle it runs.
    /// </summary>
    public required EngineCycle Cycle { get; init; }
    /// <summary>
    /// Its crank's offset in the cycle (0..1).
    /// </summary>
    public required float CrankOffset { get; init; }
    /// <summary>
    /// The exhaust bank it blows into.
    /// </summary>
    public required int Bank { get; init; }
    /// <summary>
    /// Its pipes: to the exhaust, to the intake and from the exhaust pipe to the collector.
    /// </summary>
    public required EngineWaveGuide Exhaust { get; init; }
    /// <summary>
    /// Its intake pipe.
    /// </summary>
    public required EngineWaveGuide Intake { get; init; }
    /// <summary>
    /// Its extractor, the exhaust pipe's way on to the collector.
    /// </summary>
    public required EngineWaveGuide Extractor { get; init; }
    /// <summary>
    /// The reflections at the cylinder's end with the intake valve open and closed.
    /// </summary>
    public required (float Open, float Closed) IntakeReflection { get; init; }
    /// <summary>
    /// The reflections at the cylinder's end with the exhaust valve open and closed.
    /// </summary>
    public required (float Open, float Closed) ExhaustReflection { get; init; }
    /// <summary>
    /// How strongly the piston's motion and the combustion push into the pipes, and how long the combustion takes (share of a cycle).
    /// </summary>
    public required (float Piston, float Ignition, float IgnitionTime) Drive { get; init; }
    /// <summary>
    /// The cylinder's sound this sample, and the wave the extractor returned toward the exhaust pipe.
    /// </summary>
    float _sound, _extractorBack;
    /// <summary>
    /// Its steady place in the cycle at the last sample (without the crank's wander), and this cycle's combustion's strength (1, or
    /// <see cref="WeakFire"/>).
    /// </summary>
    float _last, _fire = 1;

    /// <summary>
    /// This sample: its sound from the crank's place, the valves' reflections, and the waves its pipes hand to the intake collector, the exhaust
    /// collector and the block (returned in that order). A cycle that starts is a weak one by <paramref name="weakChance"/>
    /// (<paramref name="random"/> is asked only when there is a chance). The start is taken from <paramref name="steady"/>, the crank without
    /// its wander: the wandering place steps back now and then, which re-rolled the strength within a combustion (clicks off the throttle).
    /// </summary>
    public (float Intake, float Exhaust, float Vibration) Pop(float crank, float steady, float exhaustCollector, float intakeShift,
        float exhaustShift, float weakChance, Random random)
    {
        float c = Frac(crank + CrankOffset), s = Frac(steady + CrankOffset);
        if (s < _last) _fire = weakChance > 0 && random.NextDouble() < weakChance ? WeakFire : 1;
        _last = s;
        _sound = Piston(c) * Drive.Piston + Ignition(c) * Drive.Ignition * _fire;
        Exhaust.Alpha = ExhaustReflection.Closed + (ExhaustReflection.Open - ExhaustReflection.Closed) * Open(Frac(c + exhaustShift), Cycle.ExhaustOpen);
        Intake.Alpha = IntakeReflection.Closed + (IntakeReflection.Open - IntakeReflection.Closed) * Open(Frac(c + intakeShift), Cycle.IntakeOpen);

        var (_, exhaustOut) = Exhaust.Pop();
        var (_, intakeOut) = Intake.Pop();
        var (extractorBack, extractorOut) = Extractor.Pop();
        _extractorBack = extractorBack;
        Extractor.Push(exhaustOut, exhaustCollector);
        return (intakeOut, extractorOut, _sound);
    }

    /// <summary>
    /// After every cylinder popped: its sound into both pipes (what their valves let through) and the intake collector's wave into the intake.
    /// </summary>
    public void Push(float intake)
    {
        Exhaust.Push((1 - MathF.Abs(Exhaust.Alpha)) * _sound * 0.5f, _extractorBack);
        Intake.Push((1 - MathF.Abs(Intake.Alpha)) * _sound * 0.5f, intake);
    }

    /// <summary>
    /// The fractional part.
    /// </summary>
    public static float Frac(float x) => x - MathF.Floor(x);

    /// <summary>
    /// How far a valve is open at <paramref name="c"/>: a half sine over its part of the cycle.
    /// </summary>
    public static float Open(float c, (float Start, float Length) part) =>
        c - part.Start is > 0 and var d && d < part.Length ? MathF.Sin(MathF.PI * d / part.Length) : 0;

    /// <summary>
    /// The piston's motion, up and down.
    /// </summary>
    float Piston(float c) => MathF.Cos(c * (Cycle.PistonStrokes * 2) * MathF.PI);

    /// <summary>
    /// The combustion's pressure: one half sine from its place in the cycle, half of <see cref="Drive"/>'s time long.
    /// </summary>
    float Ignition(float c) => c > Cycle.IgnitionAt && c < Drive.IgnitionTime / 2 + Cycle.IgnitionAt
        ? MathF.Sin(2 * MathF.PI * ((c - Cycle.IgnitionAt) / Drive.IgnitionTime))
        : 0;
}
