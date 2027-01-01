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
/// right). A hull's steering is the turn rate it asks (0: hold the heading, <see cref="HullDynamics"/>), and its <paramref name="Side"/> (-1 .. 1)
/// the share of its thrusters' side force toward its +x (none without thrusters); every other vehicle ignores the side. A hull's
/// <paramref name="Slide"/> leaves its heading to its driver (<see cref="VehicleRoute.Heading"/>): its thrusters go to the side first, and
/// its helmsman turns only for a turn asked, the steering then the yaw rate itself whichever way it goes (<see cref="HullPlane"/>).
/// </summary>
internal record struct DriveInput(float Throttle, float Brake, float Steer, float Side = 0, bool Slide = false)
{
    /// <summary>
    /// Whether the player drives it by hand (<see cref="VehicleDriver.Direct"/>): a walker's legs then hold nothing back
    /// (<see cref="WalkerDynamics.Drive"/>).
    /// </summary>
    public bool ByHand { get; init; }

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
        int keep = Math.Min(Riders.Length, next.Seats.Count);
        var riders = Enumerable.Repeat(CharacterId.None, next.Seats.Count).ToArray();
        var seated = new long[next.Seats.Count];
        bool[] passive = new bool[next.Seats.Count], sheltering = new bool[next.Seats.Count];
        var covered = new int[next.Seats.Count];
        Array.Copy(Covered, covered, keep);
        Array.Copy(Riders, riders, keep);
        Array.Copy(SeatedAt, seated, keep);
        Array.Copy(Passive, passive, keep);
        Array.Copy(Sheltering, sheltering, keep);
        var kept = Definition.FuelSlots.ToList();
        Stations = VehicleWeapons.Refit(Stations, Definition, next, Unalerted);
        // A height nobody set goes with the definition's.
        if (CruiseHeight == (Definition.Flight?.CruiseHeight ?? 0)) CruiseHeight = next.Flight?.CruiseHeight ?? 0;
        (Definition, Riders, SeatedAt, Passive, Sheltering, Covered) = (next, riders, seated, passive, sheltering, covered);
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
    /// The litres in the chassis' own regular tank (a new vehicle's is full; none where it has built-in tanks instead) and its own transport
    /// tank (empty), which have no item; saved and hashed. A fuel slot's tank keeps its litres in its item (<see cref="FuelTanks"/>).
    /// </summary>
    public float OwnFuel { get; set; } = definition.BuiltInTanks.Count > 0 ? 0 : FuelTanks.Own(definition, FuelPool.Tanks);
    public float OwnCargo { get; set; }
    /// <summary>
    /// The litres in each of the chassis' built-in tanks (<see cref="VehicleDefinition.BuiltInTanks"/>; a new vehicle's full) and their
    /// switches (starting <see cref="FuelTanks.BuiltInDefault"/>), by index; saved and hashed.
    /// </summary>
    public float[] BuiltIn { get; set; } = [.. definition.BuiltInTanks.Select(t => t.Capacity)];
    public FuelTap[] BuiltInTaps { get; set; } = [.. definition.BuiltInTanks.Select(_ => FuelTanks.BuiltInDefault)];
    /// <summary>
    /// The litres in the tanks its engine burns (<see cref="FuelTanks.Used"/>), and in its transport tanks.
    /// </summary>
    public float Fuel => FuelTanks.Used(this);
    public float FuelCargo => FuelTanks.Total(this, FuelPool.Cargo);
    /// <summary>
    /// What its engine uses of each kind of store it works on, in the order of its definition's <see cref="VehicleDefinition.Feed"/> (one that
    /// does nothing for a vehicle that works on none).
    /// </summary>
    internal FeedState[] Feeds { get; private set; } = FeedState.Refit([], definition);
    /// <summary>
    /// The first feed's figures: an engine's fuel, a steam engine's water, a drive's charge.
    /// </summary>
    public float FuelBurn { get => Feeds[0].Burn; set => Feeds[0].Burn = value; }
    public float FuelOwed { get => Feeds[0].Owed; set => Feeds[0].Owed = value; }
    /// <summary>
    /// The work its drive did this tick on its wheels, its legs or a rotor's way (joules): summed over the physics steps, taken by
    /// <see cref="VehicleFuel.Step"/> after them, so 0 between ticks.
    /// </summary>
    internal float DriveWork { get; set; }
    /// <summary>
    /// The switches of each of its <see cref="VehicleDefinition.FuelSlots"/>' tanks, by index (saved and hashed; a tank put in starts as its
    /// component says, <see cref="FuelSlot.Default"/>): what the engine and workers do with it (<see cref="FuelTanks"/>, <see cref="VehicleRefuels"/>).
    /// </summary>
    public FuelTap[] Taps { get; set; } = [.. definition.FuelSlots.Select(s => s.Default)];
    /// <summary>
    /// The seconds of the window its feeds' rates are averaged over (<see cref="FeedState.Rate"/>), and the way (units) and the seconds of its
    /// travelling that their use on 100 km is told by (<see cref="Per100Km"/>), the older the fainter. Shown only: not saved or hashed.
    /// </summary>
    internal float RateSeconds { get; set; }
    internal float TripWay { get; set; }
    internal float TripSeconds { get; set; }
    /// <summary>
    /// What it uses of feed <paramref name="index"/> on 100 km as it last travelled (<see cref="VehicleFuel.Tell"/>; negative: not far enough yet
    /// to tell), kept while it stands.
    /// </summary>
    internal float Per100Km(int index) => TripSeconds >= VehicleFuel.TripLeast ? Feeds[index].Trip / TripWay * VehicleFuel.UnitsPer100Km : -1;
    /// <summary>
    /// The first feed's rate standing and its use on 100 km.
    /// </summary>
    public float FuelRate => Feeds[0].Rate;
    public float FuelPer100Km => Per100Km(0);
    /// <summary>
    /// The kind of store its engine works on and has nothing left of in those it uses (no such store at all included; the first, of several; null:
    /// none). Never with <see cref="VehicleCheat.FreeFuel"/>.
    /// </summary>
    internal FuelPool? Lacking
    {
        get
        {
            var d = Definition;
            if (d.Feeds == 0 || Cheats.Contains(VehicleCheat.FreeFuel)) return null;

            for (int i = 0; i < d.Feeds; i++)
                if (d.Feed(i).Pool is var pool && !(FuelTanks.Used(this, pool) > 0)) return pool;

            return null;
        }
    }
    /// <summary>
    /// Whether what its engine works on ran out (<see cref="Lacking"/>): fuel, a steam engine's water or carbon, a drive's charge. Its engine does
    /// not run and it takes no move order.
    /// </summary>
    public bool Dry => Lacking is not null;
    /// <summary>
    /// A steam engine's boiler (null: no steam engine).
    /// </summary>
    internal BoilerState? Boiler { get; private set; } = definition.Power.Steam is null ? null : new BoilerState();
    /// <summary>
    /// Whether it draws water out of a lake or a river now (<see cref="VehicleWater"/>).
    /// </summary>
    internal bool DrawsWater => Boiler is { Draws: true };
    /// <summary>
    /// Whether it could go, but for its boiler, which isn't hot enough yet: its fire is lit, and it takes orders.
    /// </summary>
    internal bool Heating => Boiler is { Ready: false } && Able;
    /// <summary>
    /// Whether it is under way by an order and waits for steam, its own or that of another one the same order sent (<see cref="VehicleBoiler.Await"/>):
    /// it stands or lies where it is, and nothing counts as stuck or lost meanwhile. Found again every tick, not saved.
    /// </summary>
    internal bool Awaits;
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
    /// Whether its engine runs or is starting (<see cref="VehicleEngines"/>; a steam engine's: whether its fire is lit), the tick its last start
    /// began, the ticks it has idled with nothing to do (all saved), and the driver it last had (a new one starts it; not saved:
    /// <see cref="EngineResumed"/>).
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
    /// Whether its driver left the seat by itself since the engine's last step (<see cref="VehicleEngines.GetOut"/>). Not saved: riders get out
    /// before that step in the same tick.
    /// </summary>
    public bool EngineOffAsked { get; set; }
    /// <summary>
    /// Whether its engine drives it now: running, its start over (<see cref="VehicleEngines.Step"/>'s answer at the last tick).
    /// </summary>
    public bool EngineRuns { get; set; }
    /// <summary>
    /// The electricity asked for aboard, what is made of that now, the engine's share of it (with what it charges), what the generators and
    /// batteries on its deck can give now and what goes into its batteries (negative: out of them; units, <see cref="VehicleElectrics"/>), and whether its lamps ask and get none, and how many of its deck's
    /// buildings do. An electric drive's share is what its batteries give for it. Found again every tick.
    /// </summary>
    public float ElectricAsked, ElectricLoad, EngineLoad, DeckMakes, DeckFlow;
    /// <summary>
    /// The power that went into its batteries (<see cref="ComponentDefinition.Battery"/>) at the last tick, in kilowatts (negative: out of them,
    /// for its drive and for what is used aboard). Shown only: not saved or hashed.
    /// </summary>
    public float BatteryFlow;
    /// <summary>
    /// That it is plugged in (<see cref="VehicleCharging"/>; null: it isn't).
    /// </summary>
    internal PlugState? Plug;
    /// <summary>
    /// The vehicles on its deck that are plugged in to it, and what they get of its electricity (units). Found again every tick.
    /// </summary>
    internal readonly List<Vehicle> Fed = [];
    public float FedLoad;
    public bool LampsDead;
    public int DeckDead;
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
    /// A hull's room round it as last looked at (<see cref="HullRoom"/>; its share of the waves follows it; not saved, looked at again soon after a load).
    /// </summary>
    internal float Room = float.PositiveInfinity;
    /// <summary>
    /// A hull's share of the waves (<see cref="HullSea"/>; neither saved nor hashed: the waves are the drawn water's, after a load it eases
    /// onto them again) and how much of its screw is in the water after the last physics step (<see cref="HullDynamics.Immersed"/>).
    /// </summary>
    internal float SeaShare, Immersion = 1;
    /// <summary>
    /// The water a hull moved with it at the last physics step (<see cref="HullInertia.Added"/>: kilograms along its axes, kg units² about
    /// them; none out of the water): what a blow from outside is taken with (<see cref="HullInertia.Strike"/>). Worked out again every step,
    /// so not saved.
    /// </summary>
    internal (Vector3 Linear, Vector3 Angular) Added;
    /// <summary>
    /// How the water under a hull moved at the last physics step (<see cref="HullDynamics"/>: its pitch rate about the hull's x, its rise and its
    /// roll rate about the hull's z; null before its first step): the water it moves with it is carried by the change. Not saved: a hull's
    /// first step after a load takes the water as it finds it.
    /// </summary>
    internal Vector3? WaterWas;
    /// <summary>
    /// Whether waves were there to read for the hull at the last tick, and the ticks left of its settling onto waves that just came under it
    /// (<see cref="HullSea"/>; not saved).
    /// </summary>
    internal bool WavesCovered;
    internal int SeaSettle;
    /// <summary>
    /// A hull's sea roughness of late (<see cref="HullSea.Roughness"/>: the mean square of the water's height over its level, units²) and the
    /// ticks it has been measured (not saved: measured again after a load).
    /// </summary>
    internal float SeaRough;
    internal int RoughTicks;
    /// <summary>
    /// The speed a hull's driver eased off to after being thrown about by the waves (<see cref="SeaFeel.Watch"/>; units per second, max: free),
    /// the seconds since it was last thrown and those it has been clear of the water now. Not saved, as the sea it was measured in is not:
    /// after a load it starts free.
    /// </summary>
    internal float SeaEased = float.MaxValue, SeaSteady, SeaAir;
    /// <summary>
    /// The ticks a hull has lain tilted past the recovery tilt (<see cref="HullSea.Capsized"/>; saved and hashed).
    /// </summary>
    internal int TiltedTicks;
    /// <summary>
    /// A hull's screw as it turns now, a signed share of full ahead (-1 full astern to 1), following the throttle at its response
    /// (<see cref="HullDynamics.ResponseOf"/>) and through idle to reverse; saved and hashed.
    /// </summary>
    internal float ScrewShare;
    /// <summary>
    /// Its further screws as they turn (<see cref="WaterHull.MoreScrews"/>, in their order; as <see cref="ScrewShare"/>, each following its own
    /// asked share: two screws apart turn the hull one ahead and one astern); saved and hashed.
    /// </summary>
    internal float[] MoreScrewShares = [];
    /// <summary>
    /// A hull's rudders' angle as its helmsman put them over in the last physics step (radians; positive turns its nose toward +x going ahead;
    /// <see cref="HullPlane"/>): drawn only, not saved.
    /// </summary>
    internal float Rudder;
    /// <summary>
    /// A hull's bow and stern thrusters as they pushed in the last physics step, each a signed share of its push at rest (-1 .. 1; positive
    /// pushes the hull toward +x; 0 without thrusters, with the engine off or out of the water; <see cref="HullPlane"/>): drawn only, not saved.
    /// </summary>
    internal float BowThrust, SternThrust;
    /// <summary>
    /// A test's input for a vehicle in place of its driver's while it is set and the vehicle is driven (null: its driver's; not saved).
    /// </summary>
    internal DriveInput? Manual;
    /// <summary>
    /// Its anchors (<see cref="VehicleAnchors"/>; none without <see cref="WaterHull.Anchors"/>); saved and hashed.
    /// </summary>
    internal AnchorState[] Anchors = VehicleAnchors.Make(definition);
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
    /// A hull sliding or backing to a point by its helm's zones (<see cref="HullEvasion"/>, <see cref="VehicleRoute.Helm"/>): how far it may
    /// go that way before another vehicle (units; none in the way: the most). Found again every tick, not saved.
    /// </summary>
    internal float HelmRoom = float.MaxValue;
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
    /// Whether the player has it stay where it is, whatever else it could do: an anchor holds it (<see cref="VehicleAnchors.Holding"/>) or it is
    /// plugged in (<see cref="VehicleCharging"/>). It is refused every order to move until that is undone (<see cref="VehicleOrders.TiedText"/>).
    /// </summary>
    internal bool Tied => Plug is not null || VehicleAnchors.Holding(this);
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
    /// The search for its way ran out of time (<see cref="RoutePlanner.Ask.Limit"/>).
    /// </summary>
    NoTime,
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
    /// How long after the last of the held button's orders pressing it again goes on with direct control at once (seconds of the player's,
    /// <see cref="VehicleSystem.ClockSpeed"/>).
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
    /// Seconds since the last path request, and the player's seconds since the last move order given, taken or refused.
    /// </summary>
    public float SinceAsk = float.MaxValue, SinceOrder = float.MaxValue;
    /// <summary>
    /// Whether it is under direct control, by a held button's orders (<see cref="PlayerMoves"/>): the driver aims straight at the goal.
    /// </summary>
    public bool Steering;
    /// <summary>
    /// Whether a hull's driver (<see cref="VehicleDriver.Stop"/>) or an aircraft's pilot takes its way off now: direct control was let go or, of a
    /// hull, its order ended, at its goal (<see cref="Arrive"/>) or before it (<see cref="Halt"/>); decided by the user: it stops then with all it
    /// has. One on the ground needs none: without a goal its brakes are on.
    /// </summary>
    public bool Stopping;
    /// <summary>
    /// How long a hull has been <see cref="Stopping"/> (seconds).
    /// </summary>
    public float StoppingFor;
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
    /// The move order's own goal while it is reached in stages (<see cref="VehicleDeckRoutes"/>: off a deck, to a ramp's approach point, the
    /// leg on the deck), <see cref="Goal"/> being the stage's; null otherwise.
    /// </summary>
    public Vector3? Final;
    /// <summary>
    /// The way a leg on a deck is driven (1 forward, -1 backing; 0: the driver picks, as usual).
    /// </summary>
    public sbyte Forced;
    /// <summary>
    /// Its trip aboard, off or about a carrier's deck (<see cref="VehicleDeckRoutes"/>), kept with <see cref="Final"/>; null otherwise.
    /// </summary>
    public DeckTrip? Trip;

