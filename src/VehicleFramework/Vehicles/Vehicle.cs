using System.Numerics;
using BepuPhysics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// One wheel's state between steps.
/// </summary>
internal struct WheelState
{
    /// <summary>
    /// How far the spring is pressed in (units, 0..travel; 0 while the wheel hangs free).
    /// </summary>
    public float Compression;
    /// <summary>
    /// The steering turn (radians, positive to the right).
    /// </summary>
    public float Steer;
    /// <summary>
    /// The roll about its axle (radians, kept within a turn).
    /// </summary>
    public float Spin;
    /// <summary>
    /// How fast it rolls (radians per second): with the ground under it, or spun up by the drive and slowed by the brakes while it hangs free.
    /// </summary>
    public float SpinRate;
    /// <summary>
    /// Whether the wheel stood on something at the last step.
    /// </summary>
    public bool Grounded;
    /// <summary>
    /// Whether its drive asked for more than its grip held at the last step.
    /// </summary>
    public bool Spinning;
    /// <summary>
    /// The ground type it stood on at the last step (a vehicle's deck is Metal; drawn only: the dust it kicks).
    /// </summary>
    public GroundType Ground;
    /// <summary>
    /// Its tyre's forces at the last step (diagnostics; default while it hangs free).
    /// </summary>
    public WheelForces Forces;
}

/// <summary>
/// What the driver wants of the vehicle this tick: the throttle (-1 full reverse .. 1 full ahead), the brake (0..1) and the steering (-1 left .. 1
/// right).
/// </summary>
internal record struct DriveInput(float Throttle, float Brake, float Steer)
{
    /// <summary>
    /// Brakes held, wheels straight.
    /// </summary>
    public static DriveInput Hold => new(0, 1, 0);
}

/// <summary>
/// A vehicle in the world: its definition, body, wheels, riders and where its driver takes it.
/// </summary>
internal sealed class Vehicle(VehicleId id, VehicleDefinition definition, BodyHandle body)
{
    public VehicleId Id { get; } = id;
    /// <summary>
    /// Its definition as its components make it (<see cref="VehicleDefinition.WithInstalled"/>; <see cref="VehicleFitting"/>).
    /// </summary>
    public VehicleDefinition Definition { get; private set; } = definition;
    public BodyHandle Body { get; } = body;
    /// <summary>
    /// The wheels, in the definition's order.
    /// </summary>
    public WheelState[] Wheels { get; private set; } = new WheelState[definition.Wheels.Count];
    /// <summary>
    /// Who sits in each seat (none: free), in the definition's order.
    /// </summary>
    public CharacterId[] Riders { get; private set; } = [.. Enumerable.Repeat(CharacterId.None, definition.Seats.Count)];
    /// <summary>
    /// The tick each seat's rider sat down (<see cref="VehicleExits"/>' boarding grace). Not saved: a restored rider sits down again on load.
    /// </summary>
    public long[] SeatedAt { get; private set; } = new long[definition.Seats.Count];
    /// <summary>
    /// The seats whose rider does nothing from them: an animal, or one who is down (<see cref="VehicleRiders.Acts"/>, found again every tick). It
    /// drives nothing and mans no turret. Not saved.
    /// </summary>
    public bool[] Passive { get; private set; } = new bool[definition.Seats.Count];
    /// <summary>
    /// The seats whose turret asks for electricity and gets none (<see cref="VehicleElectrics"/>, found again every tick): not
    /// manned, the seat an ordinary one meanwhile. Not saved.
    /// </summary>
    public bool[] Dead { get; private set; } = new bool[definition.Seats.Count];
    /// <summary>
    /// The seats whose rider has the framework's weather immunity now (<see cref="VehicleShelter"/>). Not saved: given again after a load.
    /// </summary>
    public bool[] Sheltering { get; private set; } = new bool[definition.Seats.Count];
    /// <summary>
    /// Its own item storage, one inventory a grid (<see cref="InventoryDefinition.Count"/>; none: its definition gives none). Its items are
    /// saved with it.
    /// </summary>
    public Items.Inventory[] Inventories { get; set; } = VehicleInventories.Make(definition.Inventory);
    /// <summary>
    /// The first of its <see cref="Inventories"/> (null: none).
    /// </summary>
    public Items.Inventory? Inventory => Inventories.Length > 0 ? Inventories[0] : null;
    /// <summary>
    /// Its installed components, as items: one section per slot, named by the slot's id (<see cref="VehicleComponents"/>). What
    /// is in it is what is installed; saved with it. A wreck keeps what it was destroyed with.
    /// </summary>
    public Items.Inventory Components { get; } = VehicleComponents.Make();

