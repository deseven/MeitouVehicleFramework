using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A wheel's tyre at its last step, for the <c>vehicle wheels</c> diagnostics (world units: forces in kg units/s², speeds in units/s): the load
/// on it, the most its grip holds, the drive its engine share asked, the push it gave along and across the wheel, and the ground's speed under it
/// along and across.
/// </summary>
public readonly record struct WheelForces(float Load, float Limit, float Drive, float Along, float Across, float Forward, float Sideways);

/// <summary>
/// A wheel as drawn: its steering turn (radians, positive toward the vehicle's +x), its roll about its axle (radians) and how far its centre sits
/// below its mount (units).
/// </summary>
public readonly record struct WheelView(float Steer, float Spin, float Drop)
{
    public bool Grounded { get; init; }
    /// <summary>
    /// Whether its drive asks for more than its grip holds (it spins: the host kicks dust under it).
    /// </summary>
    public bool Spinning { get; init; }
    /// <summary>
    /// The ground type it stands on (a vehicle's deck is Metal; meaningless while it is not <see cref="Grounded"/>).
    /// </summary>
    public GroundType Ground { get; init; }
    /// <summary>
    /// Its tyre's forces at its last step (diagnostics; default while it hangs free).
    /// </summary>
    public WheelForces Forces { get; init; }
}

/// <summary>
/// A walker's foot as drawn: its sole's middle (world), its heading, its sole's up and whether it stands on the ground.
/// </summary>
public readonly record struct LegView(Vector3 Foot, float Yaw, Vector3 Normal, bool Planted, Vector3 Bend = default, GroundType Ground = default)
{
    /// <summary>
    /// The way its toes point while the walker is down (world; zero: along its heading).
    /// </summary>
    public Vector3 Toes { get; init; }
}

/// <summary>
/// The course of a vehicle under direct control, as its driver takes the point it is steered at (flat unit vectors in the world, X and Z): the way
/// it <paramref name="SetsOff"/> (its nose's, its stern's when it backs, sideways when it slides) and the way it <paramref name="EndsUp"/> going,
/// toward the point. The same where it does not turn.
/// </summary>
public readonly record struct SteeredCourse(Vector2 SetsOff, Vector2 EndsUp)
{
    /// <summary>
    /// How hard it is driven, as a share (0 to 1) of what it makes the way it goes.
    /// </summary>
    public float Power { get; init; } = 1;
}

