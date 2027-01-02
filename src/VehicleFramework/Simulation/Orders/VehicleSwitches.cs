using System.Numerics;

namespace VehicleFramework.Vehicles;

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
/// Has a steam vehicle draw water out of the open water beside or under it, or stop (<see cref="VehicleWater"/>). One that can't now does nothing,
/// and the player is told why (<see cref="VehicleSnapshot.DrawRefusal"/>). Taken while paused too.
/// </summary>
/// <param name="Vehicle">The vehicle.</param>
/// <param name="On">On; false: it stops.</param>
public sealed record DrawWater(VehicleId Vehicle, bool On) : SimCommand, IPausedCommand;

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
/// Attaches another vehicle to the hitch of this one (<see cref="VehicleDefinition.Hitch"/>, <see cref="VehicleDefinition.Drawbar"/>): with those it
/// tows itself it comes over to the hitch. Both have to stand, the drawbar within two metres of the hitch and the way over free; the player is told when it
/// can't be.
/// </summary>
/// <param name="Vehicle">The one that tows.</param>
public sealed record CoupleVehicle(VehicleId Vehicle) : SimCommand
{
    /// <summary>
    /// The one to attach (none: the nearest, <see cref="CouplingView.Offer"/>).
    /// </summary>
    public VehicleId Towed { get; init; } = VehicleId.None;
}

/// <summary>
/// Detaches a vehicle from the one that tows it; those it tows itself stay with it. Not while it is moving: the player is told.
/// </summary>
/// <param name="Towed">The one that is towed.</param>
public sealed record UncoupleVehicle(VehicleId Towed) : SimCommand;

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