    /// <summary>
    /// Takes <paramref name="next"/> as its definition (other components), its seats' arrays sized to it (riders of seats past its count must
    /// have left them); the inventory is the caller's (<see cref="VehicleInventories.Refit"/>). Another number of wheels (a component
    /// that replaces them, a slot left empty) starts each at its rest.
    /// </summary>
    internal void Redefine(VehicleDefinition next)
    {
        int keep = Math.Min(Riders.Length, next.Seats.Count);
        var riders = Enumerable.Repeat(CharacterId.None, next.Seats.Count).ToArray();
        var seated = new long[next.Seats.Count];
        bool[] passive = new bool[next.Seats.Count], sheltering = new bool[next.Seats.Count], dead = new bool[next.Seats.Count];
        Array.Copy(Riders, riders, keep);
        Array.Copy(SeatedAt, seated, keep);
        Array.Copy(Passive, passive, keep);
        Array.Copy(Sheltering, sheltering, keep);
        Array.Copy(Dead, dead, keep);
        (Definition, Riders, SeatedAt, Passive, Sheltering, Dead) = (next, riders, seated, passive, sheltering, dead);
        if (next.Wheels.Count != Wheels.Length) Wheels = [.. next.Wheels.Select(w => new WheelState { Compression = w.Rest * w.Travel })];
        LoadKey = -1;
    }
    /// <summary>
    /// What it carries on top of its definition's mass, in kilograms (<see cref="VehicleWeights"/>): its riders, its deck
    /// passengers and its inventory. Not saved: counted again on the first tick after a load.
    /// </summary>
    public float Load { get; set; }
    public float Mass => Definition.Mass + Load;
    /// <summary>
    /// Who was aboard at the last count (<see cref="VehicleWeights"/>): a change of rider or deck passenger counts the load again at once.
    /// </summary>
    internal int LoadKey { get; set; } = -1;
    /// <summary>
    /// The mass its body was last given (<see cref="VehicleWeights"/>; 0: not yet).
    /// </summary>
    internal float BodyMass { get; set; }
    /// <summary>
    /// The damage it has taken, up to its definition's <see cref="VehicleDefinition.Health"/>: it is broken from
    /// <see cref="VehicleDefinition.BrokenAt"/> of that on (less than 30% left), until it is repaired to under it, and destroyed at all of it.
    /// </summary>
    public float Damage { get; set; }
    /// <summary>
    /// Whether it is broken: it stops, its ramp is down and it neither drives nor raises the ramp until it is repaired past
    /// <see cref="VehicleDefinition.BrokenAt"/>; one that burns loses health on by itself (<see cref="BurnShare"/>).
    /// </summary>
    public bool Broken { get; set; }
    /// <summary>
    /// Whether it is destroyed: its damage reached its health. A wreck for good: it is broken, cannot be
    /// repaired and has lost its inventory.
    /// </summary>
    public bool Destroyed { get; set; }
    /// <summary>
    /// The share of its health a broken one that burns loses a second (from 30% left it is destroyed in 300 s).
    /// </summary>
    public const float BurnShare = 0.001f;
    /// <summary>
    /// The ticks it broke and last blew up at (-1: not since the load), for the sounds and the effects, where that blast was, and
    /// the tick of its first blast, when it became a wreck. Not saved.
    /// </summary>
    public long BrokeTick = -1, BlastTick = -1, WreckedTick = -1;
    public Vector3 BlastPoint;
    /// <summary>
    /// The ground round where it blew up and the deck buildings lost with it, for the debris (<see cref="VehicleSnapshot.BlastFloor"/>,
    /// <see cref="VehicleSnapshot.Blown"/>). Not saved.
    /// </summary>
    public BlastFloor? BlastFloor;
    public IReadOnlyList<BlownSite> Blown = [];
    /// <summary>
    /// The blasts a big vehicle still has to come (<see cref="VehicleBlasts"/>) and the tick of the next. Not saved.
    /// </summary>
    public int BlastsLeft;
    public long NextBlast;
    /// <summary>
    /// The tick until which a blast's motion is its own: not held as parked or as a building, not stopped as a broken one. Not saved.
    /// </summary>
    public long ThrownUntil;
    /// <summary>
    /// The tick a destroyed vehicle's fire burns until. Not saved: a loaded wreck is burnt out.
    /// </summary>
    public long BurnUntil { get; set; }
    /// <summary>
    /// Whether its engine runs or is starting (<see cref="VehicleEngines"/>), the tick its last start began, the ticks it has idled with
    /// nothing to do (all saved), and the driver it last had (a new one starts it; not saved: <see cref="EngineResumed"/>).
    /// </summary>
    public bool EngineOn { get; set; }
    public long EngineStarted { get; set; }
    public int EngineIdle { get; set; }
    public CharacterId EngineDriver { get; set; } = CharacterId.None;
    /// <summary>
    /// Whether it was loaded with a driver in its seat: the first driver it then has is that one, not a new one.
    /// </summary>
    public bool EngineResumed { get; set; }
    /// <summary>
    /// Whether its engine drives it now: running, its start over (<see cref="VehicleEngines.Step"/>'s answer at the last tick).
    /// </summary>
    public bool EngineRuns { get; set; }
    /// <summary>
    /// The electricity asked for aboard, what is made of that now, the engine's share of it (with what it charges), what the generators and
    /// batteries on its deck can give now and what goes into its batteries (negative: out of them; units, <see cref="VehicleElectrics"/>), and whether its lamps ask and get none, and how many of its deck's
    /// buildings do. Found again every tick.
    /// </summary>
    public float ElectricAsked, ElectricLoad, EngineLoad, DeckMakes, DeckFlow;
    public bool LampsDead;
    public int DeckDead;
    /// <summary>
    /// The ids of the buildings it carries on its deck (<see cref="VehicleCargo"/>).
    /// </summary>
    public List<string> Cargo { get; } = [];
    /// <summary>
    /// Its closed deck's floor as its passengers walk it (<see cref="DeckFloor.Of"/>), or null before the first asks. Derived.
    /// </summary>
    internal DeckFloor? Floor;
    /// <summary>
    /// Whether its deck was closed (its ramp not fully down) at the last look of <see cref="VehicleCargo.Gather"/>.
    /// </summary>
    public bool DeckClosed { get; set; }
    /// <summary>
    /// The tick its cargo was last stowed at while it still waits for the static scene without it (-1: not waiting), and the collision's
    /// generation then (<see cref="VehicleSystem"/>). Not saved: a loaded world's scene is made with the cargo stowed.
    /// </summary>
    internal long StowedAt = -1;
    internal int StowedGeneration;
    /// <summary>
    /// Whether its hull touched the ground at the last tick (a beaching hull's, <see cref="WaterHull.Beaches"/>).
    /// </summary>
    public bool Aground { get; set; }
    /// <summary>
    /// The vehicle a wheel stood on in the last step (its id's value; 0: none): it parks there only while that one is parked.
    /// </summary>
    public int Under { get; set; }
    /// <summary>
    /// The vehicle whose closed deck carries it and where it stands there (<see cref="VehicleLoads"/>; null: none). Not saved.
    /// </summary>
    internal DeckMount? Carrier;
    /// <summary>
    /// The tilt test it is under (<see cref="VehicleTilt"/>; null: none). Not saved.
    /// </summary>
    internal VehicleTilt? Tilt;
    /// <summary>
    /// Its recent motion for its crashes (<see cref="VehicleCrashes"/>). Not saved.
    /// </summary>
    internal CrashState Crash { get; } = new();
    /// <summary>
    /// Its ramp's plate in the physics scene and the size it was made for (null: not made yet).
    /// </summary>
    internal (BodyHandle Body, Vector3 Size)? Plate;
    /// <summary>
    /// A fallen walker's legs in the physics scene (null: none now; made again from its <see cref="Walk"/>).
    /// </summary>
    internal WalkerLimbs? Limbs;
    /// <summary>
    /// Its ramp's gate in the physics scene (<see cref="RampGate"/>; made with the first step).
    /// </summary>
    internal (BodyHandle Body, Vector3 Size)? Gate;
    /// <summary>
    /// The characters it carries on its closed deck, in the order they came aboard (<see cref="VehicleDecks"/>).
    /// </summary>
    public List<CharacterId> Aboard { get; } = [];
    public VehicleRoute Route { get; } = new();
    /// <summary>
    /// The origin and turn at the end of the last step (what is published and what the riders follow).
    /// </summary>
    public Vector3 Position;
    public Quaternion Rotation = Quaternion.Identity;
    /// <summary>
    /// The speed along its length at the end of the last step (units per second).
    /// </summary>
    public float Speed;
    /// <summary>
    /// How far its ramp is lowered (0 raised, 1 lowered; 0 without a ramp).
    /// </summary>
    public float RampLowered;
    /// <summary>
    /// Whether its ramp is going down (or is down) rather than up.
    /// </summary>
    public bool RampDown;
    /// <summary>
    /// Its ramp's fit to the ground (<see cref="VehicleRamps"/> makes it reach the ground as it goes down): a plate that only tilts, how many
    /// times its definition's length it is when lowered; a sliding one, its lowered angle (radians).
    /// </summary>
    public float RampFit = 1;
    /// <summary>
    /// Whether <see cref="RampFit"/> was fitted to the ground where the vehicle stands now (cleared when the ramp is ordered down).
    /// </summary>
    public bool RampFitted;
    /// <summary>
    /// Its lights are switched off (false: on auto).
    /// </summary>
    public bool LightsOff;
    /// <summary>
    /// Its flat speed over the ground at the end of the last step, whichever way (units per second).
    /// </summary>
    public float GroundSpeed;
    /// <summary>
    /// Its body's velocity at the end of the last step (units per second).
    /// </summary>
    public Vector3 Velocity;
    /// <summary>
    /// An air vehicle's flight (null for the others).
    /// </summary>
    internal FlightState? Flight { get; } = definition.Medium == VehicleMedium.Air ? new FlightState() : null;
    /// <summary>
    /// A walker's legs and gait (null: no walker, or not stepped yet: <see cref="WalkerDynamics"/> stands it on its feet).
    /// </summary>
    internal WalkState? Walk { get; set; }
    /// <summary>
    /// Whether it is an air vehicle off the ground or about to be (<see cref="FlightState.Airborne"/>).
    /// </summary>
    internal bool Airborne => Flight is { Airborne: true };
    /// <summary>
    /// Whether it is an air vehicle well off the ground (<see cref="AloftHeight"/>): whoever leaves it falls.
    /// </summary>
    internal bool Aloft => Flight is { Airborne: true, Above: > AloftHeight };
    internal const float AloftHeight = 15;
    /// <summary>
    /// The body's motion as it was when the vehicle was held in mid drive for ground not ready under it (null: not so held), and the
    /// tick that began at: let go soon, it goes on as it went (<see cref="Paused"/>).
    /// </summary>
    internal BodyVelocity? Kept;
    internal long KeptAt;

