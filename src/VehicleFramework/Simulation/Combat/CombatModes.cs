namespace VehicleFramework.Vehicles;

/// <summary>
/// What the combat AI does with a vehicle in a fight (<see cref="VehicleCombat"/>). Ground: <see cref="GroundAssault"/> drives through its
/// enemies, <see cref="GroundRange"/> keeps them where its turrets reach and their blows don't, <see cref="GroundAvoid"/> keeps out of their way near its group. A walker
/// with a weapon it can fight with fights by its arcs (<see cref="MechArmed"/>), one without keeps out of the way as a wheeled one does
/// (<see cref="MechAvoid"/>), minding its balance (<see cref="WalkerPlan"/>). Air (<see cref="AirTactics"/>): <see cref="AirAssault"/>
/// circles low and close round what hurts it, <see cref="AirRange"/> circles high and out of the shooters' reach, <see cref="AirAvoid"/> circles
/// out of reach over its group's rear. None leaves the fight on its own: pulling out is the player's order.
/// </summary>
internal enum CombatMode : byte
{
    None,
    GroundAssault,
    GroundRange,
    GroundAvoid,
    AirAssault,
    AirRange,
    AirAvoid,
    // The values are hashed: the retired walker range mode's (8) stays unused.
    MechArmed = 7,
    MechAvoid = 9,
}

/// <summary>
/// What a combat mode is doing at the moment, for the trace and the hash.
/// </summary>
internal enum CombatIntent : byte
{
    None,
    /// <summary>
    /// Running at enemies to drive over them.
    /// </summary>
    Charge,
    /// <summary>
    /// Out past a pass, going on before it turns for the next.
    /// </summary>
    Break,
    /// <summary>
    /// Turning toward the next target outside the crowd.
    /// </summary>
    Turn,
    /// <summary>
    /// Keeping its distance from the enemies, its gunners at work.
    /// </summary>
    Kite,
    /// <summary>
    /// Closing in to bring its turrets within reach.
    /// </summary>
    Close,
    /// <summary>
    /// Keeping out of the hostiles' way, near its group.
    /// </summary>
    Avoid,
    /// <summary>
    /// Backing out of what stopped it.
    /// </summary>
    Unstick,
    /// <summary>
    /// Drawing the pursuit out to open ground, where it strings out behind by its runners' speeds.
    /// </summary>
    DrawOut,
    /// <summary>
    /// Out of a crowd that slowed it, by the open way out (backing counts).
    /// </summary>
    BreakOut,
    /// <summary>
    /// Turning wide in the open to face the pursuit for the next pass.
    /// </summary>
    ComeRound,
    /// <summary>
    /// A walker getting its balance back: out of the crowd at an easy pace.
    /// </summary>
    Steady,
    /// <summary>
    /// A walker on closed ground, or boxed in by it, finding its way back to open ground.
    /// </summary>
    Regain,
    /// <summary>
    /// A walker going to the open area its fight is laid in.
    /// </summary>
    Gather,
    /// <summary>
    /// Circling a point in the air, a side's guns toward it.
    /// </summary>
    Orbit,
    /// <summary>
    /// Back toward its place in its group's fight after too long out on the soft leash.
    /// </summary>
    Return,
    /// <summary>
    /// Standing at its place in its group, or on its way there.
    /// </summary>
    Hold,
    /// <summary>
    /// Stopping short and backing over its own track through the pursuers strung out behind it.
    /// </summary>
    Smash,
    /// <summary>
    /// A walker running from its pursuers to open the gap it needs to turn and face them.
    /// </summary>
    Run,
    /// <summary>
    /// A walker turning to bring its arcs onto the hostiles.
    /// </summary>
    Face,
    /// <summary>
    /// A walker standing with the hostiles in its arcs, its weapons at work.
    /// </summary>
    Fire,
    /// <summary>
    /// A walker backing away from the pursuers in its arcs, its weapons at work.
    /// </summary>
    Back,
    /// <summary>
    /// A walker too slow to outrun its pursuers walking over those at its feet, its weapons at work on the rest.
    /// </summary>
    Trample,
    /// <summary>
    /// A walker standing among those at its feet, kicking the ones out of its way.
    /// </summary>
    Kick,
}

