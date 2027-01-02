using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A kind of vehicle a mod defines: its body, wheels, seats and power. The vehicle's space has x to the right, y up and z forward,
/// its origin at the body box's middle. This file is what a mod fills in and what follows from it; what components make of it is in <c>.Fitting</c>, what can be wrong
/// with it in <c>.Problems</c>.
/// </summary>
public sealed partial record VehicleDefinition(string Id)
{
    /// <summary>
    /// The name the interface shows.
    /// </summary>
    public string Name { get; init; } = "";
    /// <summary>
    /// What it moves on: ground, water or air.
    /// </summary>
    public VehicleMedium Medium { get; init; } = VehicleMedium.Ground;
    /// <summary>
    /// The body's collision box: its full width, height and length (units).
    /// </summary>
    public Vector3 Size { get; init; } = new(18, 6, 36);
    /// <summary>
    /// The box its mass is spread over, for how hard it is to turn, pitch and roll (its full width, height and length; null:
    /// <see cref="Size"/>). A vehicle much wider than its main box (a motorcycle with a sidecar) gives its whole width here: taken
    /// for as narrow as that box, its tyres' hold threw it from side to side.
    /// </summary>
    public Vector3? MassSize { get; init; }
    /// <summary>
    /// The empty vehicle's mass in kilograms: as the mod gives it, the chassis alone; as a vehicle has it (<see cref="WithInstalled"/>),
    /// with the weight of every installed component. Its riders, deck passengers and inventory are its load on top.
    /// </summary>
    public float Mass { get; init; } = 800;
    /// <summary>
    /// The load in kilograms the springs, brakes and buoyancy are set for on top of <see cref="Mass"/>: at it the vehicle
    /// rides at its wheels' <see cref="WheelDefinition.Rest"/>, or floats at its hull's draft; more sags it, less lifts it. A rotor craft
    /// whose engine doesn't lift it with this and full tanks is <see cref="Powerless"/>.
    /// </summary>
    public float DesignLoad { get; init; }
    /// <summary>
    /// The mass it is laden with by design, what the springs, brakes, buoyancy and the top speed are set for: <see cref="Mass"/>,
    /// <see cref="DesignLoad"/> and its tanks, water and carbon stores full (<see cref="FuelMass"/>).
    /// </summary>
    public float DesignMass => Mass + DesignLoad + FuelMass;
    /// <summary>
    /// A litre of fuel's mass and a litre of water's (kg).
    /// </summary>
    public const float FuelDensity = 0.8f, WaterDensity = 1;
    /// <summary>
    /// The litres of fuel its tanks hold: as the mod gives it, the chassis' own; as a vehicle has it (<see cref="WithInstalled"/>), with
    /// every installed component's <see cref="ComponentDefinition.Fuel"/>.
    /// </summary>
    public float FuelCapacity { get; init; }
    /// <summary>
    /// The litres of fuel its engine burns an hour at its full rated power (0: it needs no fuel): as the mod gives it, the
    /// chassis' own; as a vehicle has it, with every installed component's <see cref="ComponentDefinition.Burn"/>. The hour is the one the
    /// speeds shown go by, 3600 seconds of game time (never the game clock's, 33 times shorter), so a real engine's litres an hour make
    /// a real consumption on the way. At idle it burns <see cref="VehicleFuel.IdleShare"/> of that, at full load all of it, between them by
    /// the power it uses.
    /// </summary>
    public float Burn { get; init; }
    /// <summary>
    /// The chassis' own multiplier on what its engine burns (1: as the engine's figure), or uses of water, carbon or charge.
    /// </summary>
    public float FuelUse { get; init; } = 1;
    /// <summary>
    /// Whether it needs fuel: an engine's that burns some (steam engines and electric drives burn none). Without fuel its engine does not run
    /// (<see cref="Vehicle.Dry"/>).
    /// </summary>
    public bool Fuelled => Burn > 0 && Power is { Source: PowerSource.Engine, Steam: null, Electric: null };
    /// <summary>
    /// How many kinds of store its engine works on (<see cref="Feed"/>): fuel, or water and carbon, or its batteries; none for one that burns
    /// nothing or is driven by muscle.
    /// </summary>
    internal int Feeds => Power.Source != PowerSource.Engine ? 0 : Power.Steam is not null ? 2 : Power.Electric is not null || Burn > 0 ? 1 : 0;
    /// <summary>
    /// What its engine uses of the <paramref name="index"/>th kind of store it works on (<see cref="Feeds"/>).
    /// </summary>
    internal EngineFeed Feed(int index)
    {
        float kilowatts = Power.Watts / 1000;
        return Power switch
        {
            { Steam: { } steam } when index == 0 => new EngineFeed(FuelPool.Water, steam.Water * kilowatts * FuelUse, steam.WaterIdle),
            { Steam: { } steam } => new EngineFeed(FuelPool.Carbon, steam.Carbon * kilowatts * FuelUse, steam.CarbonIdle),
            { Electric: { } electric } => new EngineFeed(FuelPool.Battery, kilowatts / electric.Efficiency * FuelUse, 0),
            _ => new EngineFeed(FuelPool.Tanks, Burn * FuelUse, VehicleFuel.IdleShare),
        };
    }
    /// <summary>
    /// The mass of what its stores hold for an engine when they are full: fuel, water, carbon (kg). A battery's charge weighs nothing.
    /// </summary>
    public float FuelMass => FuelCapacity * FuelDensity + WaterCapacity * WaterDensity + CarbonCapacity;
    /// <summary>
    /// The litres of water, the kilograms of carbon and the kilowatt hours its stores hold together, and the most electricity its batteries
    /// charge with (units), as a vehicle has it (<see cref="WithInstalled"/>): every installed component's
    /// (<see cref="ComponentDefinition.Water"/>, <see cref="ComponentDefinition.Carbon"/>, <see cref="ComponentDefinition.Battery"/>,
    /// <see cref="ComponentDefinition.ChargeRate"/>). A chassis has no such store of its own: as the mod gives it they are 0.
    /// </summary>
    public float WaterCapacity { get; init; }
    public float CarbonCapacity { get; init; }
    public float BatteryCapacity { get; init; }
    public float ChargeRate { get; init; }
    /// <summary>
    /// The litres of fuel it carries as cargo (transport tanks): as the mod gives it, the chassis' own; as a vehicle has it, with every
    /// installed component's <see cref="ComponentDefinition.FuelCargo"/>. Its engine never burns it, workers refuel it and draw from it as its
    /// tanks' switches say (<see cref="FuelTanks"/>), and its weight is load, not part of the <see cref="DesignMass"/>.
    /// </summary>
    public float FuelCargoCapacity { get; init; }
    /// <summary>
    /// Whether any number of workers may pour into and take from its tanks and its fuel cargo at once, and each twice as fast
    /// (<see cref="VehicleRefuels.Pace"/>), else one at a time (one per built-in tank): as the mod gives it, the chassis' own; as a vehicle has
    /// it, also true where any installed component that adds to that pool is <see cref="ComponentDefinition.FuelShared"/>.
    /// </summary>
    public bool FuelShared { get; init; }
    public bool FuelCargoShared { get; init; }
    /// <summary>
    /// The same for its water and its carbon (as a vehicle has it: where any component that adds to them is <see cref="ComponentDefinition.FuelShared"/>).
    /// </summary>
    public bool WaterShared { get; init; }
    public bool CarbonShared { get; init; }
    /// <summary>
    /// The slots whose installed component is a store (a tank, one of water or carbon, a battery), with what it holds and the switches it starts
    /// with (as a vehicle has it, <see cref="WithInstalled"/>; none as the mod gives it): the stores the player sets the switches of
    /// (<see cref="Vehicle.Taps"/>). The chassis' own tank is no slot's and has no item: refuelled, never drawn from, burnt last
    /// (<see cref="FuelTanks"/>).
    /// </summary>
    public IReadOnlyList<FuelSlot> FuelSlots { get; init; } = [];
    /// <summary>
    /// The tanks the chassis' own regular fuel lies in, named and placed (none: one tank, unnamed): their litres add up to its own
    /// <see cref="FuelCapacity"/>. Each is a tank of its own, with its litres and its switches (<see cref="Vehicle.BuiltIn"/>,
    /// <see cref="Vehicle.BuiltInTaps"/>: used, taking, not giving to start with), shown on the window's Fuel tab as a fuel slot's tank is; the
    /// ones worked together (burnt, filled or drawn from) share the litres by what each holds or has room for, so tanks equally full stay so
    /// (<see cref="FuelTanks"/>). Their pool takes one worker per tank at once unless it is shared (<see cref="FuelShared"/>).
    /// </summary>
    public IReadOnlyList<BuiltInTank> BuiltInTanks { get; init; } = [];
    /// <summary>
    /// The centre of mass in the vehicle's space (lower is steadier).
    /// </summary>
    public Vector3 CentreOfMass { get; init; } = new(0, -2, 0);
    /// <summary>
    /// The meshes drawn with the body.
    /// </summary>
    public IReadOnlyList<VehiclePart> Parts { get; init; } = [];
    /// <summary>
    /// The wheels (a ground vehicle needs at least three, one with a <see cref="Balance"/> two).
    /// </summary>
    public IReadOnlyList<WheelDefinition> Wheels { get; init; } = [];
    /// <summary>
    /// The drive axles drawn from the centreline to the wheels (null: none).
    /// </summary>
    public DrivetrainDefinition? Drivetrain { get; init; }
    /// <summary>
    /// The seats, in the order they are taken; exactly one is the driver's, none without a drive (<see cref="PowerSource.None"/>).
    /// </summary>
    public IReadOnlyList<SeatDefinition> Seats { get; init; } = [];
    /// <summary>
    /// Its own weapon stations (its components add theirs, <see cref="ComponentDefinition.Weapons"/>): each a mount for a weapon or an arm
    /// that carries some, worked by one of its seats' riders or its driver. As it has them now: <see cref="Stations"/>.
    /// </summary>
    public IReadOnlyList<WeaponStationDefinition> Weapons { get; init; } = [];
    /// <summary>
    /// The room for ammunition of its own (null: <see cref="AmmoStoreDefinition.Default"/> when it has <see cref="Weapons"/> of its own, none
    /// without). With its components' (<see cref="ComponentDefinition.AmmoStore"/>): <see cref="AmmoGrid"/>.
    /// </summary>
    public AmmoStoreDefinition? AmmoStore { get; init; }
    /// <summary>
    /// Its ammo store as fitted (null: none): one grid of its own room and that of every installed component that brings some, as wide as
    /// the widest and their heights added (<see cref="AmmoStoreDefinition.Join"/>). Its weapons take their ammunition from it alone, and it
    /// takes nothing but ammunition.
    /// </summary>
    public AmmoStoreDefinition? AmmoGrid => Plain is null ? AmmoStoreDefinition.Of(AmmoStore, Weapons) : FittedAmmo;
    /// <summary>
    /// <see cref="AmmoGrid"/> of a definition made with its components (<see cref="WithInstalled"/>).
    /// </summary>
    AmmoStoreDefinition? FittedAmmo { get; init; }
    /// <summary>
    /// The drive power. An engine's watts here are the chassis' own (0 for one whose engines are components: theirs are added).
    /// </summary>
    public VehiclePower Power { get; init; } = new();
    /// <summary>
    /// The steering wheels' largest turn (radians).
    /// </summary>
    public float MaxSteer { get; init; } = 0.6f;
    /// <summary>
    /// Steering by the sides' drive (null: by the wheels that steer). Its driver turns on the spot instead of backing and looping.
    /// </summary>
    public SkidSteering? Skid { get; init; }
    /// <summary>
    /// Kept upright by its rider on wheels in one line (null: it stands on its wheels by itself). Such a vehicle needs only two wheels.
    /// </summary>
    public BalanceDefinition? Balance { get; init; }
    /// <summary>
    /// Walks on legs instead of rolling on wheels (null: a vehicle on wheels or none). A walker has no wheels; its feet's grip and what
    /// walking costs are its <see cref="Ground"/> (null: <see cref="WalkerDynamics.Feet"/>), and it turns on the spot as a skid-steered
    /// vehicle does.
    /// </summary>
    public WalkerDefinition? Walker { get; init; }
    /// <summary>
    /// How it turns on the spot when it does (a skid-steered vehicle's sides, a walker's feet; null: by steering wheels).
    /// </summary>
    internal SkidSteering? Turning => Skid ?? (Walker is { } walker ? new SkidSteering { TurnRate = walker.TurnRate, Scrub = 0 } : null);
    /// <summary>
    /// What it makes in ideal conditions (units per second; 10 units a metre): flat hard ground, still air or calm water, its design mass,
    /// full power. A figure, no limit: nothing in the physics holds a vehicle to it but a puller's pace (muscle power), where it is that pace.
    /// As a vehicle has it, it is worked out of its power where <see cref="TopSpeeds"/> says so; a wheeled vehicle or a rotor craft given
    /// one and no <see cref="Resistance"/> gets the resistance its power makes it at (<see cref="TopSpeeds.Resolved"/>).
    /// </summary>
    public float TopSpeed { get; init; } = 160;
    /// <summary>
    /// How fast the drive takes a ground vehicle backwards at most, as a share of its <see cref="TopSpeed"/> (over 0, at most 1: as fast as ahead).
    /// Null: a quarter, as a car's reverse gear, and no less than 3 m/s; 3 m/s for one that balances (<see cref="Balance"/>), walked back by its
    /// rider. A walker has its own (<see cref="WalkerDefinition.BackShare"/>), and a hull's follows from its screw
    /// (<see cref="WaterHull.Astern"/>). What it comes to: <see cref="TopSpeeds.Astern"/>.
    /// </summary>
    public float? BackShare { get; init; }
    /// <summary>
    /// The brakes' deceleration on firm ground (units per second squared, 0.8 g; the tyres' grip may hold less, as a car's brakes lock its wheels).
    /// A water vehicle's: the least its brake slows it (its engine stopped, nobody paddling); a screw turning astern brakes it harder by its power (<see cref="WaterHull.Astern"/>).
    /// </summary>
    public float Braking { get; init; } = 80;
    /// <summary>
    /// The air's drag: the force at a speed is this times its square (kg per unit; about 16.7 times it is the drag area in m²). On wheels and
    /// under a rotor what resists the way is the larger of this and <see cref="Resistance"/>, so more than that lowers the top speed.
    /// </summary>
    public float Drag { get; init; } = 0.004f;
    /// <summary>
    /// How the ground types slow and hold this vehicle (null: <see cref="GroundResponse.Default"/>).
    /// </summary>
    public GroundResponse? Ground { get; init; }
    /// <summary>
    /// A water vehicle's hull (null: the defaults; a ground vehicle has none).
    /// </summary>
    public WaterHull? Hull { get; init; }
    /// <summary>
    /// An air vehicle's rotor and how it flies (the others have none).
    /// </summary>
    public FlightDefinition? Flight { get; init; }
    /// <summary>
    /// How the body meets characters (null: it passes through them, as a cart or a bicycle may).
    /// </summary>
    public CharacterImpacts? Impacts { get; init; }
    /// <summary>
    /// The damage the vehicle takes before it breaks (a blow at a gate does 20 to 60).
    /// </summary>
    public float Health { get; init; } = 1000;
    /// <summary>
    /// Whether the body is armoured: built so, or as a vehicle has it, with a component that is armour installed (<see cref="ComponentDefinition.Armour"/>).
    /// The combat AI drives an armoured ground vehicle into its enemies (<see cref="CombatChoice"/>).
    /// </summary>
    public bool Armoured { get; init; }
    /// <summary>
    /// The body's other solid boxes (a cabin), besides the main one.
    /// </summary>
    public IReadOnlyList<BodyBox> Boxes { get; init; } = [];
    /// <summary>
    /// Whether trees, boulders and ruins stop it. False (for a machine too big for a trunk to stop): only those the game itself gives a collision do,
    /// as for every vehicle with the player's "Tree and rock collisions" off, and its driver or pilot goes straight through the rest.
    /// </summary>
    public bool TreeCollisions { get; init; } = true;
    /// <summary>
    /// The snap nodes on its deck (none without a deck).
    /// </summary>
    public IReadOnlyList<VehicleMount> Mounts { get; init; } = [];
    /// <summary>
    /// Its fixed lamps (none: it has no lights and no lights row).
    /// </summary>
    public IReadOnlyList<VehicleLight> Lights { get; init; } = [];
    /// <summary>
    /// Its navigation lights (none: it has none), apart from its lamps: lit at night while anybody is aboard, whatever its lights row says.
    /// </summary>
    public IReadOnlyList<NavigationLight> NavigationLights { get; init; } = [];
    /// <summary>
    /// How it takes its own crashes.
    /// </summary>
    public CrashDefinition Crashes { get; init; } = new();
    /// <summary>
    /// How it blows up when it is destroyed; null: as <see cref="Explosion"/> has it.
    /// </summary>
    public BlastDefinition? Blast { get; init; }
    /// <summary>
    /// The mod's own sound of the vehicle breaking down instead of the synthesizer's (null: the synthesizer), made for the sample rate
    /// it is given; silence once it is over.
    /// </summary>
    public Func<int, Audio.IOneShot>? BreakVoice { get; init; }
    /// <summary>
    /// The mod's translations of this vehicle's texts (null: shown as written): its name and its seats' and slots' names are written
    /// in English and looked up here, as the mod's <c>ModContext.Tr</c> does from its catalogs.
    /// </summary>
    public Func<string, string>? Translate { get; init; }
    /// <summary>
    /// <paramref name="english"/> in the player's language (<see cref="Translate"/>), else as written.
    /// </summary>
    public string Text(string english) => english.Length > 0 && Translate?.Invoke(english) is { Length: > 0 } text ? text : english;
    /// <summary>
    /// The share of its health left under which it is broken (null: 0.3, an air vehicle's 0.5, so that one
    /// broken in the air has health left for its landing).
    /// </summary>
    public float? BreaksUnder { get; init; }
    /// <summary>
    /// The share of health left under which a vehicle is broken when <see cref="BreaksUnder"/> is null: an air one's, and any other's.
    /// </summary>
    const float BreaksUnderAir = 0.5f, BreaksUnderGround = 0.3f;
    /// <summary>
    /// The share of its health in damage from which it is broken.
    /// </summary>
    public float BrokenAt => 1 - (BreaksUnder ?? (Medium == VehicleMedium.Air ? BreaksUnderAir : BreaksUnderGround));