    /// <summary>
    /// A ground vehicle's planned way: the goal its <see cref="Path"/> was planned for (null: none yet, it waits),
    /// the plan in flight (0: none), whether it must get back onto its path (pushed off it, or backed off something), how many tries at
    /// that failed in a row, and the seconds since the plan was asked for.
    /// </summary>
    public Vector3? PlanFor;
    public long PlanRequest;
    /// <summary>
    /// A vehicle that first drives a way out of where it stands parked (<see cref="VehicleColumns"/>): where that way ends and the heading
    /// there, from where its way to the goal is planned before it moves (null: nothing planned ahead), and the plan once it is in, driven when
    /// it is out.
    /// </summary>
    public (Vector3 At, Vector2 Heading)? Ahead;
    public (IReadOnlyList<Vector3> Path, IReadOnlyList<float> Costs)? Planned;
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
    /// Whether the goal is a spot already chosen with room for the vehicle (a column's parking spot): its plan ends there as it is
    /// (<see cref="GoalFit"/> moved one beside another's spot away, the others' spots being closed to it).
    /// </summary>
    public bool Placed;
    /// <summary>
    /// Whether the goal is its own place among several vehicles one order sent (<see cref="VehicleConvoys.Send"/>).
    /// </summary>
    public bool Group;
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
    /// The side a hull comes round on toward an aim behind it (1 to starboard, -1 to port; 0: none chosen), kept until the aim is ahead
    /// (<see cref="VehicleDriver"/>: the side with open water).
    /// </summary>
    public float TurnSide;
    /// <summary>
    /// How a hull's helmsman takes the goal (<see cref="HelmZones"/>): decided once for an order to a hull sent alone, taken again every
    /// tick under direct control; null: not decided (an order not yet driven, or one for a group, a column or the combat AI, which navigate).
    /// </summary>
    public Helm? Helm;
    /// <summary>
    /// The heading a hull's slide keeps (radians, its <see cref="Vehicle.Yaw"/> as the slide started; null: not sliding) and whether its
    /// driver is bringing it back (<see cref="VehicleDriver"/>: past a few degrees off it, until it is near it again). An angle, not a rate
    /// (decided with the user: the way to the point comes first, not fighting the sea).
    /// </summary>
    public float? Heading;
    public bool Correcting;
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
    /// A hull's grounding on this order (<see cref="HullAground"/>): the seconds it has lain on the bed making no way, the seconds left of its
    /// helmsman's try to get it off (0: not trying), the way it tries (1 ahead, -1 astern) and the side it pushes to, where it went aground and
    /// how often on this order.
    /// </summary>
    public float Grounded, Refloat, RefloatWay, RefloatSide;
    public Vector2? GroundedAt;
    public int Groundings;
    /// <summary>
    /// The combat AI's steer (<see cref="VehicleCombat"/>): <see cref="Goal"/> is its point, driven straight at as direct control is, at the
    /// speed it gives (<see cref="VehicleDriver.Tactical"/>); no search, no arrival. Null: not the AI's.
    /// </summary>
    public TacticalSteer? Tactic;
    /// <summary>
    /// The combat AI's speed for a leg it drives by near searches (<see cref="Seek"/>; units per second): the driver's cap besides its own.
    /// </summary>
    public float Pace = float.MaxValue;
    /// <summary>
    /// How the driver takes its path's ground on the combat AI's leg (<see cref="Seek"/>): its costs over <see cref="Roughness"/> (1: as
    /// planned; a fight's share, <see cref="GroundFeel.Fight"/>), and no slower for them than <see cref="RoughFloor"/> (units per second: pressed
    /// by hostiles). Tilt and crests are taken as ever.
    /// </summary>
    public float Roughness = 1, RoughFloor;

