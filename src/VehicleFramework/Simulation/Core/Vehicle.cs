using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle in the world: its definition, body, wheels, riders and where its driver takes it. What it runs on is in <c>.Energy</c>, a hull's state in
/// <c>.Water</c>. What of it is saved and hashed is in <c>VehicleSystem</c>'s <c>.Saving</c> and <c>.Hash</c>.
/// </summary>
internal sealed partial class Vehicle(VehicleId id, VehicleDefinition definition, BodyHandle body)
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
    /// Its weapon stations' states, in the order of the definition's <see cref="VehicleDefinition.Stations"/> (<see cref="VehicleWeapons"/>).
    /// </summary>
    public StationState[] Stations { get; set; } = VehicleWeapons.Refit([], null, definition);
    /// <summary>
    /// The last alerts of stations a refit took away, whose shooters leave those targets' engaged lists at the next step. Not saved.
    /// </summary>
    public List<(CharacterId Target, CharacterId By)> Unalerted { get; } = [];
    /// <summary>
    /// The targets of its stations a save named, by lasting id (<see cref="VehicleWeapons.Targets"/>), given to them at its first step.
    /// </summary>
    public Dictionary<string, ulong[]>? TargetsWaiting { get; set; }
    /// <summary>
    /// The seats whose rider has the framework's weather immunity now (<see cref="VehicleShelter"/>). Not saved: given again after a load.
    /// </summary>
    public bool[] Sheltering { get; private set; } = new bool[definition.Seats.Count];
    /// <summary>
    /// The ticks each open seat's rider has been under the water (<see cref="VehicleRiders.Covered"/>; 0: not), saved and hashed.
    /// </summary>
    public int[] Covered { get; private set; } = new int[definition.Seats.Count];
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
    /// Its ammo store (<see cref="VehicleAmmo"/>, its size <see cref="VehicleDefinition.AmmoGrid"/>; null: none): where its weapons take their
    /// ammunition from, after what a gunner who loads by hand carries. Its items are saved with it.
    /// </summary>
    public Items.Inventory? AmmoStore { get; set; } = VehicleAmmo.Make(definition.AmmoGrid);
    /// <summary>
    /// Its installed components, as items: one section per slot, named by the slot's id (<see cref="VehicleComponents"/>). What
    /// is in it is what is installed; saved with it. A wreck keeps what it was destroyed with.
    /// </summary>
    public Items.Inventory Components { get; } = VehicleComponents.Make();

    /// <summary>
    /// Takes <paramref name="next"/> as its definition (other components), its seats' arrays sized to it (riders of seats past its count must
    /// have left them); the inventory and the ammo store are the caller's (<see cref="VehicleInventories.Refit"/>, <see cref="VehicleAmmo.Refit"/>). Another number of wheels (a component
    /// that replaces them, a slot left empty) starts each at its rest. A tank's fuel goes with its item; the chassis' own keeps what it still holds.
    /// </summary>
    internal void Redefine(VehicleDefinition next)
    {
        var kept = Definition.FuelSlots.ToList();
        Stations = VehicleWeapons.Refit(Stations, Definition, next, Unalerted);
        // A height nobody set goes with the definition's.
        if (CruiseHeight == (Definition.Flight?.CruiseHeight ?? 0)) CruiseHeight = next.Flight?.CruiseHeight ?? 0;
        (Riders, SeatedAt, Passive, Sheltering, Covered) = (Seated(Riders, CharacterId.None), Seated(SeatedAt, 0), Seated(Passive, false), Seated(Sheltering, false), Seated(Covered, 0));
        Definition = next;
        Feeds = FeedState.Refit(Feeds, next);
        foreach (var feed in Feeds) feed.Trip = 0;
        (TripWay, TripSeconds) = (0, 0);
        Boiler = next.Power.Steam is null ? null : Boiler ?? new BoilerState();
        OwnFuel = next.BuiltInTanks.Count > 0 ? 0 : MathF.Min(OwnFuel, FuelTanks.Own(next, FuelPool.Tanks));
        if (next.BuiltInTanks.Count != BuiltIn.Length)
        {
            (BuiltIn, BuiltInTaps) = ([.. next.BuiltInTanks.Select(t => t.Capacity)], [.. next.BuiltInTanks.Select(_ => FuelTanks.BuiltInDefault)]);
        }
        else
            for (int i = 0; i < BuiltIn.Length; i++) BuiltIn[i] = MathF.Min(BuiltIn[i], next.BuiltInTanks[i].Capacity);
        OwnCargo = MathF.Min(OwnCargo, FuelTanks.Own(next, FuelPool.Cargo));
        // A tank kept keeps its switches; one put in (or another in its place) has them as its component says.
        var taps = Taps;
        Taps = [.. next.FuelSlots.Select(slot => kept.FindIndex(s => s.Slot == slot.Slot && s.Component == slot.Component) is >= 0 and var i ? taps[i] : slot.Default)];
        if (next.Wheels.Count != Wheels.Length) Wheels = [.. next.Wheels.Select(w => new WheelState { Compression = w.Rest * w.Travel })];
        if (next.Ramps.Count != Ramps.Length) Ramps = [.. next.Ramps.Select((_, i) => i < Ramps.Length ? Ramps[i] : new RampState())];
        LoadKey = -1;

        // Each seat there still keeps its own.
        T[] Seated<T>(T[] had, T free) => [.. next.Seats.Select((_, seat) => seat < had.Length ? had[seat] : free)];
    }
    /// <summary>
    /// What it carries on top of its definition's mass, in kilograms (<see cref="VehicleWeights"/>): its riders, its deck
    /// passengers, its inventory and its fuel. Not saved: counted again on the first tick after a load.
    /// </summary>
    public float Load { get; set; }
    public float Mass => Definition.Mass + Load;
    /// <summary>
    /// The cheats switched on for every vehicle: the system's own set, which changes as they are switched. Not saved.
    /// </summary>
    internal IReadOnlySet<VehicleCheat> Cheats { get; init; } = System.Collections.Frozen.FrozenSet<VehicleCheat>.Empty;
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
    /// The tick until which a blast's or a blow's motion is its own: not held as parked or as a building, not stopped as a broken one. Not saved.
    /// </summary>
    public long ThrownUntil;
    /// <summary>
    /// The tick a destroyed vehicle's fire burns until. Not saved: a loaded wreck is burnt out.
    /// </summary>
    public long BurnUntil { get; set; }
    /// <summary>
    /// The ids of the buildings it carries on its deck (<see cref="VehicleCargo"/>).
    /// </summary>
    public List<string> Cargo { get; } = [];
    /// <summary>
    /// The cages among its cargo as the engine had them last, by id (<see cref="VehicleCargo.KeepCages"/>). Derived.
    /// </summary>
    internal readonly Dictionary<string, Locks.Fixture> Cages = [];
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
    /// The collision's generation it was last found to stand clear of rocks and trees at (null: not looked at since it was loaded or put
    /// there; <see cref="VehicleRoom"/>). Not saved: a loaded vehicle is looked at anew.
    /// </summary>
    internal int? RoomChecked;
    /// <summary>
    /// The tilt test it is under (<see cref="VehicleTilt"/>; null: none). Not saved.
    /// </summary>
    internal VehicleTilt? Tilt;
    /// <summary>
    /// Its recent motion for its crashes (<see cref="VehicleCrashes"/>). Not saved.
    /// </summary>
    internal CrashState Crash { get; } = new();
    /// <summary>
    /// A test's input for a vehicle in place of its driver's while it is set and the vehicle is driven (null: its driver's; not saved).
    /// </summary>
    internal DriveInput? Manual;
    /// <summary>
    /// A fallen walker's legs in the physics scene (null: none now; made again from its <see cref="Walk"/>).
    /// </summary>
    internal WalkerLimbs? Limbs;
    /// <summary>
    /// The characters it carries on its closed deck, in the order they came aboard (<see cref="VehicleDecks"/>).
    /// </summary>
    public List<CharacterId> Aboard { get; } = [];
    public VehicleRoute Route { get; } = new();
    /// <summary>
    /// The combat AI's state (<see cref="VehicleCombat"/>; null until it first looked round the vehicle). Not saved.
    /// </summary>
    internal CombatState? Combat;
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
    /// Its ramps' states, one for each of its definition's <see cref="VehicleDefinition.Ramps"/> in their order (<see cref="VehicleRamps"/>).
    /// </summary>
    public RampState[] Ramps { get; private set; } = [.. definition.Ramps.Select(_ => new RampState())];
    /// <summary>
    /// Its first ramp's state (one of its own without a ramp, which nothing moves).
    /// </summary>
    RampState First => Ramps.Length > 0 ? Ramps[0] : _noRamp;
    readonly RampState _noRamp = new();
    /// <summary>
    /// How far its first ramp is lowered (0 raised, 1 lowered; 0 without a ramp).
    /// </summary>
    public float RampLowered { get => First.Lowered; set => First.Lowered = value; }
    /// <summary>
    /// Whether its first ramp is going down (or is down) rather than up.
    /// </summary>
    public bool RampDown { get => First.Down; set => First.Down = value; }
    /// <summary>
    /// Its first ramp's fit to the ground (<see cref="RampState.Fit"/>).
    /// </summary>
    public float RampFit { get => First.Fit; set => First.Fit = value; }
    /// <summary>
    /// Whether its deck is open: any of its ramps is fully down and staying down.
    /// </summary>
    public bool DeckOpen => VehicleRamps.AnyOpen(Ramps);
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
    /// Whether the body is held still (kinematic): parked (until something runs into it, <see cref="VehicleSystem.Ram"/>), or its ground is not there yet.
    /// </summary>
    public bool Held;
    /// <summary>
    /// Whether a balanced vehicle (<see cref="BalanceDefinition"/>) is down: it fell and lies there until it is stood up again.
    /// </summary>
    public bool Down;
    /// <summary>
    /// The player's settings of it, its own and not its driver's: how fast its orders take it (<see cref="SetSpeedLimit"/>), what its combat AI
    /// may do (<see cref="SetCombatStance"/>) and, an air vehicle's, the height it flies at over the ground (units;
    /// <see cref="SetFlightHeight"/>, its definition's until it is set; 0 for any other).
    /// </summary>
    public SpeedLimit SpeedLimit;
    public CombatStance CombatStance;
    public float CruiseHeight = definition.Flight?.CruiseHeight ?? 0;
    /// <summary>
    /// The fastest its driver takes it this tick (units per second; <see cref="VehicleConvoys"/>: its speed limit or its driver's speed mode,
    /// the convoy, one of its convoy ahead).
    /// </summary>
    internal float SpeedCap = float.MaxValue;
    /// <summary>
    /// The tip its driver drives by this tick (<see cref="Stability"/>): its own, in a ground column the least of its members'. Not saved.
    /// </summary>
    internal float Tip = Stability.None;
    /// <summary>
    /// Whether <see cref="SpeedCap"/> is a column's (<see cref="VehicleColumns"/>): the driver only eases off the throttle over it, and brakes
    /// only past it by <see cref="VehicleDriver.SoftSlack"/>.
    /// </summary>
    internal bool SoftCap;
    /// <summary>
    /// A ground vehicle keeping clear of other vehicles (<see cref="GroundAvoidance"/>). Not saved.
    /// </summary>
    internal readonly GroundAvoidance.State Avoid = new();
    /// <summary>
    /// The speed it makes at full throttle now, on level ground, calm water or still air, with its load and power as they are (a hull's
    /// <see cref="HullDynamics.Attainable"/>, any other's <see cref="TopSpeeds.Attainable"/>; 0: not counted yet). Worked out every tick, not saved.
    /// </summary>
    internal float Attainable;
    /// <summary>
    /// What it makes at full throttle now (<see cref="Attainable"/>), its figure until that is counted.
    /// </summary>
    internal float Makes => Attainable > 0 ? Attainable : Definition.TopSpeed;
    /// <summary>
    /// The share of what it makes its speed limit leaves it this tick (<see cref="SpeedLimits"/>; 1: no limit holds), the most it is taken at by
    /// that (units per second), and the slowest such ceiling among the vehicles it is under way with, its own included
    /// (<see cref="float.MaxValue"/>: none is limited). Found again every tick, not saved.
    /// </summary>
    internal float LimitShare = 1;
    internal float Ceiling => Makes * LimitShare;
    internal float Slowed = float.MaxValue;
    /// <summary>
    /// The last tick its driver had a task (<see cref="VehicleExits.Committed"/>; min: none since the load). Not saved: after a load a parked
    /// vehicle's riders are free.
    /// </summary>
    internal long CommittedTick = long.MinValue;
    /// <summary>
    /// The convoy of its last move order (<see cref="VehicleConvoys"/>: the vehicles one order sent; 0 none). Not saved.
    /// </summary>
    internal int Convoy;
    /// <summary>
    /// The player's move order it has been given and that waits, or that keeps it under direct control (<see cref="PlayerMoves"/>; null: none).
    /// Not saved.
    /// </summary>
    internal PlayerMove? PlayerMove;
    /// <summary>
    /// The mod that has it (null: none). Not saved.
    /// </summary>
    internal VehicleClaim? Claim;
    /// <summary>
    /// The convoy it was on its way with as of the last tick, able to go on (<see cref="VehicleConvoys.Check"/>; 0: none). Not saved.
    /// </summary>
    internal int Bound;
    /// <summary>
    /// Whether it can go anywhere as it is now: somebody drives it, it works, has its parts and power enough for them, fuel, stands (or can get
    /// up by itself) and isn't <see cref="Tied"/>.
    /// </summary>
    internal bool Able => !Driver.IsNone && !Broken && !Destroyed && Definition.Operable && !Definition.Powerless && !Dry && !Down
        && Walk is not { Fallen: true, Rises: false, Lain: > LainLong } && !Tied;
    /// <summary>
    /// Whether the player has it go nowhere by itself, whatever else it could do: an anchor holds it (<see cref="VehicleAnchors.Holding"/>), it is
    /// plugged in or one it tows is (<see cref="PluggedIn"/>) or another vehicle tows it. It is refused every order to move until that is undone
    /// (<see cref="VehicleOrders.TiedText"/>).
    /// </summary>
    internal bool Tied => PluggedIn is not null || Towed || VehicleAnchors.Holding(this);
    /// <summary>
    /// Whether its driver takes its way off now (<see cref="VehicleRoute.Stopping"/>), which keeps it as busy as an order does. Not with its engine
    /// dead: nothing stops it then.
    /// </summary>
    internal bool Stops => Route.Stopping && EngineRuns;
    /// <summary>
    /// How long a fallen walker must have lain still for one that can't get up to count as down for good (seconds).
    /// </summary>
    const float LainLong = 3;
    /// <summary>
    /// Whether its body touched anything in the last step (a static, another vehicle). Not saved.
    /// </summary>
    internal bool Touching;
    /// <summary>
    /// The other vehicle its body touched in the last step (0: none). Not saved.
    /// </summary>
    internal int TouchingVehicle;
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
    /// Whether the rider of <paramref name="seat"/> works a weapon station now (<see cref="VehicleWeapons.Works"/>): one with an armed weapon
    /// and its electricity, its operator this seat's rider (a driver's station: whoever drives), acting there (not <see cref="Passive"/>).
    /// </summary>
    public bool Mans(int seat)
    {
        if (seat < 0 || seat >= Riders.Length) return false;

        for (int i = 0; i < Stations.Length; i++)
            if (VehicleWeapons.Works(this, i) && VehicleWeapons.Seat(this, i) == seat) return true;

        return false;
    }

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