    /// <summary>
    /// Whether the vehicle is held for a moment in mid drive: it counts as moving on (its riders stay in, its speed is the one it had).
    /// </summary>
    public bool Paused => Held && Kept is not null;
    /// <summary>
    /// The tick its driver last sounded the horn (<see cref="VehicleHorns"/>; negative: never).
    /// </summary>
    public long HornTick = -1;
    /// <summary>
    /// The tick it last struck a character (<see cref="VehicleCollisions"/>; long.MinValue: never). Not saved.
    /// </summary>
    public long StruckTick = long.MinValue;
    /// <summary>
    /// Whether the body is held still (kinematic): parked, or its ground is not there yet.
    /// </summary>
    public bool Held;
    /// <summary>
    /// Whether a balanced vehicle (<see cref="BalanceDefinition"/>) is down: it fell and lies there until it is stood up again.
    /// </summary>
    public bool Down;
    /// <summary>
    /// The fastest its driver takes it this tick (units per second; <see cref="VehicleConvoys"/>: the speed mode, the convoy, one of its convoy
    /// ahead).
    /// </summary>
    internal float SpeedCap = float.MaxValue;
    /// <summary>
    /// The drive's power now in watts (<see cref="VehicleSystem"/>'s count each tick: an engine's, or the work of who drives, pushes and pulls).
    /// </summary>
    internal float Watts;
    /// <summary>
    /// Whether <see cref="SpeedCap"/> is a column's (<see cref="VehicleColumns"/>): the driver only eases off the throttle over it, and brakes
    /// only past it by <see cref="VehicleDriver.SoftSlack"/>.
    /// </summary>
    internal bool SoftCap;
    /// <summary>
    /// A hull keeping clear of another (<see cref="HullEvasion"/>): how far off its way it heads this tick (radians, positive to its
    /// right), the side it chose (0: none) and the seconds it still keeps to it. Not saved.
    /// </summary>
    internal float EvadeTurn, EvadeSide, EvadeHold;
    /// <summary>
    /// The speed a hull makes at full throttle with its driver now (<see cref="HullDynamics.Attainable"/>; 0: not counted yet).
    /// </summary>
    internal float Attainable;
    /// <summary>
    /// The convoy of its last move order (<see cref="VehicleConvoys"/>: the vehicles one order sent; 0 none). Not saved.
    /// </summary>
    internal int Convoy;
    /// <summary>
    /// Whether its body touched anything in the last step (a static, another vehicle). Not saved.
    /// </summary>
    internal bool Touching;
    public DriveInput Input = DriveInput.Hold;
    /// <summary>
    /// A restored vehicle's riders by lasting id, seated at its first step (null: none waiting).
    /// </summary>
    public LastingId[]? Waiting;
    /// <summary>
    /// A restored vehicle's seat job holders by seat, their jobs named its seats again at its first step (null: none waiting).
    /// </summary>
    public LastingId[]? JobsWaiting;
    /// <summary>
    /// Saved storage items the storage has no room for now, put on the ground beside it at its first step (null: none).
    /// </summary>
    public List<Items.ItemInstance>? Spilled;
    /// <summary>
    /// Ticks the vehicle has stood still with nobody taking it anywhere (it parks after <see cref="VehicleSystem.ParkTicks"/>).
    /// </summary>
    public int StillTicks;
    /// <summary>
    /// Whether its riders hold their seats' moving clips (<see cref="SeatDefinition.MovingClip"/>), how many ticks in a row its motion has
    /// disagreed with that, and whether it has been found yet (<see cref="VehicleRiders.Track"/>). Not saved: found again from the
    /// vehicle at its first step after a load.
    /// </summary>
    public bool Moving, MovingKnown;
    public int MovingAgainst;

