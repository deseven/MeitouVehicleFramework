using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A hull's anchors (<see cref="WaterHull.Anchors"/>, <see cref="VehicleAnchors"/>), all alike: let go, each runs out of its place to its hawse,
/// falls from there to the bed under it and digs in by half its <see cref="Size"/>, then holds the hull on its chain as a leash of
/// <see cref="Leash"/> round it, measured across the water from its hawse (<see cref="Tether"/>); weighed, it is hauled back up to its hawse and
/// into its place. Its looks are drawn from <see cref="Mesh"/> and <see cref="Link"/> at its <see cref="Scale"/>.
/// </summary>
public sealed record AnchorGear
{
    /// <summary>
    /// Where each anchor is: one or more, anywhere on the hull (a stern anchor too).
    /// </summary>
    public IReadOnlyList<AnchorPlace> Places { get; init; } = [];
    /// <summary>
    /// The anchor's mesh: its origin at its shackle (where the chain bears), its shank along its -y. Empty: none drawn.
    /// </summary>
    public string Mesh { get; init; } = "";
    /// <summary>
    /// The scale the anchor and its chain are drawn at.
    /// </summary>
    public float Scale { get; init; } = 1;
    /// <summary>
    /// How far the anchor reaches from its shackle to its crown, at its <see cref="Scale"/> (units): it digs into the bed by half of it.
    /// </summary>
    public float Size { get; init; } = 10;
    /// <summary>
    /// One link of the chain's mesh (null: none drawn): its origin in its middle, its length along its z (every other link is drawn turned a
    /// quarter about it); and how far apart the links' origins lie along the chain (units at scale 1: drawn at <see cref="Scale"/> times it).
    /// </summary>
    public string? Link { get; init; }
    public float LinkPitch { get; init; } = 3;
    /// <summary>
    /// How deep its chain reaches from the hawse down to the bed (units): the anchor is not let go over a deeper bed.
    /// </summary>
    public float ChainLength { get; init; } = 300;
    /// <summary>
    /// How far its hawse goes freely across the water from over the anchor before the chain holds it (units; null: the hull's beam, its body
    /// box's width). It does not depend on the depth (decided by the user): a ship keeps its chain at the length that holds it so near.
    /// </summary>
    public float? Leash { get; init; }
    /// <summary>
    /// How fast a let-go anchor falls at most, in the air and through the water alike (units per second): its chain runs out over the
    /// windlass' brake, it does not fall freely.
    /// </summary>
    public float SinkSpeed { get; init; } = 12;
    /// <summary>
    /// How fast it is hauled up when weighed, and runs out of its place to its hawse and back in (units per second).
    /// </summary>
    public float HaulSpeed { get; init; } = 20;
    /// <summary>
    /// The most seconds apart its anchors are let go after the order (each its own random share of it, so several go at random intervals;
    /// the first goes at once).
    /// </summary>
    public float LetGoSpread { get; init; } = 3;

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem()
    {
        if (Places.Count == 0 || Places.Any(p => p is null || !float.IsFinite(p.Hawse.LengthSquared()) || p.Stowed is { } s && !float.IsFinite(s.LengthSquared())))
            return "Anchors need at least one place, each with a finite hawse.";
        if (Mesh is null || !(Size > 0 && float.IsFinite(Size)) || !(Scale > 0 && float.IsFinite(Scale)))
            return "An anchor needs a mesh (empty: none), a positive size and a positive scale.";
        if (Link is not null && (string.IsNullOrWhiteSpace(Link) || !(LinkPitch > 0))) return "A chain's link needs a mesh and a positive pitch.";
        if (!(ChainLength > 0 && float.IsFinite(ChainLength)) || Leash is { } leash && !(leash > 0 && float.IsFinite(leash)))
            return "An anchor's chain length and leash must be positive.";
        if (!(SinkSpeed > 0 && HaulSpeed > 0 && LetGoSpread >= 0 && float.IsFinite(LetGoSpread)))
            return "An anchor's sink and haul speeds must be positive, its let-go spread not negative.";

        return null;
    }
}

/// <summary>
/// Where one of a hull's anchors is (<see cref="AnchorGear.Places"/>): <paramref name="Hawse"/> is where its chain leaves the hull, in the
/// vehicle's space (units): the line's point on the body (<see cref="Tether.Local"/>), and where the anchor hangs from as it is let go.
/// </summary>
public sealed record AnchorPlace(Vector3 Hawse)
{
    /// <summary>
    /// Where the stowed anchor's shackle is, in the vehicle's space (null: at the hawse). One stowed in a hawse pipe lies back from the hawse
    /// along its +y: let go, it first runs out along its -y until its shackle is at the hawse; hauled, it ends going back in.
    /// </summary>
    public Vector3? Stowed { get; init; }
    /// <summary>
    /// The stowed anchor's turn: the mesh's axes to the vehicle's.
    /// </summary>
    public Quaternion StowedRotation { get; init; } = Quaternion.Identity;

    /// <summary>
    /// Where the stowed anchor's shackle is, in the vehicle's space.
    /// </summary>
    internal Vector3 Shackle => Stowed ?? Hawse;
}
