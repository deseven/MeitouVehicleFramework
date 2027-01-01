using System.Numerics;
using Meitou.Simulation.Player;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle in the world: a running number of the world, 0 for none. Saved with it and never given again, so what a mod saves about a
/// vehicle goes by it.
/// </summary>
public readonly record struct VehicleId(int Value)
{
    /// <summary>
    /// No vehicle.
    /// </summary>
    public static readonly VehicleId None = default;

    /// <summary>
    /// Whether this is no vehicle.
    /// </summary>
    public bool IsNone => Value == 0;
}

/// <summary>
/// Puts a vehicle of the registered definition <paramref name="Definition"/> at <paramref name="Position"/> facing <paramref name="Yaw"/>: a ground
/// vehicle on the ground there, a water vehicle on the nearest water deep enough for it (<see cref="VehicleSystem.Spawn"/>); <see cref="Driver"/>,
/// when set, takes the driver's seat at once and <see cref="Passengers"/> the others.
/// </summary>
public sealed record SpawnVehicle(string Definition, Vector3 Position, float Yaw) : SimCommand
{
    /// <summary>
    /// The character put in the driver's seat (none: the vehicle stands empty).
    /// </summary>
    public CharacterId Driver { get; init; } = CharacterId.None;
    /// <summary>
    /// The characters put in the other free seats at once, in order (those beyond the seats stay out).
    /// </summary>
    public IReadOnlyList<CharacterId> Passengers { get; init; } = [];
    /// <summary>
    /// The components it is fitted with, component id by slot id (<see cref="VehicleTemplate.Components"/>'s slots; null: its slots' stock
    /// ones). A slot not named is empty, and what a slot doesn't take, or no registered component, is left out.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Components { get; init; }
    /// <summary>
    /// What is put into its ammo store (ammunition) and its storage (anything else), how many by item record id (<see cref="VehicleTemplate.Cargo"/>; null: nothing).
    /// </summary>
    public IReadOnlyDictionary<string, int>? Cargo { get; init; }
}

/// <summary>
/// Fits a vehicle with <paramref name="Components"/> (component id by slot id, as <see cref="SpawnVehicle.Components"/>) in place of all it
/// has: the old components are gone, the new ones new items (a regular tank full, a transport one empty). A dev tool (a template,
/// <see cref="VehicleTemplate"/>). Refused, with a message, on a wreck or a vehicle under way. Taken while paused too.
/// </summary>
public sealed record RefitVehicle(VehicleId Vehicle, IReadOnlyDictionary<string, string> Components) : SimCommand, IPausedCommand;

/// <summary>
/// Takes a vehicle out of the world; its riders get out beside it.
/// </summary>
public sealed record RemoveVehicle(VehicleId Vehicle) : SimCommand;

/// <summary>
/// The right click on a vehicle: each character (the selection when none named) walks to it and takes a free seat in
/// the seats' order; the first takes <see cref="SeatIndex"/> when it is free. A character already in the vehicle moves to <see cref="SeatIndex"/> at once.
/// </summary>
public sealed record BoardOrder(IReadOnlyList<CharacterId> Characters, VehicleId Vehicle) : OrderCommand
{
    /// <summary>
    /// The seat the first character takes (-1: the first free one). Not <c>Seat</c>: a command's <see cref="SimCommand.Seat"/> is the player's
    /// seat that gave it.
    /// </summary>
    public int SeatIndex { get; init; } = -1;
}

/// <summary>
/// The driver's Lower ramp / Raise ramp: the vehicle's ramp goes down (<see cref="Lower"/>) or up, when the rules let it
/// (<see cref="VehicleRamps"/>); the player is told when they do not.
/// </summary>
public sealed record RampOrder(VehicleId Vehicle, bool Lower) : SimCommand
{
    /// <summary>
    /// Which ramp: an index into the definition's <see cref="VehicleDefinition.Ramps"/>, or <see cref="All"/> for every one of them.
    /// </summary>
    public int Ramp { get; init; }

