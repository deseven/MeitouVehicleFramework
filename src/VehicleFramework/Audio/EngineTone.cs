using VehicleFramework.Vehicles;

namespace VehicleFramework.Audio;

/// <summary>
/// An engine's working cycle as <see cref="EngineCylinder"/> runs it: how many turns of the crank it takes, how many times the piston goes up
/// and down in it, where in it (0..1) the combustion pushes into the pipes, and the parts of it the intake and the exhaust are open for.
/// </summary>
public readonly record struct EngineCycle(float Turns, float PistonStrokes, float IgnitionAt, (float Start, float Length) IntakeOpen,
    (float Start, float Length) ExhaustOpen)
{
    /// <summary>
    /// Two turns: intake in the first quarter, ignition at the middle, exhaust in the last quarter (enginesound's).
    /// </summary>
    public static readonly EngineCycle FourStroke = new(2, 2, 0.5f, (0, 0.25f), (0.75f, 0.25f));
    /// <summary>
    /// One turn, with ports instead of valves: both open around the bottom of the stroke, the exhaust's first and longer, the pressure reaching
    /// the pipes as it opens (Meitou's).
    /// </summary>
    public static readonly EngineCycle TwoStroke = new(1, 1, 0.22f, (0.36f, 0.28f), (0.28f, 0.44f));
}

/// <summary>
/// One cylinder of an <see cref="EngineTone"/>: its crank's offset in the cycle, the exhaust bank it blows into and its pipes' lengths (seconds
/// of sound).
/// </summary>
public readonly record struct EngineCylinderTone(float Offset, int Bank, float Exhaust, float Intake, float Extractor);

/// <summary>
/// What makes <see cref="EngineSynth"/> sound like one engine or another: the cycle, the cylinders and their firing
/// order, the exhaust's pipes and the mix. The defaults are enginesound's default preset, which <see cref="EngineKind.Inline4"/> is; the other
/// kinds are Meitou's tunings of the same model.
/// </summary>
public sealed record EngineTone
{
    /// <summary>
    /// The pipes of enginesound's default preset's cylinders (exhaust, intake, extractor), which every kind's cylinders take in turn.
    /// </summary>
    static readonly (float Exhaust, float Intake, float Extractor)[] Pipes =
    [
        (0.0009583333f, 0.00014583333f, 0.0005833333f), (0.00033333333f, 0.000125f, 0.00175f), (0.00070833333f, 0.00022916666f, 0.0027083333f),
    ];

    public EngineCycle Cycle { get; init; } = EngineCycle.FourStroke;
    public required EngineCylinderTone[] Cylinders { get; init; }
    /// <summary>
    /// The straight pipe from each exhaust bank's collector to the muffler (seconds of sound): banks with pipes of their own lengths keep
    /// their own uneven pulses apart, a V engine's burble.
    /// </summary>
    public float[] BankPipes { get; init; } = [0.006125f];
    /// <summary>
    /// The muffler's chambers (seconds of sound).
    /// </summary>
    public float[] Muffler { get; init; } = [0.00014583333f, 0.0001875f, 0.00020833334f, 0.00025f];
    /// <summary>
    /// The reflection at the far end of a cylinder's exhaust pipe: stronger rings more (a two-stroke's chamber).
    /// </summary>
    public float ExhaustEnd { get; init; } = 0.06f;
    /// <summary>
    /// The levels of the intake, the exhaust and the block's vibration in the mix.
    /// </summary>
    public (float Intake, float Exhaust, float Vibration) Mix { get; init; } = (0.32493597f, 0.63871837f, 0.036345694f);
    public float IntakeNoise { get; init; } = 0.18112472f;
    /// <summary>
    /// The cutoff of the block's vibration (Hz): higher lets the knock through.
    /// </summary>
    public float VibrationCutoff { get; init; } = 92.340775f;
    /// <summary>
    /// The cutoff of a low-pass over the whole mix at idle and at the top speed (Hz, moving between them by the speed; 0: none): a big
    /// engine's dull roar, or a small one's single firings rounded off where they are heard one by one.
    /// </summary>
    public (float Idle, float Top) Cutoff { get; init; }
    /// <summary>
    /// How strongly the piston's motion and the combustion push into the pipes, and how long the combustion takes (share of a cycle).
    /// </summary>
    public (float Piston, float Ignition, float IgnitionTime) Drive { get; init; } = (2.4301765f, 5, 0.06914764f);
    /// <summary>
    /// How much the crank's place wanders (share of a cycle, of low-passed noise).
    /// </summary>
    public float CrankFluctuation { get; init; } = 0.33130914f;
    /// <summary>
    /// The chance a cylinder's combustion is weak at no load, falling to none at full: a two-stroke's stutter off the throttle.
    /// </summary>
    public float Misfire { get; init; }
    /// <summary>
    /// The loudness at no load, as a share of full load's.
    /// </summary>
    public float IdleLoudness { get; init; } = 0.55f;
    /// <summary>
    /// The level that brings this tone's loudness to about <see cref="EngineKind.Inline4"/>'s (measured with tools/EngineSound).
    /// </summary>
    public float Gain { get; init; } = 1;
    /// <summary>
    /// The seconds the engine takes to rev from idle to the top, and to fall back.
    /// </summary>
    public (float Up, float Down) RevSeconds { get; init; } = (1.0f, 1.6f);