    /// <summary>
    /// The driver (none: nobody drives it: the driver's seat is free, or has one who does nothing there, <see cref="Passive"/>).
    /// </summary>
    public CharacterId Driver
    {
        get
        {
            if (Definition.DriverSeat is not (>= 0 and var seat)) return CharacterId.None;
            if (Steers(seat)) return Riders[seat];

            // With nobody at the driver's place, the first of the others who drive (a team's next puller).
            for (int s = 0; s < Riders.Length; s++)
                if (Steers(s)) return Riders[s];

            return CharacterId.None;
        }
    }

    /// <summary>
    /// Whether the rider of <paramref name="seat"/> mans a turret there now: the seat has one, its rider acts
    /// (not <see cref="Passive"/>) and the turret has the electricity it draws (not <see cref="Dead"/>).
    /// </summary>
    public bool Mans(int seat) =>
        seat >= 0 && seat < Riders.Length && Definition.Seats[seat].Turret is not null && !Riders[seat].IsNone && !Passive[seat] && !Dead[seat];

    /// <summary>
    /// Whether <paramref name="seat"/> has a rider who drives from it: a seat that drives (<see cref="VehicleDefinition.Drives"/>), its rider
    /// not <see cref="Passive"/>.
    /// </summary>
    public bool Steers(int seat) => seat >= 0 && seat < Riders.Length && !Riders[seat].IsNone && !Passive[seat] && Definition.Drives(seat);

