using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A ground vehicle's braces (<see cref="VehicleDefinition.Braces"/>): legs that come down to the ground from the standing vehicle and then push
/// it upright, those on its low side reaching out farther. By the driver's order (<see cref="BraceOrder"/>), and by themselves when it docks at a
/// wall (<see cref="DockOrder"/>). The vehicle drives only with them drawn in: an order to drive draws them in first, once its ramps are up.
/// </summary>
/// <param name="Legs">The legs. They are what is drawn, and how far they reach is how far the vehicle can be raised.</param>
/// <param name="Reach">How far a leg reaches at most from where it is mounted to the ground (units). Where one would have to reach farther to
/// stand the vehicle upright, it is straightened as far as they do reach.</param>
public sealed record BracesDefinition(IReadOnlyList<BraceLeg> Legs, float Reach)
{
    /// <summary>
    /// The seconds the braces take to come down and straighten the vehicle, and to let it down again.
    /// </summary>
    public float Seconds { get; init; } = 6;
    /// <summary>
    /// How far a leg stands out from its mount while it is drawn in (units; 0: out of sight in the body).
    /// </summary>
    public float DrawnIn { get; init; }

    /// <summary>
    /// How far to either side they can push the vehicle while they raise it (units): docking at a wall, it is brought before the gap its ramp fits
    /// through though it came to stand beside it (0: it is raised where it stands).
    /// </summary>
    public float Shift { get; init; }

    /// <summary>
    /// What is wrong with it (null: nothing).
    /// </summary>
    internal string? Problem() =>
        Legs.Count == 0 ? "Braces need at least one leg."
        : !(Reach > 0) || !(Seconds > 0) ? "The braces' reach and time must be positive."
        : !(DrawnIn >= 0 && DrawnIn < Reach) ? "A brace drawn in must stand out less than it reaches."
        : !(Shift >= 0 && Shift < Reach) ? "The braces' shift must be less than they reach."
        : null;
}

/// <summary>
/// One of a vehicle's braces (<see cref="BracesDefinition"/>).
/// </summary>
/// <param name="Mount">Where it leaves the body, in the vehicle's space (units).</param>
public sealed record BraceLeg(Vector3 Mount)
{
    /// <summary>
    /// Its rod's mesh: one unit long from its origin, the mount, down its -y, and made as long as the leg reaches (null: not drawn).
    /// </summary>
    public string? Rod { get; init; }
    /// <summary>
    /// The mesh of the sleeve its rod slides out of, made as the rod is, and the share of the leg's length it covers from the mount down (null: none).
    /// </summary>
    public string? Sleeve { get; init; }
    public float SleeveShare { get; init; } = 0.5f;
    /// <summary>
    /// Its foot's mesh, its origin in the middle of its sole (null: none).
    /// </summary>
    public string? Foot { get; init; }
}
