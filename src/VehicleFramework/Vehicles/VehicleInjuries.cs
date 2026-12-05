using System.Numerics;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Population;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What a vehicle does to a body: its damage dealt over body parts chosen as a blow chooses them,
/// and a knockout; one downed by it stops where it is. Serial phases.
/// </summary>
internal static class VehicleInjuries
{
    /// <summary>
    /// The strength taken for a character without stats.
    /// </summary>
    const float DefaultStrength = 50;

    /// <summary>
    /// <paramref name="damage"/> shared over <paramref name="parts"/> body parts of the character in <paramref name="slot"/>, then, when it is
    /// still up and <paramref name="knockOutSeconds"/> is positive, a knockout of at least that long. Whether it died.
    /// </summary>
    public static bool Hurt(World world, PopulationData? data, int slot, CharacterCold cold, HitDamage damage, int parts, float knockOutSeconds)
    {
        if (cold.Medical is not { } medical || cold.Race is not { } race || data is null) return false;

        var table = world.Characters;
        var ctx = new MedicalContext(data.Bodies.Constants, data.Bodies.Options, race)
        {
            Toughness = cold.Stats?.ScaledToughness ?? 0,
            Strength = cold.Stats?.Strength ?? DefaultStrength,
            HasStats = cold.Stats is not null,
            Seed = world.Seed,
            CharacterKey = Rng.Key(table.IdOf(slot)),
        };
        var events = new List<MedicalEvent>();
        parts = Math.Max(1, parts);
        var share = new HitDamage(damage.Cut / parts, damage.Blunt / parts, 0);
        for (int k = 0; k < parts && !medical.Dead; k++)
            if (medical.ChoosePart(ctx) is >= 0 and var part) medical.ApplyHit(part, share, ctx, events);
        if (!medical.Incapacitated && knockOutSeconds > 0) medical.KnockOut(knockOutSeconds, events);

        if (events.Any(e => e.Kind is MedicalEventKind.Died or MedicalEventKind.KnockedOut))
        {
            Ai.TaskStart.Stand(table, slot);
            table.Next[slot].Velocity = Vector3.Zero;
        }

        return medical.Dead;
    }
}
