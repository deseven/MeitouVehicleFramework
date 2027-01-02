using System.Numerics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Data.Gameplay.Bodies;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Characters repairing a vehicle, as a door is repaired (no materials): a <see cref="RepairVehicleOrder"/> sends each
/// to the body's side (one on its deck or beside it already stays), and there it works (the medic clip, <see cref="CharacterCold.ModClip"/>)
/// with its Engineering, taking damage off until the vehicle is whole; a broken one works again from <see cref="VehicleDefinition.BrokenAt"/>. A walker that stops elsewhere, gets another
/// order, fights or sits down gives up. A character with the game's Engineer job does the same by itself when the job finds no building work
/// (the job's extra work, <see cref="Ai.ChooserRegistry.JobWork"/>: <see cref="CanRun"/>, <see cref="Start"/>): the nearest standing,
/// damaged vehicle in the job's range, as the job's task. Not saved. Serial phases.
/// </summary>
internal sealed class VehicleRepairs(VehicleSystem vehicles) : Ai.IJobSource
{
    /// <summary>
    /// The share of the vehicle's health a repairer mends a second per point of Engineering, and the least (engine choice: 2.3% a second
    /// at 100, 1.15% at 50, 0.02% unskilled: under a minute, a minute and a half, over an hour for a whole vehicle).
    /// </summary>
    const float SharePerSkill = 0.00023f, LeastShare = 0.0002f;

    /// <summary>
    /// The share of a vehicle's health one of Engineering <paramref name="skill"/> (0 to 100) mends a second.
    /// </summary>
    internal static float Rate(float skill) => MathF.Max(LeastShare, SharePerSkill * Math.Clamp(skill, 0, 100));

    /// <summary>
    /// One repairer's work: the vehicle, whether it is the Engineer job's, and the point its move order goes to and whether the engine took
    /// that walk for arrived (<see cref="VehicleWorkers.Reached"/>).
    /// </summary>
    sealed class Job(CharacterId character, VehicleId vehicle, bool listed = false)
    {
        public CharacterId Character { get; } = character;
        public VehicleId Vehicle { get; } = vehicle;
        public bool Listed { get; } = listed;
        public Vector3? Walked;
        public bool Arrived;
    }

    /// <summary>
    /// The row of a repair done for the Engineer job (a task type number of the framework's own) and its name on the HUD's Goal line.
    /// </summary>
    public const TaskType Row = (TaskType)7302;
    public const string RowName = "Repairing vehicle";
    /// <summary>
    /// The least damage worth the walk to the Engineer job's repairs.
    /// </summary>
    const float LeastDamage = 1;

    /// <summary>
    /// Those whose walk to a repair failed just now: they take none up by their job.
    /// </summary>
    readonly JobPauses _pauses = new();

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
        if (vehicles.Find(vehicle) is not { Damage: > 0, Destroyed: false } v || VehicleWorkers.Submerged(v)) return;

        var table = world.Characters;
        foreach (var id in who)
        {
            Forget(id);
            if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { Riding: null } cold) continue;