    /// <summary>
    /// <see cref="Ramp"/> for every ramp of the vehicle.
    /// </summary>
    public const int All = -1;
}

/// <summary>
/// The driver's Drop anchor / Weigh anchor: a hull's anchors are let go (<see cref="Drop"/>) or hauled up, when the rules let them
/// (<see cref="VehicleAnchors"/>); the player is told when they do not. Nothing for a vehicle without anchors.
/// </summary>
public sealed record AnchorOrder(VehicleId Vehicle, bool Drop) : SimCommand;

/// <summary>
/// A character carrying another (a person or an animal, awake or not) walks to the vehicle and puts it in <see cref="SeatIndex"/>: the first of
/// the characters (the selection when none named) that carries one the seat takes. The carrier stays out.
/// </summary>
public sealed record SeatBodyOrder(IReadOnlyList<CharacterId> Characters, VehicleId Vehicle, int SeatIndex) : OrderCommand;

/// <summary>
/// A seat given as a job (a seat of the seat picker chosen with Shift held): the first of the characters (the selection when
/// none named) that is the player's holds <see cref="SeatIndex"/> of the vehicle as a job of its list, as any job. With <see cref="Each"/>
/// for the seat every one of them gets a seat of its own (Board chosen with Shift held): the one it has as a job, sits in or walks to, else the
/// next nobody uses or has as a job; those beyond the seats get none.
/// </summary>
public sealed record SeatJobOrder(IReadOnlyList<CharacterId> Characters, VehicleId Vehicle, int SeatIndex) : OrderCommand
{
    /// <summary>
    /// <see cref="SeatIndex"/> for a seat to each of the characters.
    /// </summary>
    public const int Each = -1;
}

/// <summary>
/// Everybody who has a seat of <paramref name="Vehicles"/> as a job (<see cref="SeatJobOrder"/>) goes to it, whether their Jobs switch is on or
/// off; one in another vehicle stays there. The player is told which of the vehicles can't be boarded.
/// </summary>
public sealed record BoardCrewsOrder(IReadOnlyList<VehicleId> Vehicles) : OrderCommand;

/// <summary>
/// The game's Engineer job given to each of the player's characters named (the selection when none named), as Shift with a build or a repair
/// order gives it (the vehicle menu's Repair chosen with Shift held): the job repairs vehicles too (<see cref="VehicleRepairs"/>).
/// </summary>
public sealed record EngineerJobOrder(IReadOnlyList<CharacterId> Characters) : OrderCommand;

/// <summary>
/// Exit vehicle: each character (the selection when none named) in a seat gets out beside its vehicle.
/// </summary>
public sealed record LeaveVehicleOrder(IReadOnlyList<CharacterId> Characters) : OrderCommand;

/// <summary>
/// Repair on a damaged vehicle: each character (the selection when none named) not seated walks to the vehicle and
/// mends it (<see cref="VehicleRepairs"/>).
/// </summary>
public sealed record RepairVehicleOrder(IReadOnlyList<CharacterId> Characters, VehicleId Vehicle) : OrderCommand;

/// <summary>
/// Sets a vehicle's fuel to <see cref="Litres"/>: with <see cref="Slot"/> that fuel slot's tank's, no more than it holds, else its regular
/// tanks' in their order, the chassis' own first (the console's <c>vehicle fuel</c>, a test tool; <see cref="FuelTanks.Fill"/>). In the same way
/// what its stores of another kind hold (<see cref="Pool"/>, or the slot named: kilograms of carbon, kilowatt hours).
/// </summary>
public sealed record SetVehicleFuel(VehicleId Vehicle, float Litres) : SimCommand
{
    public string? Slot { get; init; }
    public FuelPool Pool { get; init; }
}

/// <summary>
/// Fills everything a vehicle's engine may work on (a test tool): its regular tanks, water, carbon and batteries, not its transport tanks.
/// </summary>
public sealed record FillVehicle(VehicleId Vehicle) : SimCommand;