    /// <summary>
    /// Its blast: its own, else the default one for a vehicle with an engine; null for one without (nothing to blow up: it neither
    /// burns down while broken nor explodes).
    /// </summary>
    public BlastDefinition? Explosion => Blast ?? (Power.Source == PowerSource.Engine ? BlastDefinition.Default : null);
    /// <summary>
    /// Its own item storage (null: none).
    /// </summary>
    public InventoryDefinition? Inventory { get; init; }
    /// <summary>
    /// How its engine sounds (null: it makes no engine sound, a pedalled or paddled one).
    /// </summary>
    public EngineSoundDefinition? EngineSound { get; init; }
    /// <summary>
    /// How its driver's horn sounds (null: silent, those in its way still step aside).
    /// </summary>
    public HornDefinition? Horn { get; init; } = new();
    /// <summary>
    /// Its exhaust outlets (none: no smoke), smoking while its engine runs.
    /// </summary>
    public IReadOnlyList<ExhaustPipe> Exhausts { get; init; } = [];
    /// <summary>
    /// How its exhaust smokes (null: as its engine sound's kind, <see cref="ExhaustSmoke.For"/>).
    /// </summary>
    public ExhaustSmoke? Smoke { get; init; }
    /// <summary>
    /// The top of its engine, where a small fire burns and mild smoke rises while it is broken (its space; null: no engine,
    /// nothing burns).
    /// </summary>
    public Vector3? WreckFire { get; init; }
    /// <summary>
    /// How wide what burns there is (units): the engine, or the hood over it. The fire is made a tenth wider than it and the smoke
    /// grows with it.
    /// </summary>
    public float WreckFireSize { get; init; } = 6;
    /// <summary>
    /// Its slots, each for one component (none: the vehicle is whole as it is, a hand cart). The cabin and the body are the
    /// vehicle's own, never components.
    /// </summary>
    public IReadOnlyList<SlotDefinition> Slots { get; init; } = [];
    /// <summary>
    /// The mod's named fits of its slots (none: only the built-in ones, <see cref="TemplateNames"/>): what the dev tools spawn a vehicle with
    /// or refit it to. Their names may not be the built-in ones.
    /// </summary>
    public IReadOnlyList<VehicleTemplate> Templates { get; init; } = [];
    /// <summary>
    /// The picture its slots are laid out on in the vehicle window (<see cref="SlotDefinition.Point"/>): a PNG file's full
    /// path (one in the mod's folder), the vehicle seen from above with its nose up and its right side on the right, on a
    /// transparent background, drawn light on the window's panel (null: none, the slots are shown in rows).
    /// </summary>
    public string? Picture { get; init; }
    /// <summary>
    /// The picture's long side in the vehicle window, in layout pixels, within the doll's room of 660 x 500 (0: as large as leaves room
    /// for a column of boxes either side). The slots' boxes keep their size (<see cref="SlotDefinition.Box"/>), so a larger picture gives them
    /// more room on it.
    /// </summary>
    public float PictureSize { get; init; }

