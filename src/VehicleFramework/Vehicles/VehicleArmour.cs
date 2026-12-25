using System.Numerics;
using Meitou.Simulation.Combat;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The armour plates of the vehicles (<see cref="VehicleDefinition.Plates"/>): each is cover until it is broken. A bolt or a blow about to land on
/// somebody with a whole plate between it and the one who struck does not land; that plate takes the damage it carried. So does the plate a besieger
/// bashes, and those a burst reaches. What is broken lets everything through until it is repaired. Those within the plates strike out past them.
/// Limit: the engine tells of a bolt only where it meets a character, so one that flies at a plate with nobody behind it does nothing. Serial phases.
/// </summary>
internal sealed class VehicleArmour(VehicleSystem vehicles)
{
    /// <summary>
    /// How many of the last bolts stopped are remembered: a stopped one flies on, and is stopped again at the next one it meets.
    /// </summary>
    const int Remembered = 64;

    readonly Queue<int> _stopped = [];

    /// <summary>
    /// A hit about to land (<see cref="ICombatHitFilter"/>): cancelled by the first whole plate on its way from the attacker's chest to the
    /// victim's, which takes its damage.
    /// </summary>
    public void Stop(World world, ref PendingHit hit)
    {
        if (hit.Source == CombatHitSource.Execution) return;

        // Before the plates are asked: the plate it was stopped by may have broken under it.
        bool bolt = hit.Source == CombatHitSource.Projectile;
        if (bolt && _stopped.Contains(hit.Sequence))
        {
            hit.Cancelled = true;
            return;
        }

        var table = world.Characters;
        if (!table.TryResolveNext(hit.Attacker, out int a) || !table.TryResolveNext(hit.Victim, out int d)) return;

        var chest = new Vector3(0, BuildingCover.Chest, 0);
        if (Between(table.Next[a].Position + chest, table.Next[d].Position + chest) is not var (v, plate, at)) return;

        hit.Cancelled = true;
        if (bolt)
        {
            _stopped.Enqueue(hit.Sequence);
            if (_stopped.Count > Remembered) _stopped.Dequeue();
        }

        var packet = hit.Packet;
        Hurt(world, v, plate, packet.Cut + packet.Blunt + packet.Pierce, at, hit.Attacker);
    }

    /// <summary>
    /// The first whole plate on the way from <paramref name="from"/> to <paramref name="to"/> (world points), and where it is met; null: none.
    /// Those of a vehicle whose armour <paramref name="from"/> lies within do not count, unless it is a <paramref name="burst"/>'s point.
    /// </summary>
    public (Vehicle Vehicle, int Plate, Vector3 At)? Between(Vector3 from, Vector3 to, bool burst = false)
    {
        (Vehicle, int, Vector3)? first = null;
        float nearest = float.MaxValue;
        foreach (var v in vehicles.All)
        {
            var plates = v.Definition.Plates;
            if (plates.Count == 0 || v.Destroyed) continue;

            var turn = Quaternion.Conjugate(v.Rotation);
            Vector3 start = Vector3.Transform(from - v.Position, turn), end = Vector3.Transform(to - v.Position, turn);
            if (!burst && Within(v, start)) continue;

            for (int i = 0; i < plates.Count; i++)
            {
                if (!Whole(v, i) || Met(plates[i], start, end) is not { } t || t >= nearest) continue;

                (nearest, first) = (t, (v, i, Vector3.Lerp(from, to, t)));
            }
        }

        return first;
    }

    /// <summary>
    /// Whether <paramref name="v"/>'s plate <paramref name="index"/> stops what comes at it: it is not broken, and its ramp, if it is one, is up.
    /// </summary>
    static bool Whole(Vehicle v, int index)
    {
        var plate = v.Definition.Plates[index];
        return v.PlateDamage[index] < plate.Health && (plate.Ramp is not { } ramp || ramp >= v.Ramps.Length || v.Ramps[ramp].Lowered <= 0);
    }

