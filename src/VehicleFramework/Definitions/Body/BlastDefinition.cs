using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A destroyed vehicle's explosion, or a shell's burst (<see cref="VehicleBlasts"/>, <see cref="ShellDefinition.Blast"/>). What it does at a distance
/// is its share there (<see cref="Share"/>): the damage, the throw and the push are each scaled by it.
/// </summary>
public sealed record BlastDefinition
{
    internal static readonly BlastDefinition Default = new();

    /// <summary>
    /// The push on the body of a vehicle of one tonne (N·s, times 0.7 to 1.3), and the most speed it gives a body (m/s). A bigger
    /// vehicle has more to blow up, but not by its whole mass: the push grows with the square root of the mass (<see cref="Push"/>),
    /// so the speed it gives falls with it. A car of 1.2 t leaves the ground at 8 m/s, a truck of 4 t at 4.5, a barge of 130 t
    /// is bumped at 0.8.
    /// </summary>
    public float Impulse { get; init; } = 9000;
    public float MaxSpeed { get; init; } = 9;
    /// <summary>
    /// The push (N·s) of a vehicle of <paramref name="mass"/> kg.
    /// </summary>
    public float Push(float mass) => Impulse * MathF.Sqrt(mass / 1000);
    /// <summary>
    /// How far from the blast's point it is felt (units): all of it at the point, nothing from here on.
    /// </summary>
    public float Reach { get; init; } = 80;
    /// <summary>
    /// The damage to a rider, or to a body at the blast's point (each times 1 ± <see cref="Variation"/>), and the body parts it is shared over
    /// (with <see cref="Engulfs"/>, what each part takes).
    /// </summary>
    public float Blunt { get; init; } = 150;
    public float Cut { get; init; } = 50;
    public int Parts { get; init; } = 3;
    /// <summary>
    /// How far each kind of damage is rolled off its figure either way (a share: 0.5 is 0.5 to 1.5 times it).
    /// </summary>
    public float Variation { get; init; } = 0.5f;
    /// <summary>
    /// Whether it strikes every body part with its whole <see cref="Cut"/> and <see cref="Blunt"/>, each part through the armour that covers it
    /// and the character's toughness as a bolt's hit goes; else it shares them over <see cref="Parts"/> parts chosen as a blow chooses them,
    /// bare of armour and toughness (a vehicle's explosion, as ever).
    /// </summary>
    public bool Engulfs { get; init; }
    /// <summary>
    /// Its profile over its <see cref="Reach"/>: the share of the reach within which it is felt whole, and its share at the reach itself
    /// (<see cref="Share"/>). Both 0: (1 - d / reach)², a vehicle's explosion as ever.
    /// </summary>
    public float Core { get; init; }
    public float Edge { get; init; }
    /// <summary>
    /// The least share that knocks a bystander out (and so throws it, <see cref="Fling"/>); one further out is only hurt, and thrown only if that
    /// downs it. 0: everyone it reaches.
    /// </summary>
    public float KnockOutShare { get; init; }

    /// <summary>
    /// Its share at <paramref name="distance"/> (units) from its point: 1 within <see cref="Core"/> of its reach, falling as a square to
    /// <see cref="Edge"/> at the reach, nothing beyond.
    /// </summary>
    public float Share(float distance)
    {
        float x = distance / Reach;
        if (!(x < 1)) return 0;
        if (x <= Core) return 1;

        float left = (1 - x) / (1 - Core);
        return Edge + (1 - Edge) * left * left;
    }

    internal string? Problem() =>
        Reach > 0 && Core is >= 0 and < 1 && Edge is >= 0 and <= 1 && Variation is >= 0 and < 1 && KnockOutShare is >= 0 and <= 1
            && float.IsFinite(Blunt + Cut + Fling + Damage + Impulse) && Blunt >= 0 && Cut >= 0 && Fling >= 0
            ? null
            : "A blast needs a reach, a core and a variation under 1, an edge and a knock-out share of 0 to 1, and no negative damage or fling.";
    /// <summary>
    /// The speed a rider is thrown at (units per second, times 0.7 to 1.3), and one at the point (by its share further out).
    /// </summary>
    public float Fling { get; init; } = 90;
    /// <summary>
    /// The damage to another vehicle at the blast's point.
    /// </summary>
    public float Damage { get; init; } = 300;
    /// <summary>
    /// The footprint (width x length, square units) a blast stands for, and the most blasts of one vehicle: a big one blows up
    /// several times in quick succession, over its body (<see cref="Count"/>).
    /// </summary>
    public float Area { get; init; } = 2500;
    public int Most { get; init; } = 8;
    /// <summary>
    /// How many times a body of <paramref name="size"/> blows up: its footprint over <see cref="Area"/>, rounded, 1 to <see cref="Most"/>.
    /// </summary>
    public int Count(Vector3 size) => Math.Clamp((int)MathF.Round(size.X * size.Z / Area), 1, Math.Max(1, Most));
    /// <summary>
    /// The sound's level (dB) and how far it is heard (units).
    /// </summary>
    public float VolumeDb { get; init; } = 6;
    public float HeardTo { get; init; } = 6000;
    /// <summary>
    /// The mod's own explosion instead of the synthesizer's (null: the synthesizer), made for the sample rate it is given; silence
    /// once it is over.
    /// </summary>
    public Func<int, Audio.IOneShot>? Voice { get; init; }
}