/// <summary>
/// Sets how hot a steam vehicle's boiler is (a test tool): degrees C, from <see cref="SteamPlant.Ambient"/> to <see cref="SteamPlant.Working"/>.
/// </summary>
public sealed record SetBoiler(VehicleId Vehicle, float Temperature) : SimCommand;

/// <summary>
/// Puts <see cref="Count"/> items of <see cref="Record"/> into a vehicle as a hand does: ammunition into its ammo store where it has one, anything
/// else into its storage, whatever the storage takes (the console's <c>vehicle stow</c>, a test tool).
/// </summary>
public sealed record StowVehicleItems(VehicleId Vehicle, string Record, int Count) : SimCommand;

/// <summary>
/// Refuel on a vehicle whose tanks lack fuel they take (<see cref="VehicleRefuels"/>): each character (the selection when none named) not
/// seated refuels it, its own tanks first and then its fuel cargo, from what it carries, the vehicle's own storage, another standing vehicle's
/// or a standing vehicle's tanks that give fuel.
/// </summary>
public sealed record RefuelVehicleOrder(IReadOnlyList<CharacterId> Characters, VehicleId Vehicle) : OrderCommand;

/// <summary>
/// The Refuelling job given to each of the player's characters named (the selection when none named; the vehicle menu's Refuel chosen
/// with Shift held): it refuels every standing vehicle in its range that takes fuel (<see cref="VehicleRefuels"/>).
/// </summary>
public sealed record RefuelJobOrder(IReadOnlyList<CharacterId> Characters) : OrderCommand;

/// <summary>
/// Refill water and carbon on a vehicle whose stores lack any they take: as <see cref="RefuelVehicleOrder"/> for its fuel, what it lacks most
/// first.
/// </summary>
public sealed record RefillVehicleOrder(IReadOnlyList<CharacterId> Characters, VehicleId Vehicle) : OrderCommand;

/// <summary>
/// The job Refilling boilers given to each of the player's characters named (the selection when none named), as <see cref="RefuelJobOrder"/> gives
/// the Refuelling one: it fills the water and carbon of every standing vehicle in its range.
/// </summary>
public sealed record RefillJobOrder(IReadOnlyList<CharacterId> Characters) : OrderCommand;

/// <summary>
/// Has a steam vehicle draw water out of the open water beside or under it, or stop (<see cref="VehicleWater"/>). One that can't now does nothing,
/// and the player is told why (<see cref="VehicleSnapshot.DrawRefusal"/>). Taken while paused too.
/// </summary>
/// <param name="Vehicle">The vehicle.</param>
/// <param name="On">On; false: it stops.</param>
public sealed record DrawWater(VehicleId Vehicle, bool On) : SimCommand, IPausedCommand;

/// <summary>
/// Damage dealt to a vehicle (a mod's explosion, the agent's test): it takes <see cref="Damage"/> as a besieger's blow
/// does, and breaks when that uses up its health.
/// </summary>
public sealed record DamageVehicle(VehicleId Vehicle, float Damage) : SimCommand;

/// <summary>
/// Recover on a flipped vehicle without a deck: it is put down upright on the nearest level spot round it. With
/// <see cref="At"/> any vehicle is moved there instead, flipped or not, deck or not (a mod's recovery of a stuck or lost vehicle).
/// </summary>
public sealed record RecoverVehicle(VehicleId Vehicle) : SimCommand
{
    /// <summary>
    /// Where it is put (X, Z; null: round where it lies, flipped vehicles only): a ground vehicle on the nearest level spot round it, a water
    /// vehicle on the nearest water deep enough for it.
    /// </summary>
    public Vector3? At { get; init; }
}

