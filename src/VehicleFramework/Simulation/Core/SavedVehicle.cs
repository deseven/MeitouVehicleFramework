using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle as a save keeps it (<see cref="VehicleSave"/>): its definition's id, pose, each seat's rider by lasting id, whether its ramp is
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
    /// <summary>
    /// The id of the vehicle that tows it (<see cref="Vehicle.Coupling"/>; 0: none does), and where a drawbar that steers points
    /// (<see cref="Vehicle.DrawbarTurn"/>; null: straight ahead, or none).
    /// </summary>
    public int TowedBy { get; init; }
    public float? DrawbarTurn { get; init; }
}