            // One pair of hands: a repair replaces a refuelling under way.
            vehicles.StopFilling(world, id);
            var job = new Job(id, v.Id);
            _jobs.Add(job);
            job.Walked = VehicleWorkers.Send(world, id, v, table.Next[slot].Position, cold);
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
        _pauses.Purge(world);
        var table = world.Characters;
        for (int k = _jobs.Count - 1; k >= 0; k--)
        {
            var job = _jobs[k];
            if (!table.TryResolveNext(job.Character, out int slot) || table.Cold(slot) is not { Riding: null } cold || !table.Next[slot].Alive
                || cold.Medical is { Incapacitated: true } || vehicles.Find(job.Vehicle) is not { Damage: > 0, Destroyed: false } v
                || VehicleWorkers.Submerged(v))
            {
                _jobs.RemoveAt(k);
                continue;
            }

            // Having got to where it was is nothing once it is driven off: from then on only who stands by it, or on its deck, goes on.
            if (VehicleExits.Moving(v)) (job.Walked, job.Arrived) = (null, false);
            bool near = VehicleWorkers.Reached(world, slot, cold, v, job.Walked, ref job.Arrived);
            if (job.Listed)
            {
                // The job's task (its walk, then its stand at the work): replaced by anything else, or the vehicle driven off, it ends.
                bool own = cold.Running is { Source: Ai.TaskSource.Job, Row: Row } && !cold.InCombat && VehicleWorkers.Standing(v);
                if (own && near) Work(world, v, slot, cold);
                else if (!own || (Movement.CharacterTask)table.Next[slot].Task != Movement.CharacterTask.GoTo) Drop(world, k, failed: own && !near);
            }
            else if (cold.InCombat) _jobs.RemoveAt(k);
            else if (near) Work(world, v, slot, cold);
            else if (cold.Running is not { Row: TaskType.MoveCusOrdered }) _jobs.RemoveAt(k);
        }
    }

    /// <summary>
    /// Ends repair <paramref name="k"/> of the Engineer job; one whose walk <paramref name="failed"/> waits before the next.
    /// </summary>
    void Drop(World world, int k, bool failed)
    {
        if (failed) _pauses.Begin(world, _jobs[k].Character, VehicleWorkers.RetrySeconds);
        _jobs.RemoveAt(k);
    }

    /// <summary>
    /// The vehicle the Engineer job of the character in <paramref name="slot"/> repairs: the nearest that stands damaged
    /// (<see cref="VehicleWorkers.Standing"/>, <see cref="LeastDamage"/>) within <see cref="VehicleWorkers.JobRange"/>; on a closed deck, only that deck's vehicle. Null: none.
    /// </summary>
    Vehicle? Pick(World world, int slot, CharacterCold cold)
    {
        if (cold.Deck is { } place) return vehicles.Find(place.Vehicle) is { Damage: >= LeastDamage } own && VehicleWorkers.Standing(own) ? own : null;

        var at = world.Characters.Next[slot].Position;
        Vehicle? best = null;
        float nearest = VehicleWorkers.JobRange * VehicleWorkers.JobRange;
        foreach (var v in vehicles.All)
        {
            float d = Vector3.DistanceSquared(at, v.Position);
            if (v.Damage < LeastDamage || !VehicleWorkers.Standing(v) || d >= nearest) continue;

            (best, nearest) = (v, d);
        }

        return best;
    }

    /// <summary>
    /// Whether the Engineer job <paramref name="k"/> of the character in <paramref name="slot"/> has a vehicle to repair now (asked only when the
    /// game's own work for the job cannot run): on its feet (or in a seat it may leave), not waiting after a failed walk, and a vehicle picked
    /// (<see cref="Pick"/>); it runs while the character's task is that repair already.
    /// </summary>
    public Ai.DecisionCheck CanRun(World world, int slot, int k)
    {
        var table = world.Characters;
        var cold = table.Cold(slot)!;
        if (cold.Jobs[k].Type != TaskType.JobBuilder) return Ai.DecisionCheck.No("not the Engineer job");
        if (VehicleWorkers.Unfit(world, slot, cold) is { } unfit) return Ai.DecisionCheck.No(unfit);
        if (VehicleWorkers.Kept(world, vehicles, table.IdOf(slot), cold, _pauses) is { } kept) return Ai.DecisionCheck.No(kept);
        if (Pick(world, slot, cold) is null) return Ai.DecisionCheck.No("no vehicle to repair");

        return Repairing(table.IdOf(slot), cold, k) ? Ai.DecisionCheck.Runs : Ai.DecisionCheck.Run;
    }

    /// <summary>
    /// Whether the character's task is its Engineer job <paramref name="k"/>'s repair.
    /// </summary>
    bool Repairing(CharacterId id, CharacterCold cold, int k) =>
        _jobs.Exists(j => j.Character == id && j.Listed) && cold.Running is { Source: Ai.TaskSource.Job, Row: Row } run && run.Job == k;

    /// <summary>
    /// Starts the Engineer job <paramref name="k"/> of the character in <paramref name="slot"/> as a repair, after <see cref="CanRun"/>: out of its
    /// seat, it walks to the vehicle's side as the job's task, or stands to its work there.
    /// </summary>
    public void Start(World world, int slot, int k)
    {
        var table = world.Characters;
        var cold = table.Cold(slot)!;
        var id = table.IdOf(slot);
        if (Pick(world, slot, cold) is not { } v) return;
        if (_jobs.Exists(j => j.Character == id && j.Vehicle == v.Id && j.Listed) && cold.Running is { Source: Ai.TaskSource.Job, Row: Row }) return;

        Forget(id);
        vehicles.StopFilling(world, id);
        VehicleWorkers.GetUp(world, vehicles, slot, cold, LeaveReason.Repair);
        if (VehicleWorkers.Begin(world, slot, cold, v, Row, k)) _jobs.Add(new Job(id, v.Id, listed: true));
        else _pauses.Begin(world, id, VehicleWorkers.RetrySeconds);
    }

    /// <summary>
    /// One tick's work: how it looks, the skill in use, and its Engineering's share of the health mended; past
    /// <see cref="VehicleDefinition.BrokenAt"/> a broken vehicle works again.
    /// </summary>
    static void Work(World world, Vehicle v, int slot, CharacterCold cold)
    {
        VehicleWorkers.Pose(world, slot, cold, v);
        cold.UseSkill(StatsEnumerated.Engineering, world.Tick);
        float rate = Rate(cold.Stats?[StatsEnumerated.Engineering] ?? 0);
        v.Damage = MathF.Max(0, v.Damage - rate * v.Definition.Health * world.TickSeconds);
        if (v.Broken && v.Damage < v.Definition.BrokenAt * v.Definition.Health) VehicleSystem.Mend(world, v);
    }
}