    /// <summary>
    /// Where the vehicle's point <paramref name="x"/> across and <paramref name="z"/> forward lies on a picture that covers
    /// <paramref name="size"/> of its space (its width and its length in units), centred on its origin: 0 to 1 from the
    /// picture's left (the vehicle's own left, +x, as seen from above with its nose up) and from its top, as <see cref="SlotDefinition.Point"/> and <see cref="SlotDefinition.Box"/> take it.
    /// </summary>
    public static Vector2 OnPicture(Vector2 size, float x, float z) => new(0.5f - x / size.X, 0.5f - z / size.Y);
    /// <summary>
    /// What holds a wheeled vehicle or a rotor craft back at speed besides rolling or hovering, as <see cref="Drag"/> is given (kg per unit:
    /// the force at a speed is this times its square): all of it (the air, its drivetrain, a rotor's own drag). Its physics meets the larger
    /// of this and <see cref="Drag"/> (<see cref="TopSpeeds.Along"/>) and its top speed is worked out of the installed power against the same.
    /// 0: the one at which its power makes the <see cref="TopSpeed"/> given.
    /// </summary>
    public float Resistance { get; init; }
    /// <summary>
    /// A ground vehicle's gearing (null: none, the drive as <see cref="Gearing"/>'s defaults without a cap): the chassis' own, or an
    /// installed component's <see cref="ComponentDefinition.Gearing"/> instead.
    /// </summary>
    public Gearing? Gearing { get; init; }
    /// <summary>
    /// The slope (degrees) a ground vehicle's pull from rest must take on dirt with its <see cref="DesignMass"/>
    /// for it to move at all (0: none): its power over its gearing's <see cref="Gearing.PullSpeed"/> against the slope's share of
    /// its weight and its rolling. With less it does not move as fitted (<see cref="Powerless"/>), however slowly it would crawl
    /// on the flat. The ground's grip is not counted: that is the ground's, the same for any engine.
    /// </summary>
    public float LeastClimb { get; init; }
    /// <summary>
    /// The component in each slot this definition was made with, by slot id (<see cref="WithInstalled"/>; empty: none, or the
    /// definition as the mod gave it).
    /// </summary>
    public IReadOnlyDictionary<string, ComponentDefinition> Installed { get; init; } = new Dictionary<string, ComponentDefinition>();
    /// <summary>
    /// The required slots that are empty, and every slot of those of which one must be filled where none is (<see cref="SlotDefinition.OneOf"/>;
    /// <see cref="WithInstalled"/>).
    /// </summary>
    public IReadOnlyList<SlotDefinition> Missing { get; init; } = [];
    /// <summary>
    /// Whether it works: nothing is <see cref="Missing"/>. One that does not is still a vehicle (its seats and its storage are used, it
    /// is struck and repaired), but it takes no drive: its engine does not start and it goes nowhere.
    /// </summary>
    public bool Operable => Missing.Count == 0;
    /// <summary>
    /// Whether its engine makes no way with what is fitted: it works (<see cref="Operable"/>) but its top speed is none
    /// (<see cref="TopSpeeds.Of"/>: what the components take leaves no power, or a rotor that does not lift what is fitted with the
    /// <see cref="DesignMass"/>). Its engine runs, and it takes no move order.
    /// </summary>
    public bool Powerless => Operable && Power.Source == PowerSource.Engine && !(TopSpeed > 0);
    /// <summary>
    /// The installed components' parts among <see cref="Parts"/>: gone from a wreck.
    /// </summary>
    public IReadOnlyList<VehiclePart> ComponentParts { get; init; } = [];
    /// <summary>
    /// Its weapon stations as it has them now (<see cref="WithInstalled"/>): its own (<see cref="Weapons"/>) and its components', each
    /// with the weapons that stand on it.
    /// </summary>
    public IReadOnlyList<WeaponStation> Stations { get; init; } = [];
    /// <summary>
    /// What a blast throws of the installed components: <see cref="ComponentParts"/>, and the own mesh of each one that is not
    /// drawn at its mount, from there.
    /// </summary>
    public IReadOnlyList<VehiclePart> Debris { get; init; } = [];