    public static EngineTone For(EngineKind kind) => kind switch
    {
        EngineKind.Inline6 => new() { Cylinders = Even(6, 1, 1), CrankFluctuation = 0.15f },
        // 90 and 150 degrees apart in turn, a bank each.
        EngineKind.V6 => new()
        {
            Cylinders = Fired([0, 0.125f, 0.33333334f, 0.45833334f, 0.6666667f, 0.7916667f], [0, 1, 0, 1, 0, 1], 1.1f),
            BankPipes = [0.0055f, 0.0072f],
        },
        // Evenly fired, but two in a row on a bank twice a cycle.
        EngineKind.V8 => new()
        {
            Cylinders = Fired([0, 0.125f, 0.25f, 0.375f, 0.5f, 0.625f, 0.75f, 0.875f], [0, 1, 1, 0, 1, 0, 0, 1], 1.35f),
            BankPipes = [0.0065f, 0.0085f],
            IdleLoudness = 0.6f,
            Gain = 0.85f,
        },
        EngineKind.V10 => new() { Cylinders = Even(10, 2, 0.85f), BankPipes = [0.005f, 0.0058f], CrankFluctuation = 0.2f },
        EngineKind.V12 => new() { Cylinders = Even(12, 2, 0.8f), BankPipes = [0.005f, 0.0055f], CrankFluctuation = 0.12f },
        EngineKind.TwoStrokeTwin => new()
        {
            Cycle = EngineCycle.TwoStroke,
            Cylinders = [new(0, 0, 0.0011f, 0.00012f, 0.0004f), new(0.5f, 0, 0.00115f, 0.00013f, 0.00045f)],
            BankPipes = [0.002f],
            Muffler = [0.0001f, 0.00013f],
            ExhaustEnd = 0.45f,
            IntakeNoise = 0.3f,
            Drive = (1.2f, 5, 0.25f),
            CrankFluctuation = 0.4f,
            Cutoff = (2500, 14000),
            Gain = 3f,
            RevSeconds = (0.6f, 1.0f),
        },
        EngineKind.Diesel => new()
        {
            Cylinders = Even(4, 1, 3f),
            BankPipes = [0.016f],
            Muffler = [0.0006f, 0.00075f, 0.0009f, 0.0011f],
            Mix = (0.15f, 0.65f, 0.2f),
            IntakeNoise = 0.04f,
            VibrationCutoff = 160,
            Drive = (2.4301765f, 7, 0.035f),
            Cutoff = (1400, 1400),
            IdleLoudness = 0.8f,
            Gain = 1.1f,
            RevSeconds = (1.8f, 2.6f),
        },
        // The kinds after the first set are derived from their firing intervals only (a share of the cycle), not tuned by ear.
        EngineKind.Single => new()
        {
            Cylinders = Fired([0], [0], 1.6f),
            BankPipes = [0.009f],
            CrankFluctuation = 0.25f,
            IdleLoudness = 0.7f,
            Gain = 1.3f,
        },
        // 360 degrees between the firings: even.
        EngineKind.ParallelTwin => new() { Cylinders = Even(2, 1, 1.3f), BankPipes = [0.008f], CrankFluctuation = 0.25f, Gain = 1.15f },
        // 45 degrees between the cylinders: 315 then 405 degrees between the firings.
        EngineKind.VTwin => new()
        {
            Cylinders = Fired([0, 0.4375f], [0, 1], 1.4f),
            BankPipes = [0.0075f, 0.0095f],
            CrankFluctuation = 0.25f,
            IdleLoudness = 0.65f,
            Gain = 1.15f,
        },
        // 240 degrees between the firings.
        EngineKind.Inline3 => new() { Cylinders = Even(3, 1, 1.15f), BankPipes = [0.007f], CrankFluctuation = 0.22f, Gain = 1.05f },
        // Firing 1-3-2-4 every 180 degrees, the first two on one side, the others on the other.
        EngineKind.Flat4 => new()
        {
            Cylinders = Fired([0, 0.25f, 0.5f, 0.75f], [0, 0, 1, 1], 1.05f),
            BankPipes = [0.0045f, 0.0062f],
            CrankFluctuation = 0.2f,
        },
        EngineKind.DieselV6 => DieselV(Fired([0, 0.125f, 0.33333334f, 0.45833334f, 0.6666667f, 0.7916667f], [0, 1, 0, 1, 0, 1], 2.1f), [0.0095f, 0.012f], 0.3f, 1),
        EngineKind.DieselV8 => DieselV(Fired([0, 0.125f, 0.25f, 0.375f, 0.5f, 0.625f, 0.75f, 0.875f], [0, 1, 1, 0, 1, 0, 0, 1], 2.3f), [0.0105f, 0.0135f], 0.28f, 0.9f),
        // 90 degrees between the banks on a 72-degree crank: 90 and 54 degrees apart in turn, a bank each.
        EngineKind.DieselV10 => DieselV(Fired([0, 0.125f, 0.2f, 0.325f, 0.4f, 0.525f, 0.6f, 0.725f, 0.8f, 0.925f], [0, 1, 0, 1, 0, 1, 0, 1, 0, 1], 2.2f),
            [0.011f, 0.0125f], 0.24f, 1.1f),
        EngineKind.DieselV12 => DieselV(Even(12, 2, 2.4f), [0.0115f, 0.0125f], 0.18f, 1),
        // Enginesound's default preset: its uneven crank is its roughness.
        _ => new() { Cylinders = Fired([0, 0.12546758f, 0.49961516f, 0.6497125f], [0, 0, 0, 0], 1) },
    };

