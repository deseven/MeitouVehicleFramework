using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A water vehicle's class: what it is in a convoy, whatever its size. A carrier is one the convoy is
/// there to bring across (a ferry, a landing craft).
/// </summary>
public enum HullClass
{
    Small,
    Medium,
    Large,
    Carrier,
}

/// <summary>
/// A water vehicle's hull: how deep it floats, how the water holds it and how fast it turns. Its shape is its <see cref="Form"/> made over the
/// body box, or a mesh of the mod's own (<see cref="HullShape"/>).
/// </summary>
public sealed record WaterHull
{
    /// <summary>
    /// How deep the bottom of the body box floats below the water level at rest (units).
    /// </summary>
    public float Draft { get; init; } = 1.5f;
    /// <summary>
    /// How much harder the water resists it along than the resistance its mass, length and form give (<see cref="HullDynamics.Resistance"/>;
    /// 1: a working hull of its form's): what a hull, or a component on it, adds or takes off (a rough bottom, a fouled screw, a smooth
    /// racing skin). Its speed is the model's outcome, not a figure this is fitted to.
    /// </summary>
    public float Drag { get; init; } = 1;
    /// <summary>
    /// How hard its keel holds it across: the water's drag on its side (its length by its draft) times this over 40 (40: a flat side's
    /// full drag; less, a round hull that slides out in a turn).
    /// </summary>
    public float SideDrag { get; init; } = 40;
    /// <summary>
    /// The fastest its helmsman turns the hull (radians per second), with its way on or under the screw's wash; never lying still with the engine
    /// idle. Only a ceiling: what it makes is its rudder against the water and its inertia (<see cref="HullDynamics"/>).
    /// </summary>
    public float TurnRate { get; init; } = 0.8f;
    /// <summary>
    /// The radius of the tightest arc its helmsman asks for by its way through the water, in body lengths (the screw's wash turns it tighter).
    /// </summary>
    public float TurnLengths { get; init; } = 1;
    /// <summary>
    /// The share of <see cref="TurnRate"/> the screw's wash on the rudder gives while the engine pushes, whatever the hull's speed (0: it
    /// turns only by its way).
    /// </summary>
    public float Wash { get; init; } = 0.5f;
    /// <summary>
    /// The share of its drive's push the screw (or the paddles) gives astern: backing, and braking from way ahead, for which the screw
    /// is turned astern at once (way astern is braked with the whole push). Its speed astern follows from it.
    /// </summary>
    public float Astern { get; init; } = 0.6f;
    /// <summary>
    /// Its class, which gives it its place in a convoy.
    /// </summary>
    public HullClass Class { get; init; } = HullClass.Small;
    /// <summary>
    /// Whether it runs onto the shore: a goal on land is driven on to past the last open water, and a move
    /// ends as soon as the hull touches the ground.
    /// </summary>
    public bool Beaches { get; init; }
    /// <summary>
    /// The roughest sea it lowers its ramp in (<see cref="HullSea.Roughness"/>: the root mean square of the waves' height under it, units): with
    /// its ramp down a hull lies calm, held still among the waves, so it is refused on a rougher sea (the waves are lower near a coast).
    /// </summary>
    public float RampRoughness { get; init; } = DefaultRampRoughness;
    /// <summary>
    /// How fast its driver takes it through a rough sea (<see cref="SeaFeel"/>): the Froude number it keeps under, at a sea's roughness as high
    /// as its waterline is long; with a roughness σ (<see cref="HullSea.Roughness"/>) its speed is held under this times its length times
    /// √(g/σ), where the waves would throw it clear of the water, and it eases off further while they throw it about. Higher for a hull that
    /// takes the waves better, lower for a tender one; 0: its driver never eases off for the sea. The player steering by hand is never held.
    /// </summary>
    public float SeaKeeping { get; init; } = DefaultSeaKeeping;
    /// <summary>
    /// Where its screw is, in the vehicle's space (null: the middle of the body box's bottom at its stern): where it pushes, and how deep it
    /// lies in the water decides how much it pushes (<see cref="Vehicle.Immersion"/>).
    /// </summary>
    public Vector3? Screw { get; init; }
    /// <summary>
    /// Its screw's diameter (units; null: <see cref="HullScrew.DraftShare"/> of its draft, no less than <see cref="HullScrew.LeastDiameter"/>):
    /// what it pushes with from rest (its bollard pull, <see cref="HullScrew"/>) grows with its disc. A small screw on a big engine wastes
    /// power churning the water: it pulls weakly from rest and its hull reaches its speed slowly.
    /// </summary>
    public float? ScrewDiameter { get; init; }
    /// <summary>
    /// The speed its screw is pitched for (units per second; null: one matched to any speed): its push fades toward this speed, where it has
    /// none (<see cref="HullScrew"/>). A low pitch (a tug's) runs out early, a high one keeps pushing at speed.
    /// </summary>
    public float? ScrewPitch { get; init; }
    /// <summary>
    /// How long its screw takes from idle to full (seconds; null: by its size, <see cref="HullDynamics.ResponseOf"/>: about a second for a
    /// skiff, ten and more for a ship). A throttle opens and closes at that rate, and the screw goes astern only once it is back at idle (its
    /// gear shifted there): a big hull is slow to start and slow to stop, as its engine is.
    /// </summary>
    public float? Response { get; init; }
    /// <summary>
    /// Its screws beside the main one (<see cref="Screw"/>, <see cref="ScrewDiameter"/>, <see cref="ScrewPitch"/>), each pushing at its own
    /// place; the engine's power is shared equally among all of them. Two screws off the middle line turn the hull on the spot, one ahead
    /// and one astern.
    /// </summary>
    public IReadOnlyList<ScrewDefinition> MoreScrews { get; init; } = [];
    /// <summary>
    /// Its side thrusters (null: none): what lets it go sideways, turn on the spot with no way on and hold its side against a shore.
    /// A component gives them.
    /// </summary>
    public HullThrusters? Thrusters { get; init; }
    /// <summary>
    /// The shape of the hull the water acts on (<see cref="HullShape"/>), made over the body box: what floats it, rights it, slows its
    /// motion through the water and lifts its bow.
    /// </summary>
    public HullForm Form { get; init; } = new();
    /// <summary>
    /// Its anchors (null: none): what holds it at a spot of its player's choosing, and what a hull with a ramp needs down before it lowers it
    /// (<see cref="VehicleAnchors"/>).
    /// </summary>
    public AnchorGear? Anchors { get; init; }

    /// <summary>
    /// The default <see cref="RampRoughness"/> (units): at the default wave scale it lets a ramp down within a kilometre or so of a coast and on
    /// a lake, not out in the open sea.
    /// </summary>
    public const float DefaultRampRoughness = 1.2f;
    /// <summary>
    /// The default <see cref="SeaKeeping"/>: a 5 m skiff is held to about 45 km/h where the sea's roughness is 1 m (a storm) and is never held
    /// at the default wave scale; a hull of 9 m or more never is at any.
    /// </summary>
    public const float DefaultSeaKeeping = 0.8f;
}
