using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What a stage on a carrier's deck is (<see cref="DeckTrip"/>).
/// </summary>
internal enum DeckTripKind : byte
{
    /// <summary>
    /// Aboard, over a ramp to a place on the deck.
    /// </summary>
    Board,
    /// <summary>
    /// Off the deck, over a ramp.
    /// </summary>
    Leave,
    /// <summary>
    /// About on the deck, to another place on it.
    /// </summary>
    Move,
}

/// <summary>
/// A ground vehicle's trip aboard, off or about on a carrier's deck (<see cref="VehicleDeckRoutes"/>, <see cref="VehicleRoute.Trip"/>): kept
/// with the order's goal, not saved (a route is not).
/// </summary>
internal sealed class DeckTrip
{
    public VehicleId Carrier;
    public DeckTripKind Kind;
    /// <summary>
    /// The ramp it goes over (-1: none yet, or none on a move about the deck), and its lane's place across it (the ramp's frame).
    /// </summary>
    public int Ramp;
    public float Across;
    /// <summary>
    /// Its place in line for its ramp (aboard: how many were on their way to it before).
    /// </summary>
    public int Queue;
    /// <summary>
    /// Whether it drives its leg (<see cref="Leg"/>): the deck is taken until it ends.
    /// </summary>
    public bool Driving;
    /// <summary>
    /// The leg's points in the carrier's space.
    /// </summary>
    public Vector3[] Leg = [];
    /// <summary>
    /// The way its leg is driven (1 ahead, -1 backing).
    /// </summary>
    public sbyte Way;
    /// <summary>
    /// Whether it turns about on the deck pose by pose (<see cref="DeckTurns"/>), a leg at a time, each planned again from where the one before
    /// ended; how many times it was; whether its leg now goes out past a ramp's foot (the last).
    /// </summary>
    public bool Turning, Out;
    public int Replans;
    /// <summary>
    /// How many times it was driven along its lane to face the ramp.
    /// </summary>
    public int Lineups;
    /// <summary>
    /// A turn about's legs still to drive.
    /// </summary>
    public List<TurnLeg> Rest = [];

    /// <summary>
    /// A leg of a turn about: its points (the carrier's space), the way it is driven and the way the body faces where it starts.
    /// </summary>
    public readonly record struct TurnLeg(Vector3[] Points, sbyte Way, Vector2 Facing);
    /// <summary>
    /// Where its body will stand at the leg's end aboard or about (solid for the others' ways while it drives there).
    /// </summary>
    public DeckWays.Footprint Spot;
    /// <summary>
    /// The seconds it has waited blocked in for others to make way.
    /// </summary>
    public float Waited;
    /// <summary>
    /// The tick from which on it looks for its way on the deck again (<see cref="DeckTraffic.Later"/>; 0: any).
    /// </summary>
    public long Again;
    /// <summary>
    /// How many times no way was found to its approach point, each one brought nearer the ramp's foot (<see cref="VehicleDeckRoutes.Closer"/>).
    /// </summary>
    public int Closer;
}
