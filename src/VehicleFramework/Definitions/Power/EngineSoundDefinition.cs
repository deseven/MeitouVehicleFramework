namespace VehicleFramework.Vehicles;

/// <summary>
/// How a vehicle's engine sounds: the engine's speed at idle and flat out (rpm), which the host's engine
/// synthesizer runs between by the throttle and the speed, which engine it sounds like, whether a turbocharger is heard over it, how much
/// louder or softer than the synthesizer's level it is heard (dB) and how far.
/// </summary>
public sealed record EngineSoundDefinition(float IdleRpm, float MaxRpm)
{
    /// <summary>
    /// The engine it sounds like.
    /// </summary>
    public EngineKind Kind { get; init; } = EngineKind.Inline4;
    /// <summary>
    /// The synthesizer's settings instead of <see cref="Kind"/>'s (null: the kind's): a mod's own engine, made from scratch or from a
    /// kind's (<see cref="Audio.EngineTone.For"/> <c>with { ... }</c>).
    /// </summary>
    public Audio.EngineTone? Tone { get; init; }
    /// <summary>
    /// The mod's own sound instead of the synthesizer's (null: the synthesizer), made for the sample rate it is given: generated, or
    /// recorded (<see cref="Audio.SampledEngine"/>).
    /// </summary>
    public Func<int, Audio.IEngineVoice>? Voice { get; init; }
    /// <summary>
    /// Whether a turbocharger is heard over it: a whistle that spins up with the engine, loudest at the top of its speed under load.
    /// </summary>
    public bool Turbo { get; init; }
    /// <summary>
    /// Its loudness against the synthesizer's level (dB; 0 as made).
    /// </summary>
    public float VolumeDb { get; init; }
    /// <summary>
    /// How far it is heard (units; full at the vehicle, falling linearly to silence there): a big engine carries farther.
    /// </summary>
    public float Reach { get; init; } = 1000;
    /// <summary>
    /// The turns of its crank or its shaft for one turn of its driven wheels or its rotor (0: an engine with gears, a clutch and an idle), for
    /// one that turns only with them: a steam engine, a motor. It stands when they do, so its idle rpm may be 0.
    /// </summary>
    public float Direct { get; init; }

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem() => (IdleRpm > 0 || IdleRpm == 0 && Direct > 0) && MaxRpm > IdleRpm && Reach > 0 && Enum.IsDefined(Kind)
            && Direct >= 0 && float.IsFinite(Direct)
        ? null
        : "An engine sound needs a positive idle rpm (0 only for a direct one) under its top rpm, a positive reach and a known kind.";
}