/// <summary>
/// A vehicle as a tick publishes it: its definition, where its origin is and how it is turned, its wheels in the
/// definition's order and who sits in each seat (none for a free seat).
/// </summary>
public sealed record VehicleSnapshot(VehicleId Id, VehicleDefinition Definition, Vector3 Position, Quaternion Rotation, WheelView[] Wheels,
    CharacterId[] Riders)
{
    /// <summary>
    /// A walker's legs, in the definition's order (none for any other).
    /// </summary>
    public LegView[] Legs { get; init; } = [];
    /// <summary>
    /// The seats whose rider does nothing from them (an animal, one who is down), by seat; empty: none.
    /// </summary>
    public bool[] Passive { get; init; } = [];
    /// <summary>
    /// The speed along its length (units per second, negative backwards).
    /// </summary>
    public float Speed { get; init; }
    /// <summary>
    /// Where its driver takes it (null: nowhere).
    /// </summary>
    public Vector3? Goal { get; init; }
    /// <summary>
    /// The points of its path still ahead (0 while it is asked for or without a goal).
    /// </summary>
    public int PathLeft { get; init; }
    /// <summary>
    /// Its part in a convoy on its way (the dev console's list): <c>lead</c>, <c>trail</c>, <c>rejoin</c>, <c>parted</c>; null in none.
    /// </summary>
    public string? Column { get; init; }
    /// <summary>
    /// The cap on its driver's speed (units per second; the dev console's list).
    /// </summary>
    public float SpeedCap { get; init; }
    /// <summary>
    /// The player's settings of it (<see cref="SetSpeedLimit"/>, <see cref="SetCombatStance"/>; an air vehicle's height is its flight's,
    /// <see cref="FlightView.CruiseHeight"/>).
    /// </summary>
    public SpeedLimit SpeedLimit { get; init; }
    public CombatStance CombatStance { get; init; }
    /// <summary>
    /// Whether a move order of the player's is under way: being planned, waiting for its turn, on any of its stages, or a mod has it
    /// (<see cref="Claimed"/>): what <see cref="StopVehicle"/> ends. Not under direct control, nor while the combat AI drives.
    /// </summary>
    public bool Ordered { get; init; }
    /// <summary>
    /// Whether a mod has it (<see cref="VehicleClaim"/>).
    /// </summary>
    public bool Claimed { get; init; }
    /// <summary>
    /// Whether the player has it under direct control: a held button's orders, or a flight steered (<see cref="FlightSteerOrder"/>).
    /// </summary>
    public bool Steered { get; init; }
    /// <summary>
    /// Its course under direct control by a held button; null: none, or it stops, the point being at its body, or it follows another that is steered.
    /// </summary>
    public SteeredCourse? Course { get; init; }
    /// <summary>
    /// The drive's power now, in watts (an engine's; a manual one's the work of who drives, pushes and pulls it, 0 with nobody).
    /// </summary>
    public float Watts { get; init; }
    /// <summary>
    /// Its planned path still to go (the dev console's far view).
    /// </summary>
    public IReadOnlyList<Vector3> FarAhead { get; init; } = [];
    /// <summary>
    /// The points of its path still ahead (the dev console's ground view), and whether that path is an earlier order's, driven on while the way
    /// to <see cref="Goal"/> is searched.
    /// </summary>
    public IReadOnlyList<Vector3> PathAhead { get; init; } = [];
    public bool PathStale { get; init; }
    /// <summary>
    /// What is left of its column's route when it sails in a column of hulls, or the way planned from the end of its way out of a cluster
    /// while it is on that (the world map's line: its path is only the piece it steers by); empty otherwise.
    /// </summary>
    public IReadOnlyList<Vector3> RouteAhead { get; init; } = [];
    /// <summary>
    /// Whether its body is held still: parked, its driver asleep, or its ground not there yet.
    /// </summary>
    public bool Held { get; init; }
    /// <summary>
    /// How far its first ramp is lowered (0 raised, 1 lowered).
    /// </summary>
    public float RampLowered { get; init; }
    /// <summary>
    /// Whether its first ramp is going down or down.
    /// </summary>
    public bool RampDown { get; init; }
    /// <summary>
    /// Its first ramp's fit to the ground: a plate that only tilts, how many times its definition's length it is when lowered; a sliding one, its
    /// lowered angle (radians).
    /// </summary>
    public float RampFit { get; init; } = 1;
    /// <summary>
    /// Each of its ramps, in the order of its definition's <see cref="VehicleDefinition.Ramps"/>.
    /// </summary>
    public IReadOnlyList<RampView> Ramps { get; init; } = [];
    /// <summary>
    /// A hull's anchors, in the order of its <see cref="AnchorGear.Places"/> (none without <see cref="WaterHull.Anchors"/>), and whether it lies
    /// at anchor (every one down: it may lower a ramp, <see cref="VehicleAnchors"/>).
    /// </summary>
    public IReadOnlyList<AnchorView> Anchors { get; init; } = [];
    public bool Anchored { get; init; }
    /// <summary>
    /// Why the next anchor order (<see cref="VehicleAnchors.Weighs"/>) would be refused now (<see cref="VehicleAnchors.NextRefusal"/>), and
    /// why its ramps can't be lowered now (<see cref="VehicleRamps.LowerRefusal"/>, only while one is up); null: they would not be.
    /// </summary>
    public string? AnchorRefusal { get; init; }
    public string? RampRefusal { get; init; }
    /// <summary>
    /// Whether its deck is open: any of its ramps is fully down and staying down.
    /// </summary>
    public bool DeckOpen
    {
        get
        {
            foreach (var r in Ramps)
                if (r.Open) return true;

            return false;
        }
    }
    /// <summary>
    /// Its slots in the definition's order, each with what is installed in it: what a window of slots shows (each slot's kind,
    /// size and places on <see cref="VehicleDefinition.Picture"/> are the slot's own).
    /// </summary>
    public IReadOnlyList<SlotView> Slots => [.. Definition.AllSlots.Select(s => new SlotView(s, Definition.Installed.GetValueOrDefault(s.Id)))];
    /// <summary>
    /// Whether it works (<see cref="VehicleDefinition.Operable"/>), and the required slots that are empty.
    /// </summary>
    public bool Operable => Definition.Operable;
    public IReadOnlyList<SlotDefinition> Missing => Definition.Missing;
    /// <summary>
    /// The container key of its components inventory (<see cref="VehicleComponents.Key"/>): its sections are the slots, by id.
    /// </summary>
    public string ComponentsKey => VehicleComponents.Key(Id);
    /// <summary>
    /// Its lights are switched off (false: on auto).
    /// </summary>
    public bool LightsOff { get; init; }
    /// <summary>
    /// Its lights may shine: it has some, they are on auto, its driver sits in it and it is not broken (the night is the renderer's rule).
    /// </summary>
    public bool LightsLit => Definition.Lights.Count > 0 && !LightsOff && !Broken && HasDriver && !LampsDead;
    /// <summary>
    /// Whether somebody drives it from a seat that does (<see cref="VehicleDefinition.Drives"/>: its driver's, or any of a walking team's; not one
    /// who is <see cref="Passive"/> there).
    /// </summary>
    public bool HasDriver
    {
        get
        {
            for (int s = 0; s < Riders.Length; s++)
                if (!Riders[s].IsNone && Definition.Drives(s) && !(s < Passive.Length && Passive[s])) return true;

            return false;
        }
    }
    /// <summary>
    /// Whether it is night by the game's rule for its night lamps (the daylight factor at most <c>WorldLights.NightDaylightLimit</c>).
    /// </summary>
    public bool Night { get; init; }
    /// <summary>
    /// How light the sky is now: 0 by night, 1 by day, between them through the twilights (<c>VehicleSystem.SkyLight</c>).
    /// </summary>
    public float Daylight { get; init; } = 1;
    /// <summary>
    /// Its lamps shine now: <see cref="LightsLit"/> at night (their glass glows).
    /// </summary>
    public bool LightsShine => LightsLit && Night;
    /// <summary>
    /// Whether anybody is aboard: in a seat or on its closed deck.
    /// </summary>
    public bool Crewed => Aboard.Length > 0 || Riders.Any(r => !r.IsNone);
    /// <summary>
    /// Its navigation lights shine now (<see cref="VehicleDefinition.NavigationLights"/>): at night, crewed, not a wreck.
    /// </summary>
    public bool NavigationShine => Definition.NavigationLights.Count > 0 && Night && !Destroyed && Crewed;
    /// <summary>
    /// The characters it carries on its closed deck.
    /// </summary>
    public CharacterId[] Aboard { get; init; } = [];
    /// <summary>
    /// Its health left, 0 to 1.
    /// </summary>
    public float Health { get; init; } = 1;
    /// <summary>
    /// Whether it is broken (it needs repair before it drives).
    /// </summary>
    public bool Broken { get; init; }
    /// <summary>
    /// Whether its engine runs or is starting, and the seconds of game time since its
    /// last start began (under <see cref="VehicleEngines.StartSeconds"/>: it is starting and does not drive yet).
    /// </summary>
    public bool EngineOn { get; init; }
    public float EngineAge { get; init; }
    /// <summary>
    /// The electricity asked for aboard and what its generator makes of that now (units, <see cref="VehicleElectrics"/>), whether
    /// its lamps ask and get none and how many of its deck's buildings do (a weapon station's: <see cref="StationView.Unpowered"/>).
    /// </summary>
    public int DeckDead { get; init; }
    public float ElectricAsked { get; init; }
    public float ElectricLoad { get; init; }
    public float EngineLoad { get; init; }
    public float DeckMakes { get; init; }
    public float DeckFlow { get; init; }
    public bool LampsDead { get; init; }
    /// <summary>
    /// Its weapon stations now, in the order of the definition's <see cref="VehicleDefinition.Stations"/>.
    /// </summary>
    public StationView[] Stations { get; init; } = [];
    /// <summary>
    /// Whether it is a hull lying on the ground, standing: its menu offers Recover.
    /// </summary>
    public bool Stranded { get; init; }
    /// <summary>
    /// A hull's share of the waves (<see cref="Vehicle.SeaShare"/>) and how much of its screw is in the water (<see cref="Vehicle.Immersion"/>:
    /// 1 in it, 0 out of it).
    /// </summary>
    public float SeaShare { get; init; }
    /// <summary>
    /// A hull's sea roughness (<see cref="HullSea.Roughness"/>, units) and whether it is too rough for its ramp (<see cref="HullSea.TooRough"/>).
    /// </summary>
    public float Roughness { get; init; }
    public bool TooRough { get; init; }
    public float Immersion { get; init; } = 1;
    /// <summary>
    /// Whether it is destroyed: a wreck that cannot be repaired.
    /// </summary>
    public bool Destroyed { get; init; }
    /// <summary>
    /// Whether its wreck burns: broken, or destroyed not long ago.
    /// </summary>
    public bool Burning { get; init; }
    /// <summary>
    /// What its driver asks of the throttle this tick (-1 full reverse .. 1 full ahead; 0 without a driver or held); a hull's screw, its
    /// brake turning it against its way included (<see cref="HullDynamics.Screw"/>).
    /// </summary>
    public float Throttle { get; init; }
    /// <summary>
    /// Its driver's brake (0..1) this tick (diagnostics).
    /// </summary>
    public float Brake { get; init; }
    /// <summary>
    /// Its driver's steering (-1 left .. 1 right) this tick (diagnostics).
    /// </summary>
    public float Steer { get; init; }
    /// <summary>
    /// A hull's screws as they turn now, each a signed share of full ahead (-1 full astern .. 1), its main one first (none for any other
    /// vehicle). What their moving parts are drawn by (<see cref="PartInput.Screw"/>).
    /// </summary>
    public IReadOnlyList<float> Screws { get; init; } = [];
    /// <summary>
    /// A hull's rudder angle now (radians, a turn about the vehicle's up: positive takes its trailing edge toward -x; 0 for any other vehicle). What its
    /// moving parts are drawn by (<see cref="PartInput.Rudder"/>).
    /// </summary>
    public float Rudder { get; init; }
    /// <summary>
    /// A hull's bow and stern side thrusters as they push now, each a signed share of its push at rest (-1 .. 1, positive pushing the hull
    /// toward +x, its jet leaving on the -x side; fading with the hull's way; 0 without thrusters, with its engine off, held or out of the
    /// water, and for any other vehicle). What the churn at their tunnels is drawn by.
    /// </summary>
    public float BowThruster { get; init; }
    public float SternThruster { get; init; }
    /// <summary>
    /// How many items its inventories hold, all grids together (0 without one).
    /// </summary>
    public int Items { get; init; }
    /// <summary>
    /// How many items its ammo store holds and how many shots they are (0 without one; its size is its definition's
    /// <see cref="VehicleDefinition.AmmoGrid"/>).
    /// </summary>
    public int AmmoItems { get; init; }
    public int AmmoRounds { get; init; }
    /// <summary>
    /// How full its ammo store is, 0 to 1 (<see cref="VehicleAmmo.Fill"/>); null: no weapon fitted on it uses ammunition.
    /// </summary>
    public float? AmmoFill { get; init; }
    /// <summary>
    /// Its inventories, each a container of its own: its storage's grids in order, then its ammo store (none for a wreck).
    /// </summary>
    public StoreView[] Stores { get; init; } = [];
    /// <summary>
    /// What it carries on top of its definition's mass, in kilograms.
    /// </summary>
    public float Load { get; init; }
    /// <summary>
    /// The litres of fuel in the tanks its engine burns (<see cref="Vehicle.Fuel"/>), what its engine burns now (litres an hour, <see cref="VehicleFuel"/>),
    /// whether it needs fuel and has none in them, and whether workers would refuel it now as it stands, either kind of tank
    /// (<see cref="VehicleRefuels.Refuelable"/>: its menu offers Refuel).
    /// </summary>
    public float Fuel { get; init; }
    public float FuelBurn { get; init; }
    /// <summary>
    /// The figures its window shows: what its engine burns while it stands, averaged over the last seconds (litres an hour,
    /// <see cref="Vehicle.FuelRate"/>; negative: it travels or its engine is off), and the litres it burns on 100 km as it last travelled
    /// (<see cref="Vehicle.FuelPer100Km"/>; negative: not known yet).
    /// </summary>
    public float FuelRate { get; init; } = -1;
    public float FuelPer100Km { get; init; } = -1;
    public bool Dry { get; init; }
    public bool Refuelable { get; init; }
    /// <summary>
    /// Whether workers would fill its water or carbon now as it stands (<see cref="VehicleRefuels.Refillable"/>: <see cref="RefillVehicleOrder"/> has
    /// something to do).
    /// </summary>
    public bool Refillable { get; init; }
    /// <summary>
    /// Whether a steam vehicle draws water now (<see cref="VehicleWater"/>), and why it can't begin to now (the player's text; null: it can, it draws
    /// already, or it has no <see cref="Boiler"/>).
    /// </summary>
    public bool DrawsWater { get; init; }
    public string? DrawRefusal { get; init; }
    /// <summary>
    /// The kind of store its engine works on and has nothing left of in those it uses (<see cref="Vehicle.Lacking"/>; null: it isn't <see cref="Dry"/>).
    /// </summary>
    public FuelPool? Lacking { get; init; }
    /// <summary>
    /// What its engine works on, each kind by itself (a fuel engine's fuel; a steam engine's water, then its carbon; an electric drive's charge);
    /// none for one that works on nothing. The figures above are the first one's.
    /// </summary>
    public FeedView[] Feeds { get; init; } = [];
    /// <summary>
    /// A steam engine's boiler (null: none). Its fire is lit while <see cref="EngineOn"/>.
    /// </summary>
    public BoilerView? Boiler { get; init; }
    /// <summary>
    /// Whether it is under way by an order and stands until steam is up, its own or that of another one the same order sent.
    /// </summary>
    public bool Awaits { get; init; }
    /// <summary>
    /// How fast its batteries fill (kilowatts; negative: they are drawn on, for the drive and for what is used aboard, <see cref="EngineLoad"/>; 0
    /// without any).
    /// </summary>
    public float BatteryFlow { get; init; }
    /// <summary>
    /// An electric vehicle's plug (null: it has none): whether it is plugged in, where, and what it gets there.
    /// </summary>
    public ChargeView? Charging { get; init; }
    /// <summary>
    /// What the vehicles plugged in on its deck get of its electricity (units, a part of what its engine and its deck's generators make).
    /// </summary>
    public float FedLoad { get; init; }
    /// <summary>
    /// The litres in its transport tanks (of its definition's <see cref="VehicleDefinition.FuelCargoCapacity"/>), and in its regular tanks its
    /// engine does not use.
    /// </summary>
    public float FuelCargo { get; init; }
    public float FuelUnused { get; init; }
    /// <summary>
    /// The switches of each of its definition's <see cref="VehicleDefinition.FuelSlots"/>' tanks (<see cref="Vehicle.Taps"/>).
    /// </summary>
    public FuelTap[] Taps { get; init; } = [];
    /// <summary>
    /// Each of its tanks with its litres, in <see cref="FuelTanks.Of(Vehicle)"/>'s order.
    /// </summary>
    public TankView[] Tanks { get; init; } = [];

    /// <summary>
    /// The tick its driver last sounded the horn (negative: never).
    /// </summary>
    public long HornTick { get; init; } = -1;
    /// <summary>
    /// The ticks it last broke and blew up at (-1: not since the load), and where it blew up: what the sounds and the blast's effects start on.
    /// </summary>
    public long BrokeTick { get; init; } = -1;
    public long BlastTick { get; init; } = -1;
    /// <summary>
    /// The tick of its first blast (-1: not since the load): a big vehicle has several.
    /// </summary>
    public long WreckedTick { get; init; } = -1;
    public Vector3 BlastPoint { get; init; }
    /// <summary>
    /// The ground round its first blast (null: none since the load) and the deck buildings destroyed with it, as they stood: what
    /// the debris falls on and what flies off the deck.
    /// </summary>
    public BlastFloor? BlastFloor { get; init; }
    public IReadOnlyList<BlownSite> Blown { get; init; } = [];

    /// <summary>
    /// An air vehicle's flight (null for the others).
    /// </summary>
    public FlightView? Flight { get; init; }

    /// <summary>
    /// Whether its seats can be used: not broken and not overturned.
    /// </summary>
    public bool Usable => !Broken && (Definition.Balance is not null || Rises || Afoot || Vector3.Transform(Vector3.UnitY, Rotation).Y >= VehicleRecovery.UprightLeast);

    /// <summary>
    /// Whether it is a fallen walker that could get up from how it lies: it is boarded as it lies.
    /// </summary>
    public bool Rises { get; init; }
    /// <summary>
    /// Whether it is a walker that is not down: however far it leans with a hillside, it is not overturned.
    /// </summary>
    public bool Afoot { get; init; }

    /// <summary>
    /// Whether its menu offers Recover (<see cref="VehicleSystem.Recoverable"/>).
    /// </summary>
    public bool Recoverable { get; init; }
    /// <summary>
    /// Whether a balanced vehicle lies fallen (<see cref="BalanceDefinition"/>): taking a seat stands it up.
    /// </summary>
    public bool Down { get; init; }

    public Vector3 World(Vector3 local) => Position + Vector3.Transform(local, Rotation);
}

