using System.Numerics;
using Meitou.Data.Gameplay.Ai;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What everybody who works at a vehicle on foot goes by, whatever the work (<see cref="VehicleRepairs"/>, <see cref="VehicleRefuels"/>): when a
/// vehicle can be worked at, where a worker is sent and stands, who may take such work up by a job, and how it looks at it. Serial phases.
/// </summary>
internal static class VehicleWorkers
{
    /// <summary>
    /// The clip a worker plays at its work: the medic's, as building plays.
    /// </summary>
    const string WorkClip = "medic";
    /// <summary>
    /// How far beside the body a worker is sent (units), and how near its footprint it works: as far out as a walk to that point stops short
    /// of it where another body stands on it (the engine's <see cref="Movement.MovementSystem.ArriveRadius"/>). A player's move order ends
    /// further off (<see cref="Arrives"/>).
    /// </summary>
    const float WalkGap = 6, Reach = WalkGap + Movement.MovementSystem.ArriveRadius;
    /// <summary>
    /// How far a job looks for a vehicle (units, the game's job range), and how long a character whose walk to one failed waits before its job
    /// sends it out again (seconds).
    /// </summary>
    public const float JobRange = 6500, RetrySeconds = 5;
    /// <summary>
    /// The squared distance to the body's middle (units) under which a worker has no side to face.
    /// </summary>
    const float MinFaceSquared = 1e-4f;

    #region The vehicle

    /// <summary>
    /// Whether <paramref name="v"/> stands to be worked at: not destroyed, on no closed deck, still and going nowhere, not under water
    /// (<see cref="Submerged"/>).
    /// </summary>
    public static bool Standing(Vehicle v) =>
        v is { Destroyed: false, Carrier: null, Airborne: false, Head.Route.Goal: null } && v.GroundSpeed <= VehicleExits.ExitSpeed && !Submerged(v);

    /// <summary>
    /// Whether the water stands over half the height of <paramref name="v"/>'s tallest box: nobody works at it there, by order or by job.
    /// </summary>
    public static bool Submerged(Vehicle v)
    {
        float tall = v.Definition.Size.Y, low = -tall / 2;
        foreach (var box in v.Definition.Boxes)
        {
            if (!box.Carries || box.Size.Y <= tall) continue;

            (tall, low) = (box.Size.Y, box.Centre.Y - box.Size.Y / 2);
        }

        return v.Position.Y + Vector3.Transform(new Vector3(0, low + tall / 2, 0), v.Rotation).Y < Meitou.Data.World.WorldWater.Height;
    }

    #endregion

    #region The way there

    /// <summary>
    /// Whether the character stands where it works at <paramref name="v"/>: on its deck, or within <see cref="Reach"/> of its footprint.
    /// </summary>
    public static bool Near(Vehicle v, Vector3 at, CharacterCold cold)
    {
        if (cold.Deck?.Vehicle == v.Id) return true;

        var local = BodySpace.Local(v, at);
        var half = v.Definition.Size / 2;
        float dx = MathF.Max(0, MathF.Abs(local.X) - half.X), dz = MathF.Max(0, MathF.Abs(local.Z) - half.Z);
        return dx * dx + dz * dz <= Reach * Reach;
    }

    /// <summary>
    /// Where a worker standing at <paramref name="from"/> is sent: beside the body's side nearest it.
    /// </summary>
    static Vector3 WalkPoint(Vehicle v, Vector3 from)
    {
        var local = BodySpace.Local(v, from);
        var half = v.Definition.Size / 2;
        var spot = new Vector3(Math.Clamp(local.X, -half.X, half.X), 0, Math.Clamp(local.Z, -half.Z, half.Z));
        bool across = half.X - MathF.Abs(spot.X) < half.Z - MathF.Abs(spot.Z);
        spot = across ? spot with { X = MathF.CopySign(half.X + WalkGap, local.X) } : spot with { Z = MathF.CopySign(half.Z + WalkGap, local.Z) };
        return BodySpace.InWorld(v, spot);
    }

    /// <summary>
    /// By the player's order: sends <paramref name="id"/> standing at <paramref name="at"/> to <paramref name="v"/>'s side by a move order unless
    /// it is near; the point it is sent to (null: none), which <see cref="Reached"/> asks for.
    /// </summary>
    public static Vector3? Send(World world, CharacterId id, Vehicle v, Vector3 at, CharacterCold cold)
    {
        if (Near(v, at, cold)) return null;

        var point = WalkPoint(v, at);
        world.GiveOrder(id, TaskType.MoveCusOrdered, point: point);
        return point;
    }

