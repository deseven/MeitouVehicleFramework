using System.Numerics;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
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
        if (cold.Medical is not { } medical || Context(world, data, slot, cold) is not { } ctx) return false;

        var events = new List<MedicalEvent>();
        parts = Math.Max(1, parts);
        var share = new HitDamage(damage.Cut / parts, damage.Blunt / parts, 0);
        for (int k = 0; k < parts && !medical.Dead; k++)
            if (medical.ChoosePart(ctx) is >= 0 and var part) medical.ApplyHit(part, share, ctx, events);

        return Finish(world, slot, medical, knockOutSeconds, events);
    }

    /// <summary>
    /// <paramref name="damage"/> on every body part of the character in <paramref name="slot"/>, each through the worn armour that covers it (the
    /// cover of part p's piece i rolled by <paramref name="cover"/>(p x 32 + i)) and the character's toughness, as the game's hit pipeline takes a
    /// bolt's (<see cref="HitResolver"/>; the engine keeps its armour filters for mods internal, so they are not asked), then a knockout as
    /// <see cref="Hurt"/> gives. Whether it died.
    /// </summary>
    public static bool Engulf(World world, PopulationData? data, int slot, CharacterCold cold, HitDamage damage, float knockOutSeconds,
        Func<int, float> cover)
    {
        if (cold.Medical is not { } medical || Context(world, data, slot, cold) is not { } ctx) return false;

        var packet = new DamagePacket(damage.Cut, damage.Blunt, 0, 0, 1, 0);
        var armour = cold.Fighter is { } fighter ? fighter.Armour : default;
        float toughness = cold.Stats?.ScaledToughness ?? 0;
        var events = new List<MedicalEvent>();
        for (int part = 0; part < medical.Parts.Count && !medical.Dead; part++)
        {
            var effect = Armour(armour, medical.Parts[part].Template.StringId, packet, k => cover(part * PiecesAPart + k));
            medical.ApplyHit(part, HitResolver.Resolve(packet, effect, toughness, ctx.Options.GlobalDamageMultiplier, data!.Combat.Constants), ctx, events);
        }

        return Finish(world, slot, medical, knockOutSeconds, events);
    }

    /// <summary>
    /// How many cover rolls a part has room for (armour pieces past it share the last ones).
    /// </summary>
    const int PiecesAPart = 32;

    /// <summary>
    /// What the pieces of <paramref name="armour"/> that cover part <paramref name="part"/> (each by its roll) do to <paramref name="packet"/>.
    /// </summary>
    static ArmourEffect Armour(ReadOnlySpan<ArmourPiece> armour, string part, in DamagePacket packet, Func<int, float> roll)
    {
        Span<bool> covering = stackalloc bool[armour.Length];
        for (int i = 0; i < armour.Length; i++) covering[i] = ArmourStack.Covers(armour[i].Data, part, roll(Math.Min(i, PiecesAPart - 1)));

        return ArmourStack.Stack(armour, covering, packet.ArmourPenetration);
    }

    /// <summary>
    /// The medical context of the character in <paramref name="slot"/>; null without a body, a race or the game's data.
    /// </summary>
    static MedicalContext? Context(World world, PopulationData? data, int slot, CharacterCold cold)
    {
        if (cold.Medical is null || cold.Race is not { } race || data is null) return null;

        return new MedicalContext(data.Bodies.Constants, data.Bodies.Options, race)
        {
            Toughness = cold.Stats?.ScaledToughness ?? 0,
            Strength = cold.Stats?.Strength ?? DefaultStrength,
            HasStats = cold.Stats is not null,
            Seed = world.Seed,
            CharacterKey = Rng.Key(world.Characters.IdOf(slot)),
        };
    }

    /// <summary>
    /// After the damage: a knockout of at least <paramref name="knockOutSeconds"/> for one still up, and one downed stops where it is. Whether it died.
    /// </summary>
    static bool Finish(World world, int slot, MedicalState medical, float knockOutSeconds, List<MedicalEvent> events)
    {
        if (!medical.Incapacitated && knockOutSeconds > 0) medical.KnockOut(knockOutSeconds, events);

        if (events.Any(e => e.Kind is MedicalEventKind.Died or MedicalEventKind.KnockedOut))
        {
            var table = world.Characters;
            Ai.TaskStart.Stand(table, slot);
            table.Next[slot].Velocity = Vector3.Zero;
        }

        return medical.Dead;
    }
}
