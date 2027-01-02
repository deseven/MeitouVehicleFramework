using System.Numerics;

namespace VehicleFramework.Vehicles;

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
/// Damage dealt to a vehicle (a mod's explosion, the agent's test): it takes <see cref="Damage"/> as a besieger's blow
/// does, and breaks when that uses up its health.
/// </summary>
public sealed record DamageVehicle(VehicleId Vehicle, float Damage) : SimCommand;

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
/// there. One that is towed comes off its hitch for it; those it tows go with it.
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
