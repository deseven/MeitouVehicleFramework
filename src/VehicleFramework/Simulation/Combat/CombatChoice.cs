namespace VehicleFramework.Vehicles;

/// <summary>
/// Which combat mode a vehicle fights in: one that can attack (a turret worked now, <see cref="Vehicle.Mans"/>) assaults while it keeps more than
/// <see cref="AssaultHealth"/> of its health, is armoured (<see cref="VehicleDefinition.Armoured"/>) and built to run people over
/// (<see cref="Rams"/>), else keeps its range; one that cannot
/// attack avoids them (<see cref="GroundAvoid"/>). A mode is kept at least <see cref="DwellSeconds"/> and assault until under <see cref="AssaultHold"/>, so a gunner knocked out
/// for a moment or health at the line does not make it flap. A walker fights with its weapons while it has one it can fight with
/// (<see cref="MechSight.Unarmed"/>: armed, worked, powered, fed; its health only widens its margins) and avoids them without, after
/// <see cref="UnarmedSeconds"/> of none. A wheeled vehicle's test stays a worked turret, fed or not. An air vehicle's are its own (<see cref="AirChoice"/>).
/// </summary>
internal static class CombatChoice
{
    /// <summary>
    /// The share of its health over which an armoured vehicle that can attack assaults, and the one under which it stops.
    /// </summary>
    public const float AssaultHealth = 0.6f, AssaultHold = 0.57f;
    /// <summary>
    /// The least time in a mode before another is chosen (seconds).
    /// </summary>
    public const float DwellSeconds = 3;

    /// <summary>
    /// How long an armed walker goes without a weapon it can fight with before it avoids the hostiles (seconds): an operator knocked out for a
    /// moment does not make it flap.
    /// </summary>
    public const float UnarmedSeconds = 4;

    /// <summary>
    /// Whether the AI fights <paramref name="v"/> at all: a ground vehicle, on wheels, tracks or legs, or an air vehicle.
    /// </summary>
    public static bool Fights(Vehicle v) => v.Definition.Medium == VehicleMedium.Ground || v.Definition.Flight is not null;

    /// <summary>
    /// Whether a rider of <paramref name="v"/> works a turret now.
    /// </summary>
    public static bool CanAttack(Vehicle v)
    {
        for (int s = 0; s < v.Riders.Length; s++)
            if (v.Mans(s)) return true;

        return false;
    }

    public static float Health(Vehicle v) => 1 - v.Damage / MathF.Max(v.Definition.Health, 1);

    /// <summary>
    /// The mass taken for a body run over (kg), the most of its speed a vehicle may lose to one to count as carrying through a crowd (the
    /// run-over trace of a heavy tracked vehicle: 1.6 to 1.9% a body), and the least tip it needs (<see cref="Stability.Tip"/>: a body under a
    /// wheel throws a tippy one over).
    /// </summary>
    public const float BodyMass = 80, RamLoss = 0.04f, RamTip = 0.9f;

    /// <summary>
    /// The share of its speed a body run over costs <paramref name="v"/>: a body's mass over the two's.
    /// </summary>
    public static float BodyLoss(Vehicle v) => BodyMass / (BodyMass + v.Mass);

    /// <summary>
    /// Whether <paramref name="v"/> is built to run people over: heavy enough that a body costs it no more than <see cref="RamLoss"/> of its
    /// speed (<see cref="BodyLoss"/>) and stable enough not to go over on one. A light or tippy vehicle with a turret fights at range
    /// whatever its plates: a light rig rammed into a crowd at a gate was tipped and its riders thrown.
    /// </summary>
    public static bool Rams(Vehicle v) => BodyLoss(v) <= RamLoss && Stability.Tip(v.Definition) >= RamTip;

    /// <summary>
    /// The mode for <paramref name="v"/> now, from <paramref name="current"/> (<see cref="CombatMode.None"/>: it just started), and why
    /// (for the trace). Kept while it has been in it under <see cref="DwellSeconds"/> (<paramref name="inMode"/>); a walker's by how long it has
    /// had no weapon it can fight with (<paramref name="unarmed"/>, seconds; <paramref name="reason"/>: why, <see cref="MechSight.Unarmed"/>).
    /// </summary>
    public static (CombatMode Mode, string Why) Choose(Vehicle v, CombatMode current, float inMode, float unarmed = 0, string? reason = null)
    {
        if (current != CombatMode.None && inMode < DwellSeconds) return (current, "");
        if (v.Definition.Flight is not null) return AirChoice.Choose(v, current);

        if (v.Definition.Walker is not null)
            return unarmed <= 0 || current == CombatMode.MechArmed && unarmed < UnarmedSeconds ? (CombatMode.MechArmed, "armed")
                : (CombatMode.MechAvoid, reason ?? "unarmed");

        if (!CanAttack(v)) return (CombatMode.GroundAvoid, "no turret worked");

        float health = Health(v);

        bool armoured = v.Definition.Armoured;
        float line = current == CombatMode.GroundAssault ? AssaultHold : AssaultHealth;
        if (armoured && health > line && Rams(v)) return (CombatMode.GroundAssault, "armoured and healthy");

        return (CombatMode.GroundRange, !armoured ? "no armour" : health <= line ? "health low" : "too light to ram");
    }
}
