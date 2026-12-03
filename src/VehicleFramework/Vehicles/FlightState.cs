using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What an air vehicle does once it is where it was sent (README.md "Flight"): its menu's choice, saved with it.
/// </summary>
public enum FlightMode : byte
{
    /// <summary>
    /// It lands on the nearest spot that takes it.
    /// </summary>
    Land,

    /// <summary>
    /// It stays in the air there.
    /// </summary>
    Hover,
}

/// <summary>
/// Where an air vehicle is in its flight (README.md "Flight").
/// </summary>
public enum FlightPhase : byte
{
    /// <summary>
    /// Down, its rotor not lifting.
    /// </summary>
    Parked,

    /// <summary>
    /// On the ground while its rotor comes up to speed.
    /// </summary>
    Spool,

    /// <summary>
    /// Rising straight up from where it stood.
    /// </summary>
    Climb,

    /// <summary>
    /// On its way to its goal.
    /// </summary>
    Cruise,

    /// <summary>
    /// Staying where it is in the air (also while it looks for a landing spot and moves over it).
    /// </summary>
    Hover,

    /// <summary>
    /// Coming down onto its landing spot.
    /// </summary>
    Descend,

    /// <summary>
    /// In the air without lift: broken, or nobody at its controls.
    /// </summary>
    Falling,
}

/// <summary>
/// An air vehicle's flight (README.md "Flight"): its mode, its phase, its rotor and what its pilot asks of it this tick
/// (<see cref="FlightPilot"/> sets it, <see cref="FlightDynamics"/> flies it).
/// </summary>
internal sealed class FlightState
{
    /// <summary>
    /// What it does where it was sent.
    /// </summary>
    public FlightMode Mode;
    /// <summary>
    /// Where it is in its flight.
    /// </summary>
    public FlightPhase Phase;
    /// <summary>
    /// Its rotor's speed, 0 standing to 1 up to speed.
    /// </summary>
    public float Rotor;
    /// <summary>
    /// The point it holds over while it rises, hovers or comes down (X and Z).
    /// </summary>
    public Vector3 Station;
    /// <summary>
    /// The heading it holds (radians).
    /// </summary>
    public float Yaw;
    /// <summary>
    /// The goal of its route it last saw (a new one starts a new leg; none: it was stopped or has arrived).
    /// </summary>
    public Vector3? Target;
    /// <summary>
    /// Whether it is to land (its mode's, at the end of a leg; or asked to, <see cref="LandAsked"/>), the spot it found (its origin's X and Z,
    /// the surface's height) and the seconds and tries of its search.
    /// </summary>
    public bool Landing;
    public Vector3? Spot;
    public float SpotClock;
    public int SpotTries;
    /// <summary>
    /// How far off the straight line to its goal its leg heads at first, and to which side (radians).
    /// </summary>
    public float Bend;
    /// <summary>
    /// Whether it is to land where it is as soon as it can (its pilot has an order that takes it out, or a fight).
    /// </summary>
    public bool LandAsked;
    /// <summary>
    /// What the pilot asks this tick: the velocity over the ground (X and Z, units per second) and how fast to rise (negative: to sink).
    /// </summary>
    public Vector2 Velocity;
    public float Rise;
    /// <summary>
    /// The share of the rotor's most lift it gave at the last step (what its engine works at).
    /// </summary>
    public float Lift;
    /// <summary>
    /// Its height over what lies under it at the last tick (units; the ground, the water, a roof, a deck).
    /// </summary>
    public float Above;
    /// <summary>
    /// The way it lurches as its controls are let go (radians about up; null: no lurch waiting): <see cref="FlightDynamics"/> gives
    /// the body that push and tumble once.
    /// </summary>
    public float? Lurch;
    /// <summary>
    /// Ticks in a row most of its wheels stood on something, and ticks it lay still while falling.
    /// </summary>
    public int Down, Still;

    /// <summary>
    /// Whether it is off the ground or about to be: nobody gets in or out as from a standing vehicle, and it does not park.
    /// </summary>
    public bool Airborne => Phase != FlightPhase.Parked;

    /// <summary>
    /// Whether its pilot flies it (its rotor lifts and its attitude is held).
    /// </summary>
    public bool Flown => Phase is FlightPhase.Climb or FlightPhase.Cruise or FlightPhase.Hover or FlightPhase.Descend;
}
