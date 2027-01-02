using Meitou.Game.Audio;

namespace VehicleFramework.Audio;

/// <summary>
/// An engine's sound a mod makes itself (<see cref="Vehicles.EngineSoundDefinition.Voice"/>). <see cref="ISampleStream.Read"/> runs on
/// the audio thread (mono); the host sets the speed and the load from its own thread, so keep them in plain fields.
/// </summary>
public interface IEngineVoice : ISampleStream
{
    /// <summary>
    /// The engine's speed now (rpm, between the definition's idle and top).
    /// </summary>
    float Rpm { set; }
    /// <summary>
    /// How hard it works now, 0 (coasting) to 1 (full throttle).
    /// </summary>
    float Load { set; }
    /// <summary>
    /// How far round its crank is drawn now, 0 to 1 of a turn, going down when it runs backwards. Set once a frame for an engine that turns with its
    /// wheels. What a voice makes is heard some 90 ms later, so one that beats in step runs a phase of its own by its <see cref="Rpm"/> and steers it to
    /// where the crank will be by then.
    /// </summary>
    float Crank { set { } }
    /// <summary>
    /// How hot its boiler is, 0 (cold) to 1 (ready); 1 for any engine without one.
    /// </summary>
    float Heat { set { } }
    /// <summary>
    /// How hard the fire under its boiler burns, 0 (out) to 1 (all it can, as while it heats up).
    /// </summary>
    float Fire { set { } }
}

/// <summary>
/// A sound a mod makes itself that is played once (a horn's beep, a breakdown, an explosion): it says how long it lasts, and reads as
/// silence after that. Threads as <see cref="IEngineVoice"/>.
/// </summary>
public interface IOneShot : ISampleStream
{
    /// <summary>
    /// How long it sounds (seconds).
    /// </summary>
    float Seconds { get; }
}

/// <summary>
/// A rotor's sound a mod makes itself (<see cref="Vehicles.RotorSoundDefinition.Voice"/>); threads as <see cref="IEngineVoice"/>.
/// </summary>
public interface IRotorVoice : ISampleStream
{
    /// <summary>
    /// The rotor's speed now, 0 (standing) to 1 (full).
    /// </summary>
    float Speed { set; }
    /// <summary>
    /// The share of its full lift it makes now, 0 to 1.
    /// </summary>
    float Lift { set; }
}

/// <summary>
/// A spinning weapon's sound a mod makes itself (<see cref="Vehicles.SpinSoundDefinition.Voice"/>); threads as <see cref="IEngineVoice"/>.
/// </summary>
public interface ISpinVoice : ISampleStream
{
    /// <summary>
    /// Its spin now, 0 (standing) to 1 (full).
    /// </summary>
    float Spin { set; }
    /// <summary>
    /// The shots a second it fires now (0: it does not fire).
    /// </summary>
    float Rate { set; }
}