    /// <summary>
    /// A diesel's muffler chambers (seconds of sound): a truck's, between a car's and the big <see cref="EngineKind.Diesel"/>'s.
    /// </summary>
    static readonly float[] DieselMuffler = [0.0004f, 0.0005f, 0.0006f, 0.00072f];
    /// <summary>
    /// A diesel's mix: little intake (no throttle to hiss through), much of the block's knock.
    /// </summary>
    static readonly (float Intake, float Exhaust, float Vibration) DieselMix = (0.16f, 0.64f, 0.2f);
    /// <summary>
    /// A diesel's combustion: harder and shorter than a petrol engine's, its knock.
    /// </summary>
    static readonly (float Piston, float Ignition, float IgnitionTime) DieselDrive = (2.4301765f, 7, 0.04f);
    const float DieselIntakeNoise = 0.05f, DieselVibrationCutoff = 150, DieselIdleLoudness = 0.75f;
    /// <summary>
    /// The low-pass over a V diesel's mix at idle and at the top (Hz): dull, opening a little as it revs.
    /// </summary>
    static readonly (float Idle, float Top) DieselCutoff = (1700, 2600);
    /// <summary>
    /// A V diesel's heavy flywheel: slower than a petrol engine, quicker than the big <see cref="EngineKind.Diesel"/>.
    /// </summary>
    static readonly (float Up, float Down) DieselRevSeconds = (1.5f, 2.2f);

    /// <summary>
    /// A V diesel of <paramref name="cylinders"/> blowing into a pipe a bank: the layout's firing pattern with a diesel's knock, dull mix and
    /// slow revs.
    /// </summary>
    public static EngineTone DieselV(EngineCylinderTone[] cylinders, float[] bankPipes, float crankFluctuation, float gain) => new()
    {
        Cylinders = cylinders,
        BankPipes = bankPipes,
        Muffler = DieselMuffler,
        Mix = DieselMix,
        IntakeNoise = DieselIntakeNoise,
        VibrationCutoff = DieselVibrationCutoff,
        Drive = DieselDrive,
        Cutoff = DieselCutoff,
        CrankFluctuation = crankFluctuation,
        IdleLoudness = DieselIdleLoudness,
        Gain = gain,
        RevSeconds = DieselRevSeconds,
    };

    /// <summary>
    /// <paramref name="count"/> cylinders fired evenly, on <paramref name="banks"/> banks in turn, their pipes <paramref name="size"/> times
    /// the default's.
    /// </summary>
    public static EngineCylinderTone[] Even(int count, int banks, float size) =>
        Fired([.. Enumerable.Range(0, count).Select(i => (float)i / count)], [.. Enumerable.Range(0, count).Select(i => i % banks)], size);

    /// <summary>
    /// Cylinders at <paramref name="offsets"/> in the cycle on <paramref name="banks"/>, their pipes <paramref name="size"/> times the
    /// default's.
    /// </summary>
    public static EngineCylinderTone[] Fired(float[] offsets, int[] banks, float size) =>
    [
        .. offsets.Select((offset, i) =>
        {
            var (exhaust, intake, extractor) = Pipes[i % Pipes.Length];
            return new EngineCylinderTone(offset, banks[i], exhaust * size, intake * size, extractor * size);
        }),
    ];
}