    /// <summary>
    /// Whether <paramref name="character"/> drives this vehicle from its seat (<see cref="Steers"/>).
    /// </summary>
    public bool DrivenBy(CharacterId character) => !character.IsNone && Steers(Array.IndexOf(Riders, character));

    public Vector3 Forward => Vector3.Transform(Vector3.UnitZ, Rotation);

    /// <summary>
    /// The facing a character takes from it (the yaw of its forward direction: x = sin, z = cos).
    /// </summary>
    public float Yaw => MathF.Atan2(Forward.X, Forward.Z);
}

/// <summary>
/// Why a driver gave its order up.
/// </summary>
internal enum RouteFailure
{
    None,
    /// <summary>
    /// It got stuck too often.
    /// </summary>
    Stuck,
    /// <summary>
    /// No way leads on from where it is.
    /// </summary>
    NoWay,
    /// <summary>
    /// A hull ran aground on its way in a convoy.
    /// </summary>
    Aground,
    /// <summary>
    /// The player called its plan off.
    /// </summary>
    Cancelled,
}

/// <summary>
/// Where a driver takes its vehicle: the goal, the path the vehicle follows there and the state of the follower.
/// </summary>
internal sealed class VehicleRoute
{
    /// <summary>
    /// How soon after the last move order the next one makes the driver steer (s; the player holding the right button on the ground gives one
    /// every tick), and how long steering lasts after the last one.
    /// </summary>
    public const float SteerGap = 0.5f;

