namespace VehicleFramework.Vehicles;

/// <summary>
/// How a vehicle's horn sounds: a beep of two buzzing notes, <see cref="Pitch"/> and
/// <see cref="Pitch"/> times <see cref="Interval"/>, each with <see cref="Harmonics"/> harmonics; its loudness and how far it is heard.
/// The default is a car's twin horn.
/// </summary>
public sealed record HornDefinition
{
    /// <summary>
    /// The lower note (Hz): a ship's horn low, a small car's high.
    /// </summary>
    public float Pitch { get; init; } = 420;
    /// <summary>
    /// The upper note over the lower (1: one note; 1.25 a major third, as a car's twin horn; 1.5 a fifth).
    /// </summary>
    public float Interval { get; init; } = 1.25f;
    /// <summary>
    /// How many harmonics each note has (the k-th at 1 / k): more is brassier, fewer purer (1: a sine).
    /// </summary>
    public int Harmonics { get; init; } = 8;
    /// <summary>
    /// The mod's own beep instead of the synthesizer's (null: the synthesizer), made for the sample rate it is given; silence once it
    /// is over (<see cref="Audio.Samples.Once"/> for a recorded one).
    /// </summary>
    public Func<int, Audio.IOneShot>? Voice { get; init; }
    /// <summary>
    /// Its loudness against the synthesizer's level (dB; 0 as made).
    /// </summary>
    public float VolumeDb { get; init; }
    /// <summary>
    /// How far it is heard (units; full at the vehicle, falling linearly to silence there).
    /// </summary>
    public float Reach { get; init; } = 1500;
}