    /// <summary>
    /// Sets the combat AI's point and how it is driven (<see cref="Tactic"/>), the rest of the route dropped when it was not the AI's already.
    /// </summary>
    public void Steer(Vector3 point, TacticalSteer steer)
    {
        if (Tactic is null) Set(null);
        (Goal, Tactic) = (point, steer);
    }

    /// <summary>
    /// Sets the combat AI's point to be reached by near searches (<see cref="Chase"/>) and followed as a path: a new route when it was not one
    /// already, else the point moved on once it moved further than <paramref name="moved"/>. Lenient: a way that gets nowhere ends without a
    /// failure.
    /// </summary>
    public void Seek(Vector3 point, float moved)
    {
        if (Tactic is not null || Chase is not { } chased)
        {
            Set(point);
            (Chase, Lenient) = (point, true);
            return;
        }

        if (Vector3.Distance(chased, point) <= moved) return;

        (Goal, Chase, Stale) = (point, point, Path.Count > 0);
    }

    /// <summary>
    /// Sets a new goal (null: none) and drops the old path and the order's stages.
    /// </summary>
    public void Set(Vector3? goal)
    {
        Tactic = null;
        (Goal, Path, Next, Request, Stuck, Reversing, Retries, Backing, Escape) = (goal, [], 0, 0, 0, 0, 0, false, -1);
        (Final, Forced, Trip, Stale, Asked, Steering, Stopping, StoppingFor) = (null, 0, null, false, null, false, false, 0);
        (Partial, Beyond, Costs, Fails, StuckAt, Blocked) = (false, 0, [], 0, null, null);
        (Trailing, Chase, Nearest, NoCloser, CameIn, Reached, Best, SinceBest) = (false, null, float.MaxValue, 0, false, false, float.MaxValue, 0);
        (Disagree, Swing, TurnSide, Lenient, Lying, Backed, Placed, Group, Helm) = (0, 0, 0, false, false, 0, false, false, null);
        (Heading, Correcting) = (null, false);
        (PlanFor, PlanRequest, Rejoin, RejoinFails, Stall, Pace, Roughness, RoughFloor) = (null, 0, false, 0, 0, float.MaxValue, 1, 0);
        (Grounded, Refloat, RefloatWay, RefloatSide, GroundedAt, Groundings) = (0, 0, 0, 0, null, 0);
        (Ahead, Planned) = (null, null);
        Blocks.Clear();
    }

