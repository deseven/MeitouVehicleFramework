namespace VehicleFramework.Vehicles;

/// <summary>
/// A gun that shoots the game's bolts (<see cref="GunWeapon"/>), as data: one shot every <see cref="Interval"/> while its station bears and
/// the line is clear, each a shot of one of <see cref="Ammo"/> where it needs any; several on one station fire in turn, spread over the interval.
/// An interval shorter than a tick fires as many shots a tick as it makes up, each a bolt, a roll and a round of its own. One that spins
/// (<see cref="SpinUp"/>, a rotary gun) fires only at full spin.
/// </summary>
public sealed record GunDefinition
{
    /// <summary>
    /// The most shots one tick fires, whatever the interval: a bound for a mistaken figure, far over any gun's rate (1800 a second at 30 ticks).
    /// </summary>
    internal const int MostShotsATick = 60;

    /// <summary>
    /// How far it reaches (units) and how fast its shot flies (units a second).
    /// </summary>
    public float Range { get; init; } = 1500;
    public float ShotSpeed { get; init; } = 3000;
    /// <summary>
    /// The seconds between two shots.
    /// </summary>
    public float Interval { get; init; } = 1;
    /// <summary>
    /// A shot's pierce damage, between the two by its roll: what the game's bolt carries (worn armour takes its flat pierce defence off it, up
    /// to 90 for the best plate a piece, and it bleeds twice as a cut does).
    /// </summary>
    public float DamageMin { get; init; } = 20;
    public float DamageMax { get; init; } = 30;
    /// <summary>
    /// How far a shot goes off the barrel at most (degrees): the gun's own <see cref="Spread"/>, whoever works it, and on top of it the
    /// operator's unsteadiness (<see cref="Unsteady"/>), <see cref="Deviation"/> at no Turrets skill and none at 100. The shots fill that cone
    /// evenly (uniform in its disc).
    /// </summary>
    public float Spread { get; init; } = 0.5f;
    public float Deviation { get; init; } = 4;
    /// <summary>
    /// How far off its aim its station may be and still shoot (degrees).
    /// </summary>
    public float Tolerance { get; init; } = 2;
    /// <summary>
    /// How fast it lets its carriage turn (radians a second; null: the carriage's own).
    /// </summary>
    public float? TurnRate { get; init; }
    /// <summary>
    /// The mesh a shot shows in flight (empty: none).
    /// </summary>
    public string Mesh { get; init; } = "";
    /// <summary>
    /// How long a shot's tracer is in flight (units; the engine's tracers option), a short streak for a bullet; null: the engine's, 0.2 s of
    /// its flight. Display only.
    /// </summary>
    public float? TracerLength { get; init; }
    /// <summary>
    /// The items it can use, a shot each (their records' ids, in the order it takes them; none: it needs none): its weapon's
    /// <see cref="WeaponDefinition.Ammo"/> (<see cref="WeaponTick.TakeAmmo()"/>).
    /// </summary>
    public IReadOnlyList<string> Ammo { get; init; } = [];
    /// <summary>
    /// The seconds it takes to spin up from rest to full spin and to run down from full spin to rest (0 both: it does not spin, today's gun).
    /// It spins up while its station has a target it can bear on (<see cref="WeaponTick.CanBear"/>: in its arc and reach, so it spins up while
    /// its carriage still turns, and not for a target in its dead zone), it is loaded and the station is worked; it runs down otherwise, also
    /// with nobody at it. It fires only at full spin.
    /// </summary>
    public float SpinUp { get; init; }
    public float SpinDown { get; init; }

    /// <summary>
    /// Whether it spins (<see cref="SpinUp"/>, <see cref="SpinDown"/>).
    /// </summary>
    public bool Spins => SpinUp > 0 || SpinDown > 0;

    /// <summary>
    /// The operator's unsteadiness at <paramref name="turrets"/> (its Turrets level, 0 to 100; degrees): <see cref="Deviation"/> times
    /// (1 - level / 100) squared, so a novice is about as wild as the game's crossbow rule makes it and the last levels still count, and none at 100.
    /// </summary>
    public float Unsteady(float turrets)
    {
        float left = 1 - Math.Clamp(turrets / 100, 0, 1);
        return Deviation * left * left;
    }

    /// <summary>
    /// How far off its barrel a shot goes (degrees) with <paramref name="roll"/> (0 to 1): the cone of <see cref="Spread"/> and the
    /// operator's <see cref="Unsteady"/> at <paramref name="turrets"/>, filled evenly over its disc (the square root of the roll).
    /// </summary>
    public float Off(float turrets, float roll) => (Spread + Unsteady(turrets)) * MathF.Sqrt(Math.Clamp(roll, 0, 1));

    internal string? Problem()
    {
        if (!(Range > 0) || !(ShotSpeed > 0) || !(Interval > 0) || !(DamageMin >= 0) || !(DamageMax >= DamageMin) || !(Spread >= 0) || !(Deviation >= 0))
            return "A gun needs a range, a shot speed and an interval, and no negative damage or spread.";

        if (TracerLength is { } tracer && !(tracer >= 0 && float.IsFinite(tracer))) return "A gun's tracer length is units, 0 or more.";

        return SpinUp >= 0 && SpinDown >= 0 && float.IsFinite(SpinUp + SpinDown) ? null : "A gun's spin-up and spin-down are seconds, 0 or more.";
    }
}
