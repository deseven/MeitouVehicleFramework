namespace VehicleFramework.Vehicles;

/// <summary>
/// Steering by the two sides' drive instead of turning wheels (a tracked vehicle's, a skid loader's): the driver's steering asks for a turn
/// rate, and the driven wheels of one side push ahead and those of the other hold back (brake, or push backwards) until the body turns at
/// it, within the engine's power, the brakes and the grip. It turns on the spot. The wheels are dragged sideways through every turn, which
/// the ground resists.
/// </summary>
public sealed record SkidSteering
{
    /// <summary>
    /// The fastest it turns (radians per second), where its drive and the ground allow it.
    /// </summary>
    public float TurnRate { get; init; } = 0.9f;
    /// <summary>
    /// The share of a wheel's grip that resists its being dragged sideways by the body's turn (a long sole scrubs; the body's own slide
    /// sideways is held with all of the grip). Higher turns harder and needs more of the drive; at 1 a long vehicle hardly turns.
    /// At the default it turns well while its wheels reach no further fore and aft than about three times the distance between its sides, at 0.6
    /// not twice.
    /// </summary>
    public float Scrub { get; init; } = 0.3f;
}
