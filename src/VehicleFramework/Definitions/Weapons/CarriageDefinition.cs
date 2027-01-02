using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A mount that aims, as data: a turret of two joints, each within its limits and no faster than <see cref="TurnRate"/>: it turns about
/// the up axis through <see cref="Pivot"/> and then tilts about the axis across through <see cref="Elbow"/>. What stands on it rides the
/// tilting frame. A station's own (an arm that carries guns,
/// <see cref="WeaponStationDefinition.Carriage"/>) or a weapon's (the pintle it stands on by itself, <see cref="WeaponDefinition.Carriage"/>).
/// Its limits are its dead zones: a target outside them is not shot at.
/// </summary>
public sealed record CarriageDefinition
{
    /// <summary>
    /// The point the first joint's axis goes through, in the station's space (units; the station's own point: zero).
    /// </summary>
    public Vector3 Pivot { get; init; }
    /// <summary>
    /// The point the second joint's axis goes through, from <see cref="Pivot"/> in the first joint's frame: the origin of what rides the
    /// carriage.
    /// </summary>
    public Vector3 Elbow { get; init; }
    /// <summary>
    /// How far it turns from the way the station faces, to the left (toward -x) and to the right (radians, each 0 to pi; pi both: all round).
    /// </summary>
    public float Left { get; init; } = MathF.PI;
    public float Right { get; init; } = MathF.PI;
    /// <summary>
    /// How far it tilts down and up from level (radians, each 0 to half pi).
    /// </summary>
    public float Down { get; init; } = 0.35f;
    public float Up { get; init; } = 1;
    /// <summary>
    /// The fastest it turns and tilts (radians a second). A weapon may say its own (<see cref="WeaponFacts.TurnRate"/>).
    /// </summary>
    public float TurnRate { get; init; } = 1.5f;
    /// <summary>
    /// What is drawn of it: fixed in the station's space, moving with its turn and moving with its tilt, each with its joint's frame (the first
    /// joint's origin the <see cref="Pivot"/>, the second's the <see cref="Elbow"/>): its turning parts at the pivot and its tilting ones,
    /// carried by them, at the elbow. A part's <see cref="VehiclePart.Motion"/> is not read here.
    /// </summary>
    public IReadOnlyList<VehiclePart> Fixed { get; init; } = [];
    public IReadOnlyList<VehiclePart> Turning { get; init; } = [];
    public IReadOnlyList<VehiclePart> Tilting { get; init; } = [];
    internal string? Problem()
    {
        if (!(Left >= 0 && Left <= MathF.PI) || !(Right >= 0 && Right <= MathF.PI)) return "A carriage turns 0 to pi to each side.";
        if (!(Down >= 0 && Down <= MathF.PI / 2) || !(Up >= 0 && Up <= MathF.PI / 2)) return "A carriage tilts 0 to half pi down and up.";
        if (!(TurnRate > 0) || !float.IsFinite(TurnRate)) return "A carriage needs a turn rate.";

        return float.IsFinite(Pivot.LengthSquared() + Elbow.LengthSquared()) ? null : "A carriage needs finite pivots.";
    }
}