    /// <summary>
    /// The goal (null: none, the vehicle stops and holds).
    /// </summary>
    public Vector3? Goal;
    /// <summary>
    /// The path's points (empty while the first one is asked for or when none was found).
    /// </summary>
    public IReadOnlyList<Vector3> Path = [];
    /// <summary>
    /// Whether <see cref="Path"/> was found for an earlier goal of the same order's kind: it is driven on, not braked for, until the goal's own is in.
    /// </summary>
    public bool Stale;
    /// <summary>
    /// The goal the path request in flight was made for.
    /// </summary>
    public Vector3? Asked;
    /// <summary>
    /// Seconds since the last path request, and since the last move order.
    /// </summary>
    public float SinceAsk = float.MaxValue, SinceOrder = float.MaxValue;
    /// <summary>
    /// Whether move orders come in quick succession (<see cref="SteerGap"/>): the driver aims straight at the goal.
    /// </summary>
    public bool Steering;
    /// <summary>
    /// Seconds it has been steered so without a break (a hull steered for <see cref="VehicleDriver"/>'s helm time stops when the orders end).
    /// </summary>
    public float Steered;
    /// <summary>
    /// The index of the path point the vehicle drives toward.
    /// </summary>
    public int Next;
    /// <summary>
    /// The path request in flight (0: none).
    /// </summary>
    public long Request;
    /// <summary>
    /// Seconds the vehicle has pushed without getting anywhere.
    /// </summary>
    public float Stuck;
    /// <summary>
    /// Seconds left of backing off after getting stuck, at most.
    /// </summary>
    public float Reversing;
    /// <summary>
    /// How far it has still to go getting away after getting stuck (units).
    /// </summary>
    public float EscapeLeft;
    /// <summary>
    /// Path searches asked again for this goal after getting stuck.
    /// </summary>
    public int Retries;
    /// <summary>
    /// Whether the driver is backing up to the goal.
    /// </summary>
    public bool Backing;
    /// <summary>
    /// How far it has backed up since it last faced its way (units; <see cref="VehicleDriver"/> lets it back only so far).
    /// </summary>
    public float Backed;
    /// <summary>
    /// The throttle's sign while getting unstuck (1 ahead, -1 back).
    /// </summary>
    public float Escape = -1;