/// <summary>
/// An air vehicle's flight as published: its mode, its phase, its rotor's speed (0 to 1), the share of its most lift it gives and
/// its height over what lies under it (units).
/// </summary>
public sealed record FlightView(FlightMode Mode, FlightPhase Phase, float Rotor, float Lift, float Above)
{
    /// <summary>
    /// The height over the ground it is set to fly at (units; <see cref="SetFlightHeight"/>).
    /// </summary>
    public float CruiseHeight { get; init; }
    /// <summary>
    /// An airship's propellers, each -1 to 1 of its most: the push along its nose (negative: back) and the turn of its nose.
    /// </summary>
    public float Thrust { get; init; }
    public float Turn { get; init; }
}

/// <summary>
/// A character's place in a vehicle (the framework's state of the character, <see cref="CharacterCold.Mod{T}"/>): the vehicle and the seat's
/// index in its definition.
/// </summary>
public sealed record VehicleSeat(VehicleId Vehicle, int Seat);

/// <summary>
/// The vehicles as the snapshot has them (<see cref="WorldSnapshot.Extras"/>, published by <see cref="VehicleSystem"/>).
/// </summary>
/// <param name="All">Every vehicle, in the order they came.</param>
public sealed record VehicleViews(IReadOnlyList<VehicleSnapshot> All)
{
    /// <summary>
    /// A world without vehicles, cheats or a notice read.
    /// </summary>
    internal static readonly VehicleViews None = new([]);

