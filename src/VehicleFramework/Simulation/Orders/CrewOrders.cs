using Meitou.Simulation.Player;

namespace VehicleFramework.Vehicles;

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
