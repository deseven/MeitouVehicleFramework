using System.Numerics;
using Meitou.Simulation.Player;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle in the world (a running number of the world, 0 for none; not kept across a load).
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
}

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
public sealed record RampOrder(VehicleId Vehicle, bool Lower) : SimCommand;

/// <summary>
/// A character carrying another (a person or an animal, awake or not) walks to the vehicle and puts it in <see cref="SeatIndex"/>: the first of
/// the characters (the selection when none named) that carries one the seat takes. The carrier stays out.
/// </summary>
public sealed record SeatBodyOrder(IReadOnlyList<CharacterId> Characters, VehicleId Vehicle, int SeatIndex) : OrderCommand;

/// <summary>
/// A seat given as a job (a seat's row of the vehicle menu chosen with Shift held): the first of the characters (the selection when
/// none named) that is the player's holds <see cref="SeatIndex"/> of the vehicle as a job of its list, as any job.
/// </summary>
public sealed record SeatJobOrder(IReadOnlyList<CharacterId> Characters, VehicleId Vehicle, int SeatIndex) : OrderCommand;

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
public sealed record ShoveVehicle(VehicleId Vehicle, Vector3 Velocity) : SimCommand;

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
/// Sets what an air vehicle does where it is sent: its menu's mode row. Taken while paused too.
/// </summary>
public sealed record FlightModeOrder(VehicleId Vehicle, FlightMode Mode) : SimCommand, IPausedCommand;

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
}

/// <summary>
/// Switches a cheat on or off (the console's <c>vehicle-nodamage</c> and <c>vehicle-maxgrip</c>, the debug menu). Taken while paused too.
/// </summary>
public sealed record SetVehicleCheat(VehicleCheat Cheat, bool On) : SimCommand, IPausedCommand;
