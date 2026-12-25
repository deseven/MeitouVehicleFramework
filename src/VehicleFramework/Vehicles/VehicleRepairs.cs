using System.Numerics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Data.Gameplay.Bodies;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Characters repairing a vehicle, as a door is repaired (no materials): a <see cref="RepairVehicleOrder"/> sends each
/// to the body's side (one on its deck or beside it already stays), and there it works (the medic clip, <see cref="CharacterCold.ModClip"/>)
/// with its Engineering, taking damage off until the vehicle is whole, its body's first and then its armour plates'; a broken one works again from <see cref="VehicleDefinition.BrokenAt"/>. A walker that stops elsewhere, gets another
/// order or sits down gives up. A character with the game's Engineer job does the same by itself when the job finds no building work
/// (the job's extra work, <see cref="Ai.ChooserRegistry.JobWork"/>: <see cref="CanRun"/>, <see cref="Start"/>): the nearest standing,
/// damaged vehicle in the job's range, as the job's task. Not saved. Serial phases.
/// </summary>
internal sealed class VehicleRepairs(VehicleSystem vehicles) : Ai.IJobSource
{
    /// <summary>
    /// The clip a repairer plays while it works: the medic's, as building plays.
    /// </summary>
    const string WorkClip = "medic";
    /// <summary>
    /// How far beside the body a worker is sent (units), and how near its footprint it works: as far out as a walk to that point stops short
    /// of it where another body stands on it (the engine's <see cref="Movement.MovementSystem.ArriveRadius"/>). A player's move order ends
    /// further off (<see cref="Arrives"/>).
    /// </summary>
    const float WalkGap = 6, Reach = WalkGap + Movement.MovementSystem.ArriveRadius;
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
    /// that walk for arrived (<see cref="Arrives"/>).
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
    /// The Engineer job's repairs: how far a vehicle is looked for (units, the game's job range), the least damage worth the walk, and
    /// how long a character whose walk failed waits (seconds).
    /// </summary>
    const float JobRange = 6500, LeastDamage = 1, RetrySeconds = 5;

    /// <summary>
    /// The tick before which a character whose walk to a repair failed takes none up by its job.
    /// </summary>
    readonly Dictionary<CharacterId, long> _retry = [];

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
        if (vehicles.Find(vehicle) is not { Destroyed: false } v || !(VehicleArmour.Wear(v) > 0) || Submerged(v)) return;

        var table = world.Characters;
        foreach (var id in who)
        {
            Forget(id);
            if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { Riding: null } cold) continue;