    /// <summary>
    /// By its job <paramref name="k"/>, whose act-out's row is <paramref name="row"/>: has the character in <paramref name="slot"/> walk to
    /// <paramref name="v"/>'s side as the job's task, or stand to its work there when it is near; whether that started.
    /// </summary>
    public static bool Begin(World world, int slot, CharacterCold cold, Vehicle v, TaskType row, int k)
    {
        var at = world.Characters.Next[slot].Position;
        var to = WalkPoint(v, at);
        var request = Near(v, at, cold)
            ? new Ai.TaskRequest(Movement.CharacterTask.Idle, row, Ai.TaskSource.Job) { Job = k }
            : new Ai.TaskRequest(Movement.CharacterTask.GoTo, row, Ai.TaskSource.Job) { Job = k, Goal = new Vector2(to.X, to.Z) };
        return Ai.TaskStart.Start(world, slot, request) == Ai.StartResult.Started;
    }

    /// <summary>
    /// Whether the engine takes the move order of the character in <paramref name="slot"/> to <paramref name="point"/> for arrived: the move's
    /// own test (its row's <see cref="StateType.IsAtLocation"/>), which ends a player's move short of its point, while the move runs. Asked of
    /// a character not walking it holds wherever it stands, so only while its move order is the running task.
    /// </summary>
    static bool Arrives(World world, int slot, Vector3 point) =>
        world.Characters.Cold(slot) is { Running.Row: TaskType.MoveCusOrdered }
        && Ai.RowStates.Holds(world, slot, StateType.IsAtLocation, new Ai.RowTarget(CharacterId.None, null, point)) == true;

    /// <summary>
    /// Whether the character in <paramref name="slot"/> is where it works at <paramref name="v"/>: <see cref="Near"/>, or the engine took its
    /// move order to <paramref name="walked"/> for arrived (remembered in <paramref name="arrived"/> for that walk).
    /// </summary>
    public static bool Reached(World world, int slot, CharacterCold cold, Vehicle v, Vector3? walked, ref bool arrived)
    {
        if (walked is { } point && Arrives(world, slot, point)) arrived = true;
        return arrived || Near(v, world.Characters.Next[slot].Position, cold);
    }

    #endregion

    #region The worker

    /// <summary>
    /// Whether the character in <paramref name="slot"/> is not up to work (a job's reason): down, or not free to go.
    /// </summary>
    public static string? Unfit(World world, int slot, CharacterCold cold) =>
        !world.Characters.Next[slot].Alive || cold.Medical is { Incapacitated: true } ? "down"
        : !cold.CarriedBy.IsNone || !cold.Carrying.IsNone || cold.IsImprisoned || cold.InSomething != Locks.HeldState.None ? "carried, carrying or held"
        : null;

    /// <summary>
    /// Why the character can't set out for a job's work now (null: it can): its walk failed just now (<paramref name="pauses"/>), or it sits
    /// in a seat it may not leave.
    /// </summary>
    public static string? Kept(World world, VehicleSystem vehicles, CharacterId id, CharacterCold cold, JobPauses pauses) =>
        pauses.Holds(world, id) ? "its walk to a vehicle failed just now"
        : cold.Riding is { } seat && (vehicles.Find(seat.Vehicle) is not { } ridden || !VehicleExits.MayLeave(world, ridden, seat.Seat, ordered: false)) ? "it can't leave its seat now"
        : null;

    /// <summary>
    /// The character in <paramref name="slot"/> gets out of the seat it is in, if any, for a job's work.
    /// </summary>
    public static void GetUp(World world, VehicleSystem vehicles, int slot, CharacterCold cold, LeaveReason why)
    {
        if (cold.Riding is { } seat && vehicles.Find(seat.Vehicle) is { } ridden) VehicleRiders.Leave(world, ridden, seat.Seat, slot, why);
    }

    /// <summary>
    /// A tick of work as it looks: the clip, facing <paramref name="v"/>'s body (on a deck it stands as it is).
    /// </summary>
    public static void Pose(World world, int slot, CharacterCold cold, Vehicle v)
    {
        ref var hot = ref world.Characters.Next[slot];
        cold.ModClip = new ModClip(WorkClip, world.Tick);
        var face = new Vector2(v.Position.X - hot.Position.X, v.Position.Z - hot.Position.Z);
        if (cold.Deck is null && face.LengthSquared() > MinFaceSquared) hot.Yaw = MathF.Atan2(face.X, face.Y);
    }

    #endregion
}
