namespace VehicleFramework.Vehicles;

/// <summary>
/// A station's state on a vehicle (<see cref="Vehicle.Stations"/>, in the order of <see cref="VehicleDefinition.Stations"/>): where its
/// carriage stands, its target, the target it was ordered onto and its weapons' switches and own numbers are saved and hashed; who works it and
/// whether it bears are found again every tick.
/// </summary>
internal sealed class StationState(string id)
{
    /// <summary>
    /// The station's id in the vehicle (<see cref="WeaponStation.Id"/>).
    /// </summary>
    public string Id { get; } = id;
    /// <summary>
    /// Where its carriage stands: its turn and tilt, or the turn of each part of one of the game's turrets (radians).
    /// </summary>
    public float[] Angles = [];
    public WeaponState[] Weapons = [];
    /// <summary>
    /// Whether a weapon of it is in use (<see cref="WeaponSwitch.Armed"/>; an empty mount has none), and whether one in use takes targets of its
    /// operator's own (<see cref="WeaponSwitch.AtWill"/>).
    /// </summary>
    public bool Armed => Array.Exists(Weapons, w => w.Armed);
    public bool AtWill => Array.Exists(Weapons, w => w is { Armed: true, AtWill: true });

    /// <summary>
    /// Whether it asks for electricity and gets none (<see cref="VehicleElectrics"/>). Not saved.
    /// </summary>
    public bool Unpowered;
    /// <summary>
    /// Whether somebody works it this tick, and who. Not saved. Every character id here starts as none: a default one is slot 0's.
    /// </summary>
    public bool Worked;
    public CharacterId Operator = CharacterId.None;
    /// <summary>
    /// What it aims at (none: nothing): saved and hashed, the game's choice keeps a target it has. The point it aims for and whether one of
    /// its weapons bears on it are found again every tick.
    /// </summary>
    public CharacterId Target = CharacterId.None;
    public System.Numerics.Vector3? Aim;
    public bool Bears;
    /// <summary>
    /// The target the player ordered it onto (none: none; <see cref="VehicleWeapons.Order"/>): saved and hashed. It is dropped once that
    /// target is gone or down, or nobody sits at the station's place any more.
    /// </summary>
    public CharacterId Ordered = CharacterId.None;
    /// <summary>
    /// How far its armed weapons reach now (the furthest of them; 0: it has none) and whether one of them could shoot. Not saved.
    /// </summary>
    public float Range;
    public bool Ready;
    /// <summary>
    /// The target its last shot alerted and the shooter that stands on its engaged list for it (the engine's <c>ModShotOver</c>). Not saved.
    /// </summary>
    public CharacterId Alerted = CharacterId.None, AlertedBy = CharacterId.None;
}

/// <summary>
/// A weapon's state on its station: its own numbers (<see cref="WeaponDefinition.Memory"/>), how many shots it has fired (its rolls' counter)
/// and the player's switches, saved and hashed; the tick of its last shot is for the display, and what it said of itself this tick and whether
/// it bears are found again every tick.
/// </summary>
internal sealed class WeaponState
{
    public float[] Memory = [];
    public int Shots;
    /// <summary>
    /// The player's switches (<see cref="WeaponSwitch"/>).
    /// </summary>
    public bool Armed = true, AtWill = true;
    public long FiredTick = -1;
    /// <summary>
    /// Its reach, its tolerance, its lofted elevation and its least range this tick (<see cref="WeaponFacts"/>), and whether it bears: its
    /// station within its tolerance of its aim and the target within its own reach and beyond its least range. Not saved.
    /// </summary>
    public float Range, Tolerance = 1, MinRange;
    public float? Elevation;
    public bool Bears;
    /// <summary>
    /// Whether it said it could not shoot (<see cref="WeaponFacts.Ready"/>) with ammunition at hand, at its last tick in use. Not saved.
    /// </summary>
    public bool Unready;
}