    /// <summary>
    /// Whether the point <paramref name="local"/> of <paramref name="v"/>'s space lies within its armour: inside the box round all of its plates.
    /// </summary>
    static bool Within(Vehicle v, Vector3 local)
    {
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var plate in v.Definition.Plates) (min, max) = (Vector3.Min(min, plate.Min), Vector3.Max(max, plate.Max));
        return Vector3.Clamp(local, min, max) == local;
    }

    /// <summary>
    /// Where (0 to 1) the way from <paramref name="start"/> to <paramref name="end"/> enters the plate's box; null when it does not.
    /// </summary>
    static float? Met(ArmourPlate plate, Vector3 start, Vector3 end)
    {
        float enter = 0, leave = 1;
        for (int k = 0; k < 3; k++)
        {
            float from = start[k], way = end[k] - from, low = plate.Min[k] - from, high = plate.Max[k] - from;
            if (way == 0)
            {
                if (low > 0 || high < 0) return null;
                continue;
            }

            float one = low / way, other = high / way;
            enter = MathF.Max(enter, MathF.Min(one, other));
            leave = MathF.Min(leave, MathF.Max(one, other));
        }

        return enter <= leave ? enter : null;
    }

    /// <summary>
    /// A besieger's blow of <paramref name="damage"/> on <paramref name="v"/>'s side at <paramref name="at"/> (world, its feet's height): the plate
    /// before its chest takes it, no farther than <paramref name="reach"/>, by <paramref name="by"/>. False when none there stands or it is one that
    /// never breaks: the blow is the vehicle's.
    /// </summary>
    public bool Bashed(World world, Vehicle v, Vector3 at, float reach, float damage, CharacterId by)
    {
        if (Nearest(v, at + new Vector3(0, BuildingCover.Chest, 0), whole: true) is not var (plate, distance) || distance > reach) return false;

        Hurt(world, v, plate, damage, at, by);
        return true;
    }

    /// <summary>
    /// A burst of <paramref name="blast"/> at <paramref name="point"/>: every plate it has a share of <paramref name="least"/> or more in takes that
    /// share of its damage to vehicles. Whether the plate nearest the point stood before it: the vehicle behind it is spared.
    /// </summary>
    public bool Burst(World world, Vehicle v, BlastDefinition blast, Vector3 point, float least)
    {
        if (Nearest(v, point, whole: false) is not var (first, _)) return false;

        bool stood = Whole(v, first) && !float.IsInfinity(v.Definition.Plates[first].Health);
        for (int i = 0; i < v.Definition.Plates.Count; i++)
        {
            var (distance, on) = Gap(v, i, point);
            float share = blast.Share(distance);
            if (share >= least && Whole(v, i)) Hurt(world, v, i, blast.Damage * share, on);
        }

        return stood;
    }

    /// <summary>
    /// The plate (a <paramref name="whole"/> one that can break, or any) of <paramref name="v"/> nearest the world's <paramref name="point"/>, and
    /// how far off it is.
    /// </summary>
    static (int Plate, float Distance)? Nearest(Vehicle v, Vector3 point, bool whole)
    {
        (int, float Distance)? best = null;
        for (int i = 0; i < v.Definition.Plates.Count; i++)
        {
            if (whole && (!Whole(v, i) || float.IsInfinity(v.Definition.Plates[i].Health))) continue;

            float distance = Gap(v, i, point).Distance;
            if (best is null || distance < best.Value.Distance) best = (i, distance);
        }

        return best;
    }

    static (float Distance, Vector3 On) Gap(Vehicle v, int plate, Vector3 point)
    {
        var local = Vector3.Transform(point - v.Position, Quaternion.Conjugate(v.Rotation));
        var on = Vector3.Clamp(local, v.Definition.Plates[plate].Min, v.Definition.Plates[plate].Max);
        return (Vector3.Distance(on, local), v.Position + Vector3.Transform(on, v.Rotation));
    }

    /// <summary>
    /// <paramref name="damage"/> taken by the plate <paramref name="index"/> of <paramref name="v"/> at <paramref name="at"/> (world), shown as a
    /// building's hit; one with endless health takes none. Struck by <paramref name="by"/> (null: nobody), its vehicle is attacked as by a blow on
    /// its body.
    /// </summary>
    public void Hurt(World world, Vehicle v, int index, float damage, Vector3 at, CharacterId? by = null)
    {
        float health = v.Definition.Plates[index].Health;
        if (damage > 0 && by is { IsNone: false } attacker && !v.Riders.Contains(attacker)) VehicleCombat.Hurt(world, v);
        if (!(damage > 0) || float.IsInfinity(health) || vehicles.Unharmed) return;

        v.PlateDamage[index] = MathF.Min(v.PlateDamage[index] + damage, health);
        world.Floaters?.Enqueue(Floater.BuildingHit(at, (int)damage));
    }

    /// <summary>
    /// The damage its body and its plates have taken together: what a repair has to mend.
    /// </summary>
    public static float Wear(Vehicle v)
    {
        float wear = v.Damage;
        foreach (float damage in v.PlateDamage) wear += damage;
        return wear;
    }

    /// <summary>
    /// <paramref name="amount"/> of health mended: the body's first, then the plates' one after another.
    /// </summary>
    public static void Mend(Vehicle v, float amount)
    {
        float mended = MathF.Min(v.Damage, amount);
        v.Damage -= mended;
        for (int i = 0; i < v.PlateDamage.Length && mended < amount; i++)
        {
            float here = MathF.Min(v.PlateDamage[i], amount - mended);
            v.PlateDamage[i] -= here;
            mended += here;
        }
    }

    /// <summary>
    /// The plates' damage of a save (null: none) for a vehicle of <paramref name="d"/>: one that fits none of its plates is dropped.
    /// </summary>
    public static float[] Read(VehicleDefinition d, float[]? saved)
    {
        var damage = new float[d.Plates.Count];
        for (int i = 0; i < damage.Length && saved is not null && i < saved.Length; i++)
            if (float.IsFinite(saved[i])) damage[i] = Math.Clamp(saved[i], 0, d.Plates[i].Health);
        return damage;
    }
}