    /// <summary>
    /// The move order's own goal while it is reached in stages (<see cref="VehicleDeckRoutes"/>: off a deck, to a lane's lead-in point, along
    /// the lane), <see cref="Goal"/> being the stage's; null otherwise.
    /// </summary>
    public Vector3? Final;
    /// <summary>
    /// The way a straight leg along a deck's lane is driven (1 forward, -1 backing; 0: the driver picks, as usual).
    /// </summary>
    public sbyte Forced;
    /// <summary>
    /// The deck lane place it is going to (<see cref="VehicleDeckRoutes"/>: the carrier, the lane's x in its space and the depth inward from its
    /// hinge), kept with <see cref="Final"/>; null otherwise.
    /// </summary>
    public (VehicleId Carrier, float X, float Depth)? Lane;

    /// <summary>
    /// A ground vehicle's planned way: the goal its <see cref="Path"/> was planned for (null: none yet, it waits),
    /// the plan in flight (0: none), whether it must get back onto its path (pushed off it, or backed off something), how many tries at
    /// that failed in a row, and the seconds since the plan was asked for.
    /// </summary>
    public Vector3? PlanFor;
    public long PlanRequest;
    public bool Rejoin;
    public int RejoinFails;
    /// <summary>
    /// Seconds since the driver's speed was last logged (<see cref="RouteTrace.Speed"/>).
    /// </summary>
    public float TraceClock;
    /// <summary>
    /// Seconds the vehicle has stood though its driver wants it to go (<see cref="VehicleDriver"/> opens the throttle by it).
    /// </summary>
    public float Stall;
    /// <summary>
    /// The target of its near search in flight (a column's follower's, or its way back onto its path).
    /// </summary>
    public Vector3 NearTarget;
    /// <summary>
    /// Whether <see cref="Path"/> ends on the way to the goal, not at it, and how far its end is from the goal (units; 0 at it).
    /// </summary>
    public bool Partial;
    public float Beyond;
    /// <summary>
    /// The ground cost of the way to each point of <see cref="Path"/> (<see cref="GroundPaths.Found.Costs"/>; empty: unknown).
    /// </summary>
    public IReadOnlyList<float> Costs = [];
    /// <summary>
    /// Whether a search that finds no way to the goal ends the move as reached, not as failed (a column's hull sent to its station or
    /// its mooring: it goes on with the column from where it is).
    /// </summary>
    public bool Lenient;
    /// <summary>
    /// A hull that lies still until its turn to set off in its column comes: closed water for the others' searches.
    /// </summary>
    public bool Lying;
    /// <summary>
    /// The spots the vehicle got stuck at, closed for its searches until their tick (<see cref="VehicleDriver"/>).
    /// </summary>
    public List<(Vector2 At, float Radius, long Until)> Blocks = [];
    /// <summary>
    /// A spot the driver got stuck at this tick, not yet in <see cref="Blocks"/> (the driver knows no tick).
    /// </summary>
    public (Vector2 At, float Radius)? Blocked;
    /// <summary>
    /// Where the vehicle last got stuck (null: nowhere on this order).
    /// </summary>
    public Vector2? StuckAt;
    /// <summary>
    /// Whether <see cref="Path"/> is its column leader's trail (<see cref="VehicleColumns"/>): no search is asked for it.
    /// </summary>
    public bool Trailing;
    /// <summary>
    /// The point its near searches head for instead of the goal (a column's follower finding its way back to the trail); null otherwise.
    /// </summary>
    public Vector3? Chase;
    /// <summary>
    /// The point the driver steers for now, for the trace (<see cref="RouteTrace"/>).
    /// </summary>
    public Vector2 Aim;
    /// <summary>
    /// The nearest it got to the goal within <see cref="VehicleDriver"/>'s arrival slack (units), and the seconds since it last got nearer;
    /// whether it was ever farther than the slack on this order (one that starts near gets less of it).
    /// </summary>
    public float Nearest = float.MaxValue, NoCloser;
    public bool CameIn;
    /// <summary>
    /// The least way it had left on this order (along its path) and the seconds since that last shrank by <see cref="VehicleDriver"/>'s
    /// progress step.
    /// </summary>
    public float Best = float.MaxValue, SinceBest;
    /// <summary>
    /// Whether the goal was dropped because it was reached (<see cref="Arrive"/>), not given up or stopped.
    /// </summary>
    public bool Reached;
    /// <summary>
    /// Seconds left of the backing leg of a turn in several points (<see cref="VehicleDriver"/>: no room for a loop to a way behind it).
    /// </summary>
    public float Swing;
    /// <summary>
    /// How far that leg has still to back (units).
    /// </summary>
    public float SwingLeft;
    /// <summary>
    /// Near searches in a row whose way turned off the one it drives (<see cref="VehiclePaths"/>: not taken until they agree).
    /// </summary>
    public int Disagree;
    /// <summary>
    /// Near searches in a row that found no way worth driving.
    /// </summary>
    public int Fails;
    /// <summary>
    /// Why the driver gave its order up this tick (<see cref="VehicleSystem"/> tells the player and clears it).
    /// </summary>
    public RouteFailure Failure;