    /// <summary>
    /// The cheats switched on (<see cref="VehicleCheat"/>).
    /// </summary>
    public IReadOnlySet<VehicleCheat> Cheats { get; init; } = new HashSet<VehicleCheat>();
    /// <summary>
    /// The number of the last notice the player has read in this game (0: none).
    /// </summary>
    public int NoticeRead { get; init; }
    /// <summary>
    /// Whether the vehicles go by their drivers' speed modes and not by their own limits (<see cref="SetSpeedControl"/>).
    /// </summary>
    public bool CharacterSpeeds { get; init; }
    /// <summary>
    /// The game's speed as the simulation was told it (<see cref="SetClockSpeed"/>).
    /// </summary>
    public float ClockSpeed { get; init; } = 1;
    /// <summary>
    /// The shells in flight, and those that burst within the last second (<see cref="VehicleShells"/>).
    /// </summary>
    public IReadOnlyList<ShellView> Shells { get; init; } = [];
    public IReadOnlyList<BurstView> Bursts { get; init; } = [];
}

/// <summary>
/// The vehicles' part of the engine's snapshots, in the framework's terms.
/// </summary>
public static class VehicleSnapshots
{
    extension(WorldSnapshot snapshot)
    {
        /// <summary>
        /// The vehicles in the snapshot (empty without any).
        /// </summary>
        public IReadOnlyList<VehicleSnapshot> Vehicles => snapshot.Extra<VehicleViews>()?.All ?? [];

