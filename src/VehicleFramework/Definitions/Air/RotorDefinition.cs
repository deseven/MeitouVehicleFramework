using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What turns a drawn rotor (<see cref="RotorDefinition.Drive"/>).
/// </summary>
public enum RotorDrive : byte
{
    /// <summary>
    /// The lifting rotor's speed: turning whenever the machine runs.
    /// </summary>
    Lift,

    /// <summary>
    /// An airship's push along its nose: turning only while it pushes, the other way round to push back.
    /// </summary>
    Thrust,

    /// <summary>
    /// An airship's turn about its height: turning only while it turns its nose, one way or the other.
    /// </summary>
    Turn,
}

/// <summary>
/// A rotor drawn turning with an air vehicle: its mesh, its hub's place in the vehicle's space and the
/// axis it turns about, at <see cref="Rpm"/> when up to speed.
/// </summary>
/// <param name="Mesh">The rotor's mesh, its origin at the hub's middle.</param>
/// <param name="Position">Where its hub sits in the vehicle's space.</param>
/// <param name="Axis">The axis it turns about, in the vehicle's space (not normalised).</param>
public sealed record RotorDefinition(string Mesh, Vector3 Position, Vector3 Axis)
{
    /// <summary>
    /// Its turns a minute when up to speed.
    /// </summary>
    public float Rpm { get; init; } = 260;
    /// <summary>
    /// How many blades it has, evenly round its hub (the drawing keeps a fast one's steps between frames under what would show it
    /// standing or turning backwards).
    /// </summary>
    public int Blades { get; init; } = 3;
    /// <summary>
    /// What turns it.
    /// </summary>
    public RotorDrive Drive { get; init; }
}

/// <summary>
/// How an air vehicle's rotor sounds: its blades' beat on top of the engine sound.
/// </summary>
public sealed record RotorSoundDefinition
{
    /// <summary>
    /// The blades of the rotor heard and its turns a minute when up to speed (the beat is their product).
    /// </summary>
    public int Blades { get; init; } = 3;
    public float Rpm { get; init; } = 260;
    /// <summary>
    /// Its loudness (dB on top of the mix) and how far it is heard (units, as an engine sound's).
    /// </summary>
    public float VolumeDb { get; init; }
    public float Reach { get; init; } = 2500;
    /// <summary>
    /// What its beat is made of (null: the default, a light machine's).
    /// </summary>
    public Audio.RotorTone? Tone { get; init; }
    /// <summary>
    /// The mod's own sound instead of the synthesizer's (null: the synthesizer), made for the sample rate it is given.
    /// </summary>
    public Func<int, Audio.IRotorVoice>? Voice { get; init; }
}
