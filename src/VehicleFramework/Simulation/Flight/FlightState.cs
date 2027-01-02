using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What an air vehicle does once it is where it was sent: its menu's choice, saved with it.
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
/// Where an air vehicle is in its flight.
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

    /// <summary>
    /// Broken in the air, its pilot still at the controls: coming down where it can stop, as softly as its failing engine lets it.
    /// </summary>
    Emergency,

    /// <summary>
    /// In the air on its gas with nobody at its controls (<see cref="GasLift"/>): it hangs where it is, or sinks if it is broken.
    /// </summary>
    Adrift,
}

/// <summary>
/// An air vehicle's flight: its mode, its phase, its rotor and what its pilot asks of it this tick
/// (<see cref="FlightPilot"/> sets it, <see cref="FlightDynamics"/> flies it).
/// </summary>
internal sealed class FlightState
{
    public FlightMode Mode;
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
    /// The station its search goes round, and how many likely spots of this round of it were judged already (a search waits for
    /// the scene round a likely spot and goes on from there).
    /// </summary>
    public Vector3 SpotRound;
    public int SpotJudged;
    /// <summary>
    /// The point its landing spot is looked for round, when it came with others (the order's point: they land together by it,
    /// not each by its own place); null: its own station.
    /// </summary>
    public Vector3? Together;
    public float DescendFor;
    /// <summary>
    /// The speed the ground and the things ahead hold it to now (units per second), let up only gently.
    /// </summary>
    public float LimitCap = float.MaxValue;
    /// <summary>
    /// For the trace: the speed it asked for last tick, and how much that has changed from tick to tick since the last line (a
    /// steady flight's is small).
    /// </summary>
    public float AskedSpeed, AskedChange;
    /// <summary>
    /// The height its origin needs now for the ground far ahead on its leg (the long look, <see cref="FlightSight.Ahead"/>, taken every few
    /// ticks; float.MinValue: none yet).
    /// </summary>
    public float Far = float.MinValue;
    /// <summary>
    /// Whether it is to land where it is as soon as it can (its pilot has an order that takes it out, or a fight).
    /// </summary>
    public bool LandAsked;
    /// <summary>
    /// Flying in a wedge (<see cref="FlightWedges"/>, set each tick): a follower's place off its leader now and the leader's velocity
    /// over the ground (null: none, it flies its own leg), and the speed a leader keeps to for its followers.
    /// </summary>
    public Vector3? Slot;
    public Vector2 SlotVelocity;
    public float WedgeCap = float.MaxValue;
    /// <summary>
    /// What stands over the ground on its way that its looks down have met (a tree's trunk is thin: a look meets it in one tick and
    /// misses it in the next), each with its top's height and the tick it was last met (<see cref="FlightSight.Level"/>).
    /// </summary>
    public readonly List<(Vector3 Top, long Tick)> Seen = [];
    /// <summary>
    /// The ceiling: the height its origin holds on a leg, raised at once for what stands as high as it
    /// flies and lowered only slowly as it flies on (float.MinValue: none yet); and the tallest thing over the ground it has met
    /// lately (units), forgotten as slowly.
    /// </summary>
    public float Hold = float.MinValue, Tall;
    /// <summary>
    /// The bend it flies round something it cannot climb over in time (radians off its way, positive toward +X of its way's right;
    /// 0: none), kept to one side until its own way is free again.
    /// </summary>
    public float Dodge;
    /// <summary>
    /// How many things it has bent round lately (one more each time a bend begins, one less every <see cref="FlightBends.DodgeForget"/> units flown):
    /// past two it is over a forest of them and goes up instead.
    /// </summary>
    public float Dodges;
    /// <summary>
    /// From its last look along its way: the height its origin would hold to be well over the things that stand as high as it
    /// flies (float.MinValue: none), whether that look held it under the speed it wanted, and whether it (alone, or its wedge's
    /// leader) goes up for such things rather than round them.
    /// </summary>
    public float TallFloor = float.MinValue;
    public bool Pressed, Raises;
    /// <summary>
    /// A wedge's leader (<see cref="FlightWedges"/>, set each tick; null: none): the ones it leads, and how far to each side of its
    /// way they fly (units). It bends for them all.
    /// </summary>
    public List<Vehicle>? Flock;
    public float FlockHalf;
    /// <summary>
    /// A wedge's follower (set each tick): whether its leader goes up for tall things, and the height that takes for the tall
    /// things any of the wedge has on its way (float.MinValue: none). They go up together, not the threatened one alone.
    /// </summary>
    public bool LeaderRaises;
    public float FlockTall = float.MinValue;
    /// <summary>
    /// The fastest its last look along its way let it fly (units per second): a wedge's leader keeps to the least of them all,
    /// so they slow together rather than one falling behind.
    /// </summary>
    public float Limit = float.MaxValue;
    /// <summary>
    /// The speed its sight holds it to now (units per second; <see cref="FlightSight.Sight"/>), let up only gently.
    /// </summary>
    public float SightCap = float.MaxValue;
    /// <summary>
    /// The height its origin was last asked to keep (for the trace).
    /// </summary>
    public float Asked;
    /// <summary>
    /// The seconds it has asked for speed and made none (held by something), and whether its order ended for that.
    /// </summary>
    public float StuckFor;
    public bool Stuck;
    /// <summary>
    /// The velocity over the ground that keeps it clear of another air vehicle near it (<see cref="FlightWedges"/>, set each tick).
    /// </summary>
    public Vector2 Avoid;
    /// <summary>
    /// The heights its origin keeps under and over for another air vehicle right over or under it (<see cref="FlightWedges"/>, set
    /// each tick; none: the float's ends).
    /// </summary>
    public float Ceiling = float.MaxValue, Under = float.MinValue;
    /// <summary>
    /// The combat AI's height with its steer (<see cref="VehicleCombat"/>, set each tick while it flies the vehicle; null otherwise).
    /// </summary>
    public FlightTactic? Tactic;
    /// <summary>
    /// Direct 3D steering (<see cref="FlightSteerOrder"/>): the clamped steer (X and Z horizontal, Y vertical), optional heading, and the
    /// seconds left before it expires back to hover (0: none). Not saved.
    /// </summary>
    public Vector3 DirectSteer;
    public float? DirectYaw;
    public float DirectLeft;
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
    /// An airship's propellers at the last step, each -1 to 1 of its most: the push along its nose (negative: back) and the turn
    /// of its nose.
    /// </summary>
    public float Thrust, Turn;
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
    /// The share of its engine's power it has: 1, falling by <see cref="FlightPilot.PowerLoss"/> a
    /// second while it is broken off the ground, 1 again once repaired. Not saved.
    /// </summary>
    public float Power = 1;
    /// <summary>
    /// Ticks in a row most of its wheels stood on something, and ticks it lay still while falling.
    /// </summary>
    public int Down, Still;

    /// <summary>
    /// Whether it is off the ground or about to be: nobody gets in or out as from a standing vehicle, and it does not park.
    /// </summary>
    public bool Airborne => Phase != FlightPhase.Parked;

    /// <summary>
    /// Whether it is held in the air (it is lifted and its attitude is held): its pilot flies it, or its gas carries it adrift.
    /// </summary>
    public bool Flown => Phase is FlightPhase.Climb or FlightPhase.Cruise or FlightPhase.Hover or FlightPhase.Descend or FlightPhase.Emergency
        or FlightPhase.Adrift;

    /// <summary>
    /// The player's direct steering is over: nothing of it is left for the next time.
    /// </summary>
    public void LetGoOfDirect() => (DirectSteer, DirectYaw, DirectLeft) = (Vector3.Zero, null, 0);

    /// <summary>
    /// Its order has ended, done or lost: no leg to fly and no landing to make.
    /// </summary>
    public void EndOrder() => (Landing, Spot, LandAsked, Target) = (false, null, false, null);
}