        /// <summary>
        /// The shells in flight and the bursts of the last second in the snapshot (empty without any).
        /// </summary>
        public IReadOnlyList<ShellView> Shells => snapshot.Extra<VehicleViews>()?.Shells ?? [];
        public IReadOnlyList<BurstView> Bursts => snapshot.Extra<VehicleViews>()?.Bursts ?? [];

        /// <summary>
        /// The number of the framework's last notice read in this game (0: none).
        /// </summary>
        public int VehicleNoticeRead => snapshot.Extra<VehicleViews>()?.NoticeRead ?? 0;

        /// <summary>
        /// Whether the vehicles go by their drivers' speed modes and not by their own limits (<see cref="SetSpeedControl"/>).
        /// </summary>
        public bool VehicleCharacterSpeeds => snapshot.Extra<VehicleViews>()?.CharacterSpeeds ?? false;

        /// <summary>
        /// The game's speed as the vehicles were told it (<see cref="SetClockSpeed"/>).
        /// </summary>
        public float VehicleClockSpeed => snapshot.Extra<VehicleViews>()?.ClockSpeed ?? 1;

        /// <summary>
        /// Whether the snapshot is of a tick the world published with the vehicles in it: false for a world just made or loaded, whose
        /// snapshot does not tell what its save holds yet.
        /// </summary>
        public bool VehiclesPublished => snapshot.Extra<VehicleViews>() is not null;

        public bool VehicleCheatOn(VehicleCheat cheat) => snapshot.Extra<VehicleViews>()?.Cheats.Contains(cheat) ?? false;
    }