/// <summary>
/// A blow to a vehicle (a mod's blast or ram, the agent's shove test): its body's velocity changes by <see cref="Velocity"/> (world,
/// units per second) at once, and the physics takes it from there. A walker staggers by it or falls.
/// </summary>
public sealed record ShoveVehicle(VehicleId Vehicle, Vector3 Velocity) : SimCommand
{
    /// <summary>
    /// Where the blow lands (world; null: through the body's centre of mass). Off the centre it also turns the body, as a blast under one
    /// side tips a car over; the same impulse as without it.
    /// </summary>
    public Vector3? At { get; init; }
}

/// <summary>
/// The combat AI's setting for a vehicle (the dev console's test): <c>auto</c> (its own choice), <c>off</c> (never), or a mode it always
/// fights in (<c>ground_assault</c>, <c>air_range</c>, ...: <see cref="CombatSetting.Name"/>). Not saved.
/// </summary>
public sealed record SetVehicleCombat(VehicleId Vehicle, string Setting) : SimCommand;

/// <summary>
/// Puts a vehicle at <see cref="Position"/> (its origin) turned by <see cref="Rotation"/>, moving at <see cref="Velocity"/> (still by default; a
/// mod's teleport; the agent's tip test): its body is set there as it is, without a look at the ground, and the physics takes it from
/// there.
/// </summary>
public sealed record PlaceVehicle(VehicleId Vehicle, Vector3 Position, Quaternion Rotation) : SimCommand
{
    /// <summary>
    /// The body's velocity as it is put there (units per second; none: still).
    /// </summary>
    public Vector3 Velocity { get; init; }
}

/// <summary>
/// A test (the agent's <c>order launch</c>): <see cref="Vehicle"/> driven forward at <see cref="Speed"/> m/s while
/// it pitches nose down evenly to <see cref="Degrees"/> over <see cref="Seconds"/>, then let go (<see cref="VehicleTilt"/>).
/// </summary>
public sealed record TiltVehicle(VehicleId Vehicle, float Degrees, float Seconds, float Speed) : SimCommand
{
    /// <summary>
    /// The heading it is turned to first (radians about up from +z toward +x; null: its own).
    /// </summary>
    public float? Yaw { get; init; }
}

/// <summary>
/// The player has read the framework's notice number <see cref="Number"/> (the welcome window's button): kept with the save, so it is not
/// shown again in that game. Taken while paused too.
/// </summary>
public sealed record ReadVehicleNotice(int Number) : SimCommand, IPausedCommand;

/// <summary>
/// Installs a component into <see cref="Slot"/> of a vehicle: the item leaves <see cref="Character"/>'s inventory (the first of
/// record <see cref="Item"/> there, in its bag too), or the ground (<see cref="GroundItem"/>) when no character is named, for the
/// slot. Refused, with a message, when the slot does not take it now (<see cref="VehicleSystem.Refusal"/>). It asks nobody to
/// walk anywhere: reach is the caller's to check. Taken while paused too, so a save made then keeps it.
/// </summary>
public sealed record InstallComponent(VehicleId Vehicle, string Slot) : SimCommand, IPausedCommand
{
    /// <summary>
    /// Whose inventory the item comes from (none: from the ground).
    /// </summary>
    public CharacterId Character { get; init; } = CharacterId.None;
    /// <summary>
    /// The component's id (its item's record), for one from an inventory.
    /// </summary>
    public string Item { get; init; } = "";
    /// <summary>
    /// The lying item's id (<c>World.GroundItems</c>), for one from the ground.
    /// </summary>
    public int GroundItem { get; init; } = -1;
}

/// <summary>
/// Takes the component out of <see cref="Slot"/> of a vehicle: into <see cref="Character"/>'s inventory when it has room, else
/// (or with no character named) onto the ground beside the vehicle. Not from a wreck or a vehicle under way. Taken while paused too.
/// </summary>
public sealed record RemoveComponent(VehicleId Vehicle, string Slot) : SimCommand, IPausedCommand
{
    /// <summary>
    /// Who gets the item (none: it is laid beside the vehicle).
    /// </summary>
    public CharacterId Character { get; init; } = CharacterId.None;
}

