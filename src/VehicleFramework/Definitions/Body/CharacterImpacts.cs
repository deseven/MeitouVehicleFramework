namespace VehicleFramework.Vehicles;

/// <summary>
/// How a vehicle's body meets characters: below <see cref="MinSpeed"/> of closing speed one no heavier than
/// <see cref="HeavyMass"/> stops against them; faster, or heavier, they take the blunt and cut damage the hit's momentum gives, are knocked out and thrown by the body, the vehicle loses the momentum
/// it gives them, and the driver is taken for their attacker.
/// </summary>
public sealed record CharacterImpacts
{
    /// <summary>
    /// The momentum of the reference hit <see cref="Blunt"/> and <see cref="Cut"/> are given for: 1000 kg closing at 10 m/s (kg x units/s).
    /// </summary>
    public const float ReferenceMomentum = 1000 * 100;
    /// <summary>
    /// The closing speed below which a vehicle no heavier than <see cref="HeavyMass"/> stops against a character instead of hitting it (units per
    /// second; 3 m/s).
    /// </summary>
    public float MinSpeed { get; init; } = 30;
    /// <summary>
    /// The mass (kg) past which no character stops the vehicle: one it closes on at any speed is hit (run over), as at <see cref="MinSpeed"/> at
    /// least. A hit hurts as one of a vehicle this heavy at most (a heavier one does not throw a character harder).
    /// </summary>
    public float HeavyMass { get; init; } = 2000;
    /// <summary>
    /// The blunt damage of the reference hit (<see cref="ReferenceMomentum"/>); a hit's is this times its vehicle's mass times its closing speed over
    /// the reference's, shared over <see cref="Parts"/> body parts. Blunt damage is mostly stun, a share of it permanent (the race's
    /// <c>blunt permanent organ damage</c>).
    /// </summary>
    public float Blunt { get; init; } = 100;
    /// <summary>
    /// The cut damage of the reference hit, scaled and shared as <see cref="Blunt"/>: permanent, and it bleeds.
    /// </summary>
    public float Cut { get; init; }
    /// <summary>
    /// How many body parts a hit spreads its damage over, each chosen as a blow chooses it.
    /// </summary>
    public int Parts { get; init; } = 2;
    /// <summary>
    /// How long a hit character stays knocked out at least (seconds), when the damage did not already down it.
    /// </summary>
    public float KnockOutSeconds { get; init; } = 15;
    /// <summary>
    /// How springy a hit is: a struck body part leaves the body at its speed there plus this share of the closing speed (0: it moves on with the
    /// body, 1: a perfectly elastic hit). The vehicle loses the momentum that throw takes.
    /// </summary>
    public float Bounce { get; init; } = 0.6f;
    /// <summary>
    /// The upward speed a struck body part gets, as a share of the closing speed: the throw's lift.
    /// </summary>
    public float Lift { get; init; } = 0.3f;
}