    /// <summary>
    /// The slots of the installed components (<see cref="ComponentDefinition.Slots"/>, as <see cref="SlotDefinition.Fitted"/>), after
    /// the vehicle's own in their order (<see cref="WithInstalled"/>).
    /// </summary>
    public IReadOnlyList<SlotDefinition> Fittings { get; init; } = [];

    /// <summary>
    /// Every slot the vehicle has now: its own, then those of its installed components (<see cref="Fittings"/>).
    /// </summary>
    public IReadOnlyList<SlotDefinition> AllSlots => Fittings.Count == 0 ? Bare.Slots : [.. Bare.Slots, .. Fittings];

    /// <summary>
    /// The definition as the mod gave it, without components (itself when it was not made with any).
    /// </summary>
    public VehicleDefinition Bare => Plain ?? this;

    /// <summary>
    /// The definition this one was made from (null: this one is the mod's).
    /// </summary>
    VehicleDefinition? Plain { get; init; }
    /// <summary>
    /// The vehicle's ramps (empty: none), each at a side of its deck (<see cref="RampDefinition.Side"/>), lowered and raised one by one. The
    /// first is the one a single-ramp vehicle's orders, saves and moving parts mean.
    /// </summary>
    public IReadOnlyList<RampDefinition> Ramps { get; init; } = [];
    /// <summary>
    /// Its one ramp: the first of <see cref="Ramps"/> (null: none); setting it makes it the only one.
    /// </summary>
    public RampDefinition? Ramp { get => Ramps.Count > 0 ? Ramps[0] : null; init => Ramps = value is null ? [] : [value]; }
    /// <summary>
    /// The deck characters stand and walk on (null: none; they only ride in seats).
    /// </summary>
    public DeckDefinition? Deck { get; init; }
    /// <summary>
    /// Where it tows another vehicle (null: it tows none), and the arm it is towed by (null: nothing tows it). One with both can stand in the middle
    /// of a train.
    /// </summary>
    public HitchDefinition? Hitch { get; init; }
    public DrawbarDefinition? Drawbar { get; init; }