    /// <summary>
    /// Drives the way planned for <paramref name="goal"/> from here on, as it is.
    /// </summary>
    public void Drive(Vector3 goal, IReadOnlyList<Vector3> path, IReadOnlyList<float> costs)
    {
        (Path, Costs, Next, Stale, Partial, Beyond) = (path, costs, 0, false, false, 0);
        (PlanFor, Rejoin, RejoinFails, Fails) = (goal, false, 0, 0);
        (Ahead, Planned) = (null, null);

        // Its headway is measured along this path from here on.
        (Best, SinceBest) = (float.MaxValue, 0);
    }

    /// <summary>
    /// The path a move order keeps driving on (<see cref="Resume"/>): the path, the point it heads for, the search in flight and its goal, and
    /// the helm's zone, the slide's heading and whether it backs.
    /// </summary>
    public readonly record struct Kept(IReadOnlyList<Vector3> Path, int Next, long Request, Vector3? Asked, bool Partial,
        float Beyond, IReadOnlyList<float> Costs, Helm? Helm, float? Heading, bool Correcting, bool Backing);

    /// <summary>
    /// What <see cref="Resume"/> takes back after a move order set its goal.
    /// </summary>
    public Kept Keep() => new(Path, Next, Request, Asked, Partial, Beyond, Costs, Helm, Heading, Correcting, Backing);

