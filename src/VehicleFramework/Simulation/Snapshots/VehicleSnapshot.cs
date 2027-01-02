using System.Numerics;

namespace VehicleFramework.Vehicles;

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
    /// Its lights may shine: it has some, they are on auto, somebody drives it, or what tows it with the lights on there, and it is not broken (the
    /// night is the renderer's rule).
    /// </summary>
    public bool LightsLit => Definition.Lights.Count > 0 && !LightsOff && !Broken && !LampsDead
        && (Coupling is { TowedBy.IsNone: false } train ? train.Lit : HasDriver);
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
    /// What it carries on top of its definition's mass, and what it weighs with that, in kilograms.
    /// </summary>
    public float Load { get; init; }
    public float Mass => Definition.Mass + Load;
    /// <summary>
    /// What it is coupled to (null: it has neither a hitch nor a drawbar).
    /// </summary>
    public CouplingView? Coupling { get; init; }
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