    /// <summary>
    /// Sets a new goal (null: none) and drops the old path and the order's stages.
    /// </summary>
    public void Set(Vector3? goal)
    {
        (Goal, Path, Next, Request, Stuck, Reversing, Retries, Backing, Escape) = (goal, [], 0, 0, 0, 0, 0, false, -1);
        (Final, Forced, Lane, Stale, Asked, Steering, Steered) = (null, 0, null, false, null, false, 0);
        (Partial, Beyond, Costs, Fails, StuckAt, Blocked) = (false, 0, [], 0, null, null);
        (Trailing, Chase, Nearest, NoCloser, CameIn, Reached, Best, SinceBest) = (false, null, float.MaxValue, 0, false, false, float.MaxValue, 0);
        (Disagree, Swing, Lenient, Lying, Backed) = (0, 0, false, false, 0);
        (PlanFor, PlanRequest, Rejoin, RejoinFails, Stall) = (null, 0, false, 0, 0);
        Blocks.Clear();
    }

    /// <summary>
    /// The path a move order keeps driving on (<see cref="Resume"/>): the path, the point it heads for, the search in flight and its goal, whether
    /// there was a goal and the seconds since the order before.
    /// </summary>
    public readonly record struct Kept(IReadOnlyList<Vector3> Path, int Next, long Request, Vector3? Asked, bool Driving, float SinceOrder,
        bool Partial, float Beyond, IReadOnlyList<float> Costs, float Steered);

    /// <summary>
    /// What <see cref="Resume"/> takes back after a move order set its goal.
    /// </summary>
    public Kept Keep() => new(Path, Next, Request, Asked, Goal is not null, SinceOrder, Partial, Beyond, Costs, Steered);

    /// <summary>
    /// After a move order set a plain new goal: the old path is driven on as <see cref="Stale"/> and a search in flight goes on, so the driver does
    /// not brake for the new search; an order within <see cref="SteerGap"/> of the one before makes it steer.
    /// </summary>
    public void Resume(Kept kept)
    {
        (Path, Next, Request, Asked, Partial, Beyond, Costs) = (kept.Path, kept.Next, kept.Request, kept.Asked, kept.Partial, kept.Beyond, kept.Costs);
        Stale = Path.Count > 0;
        // Whether the order before still stands or not: one that ended at once (a point beside the body) broke the chain, and a
        // near point was never driven to.
        Steering = kept.SinceOrder < SteerGap;
        Steered = Steering ? kept.Steered : 0;
        SinceOrder = 0;
    }

    /// <summary>
    /// The stage's goal reached: no goal until the next stage is planned (the order's own goal kept).
    /// </summary>
    public void Arrive()
    {
        var (final, lane) = (Final, Lane);
        Set(null);
        (Final, Lane, Reached) = (final, lane, true);
    }
}