/// <summary>
/// Switches a vehicle's lights off, or back to auto: its Lights row. Taken while paused too.
/// </summary>
/// <param name="Vehicle">The vehicle.</param>
/// <param name="Off">Off; false: auto.</param>
public sealed record VehicleLightsOrder(VehicleId Vehicle, bool Off) : SimCommand, IPausedCommand;

/// <summary>
/// Sets the switch "Keep steam up" of a steam vehicle: on, its fire isn't let go out as its driver leaves (one that is out stays out until somebody
/// drives). Taken while paused too.
/// </summary>
/// <param name="Vehicle">The vehicle.</param>
/// <param name="On">On; false: the fire goes out with the driver.</param>
public sealed record KeepSteam(VehicleId Vehicle, bool On) : SimCommand, IPausedCommand;

/// <summary>
/// Plugs an electric vehicle in where it stands, to charge its batteries, or unplugs it (<see cref="VehicleCharging"/>). Plugged in it takes no orders
/// to move. Refused with the reason told where it can't be (<see cref="ChargeView.Refusal"/>). Taken while paused too.
/// </summary>
/// <param name="Vehicle">The vehicle.</param>
/// <param name="On">Plug it in; false: unplug it.</param>
public sealed record PlugVehicle(VehicleId Vehicle, bool On) : SimCommand, IPausedCommand;

/// <summary>
/// Switches one of a vehicle's fuel slot's tank's switches on or off (<see cref="FuelTanks.Settable"/>: a transport tank has no Use, a battery none of them) (<see cref="FuelTap"/>, <see cref="Vehicle.Taps"/>), or a
/// built-in tank's (<see cref="Slot"/> its key, <c>built-in-0</c>..., <see cref="Vehicle.BuiltInTaps"/>): its Fuel tab's tick
/// buttons, the console's <c>vehicle tap</c>. Taken while paused too.
/// </summary>
public sealed record SetFuelTap(VehicleId Vehicle, string Slot, FuelSwitch Switch, bool On) : SimCommand, IPausedCommand;

/// <summary>
/// One of a tank's three switches (<see cref="FuelTap"/>).
/// </summary>
public enum FuelSwitch
{
    Use,
    Gives,
    Takes,
}

/// <summary>
/// Sets one of the player's switches of a vehicle's weapon (<see cref="WeaponSwitch"/>): the vehicle window's Weapons tab, the console's
/// <c>vehicle fire</c>. Taken while paused too.
/// </summary>
/// <param name="Vehicle">The vehicle.</param>
/// <param name="Station">The id of the station it stands on (<see cref="WeaponStation.Id"/>).</param>
/// <param name="Weapon">Its number among the station's weapons (<see cref="WeaponStation.Weapons"/>).</param>
/// <param name="Switch">The switch.</param>
/// <param name="On">What it is set to.</param>
public sealed record SetWeaponSwitch(VehicleId Vehicle, string Station, int Weapon, WeaponSwitch Switch, bool On) : SimCommand, IPausedCommand;

/// <summary>
/// Sets what an air vehicle does where it is sent: its menu's mode row. Taken while paused too.
/// </summary>
public sealed record FlightModeOrder(VehicleId Vehicle, FlightMode Mode) : SimCommand, IPausedCommand;

/// <summary>
/// Sets how fast a vehicle is taken by the player's move orders (<see cref="Vehicle.SpeedLimit"/>; not under direct control, nor by the combat
/// AI). Vehicles sent together go by the slowest of them, its limit counted. Taken while paused too.
/// </summary>
public sealed record SetSpeedLimit(VehicleId Vehicle, SpeedLimit Limit) : SimCommand, IPausedCommand;

/// <summary>
/// Sets the height an air vehicle flies at over the ground (<see cref="Vehicle.CruiseHeight"/>), <paramref name="Metres"/> kept within
/// <see cref="FlightHeights.Steps"/>; one in the air goes to it at once. Taken while paused too.
/// </summary>
public sealed record SetFlightHeight(VehicleId Vehicle, float Metres) : SimCommand, IPausedCommand;

