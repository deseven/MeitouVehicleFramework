using System.Numerics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Data.Gameplay.Bodies;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Characters repairing a vehicle (README.md "Health"), as a door is repaired (no materials): a <see cref="RepairVehicleOrder"/> sends each
/// to the body's side (one on its deck or beside it already stays), and there it works (the medic clip, <see cref="CharacterCold.ModClip"/>)
/// with its Engineering, taking damage off until the vehicle is whole, which mends a broken one. A walker that stops elsewhere, gets another
/// order or sits down gives up. Not saved. Serial phases.
/// </summary>
internal sealed class VehicleRepairs(VehicleSystem vehicles)
{
    /// <summary>
    /// The clip a repairer plays while it works: the medic's, as building plays.
    /// </summary>
    const string WorkClip = "medic";
    /// <summary>
    /// How near the body's footprint a repairer works (units), and how far beside the body it is sent.
    /// </summary>
    const float Reach = 16, WalkGap = 6;
    /// <summary>
    /// The share of the vehicle's health a repairer mends a second at Engineering 0 and 100 (engine choice: the door's repair rate is 0.3 to 2
    /// for its target, about 1 to 6 minutes for a whole vehicle).
    /// </summary>
    const float SlowShare = 0.003f, FastShare = 0.02f;

    /// <summary>
    /// A character repairing a vehicle, or on its way to.
    /// </summary>
    readonly record struct Job(CharacterId Character, VehicleId Vehicle);

    /// <summary>
    /// The repairers, in order of their orders.
    /// </summary>
    readonly List<Job> _jobs = [];

    /// <summary>
    /// The repairers (for the state hash).
    /// </summary>
    public int Count => _jobs.Count;

    /// <summary>
    /// The player's order: each of <paramref name="who"/> not seated sets out to repair <paramref name="vehicle"/> when it is damaged.
    /// </summary>
    public void Order(World world, IReadOnlyList<CharacterId> who, VehicleId vehicle)
    {
        if (vehicles.Find(vehicle) is not { Damage: > 0 } v) return;

        var table = world.Characters;
        foreach (var id in who)
        {
            Forget(id);
            if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { Riding: null } cold) continue;

            _jobs.Add(new Job(id, v.Id));
            if (!Near(v, table.Next[slot].Position, cold)) world.GiveOrder(id, TaskType.MoveCusOrdered, point: WalkPoint(v, table.Next[slot].Position));
        }
    }

    /// <summary>
    /// Drops <paramref name="character"/>'s repair (another order replaces it).
    /// </summary>
    public void Forget(CharacterId character) => _jobs.RemoveAll(j => j.Character == character);

    /// <summary>
    /// Drops the repairs of <paramref name="vehicle"/> (it was removed).
    /// </summary>
    public void Forget(VehicleId vehicle) => _jobs.RemoveAll(j => j.Vehicle == vehicle);

    /// <summary>
    /// Each repairer's tick: near the body it works; on its way it waits; else, or when the vehicle is whole or gone, its repair ends.
    /// </summary>
    public void Step(World world)
    {
        var table = world.Characters;
        for (int k = _jobs.Count - 1; k >= 0; k--)
        {
            var job = _jobs[k];
            if (!table.TryResolveNext(job.Character, out int slot) || table.Cold(slot) is not { Riding: null } cold || !table.Next[slot].Alive
                || cold.Medical is { Incapacitated: true } || vehicles.Find(job.Vehicle) is not { Damage: > 0 } v)
            {
                _jobs.RemoveAt(k);
                continue;
            }

            if (Near(v, table.Next[slot].Position, cold)) Work(world, v, slot, cold);
            else if (cold.Running is not { Row: TaskType.MoveCusOrdered }) _jobs.RemoveAt(k);
        }
    }

    /// <summary>
    /// One tick's work: the clip, the skill in use, facing the body, and its Engineering's share of the health mended; whole, a broken vehicle is
    /// mended.
    /// </summary>
    static void Work(World world, Vehicle v, int slot, CharacterCold cold)
    {
        ref var hot = ref world.Characters.Next[slot];
        cold.ModClip = new ModClip(WorkClip, world.Tick);
        cold.UseSkill(StatsEnumerated.Engineering, world.Tick);
        var face = new Vector2(v.Position.X - hot.Position.X, v.Position.Z - hot.Position.Z);
        if (cold.Deck is null && face.LengthSquared() > 1e-4f) hot.Yaw = MathF.Atan2(face.X, face.Y);

        float skill = Math.Clamp(cold.Stats?[StatsEnumerated.Engineering] ?? 0, 0, 100) / 100;
        v.Damage = MathF.Max(0, v.Damage - (SlowShare + (FastShare - SlowShare) * skill) * v.Definition.Health * world.TickSeconds);
        if (v.Damage <= 0) v.Broken = false;
    }

    /// <summary>
    /// Whether the character stands where it repairs <paramref name="v"/>: on its deck, or within <see cref="Reach"/> of its footprint.
    /// </summary>
    static bool Near(Vehicle v, Vector3 at, CharacterCold cold)
    {
        if (cold.Deck?.Vehicle == v.Id) return true;

        var local = Vector3.Transform(at - v.Position, Quaternion.Conjugate(v.Rotation));
        var half = v.Definition.Size / 2;
        float dx = MathF.Max(0, MathF.Abs(local.X) - half.X), dz = MathF.Max(0, MathF.Abs(local.Z) - half.Z);
        return dx * dx + dz * dz <= Reach * Reach;
    }

    /// <summary>
    /// Where a repairer is sent: beside the body's side nearest it.
    /// </summary>
    static Vector3 WalkPoint(Vehicle v, Vector3 from)
    {
        var local = Vector3.Transform(from - v.Position, Quaternion.Conjugate(v.Rotation));
        var half = v.Definition.Size / 2;
        var spot = new Vector3(Math.Clamp(local.X, -half.X, half.X), 0, Math.Clamp(local.Z, -half.Z, half.Z));
        bool across = half.X - MathF.Abs(spot.X) < half.Z - MathF.Abs(spot.Z);
        spot = across ? spot with { X = MathF.CopySign(half.X + WalkGap, local.X) } : spot with { Z = MathF.CopySign(half.Z + WalkGap, local.Z) };
        return v.Position + Vector3.Transform(spot, v.Rotation);
    }
}