    /// <summary>
    /// After a move order set a plain new goal: the old path is driven on as <see cref="Stale"/>, so the driver does not brake for the new
    /// search. A search in flight goes on only when it is for this same goal; else it is dropped, and the new goal's does not wait for it.
    /// Under direct control (<paramref name="steer"/>) it steers, with the helm's zone and the slide's heading it had, and backs on if it did.
    /// </summary>
    public void Resume(Kept kept, bool steer)
    {
        (Path, Next, Partial, Beyond, Costs) = (kept.Path, kept.Next, kept.Partial, kept.Beyond, kept.Costs);
        if (kept.Asked == Goal) (Request, Asked) = (kept.Request, kept.Asked);
        Stale = Path.Count > 0;
        Steering = steer;
        // Steered by hand, a hull keeps the zone it took (HelmZones holds it a little past its border) and any other backs on past a right angle.
        Helm = Steering ? kept.Helm : null;
        Backing = Steering && kept.Backing;
        (Heading, Correcting) = Steering ? (kept.Heading, kept.Correcting) : (null, false);
        if (steer) SinceOrder = 0;
    }

    /// <summary>
    /// Ends the order of <paramref name="v"/> before its goal, to stop where it is: a hull that does not lie at anchor takes its way off
    /// (<see cref="Stopping"/>), where <see cref="Set"/> leaves it to the water.
    /// </summary>
    public void Halt(Vehicle v)
    {
        Set(null);
        Stopping = v.Definition.Medium == VehicleMedium.Water && !VehicleAnchors.Holding(v);
    }

