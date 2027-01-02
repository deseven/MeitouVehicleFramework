using System.Numerics;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;

namespace VehicleFramework.Vehicles;

/// <summary>
/// One standing hostile character round a vehicle: where it is (world x, z), how far from the body's footprint (units), whether its fight's
/// target rides the vehicle, whether it besieges it, whether it fights at range, and how it moves (world units a second, x and z).
/// </summary>
internal readonly record struct Hostile(int Slot, Vector2 At, float Gap, bool Targets, bool Besieges, bool Ranged, Vector2 Velocity = default)
{
    /// <summary>
    /// Whether its fight is with the vehicle: it is after somebody aboard or besieges the body.
    /// </summary>
    public bool Threatens => Targets || Besieges;
}

/// <summary>
/// What the combat AI knows of the hostiles round a vehicle (<see cref="Sense"/>), found again a few times a second into buffers kept with
/// the vehicle (no allocation once they are big enough). Derived state: never saved, found again after a load.
/// </summary>
internal sealed class CombatPicture
{
    /// <summary>
    /// How far round the vehicle hostiles are looked for (units), and the most kept (the nearest).
    /// </summary>
    public const float Radius = 700;
    const int Most = 96;
    /// <summary>
    /// The ring round the footprint the near crowd is counted in, and the middle ring a walker's way of turning goes by (units).
    /// </summary>
    public const float Close = 60, Middle = 200;
    /// <summary>
    /// How much more a threat (one targeting or besieging the vehicle) weighs in the crowd's centre than a hostile who only stands by.
    /// </summary>
    const float ThreatWeight = 2;
    /// <summary>
    /// How near a turret's aim point a hostile counts as its target (units): the engine keeps a turret's target to itself, and a gunner's own
    /// fight target stays empty.
    /// </summary>
    const float AimNear = 30;

    public readonly Hostile[] Hostiles = new Hostile[Most];
    public int Count;
    /// <summary>
    /// Hostiles whose fight is with the vehicle (its riders their target, or besieging it).
    /// </summary>
    public int Threats;
    public int Besiegers;
    /// <summary>
    /// Standing hostiles within <see cref="Close"/> of the footprint.
    /// </summary>
    public int Near;
    /// <summary>
    /// Riders whose own fight is with a hostile in sight (a gunner shooting, one striking over the side), and gunners whose turret aims at one
    /// (its target or not): a fight the crew started.
    /// </summary>
    public int Answered, Aiming;
    /// <summary>
    /// The nearest hostile's gap (units; <see cref="Radius"/> without any).
    /// </summary>
    public float Nearest;
    /// <summary>
    /// The middle of the hostiles weighted by nearness and threat (world x, z; the vehicle's own place without any).
    /// </summary>
    public Vector2 Centre;
    /// <summary>
    /// Past <see cref="Radius"/>, within the watch a look was asked for: the hostiles whose fight is with the vehicle, the other hostiles there,
    /// and the middle of them all (world x, z).
    /// </summary>
    public int Watched, Others;
    public Vector2 WatchCentre;

    /// <summary>
    /// Looks round <paramref name="v"/> for standing hostiles of <paramref name="reference"/> (its driver, or another rider): those who regard it
    /// as an enemy or it them, and anyone whose fight's target rides it.
    /// </summary>
    public void Sense(World world, VehicleSystem vehicles, Vehicle v, int reference, float watch = 0)
    {
        (Count, Threats, Besiegers, Near, Nearest, Answered, Aiming) = (0, 0, 0, 0, Radius, 0, 0);
        (Watched, Others, _watchSum) = (0, 0, Vector2.Zero);
        var table = world.Characters;
        if (reference < 0 || table.Cold(reference) is not { } mine || world.SystemOf<CombatSystem>() is not { } combat) return;

        var scan = new Scan(world, vehicles, combat, v, reference, mine, this, watch);
        world.Grid.Query(v.Position.X, v.Position.Z, MathF.Max(Radius, watch) + v.Definition.Radius, ref scan, static (int slot, ref Scan s) => s.Visit(slot));
        WatchCentre = Watched + Others > 0 ? _watchSum / (Watched + Others) : new Vector2(v.Position.X, v.Position.Z);
        Summarise(v);
        Crew(world, combat, v);
    }

    void Crew(World world, CombatSystem combat, Vehicle v)
    {
        var table = world.Characters;
        for (int seat = 0; seat < v.Riders.Length; seat++)
        {
            var rider = v.Riders[seat];
            if (rider.IsNone || !table.TryResolveNext(rider, out int me)) continue;

            Vector3? aim = null;
            for (int i = 0; i < v.Stations.Length && aim is null; i++)
                if (v.Stations[i] is { Worked: true, Aim: { } point } station && station.Operator == rider) aim = point;

            var st = combat.StateOf(rider);
            bool aiming = false, answered = false;
            for (int i = 0; i < Count && !(aiming && answered); i++)
            {
                if (!aiming && aim is { } aimed && Vector2.DistanceSquared(Hostiles[i].At, new Vector2(aimed.X, aimed.Z)) < AimNear * AimNear)
                {
                    aiming = true;
                    Aiming++;
                }

                if (!answered && Hostiles[i].Slot == st.TargetSlot && table.Next[st.TargetSlot].Generation == st.TargetGeneration)
                {
                    answered = true;
                    Answered++;
                }
            }
        }
    }

