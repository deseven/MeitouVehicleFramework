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
/// The right click on a vehicle (README.md "Getting in"): each character (the selection when none named) walks to it and takes a free seat in
/// the seats' order; the first takes <see cref="Seat"/> when it is free. A character already in the vehicle moves to <see cref="Seat"/> at once.
/// </summary>
public sealed record BoardOrder(IReadOnlyList<CharacterId> Characters, VehicleId Vehicle) : OrderCommand
{
    /// <summary>
    /// The seat the first character takes (-1: the first free one).
    /// </summary>
    public int Seat { get; init; } = -1;
}

/// <summary>
/// The driver's Lower ramp / Raise ramp (README.md "Ramp"): the vehicle's ramp goes down (<see cref="Lower"/>) or up, when the rules let it
/// (<see cref="VehicleRamps"/>); the player is told when they do not.
/// </summary>
public sealed record RampOrder(VehicleId Vehicle, bool Lower) : SimCommand;

/// <summary>
/// A seat given as a job (README.md "Seat jobs"; the vehicle menu's rows with Shift held): the first of the characters (the selection when
/// none named) that is the player's holds <see cref="Seat"/> of the vehicle as a job of its list, as any job.
/// </summary>
public sealed record SeatJobOrder(IReadOnlyList<CharacterId> Characters, VehicleId Vehicle, int Seat) : OrderCommand;

/// <summary>
/// A test aid (the agent's <c>vehicle engineer</c>): each character (the selection when none named) takes the game's Engineer job, as
/// Shift with a build order gives it, to try the job's vehicle repairs (README.md "Health", repair).
/// </summary>
public sealed record EngineerJobTest(IReadOnlyList<CharacterId> Characters) : OrderCommand;

/// <summary>
/// Exit vehicle (README.md "Getting out"): each character (the selection when none named) in a seat gets out beside its vehicle.
/// </summary>
public sealed record LeaveVehicleOrder(IReadOnlyList<CharacterId> Characters) : OrderCommand;

/// <summary>
/// Repair on a damaged vehicle (README.md "Health"): each character (the selection when none named) not seated walks to the vehicle and
/// mends it (<see cref="VehicleRepairs"/>).
/// </summary>
public sealed record RepairVehicleOrder(IReadOnlyList<CharacterId> Characters, VehicleId Vehicle) : OrderCommand;

/// <summary>
/// Damage dealt to a vehicle (README.md "Health"; a mod's explosion, the agent's test): it takes <see cref="Damage"/> as a besieger's blow
/// does, and breaks when that uses up its health.
/// </summary>
public sealed record DamageVehicle(VehicleId Vehicle, float Damage) : SimCommand;

/// <summary>
/// Recover on a flipped vehicle without a deck (README.md "Recover"): it is put down upright on the nearest level spot round it. With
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
/// A test (the agent's <c>order launch</c>, README.md "Deck passengers"): <see cref="Vehicle"/> driven forward at <see cref="Speed"/> m/s while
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
/// Makes <see cref="Choice"/> in the option slot <see cref="Slot"/> of a vehicle (README.md "Options"; the vehicle info window's dropdowns):
/// <see cref="VehicleOptions"/>. Taken while paused too, so a save made then keeps it.
/// </summary>
public sealed record ConfigureVehicle(VehicleId Vehicle, string Slot, string Choice) : SimCommand, IPausedCommand;

/// <summary>
/// Fits <see cref="Attachment"/> (an attachment's id; null: none) to a vehicle at its attachment point <see cref="Point"/> (null: the point
/// that has such an attachment, the first one for none) (README.md "Attachments"; the vehicle info window): <see cref="VehicleAttachments"/>.
/// Taken while paused too, so a save made then keeps it.
/// </summary>
public sealed record AttachVehicle(VehicleId Vehicle, string? Attachment) : SimCommand, IPausedCommand
{
    /// <summary>
    /// The attachment point's id (<see cref="AttachmentPoint.Id"/>).
    /// </summary>
    public string? Point { get; init; }
}

/// <summary>
/// Switches a vehicle's lights off, or back to auto (README.md "Lights"): its Lights row. Taken while paused too.
/// </summary>
/// <param name="Vehicle">The vehicle.</param>
/// <param name="Off">Off; false: auto.</param>
public sealed record VehicleLightsOrder(VehicleId Vehicle, bool Off) : SimCommand, IPausedCommand;

/// <summary>
/// Sets what an air vehicle does where it is sent (README.md "Flight"): its menu's mode row. Taken while paused too.
/// </summary>
public sealed record FlightModeOrder(VehicleId Vehicle, FlightMode Mode) : SimCommand, IPausedCommand;

/// <summary>
/// The framework's cheats (README.md "Cheats"): switched for every vehicle of the world until it is left; not saved.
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
