using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// One of a vehicle's slots with the component installed in it (null: empty).
/// </summary>
public readonly record struct SlotView(SlotDefinition Slot, ComponentDefinition? Component);

/// <summary>
/// One of a vehicle's ramps as the display reads it: how far it is lowered (0 raised, 1 lowered), whether it is going down or down, and its fit
/// to the ground (<see cref="VehicleSnapshot.RampFit"/>).
/// </summary>
public readonly record struct RampView(float Lowered, bool Down, float Fit)
{
    /// <summary>
    /// Whether it is fully down and staying down.
    /// </summary>
    public bool Open => Down && Lowered >= 1;
}

/// <summary>
/// What a vehicle that can tow or be towed is coupled to (<see cref="VehicleDefinition.Hitch"/>, <see cref="VehicleDefinition.Drawbar"/>).
/// </summary>
/// <param name="TowedBy">The one that tows it (<see cref="VehicleId.None"/>: none).</param>
/// <param name="Tows">The one it tows (none: none).</param>
/// <param name="Head">The one that pulls the whole train: itself when nothing tows it.</param>
public sealed record CouplingView(VehicleId TowedBy, VehicleId Tows, VehicleId Head)
{
    /// <summary>
    /// The one <see cref="CoupleVehicle"/> would attach to it now: near enough, both standing (none: none).
    /// </summary>
    public VehicleId Offer { get; init; } = VehicleId.None;
    /// <summary>
    /// Whether the train's lamps are on by night: somebody drives its head, whose own are not switched off (<see cref="VehicleSnapshot.LightsLit"/>).
    /// </summary>
    public bool Lit { get; init; }
    /// <summary>
    /// Why it can't be detached from the one that tows it now (the player's text; null: it can, or nothing tows it).
    /// </summary>
    public string? Refusal { get; init; }
    /// <summary>
    /// Where its drawbar points, and how far that is raised from where it is modelled (radians; <see cref="PartInput.DrawbarTurn"/>,
    /// <see cref="PartInput.DrawbarTilt"/>).
    /// </summary>
    public float Turn { get; init; }
    public float Tilt { get; init; }
}

/// <summary>
/// Where one of a hull's anchors is (<see cref="VehicleAnchors"/>).
/// </summary>
public enum AnchorPhase : byte
{
    /// <summary>
    /// In its place on the hull (<see cref="AnchorPlace.Stowed"/>).
    /// </summary>
    Stowed,
    /// <summary>
    /// Still in its place, about to be let go (each anchor waits its own while after the order).
    /// </summary>
    Waiting,
    /// <summary>
    /// Falling to the bed.
    /// </summary>
    Falling,
    /// <summary>
    /// On the bed, dug in: its chain holds the hull.
    /// </summary>
    Down,
    /// <summary>
    /// Being hauled up to its place: hanging under the hawse on the line still out, then running into its place.
    /// </summary>
    Hauling,
    /// <summary>
    /// Still on the bed while its line is hauled in, until it breaks out (and is <see cref="Hauling"/>): the hull is free to go, and one that lies
    /// still is drawn over the anchor by the shortening line.
    /// </summary>
    Heaving,
}

/// <summary>
/// One of a hull's anchors as the display draws it (<see cref="AnchorGear"/>), all in the world (units): its phase; where its shackle is
/// (<see cref="AnchorGear.Mesh"/>'s origin) and its turn (in or running out of its place: its place's on the hull; out of it: hanging, its shank
/// down, turned about the up as the hull was when it was let go; down: lying on the bed with its shank pointing away from the hull and down into
/// the bed, its crown half its size under it); where the chain leaves the hull (<see cref="AnchorPlace.Hawse"/>); the chain paid out (0 in or
/// running out of its place, where none is drawn; falling the straight way from the hawse to the shackle; hauled the line still out; down from the hawse to the
/// anchor and on to the leash's reach, which hangs slack between them while the hull lies within its reach); how taut the chain is (0 slack to
/// 1 holding the hull at its reach; 1 while it is hauled); and how far it is out of its place (<see cref="AnchorPlace.Stowed"/>: 0 stowed, 1 its
/// shackle at the hawse and beyond).
/// </summary>
public readonly record struct AnchorView(AnchorPhase Phase, Vector3 Position, Quaternion Rotation, Vector3 Hawse, float Chain, float Tension, float Out);

/// <summary>
/// An inventory of a vehicle as the display gets it (<see cref="VehicleSnapshot.Stores"/>).
/// </summary>
/// <param name="Key">Its container's key.</param>
/// <param name="Ammo">Whether it is the ammo store.</param>
/// <param name="Width">Its grid's width (cells).</param>
/// <param name="Height">Its grid's height (cells).</param>
/// <param name="Taken">How many of its cells items take.</param>
/// <param name="Weight">What it holds weighs, as the vehicle's load counts it (kg).</param>
public readonly record struct StoreView(string Key, bool Ammo, int Width, int Height, int Taken, float Weight)
{
    public int Cells => Width * Height;
}