/// <summary>
/// How the combat AI's point is driven (<see cref="VehicleRoute.Tactic"/>): the speed it asks for (units per second; 0 stops it) and whether it
/// backs to the point.
/// </summary>
internal readonly record struct TacticalSteer(float Speed, bool Reverse);

/// <summary>
/// A mode's choice for the next moments: the point it steers at (world x, z), how fast, backing or not, and what it is doing; for an air
/// vehicle the height it keeps over the ground (units; <see cref="FlightTactic"/>); with <paramref name="Seek"/> the point is reached by a near
/// search and followed as a path, not steered at straight.
/// </summary>
internal readonly record struct CombatPlan(System.Numerics.Vector2 Point, float Speed, bool Reverse, CombatIntent Intent, float Height = 0,
    bool Seek = false);

/// <summary>
/// What the player lets the combat AI do with a vehicle (<see cref="Vehicle.CombatStance"/>, <see cref="SetCombatStance"/>). What the player
/// orders and its gunners' weapons are none of its: both go on under any.
/// </summary>
public enum CombatStance : byte
{
    /// <summary>
    /// It fights or keeps out of the way, by its own choice (<see cref="CombatChoice"/>).
    /// </summary>
    Auto,
    /// <summary>
    /// It keeps out of the way however well it is armed.
    /// </summary>
    Evade,
    /// <summary>
    /// It never drives the vehicle: attacked, the vehicle stays as it is.
    /// </summary>
    Off,
}

/// <summary>
/// The combat AI's setting for one vehicle: its own choice, never, or always the given mode while it fights. The dev console's
/// <c>vehicle combat</c> where that is set, else what the vehicle's stance comes to (<see cref="Of(Vehicle)"/>).
/// </summary>
internal readonly record struct CombatSetting(bool Off, CombatMode Forced)
{
    /// <summary>
    /// What decides <paramref name="v"/>'s mode now.
    /// </summary>
    public static CombatSetting Of(Vehicle v) => v.Combat is { } state && state.Setting != Auto ? state.Setting : v.CombatStance switch
    {
        CombatStance.Off => new(true, CombatMode.None),
        CombatStance.Evade => new(false, v.Flight is not null ? CombatMode.AirAvoid : v.Definition.Walker is not null ? CombatMode.MechAvoid : CombatMode.GroundAvoid),
        _ => Auto,
    };

    public static readonly CombatSetting Auto = new(false, CombatMode.None);

    /// <summary>
    /// The setting a console word names (<c>auto</c>, <c>off</c>, or a mode as the trace writes it: <c>ground_avoid</c>); null for none.
    /// </summary>
    public static CombatSetting? Parse(string word) => word switch
    {
        "auto" => Auto,
        "off" => new CombatSetting(true, CombatMode.None),
        _ => Enum.GetValues<CombatMode>().Where(m => m != CombatMode.None && Name(m) == word).Select(m => (CombatSetting?)new CombatSetting(false, m))
            .FirstOrDefault(),
    };

    /// <summary>
    /// A mode as the trace and the console write it (<c>ground_assault</c>).
    /// </summary>
    public static string Name(CombatMode mode) => mode switch
    {
        CombatMode.None => "none",
        CombatMode.GroundAssault => "ground_assault",
        CombatMode.GroundRange => "ground_range",
        CombatMode.GroundAvoid => "ground_avoid",
        CombatMode.AirAssault => "air_assault",
        CombatMode.AirRange => "air_range",
        CombatMode.AirAvoid => "air_avoid",
        CombatMode.MechArmed => "mech_armed",
        _ => "mech_avoid",
    };
}