    extension(CharacterSnapshot character)
    {
        /// <summary>
        /// The vehicle the character sits in (none: on its feet).
        /// </summary>
        public VehicleId Riding => VehicleState.Vehicle(character.HeldBy) ?? VehicleId.None;
    }
}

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
/// One of a vehicle's tanks or other stores as the display reads it: its fuel slot's index (negative: the chassis' own), its kind, what it holds when
/// full and now (litres; a carbon store's kilograms, a battery's kilowatt hours), and its switches.
/// </summary>
public readonly record struct TankView(int Slot, FuelPool Pool, float Capacity, float Litres, FuelTap Tap)
{
    /// <summary>
    /// Whether it is a transport tank.
    /// </summary>
    public bool Transport => Pool == FuelPool.Cargo;
}

/// <summary>
/// What a vehicle's engine uses of one kind of store: what is in those of that kind it uses, and what they hold when full (litres, kilograms,
/// kilowatt hours).
/// </summary>
public readonly record struct FeedView(FuelPool Pool, float Amount, float Capacity)
{
    /// <summary>
    /// What is used of it now (an hour; a battery's with what is used aboard).
    /// </summary>
    public float Burn { get; init; }
    /// <summary>
    /// The same while it stands, averaged over the last seconds (negative: it travels, or nothing is used), and the use on 100 km as it last
    /// travelled (negative: not known yet).
    /// </summary>
    public float Rate { get; init; } = -1;
    public float Per100Km { get; init; } = -1;
}

/// <summary>
/// A steam engine's boiler as the display reads it: how hot it is (degrees C), whether its engine works at that, the seconds of game time until it
/// does with the fire lit (0: it does), whether the player has its fire kept (<see cref="KeepSteam"/>) and how hard that burns (0: out, 1: all the
/// carbon it takes).
/// </summary>
public readonly record struct BoilerView(float Temperature, bool Ready, float SecondsLeft, bool Keep, float Fire)
{
    /// <summary>
    /// What its fire burns only to keep steam up (kilograms of carbon an hour, as every use).
    /// </summary>
    public float Keeping { get; init; }
}

/// <summary>
/// An electric vehicle's plug as the display reads it (<see cref="VehicleCharging"/>): whether it is plugged in; if not, why the player's order to
/// (<see cref="PlugVehicle"/>) would be refused now (null: it wouldn't); and the name of the town, the outpost or the vehicle it is plugged in to, or
/// would be (null: none).
/// </summary>
public readonly record struct ChargeView(bool Plugged, string? Refusal, string? Place)
{
    /// <summary>
    /// What its batteries ask for as full as they are (kilowatts, which are units of electricity), plugged in or not.
    /// </summary>
    public float Asked { get; init; }
    /// <summary>
    /// What they get, averaged over the last seconds (kilowatts; null: not plugged in, or not known yet, for a second after it was). What is used
    /// aboard meanwhile still goes out of them (<see cref="VehicleSnapshot.BatteryFlow"/> is the sum).
    /// </summary>
    public float? Got { get; init; }
    /// <summary>
    /// What the place's own batteries take meanwhile (kilowatts): they come first, so until they are full there may be nothing for the vehicle.
    /// </summary>
    public float OwnBatteries { get; init; }
    /// <summary>
    /// The seconds of game time until they are full at that rate (0: they are; null: they don't fill).
    /// </summary>
    public float? SecondsLeft { get; init; }
}

