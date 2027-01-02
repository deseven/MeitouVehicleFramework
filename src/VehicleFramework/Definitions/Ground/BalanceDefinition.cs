namespace VehicleFramework.Vehicles;

/// <summary>
/// A ground vehicle on wheels in one line (a motorcycle, a bicycle), which nothing but its rider keeps upright: the rider leans it into
/// its turns and brings it back from what pushes it over, as far as <see cref="Hold"/> goes; past that it tips, and past
/// <see cref="FallTilt"/> it is down: its riders are thrown and it lies on its side until somebody takes a seat, which stands it up
/// again. Left standing by a rider who got out, it stays upright (its stand). It is meant to fall more than a car does, that is its price
/// (decided by the user), but nine in ten should drive 10 km of rough ground.
/// </summary>
public sealed record BalanceDefinition
{
    /// <summary>
    /// The furthest its rider leans it into a turn (radians from upright; the steering turns no further at speed than this lean holds).
    /// </summary>
    public float MaxLean { get; init; } = 0.6f;
    /// <summary>
    /// How far off its balance its rider still brings it back (radians): the rider's push is what holds its weight leaning that far.
    /// </summary>
    public float Hold { get; init; } = 0.35f;
    /// <summary>
    /// The speed under which its rider's feet help hold it (units per second), and how many times the hold they make it standing
    /// (evenly less up to that speed): at a crawl it is not tipped by what tips it at speed, where only its steering saves it.
    /// </summary>
    public float FeetSpeed { get; init; } = 30;
    public float FeetHold { get; init; } = 3;
    /// <summary>
    /// The tilt past which it is down (radians off upright, 65 degrees; decided by the user: a rider holds on tight). At 50 its rider was
    /// thrown from leans it comes back from, and the body, not on its side yet, rocked back upright without them.
    /// </summary>
    public float FallTilt { get; init; } = 65 * MathF.PI / 180;
    /// <summary>
    /// How quickly its rider leans it (Hz): the lean follows the one wanted at this many turns of what it lacks a second.
    /// </summary>
    public float Frequency { get; init; } = 2;
    /// <summary>
    /// The speeds (units per second) under which a fall does not hurt its riders, and at which it does the crashes' full blunt damage
    /// (<see cref="CrashDefinition.RiderBlunt"/>; more past it).
    /// </summary>
    public float SafeSpeed { get; init; } = 30;
    public float HurtSpeed { get; init; } = 150;

    internal string? Problem() =>
        MaxLean > 0 && FallTilt > MaxLean && FallTilt < MathF.PI / 2 && Hold > 0 && Frequency > 0 && SafeSpeed >= 0 && HurtSpeed > SafeSpeed
            && FeetSpeed >= 0 && FeetHold >= 1
            ? null
            : "A balance needs a positive lean under its fall tilt (under a quarter turn), a positive hold and frequency, a hurt speed over its safe speed, and feet that hold no less than at speed.";
}
