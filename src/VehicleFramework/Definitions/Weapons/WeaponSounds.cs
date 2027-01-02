using VehicleFramework.Audio;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How a shot sounds (<see cref="ShotSoundDefinition.Kind"/>).
/// </summary>
public enum ShotKind : byte
{
    /// <summary>
    /// A gun's report (<see cref="ShotSoundDefinition.Calibre"/>).
    /// </summary>
    Gun,
    /// <summary>
    /// A rocket's launch: a short whoosh, deeper and longer the bigger its calibre.
    /// </summary>
    Rocket,
}

/// <summary>
/// A spinning weapon's continuous sound (<see cref="WeaponDefinition.SpinSound"/>): the framework's synthesized motor and firing buzz, or the
/// mod's own voice (<see cref="ISpinVoice"/>).
/// </summary>
public sealed record SpinSoundDefinition
{
    /// <summary>
    /// The motor's whine at full spin (Hz): it rises from a growl with the spin.
    /// </summary>
    public float MotorHz { get; init; } = 220;
    /// <summary>
    /// The size of its shots as heard (as <see cref="ShotSoundDefinition.Calibre"/>; a rotary gun's smaller rounds are under 1).
    /// </summary>
    public float Calibre { get; init; } = 0.6f;
    /// <summary>
    /// How loud it is (dB over the framework's level) and how far it is heard (units).
    /// </summary>
    public float VolumeDb { get; init; }
    public float Reach { get; init; } = 4000;
    /// <summary>
    /// The mod's own sound (null: the framework's), made when the weapon starts to be heard: given the sample rate.
    /// </summary>
    public Func<int, ISpinVoice>? Voice { get; init; }
}

/// <summary>
/// A weapon's mechanism as it is heard (<see cref="WeaponDefinition.Mechanism"/>), the framework's synthesized sounds: a round sliding home
/// and locking, and an electric motor's hum at <see cref="MotorHz"/>.
/// </summary>
public sealed record MechanismSoundDefinition
{
    public float MotorHz { get; init; } = 95;
    /// <summary>
    /// The size of what is loaded as heard (1: a light rocket; more is heavier and slower).
    /// </summary>
    public float Size { get; init; } = 1;
    /// <summary>
    /// How loud they are (dB over the framework's level) and how far they are heard (units).
    /// </summary>
    public float VolumeDb { get; init; } = -6;
    public float Reach { get; init; } = 1200;
}

/// <summary>
/// A shot's sound (<see cref="WeaponDefinition.Sound"/>): the framework's synthesized gunshot for a gun of <see cref="Calibre"/>, or the
/// mod's own voice.
/// </summary>
public sealed record ShotSoundDefinition
{
    /// <summary>
    /// The gun's size as it is heard: 1 a heavy machine gun, less a lighter and sharper one, more a cannon's deeper and longer shot.
    /// </summary>
    public float Calibre { get; init; } = 1;
    /// <summary>
    /// What the framework's sound is: a gun's report or a rocket's whoosh.
    /// </summary>
    public ShotKind Kind { get; init; }
    /// <summary>
    /// How loud it is (dB over the framework's level) and how far it is heard (units).
    /// </summary>
    public float VolumeDb { get; init; }
    public float Reach { get; init; } = 4000;
    /// <summary>
    /// The mod's own sound for a shot (null: the framework's), made for each shot heard: given the sample rate.
    /// </summary>
    public Func<int, IOneShot>? Voice { get; init; }
}
