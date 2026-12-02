namespace VehicleFramework.Vehicles;

/// <summary>
/// The engines the framework's synthesizer can sound like (README.md "Engine sound"; <see cref="EngineSoundDefinition.Kind"/>).
/// </summary>
public enum EngineKind
{
    /// <summary>
    /// A rough four-stroke inline-four (the framework's first and default sound).
    /// </summary>
    Inline4,
    /// <summary>
    /// A smooth four-stroke inline-six.
    /// </summary>
    Inline6,
    /// <summary>
    /// An odd-firing V6 with an exhaust a bank.
    /// </summary>
    V6,
    /// <summary>
    /// A cross-plane V8, burbling through an exhaust a bank.
    /// </summary>
    V8,
    /// <summary>
    /// A high-revving V10.
    /// </summary>
    V10,
    /// <summary>
    /// A smooth, high-revving V12.
    /// </summary>
    V12,
    /// <summary>
    /// A two-stroke twin, a buggy's or a moped's: ringing, and stuttering off the throttle.
    /// </summary>
    TwoStrokeTwin,
    /// <summary>
    /// A big slow diesel, a bulldozer's or a ship's: knocking, slow to rev.
    /// </summary>
    Diesel,
}
