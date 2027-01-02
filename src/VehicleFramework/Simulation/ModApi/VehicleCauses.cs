namespace VehicleFramework.Vehicles;

/// <summary>
/// What takes health from a vehicle (<see cref="PendingDamage.Cause"/>).
/// </summary>
public enum DamageCause : byte
{
    /// <summary>
    /// Nothing named.
    /// </summary>
    Other,
    /// <summary>
    /// A besieger's swing at the body (<see cref="VehicleSieges"/>).
    /// </summary>
    Bash,
    /// <summary>
    /// The vehicle's share of a besieger's blow over the side on an open seat's rider.
    /// </summary>
    Strike,
    /// <summary>
    /// The vehicle's share of an engine hit (a bolt, a blow) on a seated rider.
    /// </summary>
    Collateral,
    /// <summary>
    /// A crash of its body (<see cref="VehicleCrashes"/>).
    /// </summary>
    Crash,
    /// <summary>
    /// A broken vehicle burning.
    /// </summary>
    Burn,
    /// <summary>
    /// Water over its wheels or body.
    /// </summary>
    Flood,
    /// <summary>
    /// Another vehicle's blast (<see cref="VehicleBlasts"/>).
    /// </summary>
    Blast,
    /// <summary>
    /// A walker's foot standing on it (<see cref="WalkerLegs"/>).
    /// </summary>
    Press,
    /// <summary>
    /// A damage command (<see cref="DamageVehicle"/>: a mod's, a test's or the console's).
    /// </summary>
    Command,
}

/// <summary>
/// Why a rider left its seat: the code path that put it out (<see cref="VehicleRiders.Leave"/>, <see cref="VehicleRiders.Throw"/>).
/// </summary>
internal enum LeaveReason : byte
{
    /// <summary>
    /// Nothing named.
    /// </summary>
    Other,
    /// <summary>
    /// A player's order (a leave order, another order the rider had to get out for, at once or once the vehicle slowed).
    /// </summary>
    Order,
    /// <summary>
    /// A fight it got out for once the vehicle stood.
    /// </summary>
    Fight,
    /// <summary>
    /// A job of its list elsewhere it got out for once the vehicle stood.
    /// </summary>
    Job,
    /// <summary>
    /// The vehicle broke or lies overturned and came to rest.
    /// </summary>
    Wrecked,
    /// <summary>
    /// It went down in a seat that holds nobody who is down (a walking one).
    /// </summary>
    Down,
    /// <summary>
    /// Dead, carried off, gone from the world or no longer this vehicle's.
    /// </summary>
    Gone,
    /// <summary>
    /// Thrown from an open seat as the vehicle rolled past its side (or tilted with the rider down).
    /// </summary>
    Thrown,
    /// <summary>
    /// A downed rider thrown from an open seat by a jolt under the riders' least.
    /// </summary>
    Shake,
    /// <summary>
    /// Thrown from its seat by a crash's jolt.
    /// </summary>
    Jolt,
    /// <summary>
    /// A balanced vehicle fell over.
    /// </summary>
    Tip,
    /// <summary>
    /// Thrown by the vehicle's own blast.
    /// </summary>
    Blast,
    /// <summary>
    /// One not the player's that came to in its seat.
    /// </summary>
    Woke,
    /// <summary>
    /// It moved to another seat of the same vehicle.
    /// </summary>
    Switch,
    /// <summary>
    /// It was sent to a seat of another vehicle.
    /// </summary>
    Reseat,
    /// <summary>
    /// It went to refuel a vehicle, or to fill its water and carbon.
    /// </summary>
    Refuel,
    /// <summary>
    /// It went to repair a vehicle.
    /// </summary>
    Repair,
    /// <summary>
    /// Its seat job sent it to another vehicle's seat.
    /// </summary>
    SeatJob,
    /// <summary>
    /// Its seat went with a component changed.
    /// </summary>
    Refit,
    /// <summary>
    /// The vehicle was removed from the world.
    /// </summary>
    Removed,
    /// <summary>
    /// The water came over it in an open seat or on the deck.
    /// </summary>
    Swamped,
}