    /// <summary>
    /// The stage's goal of <paramref name="v"/> reached: no goal until the next stage is planned (the order's own goal kept), and it stops there as
    /// it does before a goal (<see cref="Halt"/>). Left to the water at its goal, a hull ran on with the way it had and on what its screws still
    /// pushed as they wound down, a boat backed to a point close by for 100 m.
    /// </summary>
    public void Arrive(Vehicle v)
    {
        var (final, trip) = (Final, Trip);
        Halt(v);
        (Final, Trip, Reached) = (final, trip, true);
    }
}

/// <summary>
/// One ramp's state (<see cref="Vehicle.Ramps"/>, <see cref="VehicleRamps"/>): saved by whether it is down, hashed whole.
/// </summary>
internal sealed class RampState
{
    /// <summary>
    /// How far it is lowered (0 raised, 1 lowered).
    /// </summary>
    public float Lowered;
    /// <summary>
    /// Whether it is going down (or is down) rather than up.
    /// </summary>
    public bool Down;
    /// <summary>
    /// Its fit to the ground (<see cref="VehicleRamps"/> makes it reach the ground as it goes down): a plate that only tilts, how many times its
    /// definition's length it is when lowered; a sliding one, its lowered angle (radians).
    /// </summary>
    public float Fit = 1;
    /// <summary>
    /// Whether <see cref="Fit"/> was fitted to the ground where the vehicle stands now (cleared when it is ordered down).
    /// </summary>
    public bool Fitted;
    /// <summary>
    /// Whether it is fully down and staying down: the deck is open from its side.
    /// </summary>
    public bool Open => Down && Lowered >= 1;
    /// <summary>
    /// Its plate and its gate in the physics scene and the sizes they were made for (null: not made yet).
    /// </summary>
    internal (BodyHandle Body, Vector3 Size)? Plate, Gate;
}