            // One pair of hands: a repair replaces a refuelling under way.
            vehicles.Refuels.Forget(world, id);
            var job = new Job(id, v.Id);
            _jobs.Add(job);
            job.Walked = Send(world, id, v, table.Next[slot].Position, cold);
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
                || cold.Medical is { Incapacitated: true } || vehicles.Find(job.Vehicle) is not { Destroyed: false } v || !(VehicleArmour.Wear(v) > 0)
                || Submerged(v))
            {
                _jobs.RemoveAt(k);
                continue;
            }

            bool near = Reached(world, slot, cold, v, job.Walked, ref job.Arrived);
            if (job.Listed)
            {
                // The job's task (its walk, then its stand at the work): replaced by anything else, or the vehicle driven off, it ends.
                bool own = cold.Running is { Source: Ai.TaskSource.Job, Row: Row } && !cold.InCombat && Standing(v);
                if (own && near) Work(world, v, slot, cold);
                else if (!own || (Movement.CharacterTask)table.Next[slot].Task != Movement.CharacterTask.GoTo) Drop(world, k, failed: own && !near);
            }
            else if (near) Work(world, v, slot, cold);
            else if (cold.Running is not { Row: TaskType.MoveCusOrdered }) _jobs.RemoveAt(k);
        }
    }

    /// <summary>
    /// Ends repair <paramref name="k"/> of the Engineer job; one whose walk <paramref name="failed"/> waits before the next.
    /// </summary>
    void Drop(World world, int k, bool failed)
    {
        if (failed) _retry[_jobs[k].Character] = world.Tick + (long)(RetrySeconds / world.TickSeconds);
        _jobs.RemoveAt(k);
    }

    /// <summary>
    /// Whether <paramref name="v"/> stands to be repaired by the job: damaged but not destroyed, on no closed deck, still and going nowhere, not under water (<see cref="Submerged"/>).
    /// </summary>
    internal static bool Standing(Vehicle v) =>
        v is { Destroyed: false, Carrier: null, Airborne: false, Route.Goal: null } && v.GroundSpeed <= VehicleExits.ExitSpeed && !Submerged(v);

    /// <summary>
    /// Whether the water stands over half the height of <paramref name="v"/>'s tallest box: nobody repairs it
    /// there, by order or by job.
    /// </summary>
    internal static bool Submerged(Vehicle v)
    {
        float tall = v.Definition.Size.Y, low = -tall / 2;
        foreach (var box in v.Definition.Boxes)
        {
            if (!box.Carries || box.Size.Y <= tall) continue;

            (tall, low) = (box.Size.Y, box.Centre.Y - box.Size.Y / 2);
        }

        return v.Position.Y + Vector3.Transform(new Vector3(0, low + tall / 2, 0), v.Rotation).Y < Meitou.Data.World.WorldWater.Height;
    }

    /// <summary>
    /// The vehicle the Engineer job of the character in <paramref name="slot"/> repairs: the nearest that stands damaged
    /// (<see cref="Standing"/>, <see cref="LeastDamage"/>) within <see cref="JobRange"/>; on a closed deck, only that deck's vehicle. Null: none.
    /// </summary>
    Vehicle? Pick(World world, int slot, CharacterCold cold)
    {
        if (cold.Deck is { } place) return vehicles.Find(place.Vehicle) is { } own && VehicleArmour.Wear(own) >= LeastDamage && Standing(own) ? own : null;

        var at = world.Characters.Next[slot].Position;
        Vehicle? best = null;
        float nearest = JobRange * JobRange;
        foreach (var v in vehicles.All)
        {
            float d = Vector3.DistanceSquared(at, v.Position);
            if (VehicleArmour.Wear(v) < LeastDamage || !Standing(v) || d >= nearest) continue;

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
        if (!table.Next[slot].Alive || cold.Medical is { Incapacitated: true }) return Ai.DecisionCheck.No("down");
        if (!cold.CarriedBy.IsNone || !cold.Carrying.IsNone || cold.IsImprisoned || cold.InSomething != Locks.HeldState.None)
            return Ai.DecisionCheck.No("carried, carrying or held");
        if (_retry.TryGetValue(table.IdOf(slot), out long until) && world.Tick < until) return Ai.DecisionCheck.No("its walk to a vehicle failed just now");
        if (cold.Riding is { } seat && (vehicles.Find(seat.Vehicle) is not { } ridden || !VehicleExits.MayLeave(world, ridden, seat.Seat, ordered: false)))
            return Ai.DecisionCheck.No("it can't leave its seat now");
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
        vehicles.Refuels.Forget(world, id);
        if (cold.Riding is { } seat && vehicles.Find(seat.Vehicle) is { } ridden) VehicleRiders.Leave(world, ridden, seat.Seat, slot, LeaveReason.Repair);

        var at = table.Next[slot].Position;
        bool near = Near(v, at, cold);
        var to = WalkPoint(v, at);
        var request = near
            ? new Ai.TaskRequest(Movement.CharacterTask.Idle, Row, Ai.TaskSource.Job) { Job = k }
            : new Ai.TaskRequest(Movement.CharacterTask.GoTo, Row, Ai.TaskSource.Job) { Job = k, Goal = new Vector2(to.X, to.Z) };
        if (Ai.TaskStart.Start(world, slot, request) == Ai.StartResult.Started) _jobs.Add(new Job(id, v.Id, listed: true));
        else _retry[id] = world.Tick + (long)(RetrySeconds / world.TickSeconds);
    }

    /// <summary>
    /// One tick's work: the clip, the skill in use, facing the body, and its Engineering's share of the health mended; past
    /// <see cref="VehicleDefinition.BrokenAt"/> a broken vehicle works again.
    /// </summary>
    static void Work(World world, Vehicle v, int slot, CharacterCold cold)
    {
        ref var hot = ref world.Characters.Next[slot];
        cold.ModClip = new ModClip(WorkClip, world.Tick);
        cold.UseSkill(StatsEnumerated.Engineering, world.Tick);
        var face = new Vector2(v.Position.X - hot.Position.X, v.Position.Z - hot.Position.Z);
        if (cold.Deck is null && face.LengthSquared() > 1e-4f) hot.Yaw = MathF.Atan2(face.X, face.Y);

        float rate = Rate(cold.Stats?[StatsEnumerated.Engineering] ?? 0);
        VehicleArmour.Mend(v, rate * v.Definition.Health * world.TickSeconds);
        if (v.Broken && v.Damage < v.Definition.BrokenAt * v.Definition.Health) VehicleSystem.Mend(world, v);
    }

    /// <summary>
    /// Whether the character stands where it repairs <paramref name="v"/>: on its deck, or within <see cref="Reach"/> of its footprint.
    /// </summary>
    internal static bool Near(Vehicle v, Vector3 at, CharacterCold cold)
    {
        if (cold.Deck?.Vehicle == v.Id) return true;

        var local = Vector3.Transform(at - v.Position, Quaternion.Conjugate(v.Rotation));
        var half = v.Definition.Size / 2;
        float dx = MathF.Max(0, MathF.Abs(local.X) - half.X), dz = MathF.Max(0, MathF.Abs(local.Z) - half.Z);
        return dx * dx + dz * dz <= Reach * Reach;
    }

    /// <summary>
    /// Whether the engine takes the move order of the character in <paramref name="slot"/> to <paramref name="point"/> for arrived: the move's
    /// own test (its row's <see cref="StateType.IsAtLocation"/>), which ends a player's move short of its point, while the move runs. Asked of
    /// a character not walking it holds wherever it stands, so only while its move order is the running task.
    /// </summary>
    internal static bool Arrives(World world, int slot, Vector3 point) =>
        world.Characters.Cold(slot) is { Running.Row: TaskType.MoveCusOrdered }
        && Ai.RowStates.Holds(world, slot, StateType.IsAtLocation, new Ai.RowTarget(CharacterId.None, null, point)) == true;

    /// <summary>
    /// Whether the character in <paramref name="slot"/> is where it works at <paramref name="v"/>: <see cref="Near"/>, or the engine took its
    /// move order to <paramref name="walked"/> for arrived (remembered in <paramref name="arrived"/> for that walk).
    /// </summary>
    internal static bool Reached(World world, int slot, CharacterCold cold, Vehicle v, Vector3? walked, ref bool arrived)
    {
        if (walked is { } point && Arrives(world, slot, point)) arrived = true;
        return arrived || Near(v, world.Characters.Next[slot].Position, cold);
    }

    /// <summary>
    /// Sends <paramref name="id"/> standing at <paramref name="at"/> to <paramref name="v"/>'s side by a move order unless it is near; the
    /// point it is sent to (null: none).
    /// </summary>
    internal static Vector3? Send(World world, CharacterId id, Vehicle v, Vector3 at, CharacterCold cold)
    {
        if (Near(v, at, cold)) return null;

        var point = WalkPoint(v, at);
        world.GiveOrder(id, TaskType.MoveCusOrdered, point: point);
        return point;
    }

    /// <summary>
    /// Where a repairer is sent: beside the body's side nearest it.
    /// </summary>
    internal static Vector3 WalkPoint(Vehicle v, Vector3 from)
    {
        var local = Vector3.Transform(from - v.Position, Quaternion.Conjugate(v.Rotation));
        var half = v.Definition.Size / 2;
        var spot = new Vector3(Math.Clamp(local.X, -half.X, half.X), 0, Math.Clamp(local.Z, -half.Z, half.Z));
        bool across = half.X - MathF.Abs(spot.X) < half.Z - MathF.Abs(spot.Z);
        spot = across ? spot with { X = MathF.CopySign(half.X + WalkGap, local.X) } : spot with { Z = MathF.CopySign(half.Z + WalkGap, local.Z) };
        return v.Position + Vector3.Transform(spot, v.Rotation);
    }
}
