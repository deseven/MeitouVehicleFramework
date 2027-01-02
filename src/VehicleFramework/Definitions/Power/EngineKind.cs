namespace VehicleFramework.Vehicles;

/// <summary>
/// The engines the framework's synthesizer can sound like (<see cref="EngineSoundDefinition.Kind"/>).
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
    /// <summary>
    /// A four-stroke single, a small bike's or a pump's: one firing in two turns, a thump with gaps (untuned).
    /// </summary>
    Single,
    /// <summary>
    /// A four-stroke parallel twin with a 360-degree crank: two even firings, a steady beat (untuned).
    /// </summary>
    ParallelTwin,
    /// <summary>
    /// A 45-degree V-twin: two firings close together, then a long gap, the uneven beat of a cruiser (untuned).
    /// </summary>
    VTwin,
    /// <summary>
    /// A four-stroke inline-three: three even firings, a light thrum (untuned).
    /// </summary>
    Inline3,
    /// <summary>
    /// A flat-four, a boxer: even firings, two on each side in turn, burbling through uneven pipes (untuned).
    /// </summary>
    Flat4,
    /// <summary>
    /// A truck's or a tank's V6 diesel: the V6's uneven beat with a diesel's knock, low-revving and slow to rev. As the V diesels after it, made
    /// for about 600 to 2800 rpm (untuned).
    /// </summary>
    DieselV6,
    /// <summary>
    /// A V8 diesel: the cross-plane burble, knocking and heavy.
    /// </summary>
    DieselV8,
    /// <summary>
    /// A 90-degree V10 diesel: odd-firing, a lumpy heavy drone.
    /// </summary>
    DieselV10,
    /// <summary>
    /// A V12 diesel, a tank's: even and deep, the knock running together into a growl.
    /// </summary>
    DieselV12,
}