    /// <summary>
    /// The name of seat <paramref name="seat"/> in the player's language: its own, else "Seat" and its number from 1.
    /// </summary>
    public string SeatName(int seat) =>
        Seats[seat].Name is { Length: > 0 } name ? Text(name) : Texts.Tr("Seat {1}", seat + 1);

    /// <summary>
    /// The name of weapon station <paramref name="station"/> (of <see cref="Stations"/>) in the player's language: its own, else its
    /// operator's seat's (the driver's for a driver's station), else its id.
    /// </summary>
    public string StationName(int station)
    {
        var s = Stations[station];
        int seat = s.Seat >= 0 ? s.Seat : DriverSeat;
        if (s.Definition.Name is { Length: > 0 } name) return Text(name);

        return seat >= 0 && seat < Seats.Count ? SeatName(seat) : s.Id;
    }

    /// <summary>
    /// Whether whoever has <paramref name="seat"/> drives: the driver's seat, and with a driver who walks every other walking seat too
    /// (any of a team leads it where it is told).
    /// </summary>
    public bool Drives(int seat) => seat >= 0 && DriverSeat is >= 0 and var driver && (seat == driver || seat < Seats.Count && Seats[seat].Walks && Seats[driver].Walks);

    /// <summary>
    /// The index of the driver's seat (-1: none).
    /// </summary>
    public int DriverSeat
    {
        get
        {
            for (int i = 0; i < Seats.Count; i++)
                if (Seats[i].Driver) return i;

            return -1;
        }
    }