/// <summary>
/// A vehicle as a save keeps it (<see cref="Saving.VehicleSave"/>): its definition's id, pose, each seat's rider by lasting id, whether its ramp is
/// down, the damage it has taken, its components, its inventory and its ammo store.
/// </summary>
internal readonly record struct SavedVehicle(string Definition, Vector3 Position, Quaternion Rotation, LastingId[] Riders, bool RampDown, float Damage)
{
    /// <summary>
    /// Its <see cref="VehicleId"/>'s number (0: a save from before they were kept).
    /// </summary>
    public int Id { get; init; }
    /// <summary>
    /// The component in each slot, by slot id: its id (its item's record). Null in a save from before the components.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Components { get; init; }
    /// <summary>
    /// Its components inventory as the engine's container save writes it, each item in its slot's section (a slot whose item
    /// it lacks: the item is made anew from <see cref="Components"/>).
    /// </summary>
    public string? ComponentItems { get; init; }
    /// <summary>
    /// Its inventories, one a grid (none: no storage); written.
    /// </summary>
    public IReadOnlyList<Items.Inventory> Inventories { get; init; } = [];
    /// <summary>
    /// The items of its inventory's further grids as the save has them (null: one grid or none); read, the first grid's beside it.
    /// </summary>
    public string?[]? MoreItems { get; init; }
    /// <summary>
    /// Its ammo store's items as the engine's container save writes them (null: none, or an older save).
    /// </summary>
    public string? Ammo { get; init; }
    /// <summary>
    /// Whether each of its ramps is down (null: one ramp or none, whose state is <see cref="RampDown"/>).
    /// </summary>
    public bool[]? RampsDown { get; init; }
    /// <summary>
    /// Who holds each seat as a job, by seat (null: nobody).
    /// </summary>
    public LastingId[]? SeatJobs { get; init; }
    /// <summary>
    /// The ids of the buildings on its deck (null: none, or a save from before this): what is cleared when its definition is gone.
    /// </summary>
    public string[]? Cargo { get; init; }
    /// <summary>
    /// How it stood or moved when it was saved, so it goes on from there instead of settling anew: each wheel's spring compression
    /// (null in an older save: at rest length), its body's linear and angular velocity (six numbers; null: at rest), how long it had
    /// stood still (ticks) and whether it was held.
    /// </summary>
    public float[]? Wheels { get; init; }
    public float[]? Motion { get; init; }
    public int Still { get; init; }
    public bool Held { get; init; }
    /// <summary>
    /// Whether a balanced vehicle lay fallen (<see cref="Vehicle.Down"/>).
    /// </summary>
    public bool Down { get; init; }
    /// <summary>
    /// A walker's legs and gait (<see cref="WalkerSave"/>; null: none, or one from an older save: it stands on its feet where it is).
    /// </summary>
    public float[]? Walk { get; init; }
    /// <summary>
    /// The ticks a hull has lain tilted past the recovery tilt (<see cref="Vehicle.TiltedTicks"/>; null: none).
    /// </summary>
    public int? Tilted { get; init; }
    /// <summary>
    /// A hull's screw as it turns (<see cref="Vehicle.ScrewShare"/>; null: idle).
    /// </summary>
    public float? Screw { get; init; }
    /// <summary>
    /// A hull's further screws as they turn (<see cref="Vehicle.MoreScrewShares"/>; null: all idle).
    /// </summary>
    public float[]? Screws { get; init; }
    /// <summary>
    /// A hull's anchors (<see cref="VehicleAnchors.Saved"/>; null: it has none, or a save from before them).
    /// </summary>
    public float[][]? Anchors { get; init; }
    /// <summary>
    /// The ticks each open seat's rider has been under the water (<see cref="Vehicle.Covered"/>; null: none).
    /// </summary>
    public int[]? Covered { get; init; }
    /// <summary>
    /// The litres in the chassis' own regular and transport tanks (null: full, and empty). A fuel slot's tank keeps its litres in its item.
    /// </summary>
    public float? OwnFuel { get; init; }
    public float? OwnCargo { get; init; }
    /// <summary>
    /// The litres burnt but not yet taken from its tanks (<see cref="Vehicle.FuelOwed"/>; null: none).
    /// </summary>
    public float? FuelOwed { get; init; }
    /// <summary>
    /// The same of its engine's further feeds, from the second on (<see cref="Vehicle.Feeds"/>; null: none owed).
    /// </summary>
    public float[]? MoreOwed { get; init; }
    /// <summary>
    /// A steam engine's boiler (<see cref="BoilerState"/>): its temperature (null: cold, or none) and whether its fire is kept.
    /// </summary>
    public float? Boiler { get; init; }
    public bool KeepSteam { get; init; }
    /// <summary>
    /// Whether it is plugged in (<see cref="Vehicle.Plug"/>).
    /// </summary>
    public bool Plugged { get; init; }
    /// <summary>
    /// The litres in each of its built-in tanks (<see cref="Vehicle.BuiltIn"/>; null: none, or a save from before them).
    /// </summary>
    public float[]? BuiltIn { get; init; }
    /// <summary>
    /// Its fuel slots whose tank the engine uses, gives fuel and takes fuel (<see cref="FuelTap"/>; null: as their components say).
    /// </summary>
    public string[]? Uses { get; init; }
    public string[]? Gives { get; init; }
    public string[]? Takes { get; init; }
    /// <summary>
    /// Its weapon stations by id, as <see cref="VehicleWeapons.Saved"/> writes them (null: none, or an older save).
    /// </summary>
    public Dictionary<string, float[]>? Weapons { get; init; }
    /// <summary>
    /// Its weapon stations' targets by id, as <see cref="VehicleWeapons.Targets"/> writes them (null: none, or an older save).
    /// </summary>
    public Dictionary<string, ulong[]>? WeaponTargets { get; init; }
    /// <summary>
    /// Its engine (null: off and not idling, or an older save): whether it ran, the ticks since its last start began, the ticks it
    /// had idled and whether it had a driver (<see cref="VehicleEngines"/>).
    /// </summary>
    public int[]? Engine { get; init; }
    /// <summary>
    /// Its lights are switched off.
    /// </summary>
    public bool LightsOff { get; init; }
    /// <summary>
    /// An air vehicle's mode, and whether it was flying.
    /// </summary>
    public FlightMode FlightMode { get; init; }
    public bool Flying { get; init; }
    /// <summary>
    /// The player's settings of it, and the height it is set to fly at (units; null: its definition's).
    /// </summary>
    public SpeedLimit SpeedLimit { get; init; }
    public CombatStance CombatStance { get; init; }
    public float? CruiseHeight { get; init; }
}

/// <summary>
/// A deck building destroyed with its vehicle: its BUILDING record and where it stood.
/// </summary>
public readonly record struct BlownSite(string Record, Vector3 Position, Quaternion Rotation);

/// <summary>
/// The terrain's heights round a blast (the bed under water), sampled once on a square grid: the display has no ground to ask, and
/// the debris must land on it.
/// </summary>
public sealed class BlastFloor
{
    /// <summary>
    /// The grid's cell (units) and its cells each way from the middle: 384 units, further than any piece flies.
    /// </summary>
    const float Cell = 32;
    const int Half = 12, Side = 2 * Half + 1;

    readonly float _x, _z;
    readonly float[] _heights = new float[Side * Side];

