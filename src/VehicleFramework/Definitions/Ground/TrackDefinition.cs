using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A track unit: a belt of <see cref="Links"/> links running round its <see cref="Wheels"/> as far as the wheel it stands for rolls. Drawn
/// in that wheel's space (its hub the origin, its axle along x); a mirrored wheel's unit is turned half round with its frame. A long belt
/// (<see cref="Long"/>: some of its wheels ride other wheels of the vehicle) is the body's instead: drawn from its wheel's mount, neither
/// steered, dropped nor turned round, with no frame (the body's parts have it), bending where the wheels it rides rise and drop.
/// </summary>
/// <param name="Link">One link's mesh: its origin on the belt's line, its outer face toward its y, its length along its z.</param>
public sealed record TrackDefinition(string Link)
{
    /// <summary>
    /// The wheels the belt runs round, in order round the unit (either way), each on the outside of the loop: a sprocket, the idlers.
    /// </summary>
    public IReadOnlyList<TrackWheel> Wheels { get; init; } = [];
    /// <summary>
    /// How many links the belt has, spread evenly over its length.
    /// </summary>
    public int Links { get; init; } = 24;
    /// <summary>
    /// How far outside the wheels' rims the links' origins run (units).
    /// </summary>
    public float Lift { get; init; }
    /// <summary>
    /// Whether the belt runs over several of the vehicle's wheels (<see cref="TrackWheel.Rides"/>).
    /// </summary>
    public bool Long => Wheels.Any(w => w.Rides is not null);

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Link) || Links < 1) return "A track needs its link's mesh and at least one link.";
        if (Wheels.Count < 2 || Wheels.Any(w => !(w.Radius > 0)) || !(Lift >= 0)) return "A track runs round at least two wheels of a positive radius.";

        return null;
    }
}

/// <summary>
/// One of the wheels a track's belt runs round: its centre in the unit's side view (X forward, Y up from the hub) and its radius.
/// </summary>
public sealed record TrackWheel(Vector2 Centre, float Radius)
{
    /// <summary>
    /// Its mesh (its axle along the mesh's x, its origin on it), turned with the belt; null: none drawn (a part of the frame).
    /// </summary>
    public string? Mesh { get; init; }
    /// <summary>
    /// The vehicle's wheel (its index) whose hub this one sits on, following its suspension, <see cref="TrackWheel.Centre"/> then set off from
    /// that hub; null: fixed in the unit. A belt with such a wheel is a long one (<see cref="TrackDefinition.Long"/>).
    /// </summary>
    public int? Rides { get; init; }
}
