namespace VehicleFramework.Vehicles;

/// <summary>
/// What a weapon tells of itself each tick before its station aims (<see cref="IVehicleWeapon.Facts"/>).
/// </summary>
/// <param name="Range">How far it reaches (units): its station takes no target further off, and the combat AI keeps its distance by it.</param>
/// <param name="ShotSpeed">How fast its shot flies (units a second): the station leads its target by it.</param>
public readonly record struct WeaponFacts(float Range, float ShotSpeed)
{
    /// <summary>
    /// Whether it could shoot now if it bore (loaded, with ammunition): one that is not is no reason to take a target or to stay in a fight.
    /// </summary>
    public bool Ready { get; init; } = true;
    /// <summary>
    /// How fast it lets its carriage turn (radians a second; null: the carriage's own).
    /// </summary>
    public float? TurnRate { get; init; }
    /// <summary>
    /// How far off its aim it may be and still bear (degrees).
    /// </summary>
    public float Tolerance { get; init; } = 1;
    /// <summary>
    /// How it is aimed (radians up from the station's level; null: along the line to the target): lofted, its station turns to the target's
    /// bearing and holds this elevation, and bears by that (<see cref="WeaponAiming.Lofted"/>), as a launcher of shells that fly an arc does.
    /// The carriage's <see cref="CarriageDefinition.Up"/> must reach it, or it never bears.
    /// </summary>
    public float? Elevation { get; init; }
    /// <summary>
    /// The nearest it shoots at (units, level from its station): a nearer target is not borne on.
    /// </summary>
    public float MinRange { get; init; }
}

/// <summary>
/// What a weapon does. One object serves every weapon of its definition: what it keeps of one lies in <see cref="WeaponTick.Memory"/>.
/// Simulation code: deterministic (its randomness from <see cref="WeaponTick.Roll"/>), reading nothing of the display.
/// </summary>
public interface IVehicleWeapon
{
    /// <summary>
    /// What it is like now, asked each tick its station is worked, before the station takes its target and aims.
    /// </summary>
    WeaponFacts Facts(WeaponTick tick);

    /// <summary>
    /// One tick of a worked station, after it aimed: reload, and shoot when it wants to (<see cref="WeaponTick.Bears"/>).
    /// </summary>
    void Work(WeaponTick tick);

    /// <summary>
    /// One tick of a weapon nobody works (no operator, no electricity, disarmed, a wreck) for its own <paramref name="memory"/>: what runs down
    /// by itself (a spin). Nothing by default.
    /// </summary>
    void Unworked(Span<float> memory, float seconds)
    {
    }

    /// <summary>
    /// Whether it would shoot at the character in slot <paramref name="target"/> once it bears, beyond reach and aim (a launcher's crowd
    /// rule): the question its operator's shared choice of target asks of each candidate (<see cref="StationTick.CanBear(int)"/>). True by default.
    /// </summary>
    bool Takes(WeaponTick tick, int target) => true;

    /// <summary>
    /// What the display shows of it (<see cref="WeaponLook"/>), from its own numbers. At rest by default.
    /// </summary>
    WeaponLook Look(ReadOnlySpan<float> memory) => default;
}

/// <summary>
/// A station's choice of target (<see cref="WeaponStationDefinition.Targeting"/>). Simulation code, as <see cref="IVehicleWeapon"/>.
/// </summary>
public interface IWeaponTargeting
{
    /// <summary>
    /// The character's slot the station aims at now; -1: none. Not asked while no weapon of the station fires at will: it then aims only at the
    /// target it is ordered onto.
    /// </summary>
    int Choose(StationTick tick);
}