/// <summary>
/// Sets what the combat AI may do with a vehicle (<see cref="Vehicle.CombatStance"/>), in the middle of a fight too. Taken while paused too.
/// </summary>
public sealed record SetCombatStance(VehicleId Vehicle, CombatStance Stance) : SimCommand, IPausedCommand;

/// <summary>
/// Sets whose speed settings the world's vehicles go by: their own limits (<see cref="SetSpeedLimit"/>), those one order sent going together
/// (false, the default), or their drivers' speed modes, only the ones in group speed going together (true: for an interface with no way to set
/// the vehicles' own). Taken while paused too.
/// </summary>
public sealed record SetSpeedControl(bool Characters) : SimCommand, IPausedCommand;

/// <summary>
/// Tells how many seconds of game time pass in one of the player's (the game's speed, 1 the default): a held button is told from a click by the
/// player's time. Taken while paused too.
/// </summary>
public sealed record SetClockSpeed(float Speed) : SimCommand, IPausedCommand;

/// <summary>
/// Ends a vehicle's move order as a stop to its driver does (nothing without one under way, <see cref="VehicleSnapshot.Ordered"/>); an air
/// vehicle then does where it stops what its mode says (<see cref="FlightModeOrder"/>). Not taken while paused: it would come before a move
/// order given ahead of it.
/// </summary>
public sealed record StopVehicle(VehicleId Vehicle) : SimCommand;

/// <summary>
/// Direct 3D steering for an air vehicle (a mod's keyboard or stick flight): horizontal X and Z (world, -1..1 of its top speed) and vertical
/// Y (-1..1 of its climb or descent rate). While orders arrive (send every frame: the hold is <see cref="VehicleRoute.SteerGap"/> of game
/// time) the player flies with no terrain-clearance protection (decided by the user); when orders stop or a zero vector arrives, the stock pilot
/// resumes its mode's behaviour (<see cref="FlightMode.Hover"/> hovers at cruise height, <see cref="FlightMode.Land"/> looks for a landing spot).
/// A parked aircraft takes off only on an upward steer (<c>Steer.Y &gt; 0</c>). Ignored unless crewed, operable, fuelled, and not in
/// <see cref="FlightPhase.Emergency"/>, <see cref="FlightPhase.Falling"/> or <see cref="FlightPhase.Adrift"/>.
/// </summary>
public sealed record FlightSteerOrder(VehicleId Vehicle, Vector3 Steer) : SimCommand
{
    /// <summary>
    /// Optional heading to turn its nose toward (radians about up from +z toward +x; null: turn toward the horizontal steer while moving,
    /// else keep its heading). Ignored for an airship while moving horizontally (an airship makes no way sideways).
    /// </summary>
    public float? Yaw { get; init; }
}

/// <summary>
/// The framework's cheats: switched for every vehicle of the world until it is left; not saved.
/// </summary>
public enum VehicleCheat
{
    /// <summary>
    /// The vehicles take no damage.
    /// </summary>
    NoDamage,
    /// <summary>
    /// Every tyre grips as the firmest ground's best (<see cref="VehicleDynamics.MaxGrip"/>) on any ground.
    /// </summary>
    MaxGrip,
    /// <summary>
    /// Engines burn nothing and run on empty tanks (<see cref="Vehicle.Dry"/>).
    /// </summary>
    FreeFuel,
    /// <summary>
    /// Everything aboard that draws electricity has it, from nothing (<see cref="VehicleElectrics"/>).
    /// </summary>
    FreePower,
    /// <summary>
    /// The vehicles' weapons use no ammunition and need none; they load as long as ever.
    /// </summary>
    FreeAmmo,
}

/// <summary>
/// Switches a cheat on or off (the console's <c>vehicle-nodamage</c> and the others, the debug menu). Taken while paused too.
/// </summary>
public sealed record SetVehicleCheat(VehicleCheat Cheat, bool On) : SimCommand, IPausedCommand;
