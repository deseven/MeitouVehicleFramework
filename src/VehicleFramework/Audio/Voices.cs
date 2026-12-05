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