    /// <summary>
    /// The heights round (<paramref name="x"/>, <paramref name="z"/>) as <paramref name="height"/> gives them.
    /// </summary>
    public BlastFloor(float x, float z, Func<float, float, float> height)
    {
        (_x, _z) = (x - Half * Cell, z - Half * Cell);
        for (int j = 0; j < Side; j++)
            for (int i = 0; i < Side; i++) _heights[j * Side + i] = height(_x + i * Cell, _z + j * Cell);
    }

    /// <summary>
    /// The ground's height at a point (the grid's edge beyond it).
    /// </summary>
    public float At(float x, float z)
    {
        float u = Math.Clamp((x - _x) / Cell, 0, Side - 1.001f), w = Math.Clamp((z - _z) / Cell, 0, Side - 1.001f);
        int i = (int)u, j = (int)w;
        float a = u - i, b = w - j;
        float near = float.Lerp(_heights[j * Side + i], _heights[j * Side + i + 1], a);
        float far = float.Lerp(_heights[(j + 1) * Side + i], _heights[(j + 1) * Side + i + 1], a);
        return float.Lerp(near, far, b);
    }
}

/// <summary>
/// A weapon station as the display gets it (<see cref="VehicleSnapshot.Stations"/>): where its carriage stands (its turn and tilt, or the
/// turn of each part of one of the game's turrets; radians), whether somebody works it, whether it asks for electricity and gets none, whether
/// it has a target and bears on it, and the tick of each weapon's last shot (-1: none yet).
/// </summary>
public sealed record StationView(float[] Angles, bool Worked, bool Unpowered, bool Aiming, bool Bears, long[] Fired)
{
    /// <summary>
    /// Who works it, what it aims at and what the player ordered it onto (none: nobody, nothing).
    /// </summary>
    public CharacterId Operator { get; init; } = CharacterId.None;
    public CharacterId Target { get; init; } = CharacterId.None;
    public CharacterId Ordered { get; init; } = CharacterId.None;
    /// <summary>
    /// The shots each weapon has fired, in its weapons' order.
    /// </summary>
    public int[] Shots { get; init; } = [];
    /// <summary>
    /// How each weapon looks now, in its weapons' order (<see cref="IVehicleWeapon.Look"/>): its spin and whether it fires.
    /// </summary>
    public WeaponLook[] Looks { get; init; } = [];

    /// <summary>
    /// Its weapons now, in their order.
    /// </summary>
    public WeaponView[] Weapons { get; init; } = [];

    /// <summary>
    /// <paramref name="v"/>'s stations now. Who works one, its power and what its switches allow are found from the state, not the last tick's,
    /// so the paused game shows a switch or a load at once.
    /// </summary>
    internal static StationView[] Of(World? world, Vehicle v, bool night)
    {
        if (v.Stations.Length == 0) return [];

        bool[] without = world is null ? [.. v.Stations.Select(s => s.Unpowered)] : VehicleElectrics.Unpowered(world, v, night);
        return [.. v.Stations.Select((_, i) => Of(world, v, i, without[i]))];
    }

    static StationView Of(World? world, Vehicle v, int index, bool unpowered)
    {
        var state = v.Stations[index];
        var station = v.Definition.Stations[index];
        var sitter = VehicleWeapons.Sitter(world, v, index);
        bool worked = !v.Destroyed && state.Armed && !unpowered && sitter.Acts;
        var target = worked && (state.AtWill || state.Target == state.Ordered) ? state.Target : CharacterId.None;
        bool bears = !target.IsNone && state.Weapons.Any(w => w.Armed && w.Bears);
        return new([.. state.Angles], worked, unpowered, !target.IsNone, bears, [.. state.Weapons.Select(w => w.FiredTick)])
        {
            Operator = worked ? sitter.Id : CharacterId.None,
            Target = target,
            Ordered = state.Ordered,
            Shots = [.. state.Weapons.Select(w => w.Shots)],
            Looks = [.. state.Weapons.Select((w, k) => station.Weapons[k].Weapon.Behaviour.Look(w.Memory))],
            Weapons = [.. state.Weapons.Select((_, k) => WeaponView.Of(world, v, index, k, unpowered))],
        };
    }
}

/// <summary>
/// A weapon of a station as the display gets it: the player's switches, whether it could fire now or what keeps it from it, and its ammunition
/// in shots, all kinds it takes together: in the vehicle's ammo store (shared by every weapon that takes them) and, where its operator's
/// seat has it load by hand (<see cref="SeatDefinition.LoadsWeapons"/>), what its operator carries (-1: it needs none, or its operator loads nothing).
/// </summary>
public readonly record struct WeaponView(bool Armed, bool AtWill, WeaponStatus Status, int Stored, int Carried)
{
    /// <summary>
    /// Weapon <paramref name="index"/> of <paramref name="v"/>'s station <paramref name="station"/> now (<paramref name="unpowered"/>: the
    /// station asks for electricity and gets none).
    /// </summary>
    internal static WeaponView Of(World? world, Vehicle v, int station, int index, bool unpowered)
    {
        var state = v.Stations[station].Weapons[index];
        var kinds = v.Definition.Stations[station].Weapons[index].Weapon.Ammo;
        return new(state.Armed, state.AtWill, VehicleWeapons.Status(world, v, station, index, unpowered),
            kinds.Count == 0 ? -1 : VehicleAmmo.Count(v.AmmoStore, kinds), VehicleWeapons.Carried(world, v, station, index));
    }
}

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