    void Summarise(Vehicle v)
    {
        var at = new Vector2(v.Position.X, v.Position.Z);
        Vector2 sum = Vector2.Zero;
        float weights = 0;
        for (int i = 0; i < Count; i++)
        {
            ref readonly var h = ref Hostiles[i];
            if (h.Gap < Nearest) Nearest = h.Gap;
            if (h.Gap <= Close) Near++;
            if (h.Besieges) Besiegers++;
            if (h.Threatens) Threats++;
            float w = (h.Threatens ? ThreatWeight : 1) / MathF.Max(h.Gap, Close);
            sum += h.At * w;
            weights += w;
        }

        Centre = weights > 0 ? sum / weights : at;
    }

    void Add(in Hostile h)
    {
        if (Count < Most)
        {
            Hostiles[Count++] = h;
            return;
        }

        // Full: the farthest makes room for a nearer one.
        int far = 0;
        for (int i = 1; i < Count; i++)
            if (Hostiles[i].Gap > Hostiles[far].Gap || Hostiles[i].Gap == Hostiles[far].Gap && Hostiles[i].Slot > Hostiles[far].Slot) far = i;
        if (h.Gap < Hostiles[far].Gap) Hostiles[far] = h;
    }

    /// <summary>
    /// How far <paramref name="at"/> lies from <paramref name="v"/>'s footprint (units, 0 within it).
    /// </summary>
    public static float Gap(Vehicle v, Vector3 at)
    {
        var local = Vector3.Transform(at - v.Position, Quaternion.Conjugate(v.Rotation));
        var half = v.Definition.Size / 2;
        return new Vector2(MathF.Max(0, MathF.Abs(local.X) - half.X), MathF.Max(0, MathF.Abs(local.Z) - half.Z)).Length();
    }

    /// <summary>
    /// Whether the characters in slots <paramref name="a"/> and <paramref name="b"/> are enemies: of two factions, and either regards the other so.
    /// </summary>
    public static bool Enemies(World world, VehicleSystem vehicles, int a, CharacterCold ac, int b, CharacterCold bc)
    {
        if (ac.Faction == bc.Faction) return false;

        var memory = world.SystemOf<CombatSystem>()?.Memory;
        return vehicles.Data?.Relations is { } relations
            ? CharacterFacts.RegardsEnemy(world, memory, relations, a, ac, b, bc) || CharacterFacts.RegardsEnemy(world, memory, relations, b, bc, a, ac)
            : CharacterFacts.SquadMemoryEnemy(world, memory, a, ac, b, bc) == true || CharacterFacts.SquadMemoryEnemy(world, memory, b, bc, a, ac) == true;
    }

    Vector2 _watchSum;

    struct Scan(World world, VehicleSystem vehicles, CombatSystem combat, Vehicle v, int reference, CharacterCold mine, CombatPicture into, float watch)
    {
        public readonly void Visit(int slot)
        {
            var table = world.Characters;
            ref var hot = ref table.Next[slot];
            if (slot == reference || !hot.Alive || table.Cold(slot) is not { } cold || !CharacterFacts.Standing(cold) || cold.Riding is not null
                || cold.Deck is not null || !cold.CarriedBy.IsNone) return;

            float gap = Gap(v, hot.Position);
            if (gap > Radius && gap > watch) return;

            var state = combat.StateOf(table.IdOf(slot));
            int t = state.TargetSlot;
            bool targets = t >= 0 && t < table.HighWater && table.Next[t].Alive && table.Next[t].Generation == state.TargetGeneration
                && table.Cold(t) is { } target && (target.Riding?.Vehicle ?? target.Deck?.Vehicle) == v.Id;
            bool besieges = cold.Besieging == v.Id;
            if (!targets && !besieges && !Enemies(world, vehicles, reference, mine, slot, cold)) return;

            if (gap > Radius)
            {
                if (!targets && !besieges) into.Others++;
                else into.Watched++;
                into._watchSum += new Vector2(hot.Position.X, hot.Position.Z);
                return;
            }

            into.Add(new Hostile(slot, new Vector2(hot.Position.X, hot.Position.Z), gap, targets, besieges,
                CombatSystem.RangedCombatMode(cold), new Vector2(hot.Velocity.X, hot.Velocity.Z)));
        }
    }
}