    /// <summary>
    /// The radius of a circle round the body's footprint (what a path must leave free).
    /// </summary>
    public float Radius => MathF.Sqrt(Size.X * Size.X + Size.Z * Size.Z) / 2;

    /// <summary>
    /// How far the body reaches to either side of its middle line (units), what a way must leave free beside it: half its box, or
    /// where another of its boxes ends further out (a sidecar's). A walker's feet don't count: with a splayed one's, it found no way
    /// through gullies it walks through.
    /// </summary>
    public float HalfWidth
    {
        get
        {
            float most = Size.X / 2;
            foreach (var box in Boxes) most = MathF.Max(most, MathF.Abs(box.Centre.X) + box.Size.X / 2);

            return most;
        }
    }

    /// <summary>
    /// Where the mount of <paramref name="wheel"/> is with its steering turned by <paramref name="steer"/> (radians): an axle that a drawbar steers
    /// (<see cref="DrawbarDefinition.Steers"/>) turns as a whole about the drawbar's pivot, every other wheel turns where it stands.
    /// </summary>
    internal Vector3 MountOf(WheelDefinition wheel, float steer)
    {
        if (steer == 0 || !wheel.Steers || Drawbar is not { Steers: true, Pivot: var pivot }) return wheel.Mount;

        var from = new Vector3(pivot.X, 0, pivot.Z);
        return from + Vector3.Transform(wheel.Mount - from, Quaternion.CreateFromAxisAngle(Vector3.UnitY, steer));
    }
}
