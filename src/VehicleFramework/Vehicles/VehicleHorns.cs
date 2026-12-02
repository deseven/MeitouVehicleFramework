using System.Numerics;
using Meitou.Data.Gameplay.Ai;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Who steps out of a driving vehicle's way, and its horn (README.md "Hitting characters", Dodging; engine choice). A vehicle that hits
/// characters and drives sweeps a lane ahead of its body; a character in it that yields (<see cref="Yields"/>) is noticed, the driver sounds
/// the horn (<see cref="Vehicle.HornTick"/>, <see cref="HornSeconds"/> long), and <see cref="ReactSeconds"/> after hearing it the character
/// steps out sideways, to the body's side it is on, until it stands <see cref="ClearMargin"/> past the lane's edge; then it stands still for
/// <see cref="PauseSeconds"/> (a horn heard again, it steps at once). The engine moves it: each tick a small lane of its own round each
/// stepping character is published (docs/modding.md "Carriers", <c>SetLanes</c>), so nobody else is moved; the pause is a mod hold
/// (<see cref="CharacterCold.ModHold"/>) of a carrier of its own. The rest stand and are hit, and nobody fighting or at a work post is
/// moved (<see cref="Busy"/>).
/// </summary>
internal sealed class VehicleHorns(Population.PopulationData? data)
{
    /// <summary>
    /// Seconds of a vehicle's speed its lane reaches ahead of its body, before the reaction's.
    /// </summary>
    const float LookSeconds = 2;
    /// <summary>
    /// The least ground speed (units per second) at which a vehicle is dodged.
    /// </summary>
    const float MinSpeed = 5;
    /// <summary>
    /// How far past the body's sides, beyond the character's radius, the lane is wide; how much wider for a character noticed already (it
    /// does not waver at the lane's edge); how far above or below the body it reaches (units).
    /// </summary>
    const float SideMargin = 6, KeepMargin = 3, HeightReach = 20;
    /// <summary>
    /// How far past the lane's edge a character that steps out goes before it stops (units).
    /// </summary>
    const float ClearMargin = 15;
    /// <summary>
    /// The seconds a character that stepped out stands still before it goes on.
    /// </summary>
    const float PauseSeconds = 0.5f;
    /// <summary>
    /// The least speed (units per second) at which a character is on its way; slower, at a work post it is at work.
    /// </summary>
    const float StillSpeed = 1;
    /// <summary>
    /// The seconds between a character hearing the horn and stepping out, the horn's length, and the least silence between two horns.
    /// </summary>
    internal const float ReactSeconds = 0.3f, HornSeconds = 1, GapSeconds = 0.25f;
    /// <summary>
    /// The seconds a character out of the lane is remembered: back in it within them (its path leads it there), it steps out at once and
    /// is not honked at again.
    /// </summary>
    const float RememberSeconds = 2;
    /// <summary>
    /// How far from where it was noticed a character still stands in its own lane (units).
    /// </summary>
    const float Slack = 1;

    /// <summary>
    /// A character noticed in a vehicle's lane: the tick it heard the horn (<see cref="long.MaxValue"/>: not yet) and the last tick it was in
    /// the lane.
    /// </summary>
    sealed class Notice
    {
        /// <summary>
        /// The tick it heard the horn.
        /// </summary>
        public long Heard = long.MaxValue;
        /// <summary>
        /// The last tick it was in the lane.
        /// </summary>
        public long Seen;
        /// <summary>
        /// Whether it is stepping out.
        /// </summary>
        public bool Stepping;
    }

    /// <summary>
    /// The carrier the pauses' holds name (not a vehicle: the framework's owner would make the character a rider).
    /// </summary>
    static readonly CarrierId PauseCarrier = CarrierId.Of(VehicleFrameworkMod.Id + ".pause", 0);

    /// <summary>
    /// The characters noticed, by vehicle.
    /// </summary>
    readonly Dictionary<(int Vehicle, CharacterId Character), Notice> _notices = [];
    /// <summary>
    /// The notices to forget this tick, reused.
    /// </summary>
    readonly List<(int Vehicle, CharacterId Character)> _stale = [];
    /// <summary>
    /// The characters that stepped out last tick and this one, reused.
    /// </summary>
    HashSet<CharacterId> _stepped = [], _stepping = [];
    /// <summary>
    /// The characters standing still after stepping out: their hold and the tick it ends.
    /// </summary>
    readonly Dictionary<CharacterId, (CharacterHold Hold, long Until)> _pauses = [];
    /// <summary>
    /// The pauses to end this tick, reused.
    /// </summary>
    readonly List<CharacterId> _ended = [];
    /// <summary>
    /// The squads' memory of this step (their temporary enemies; null without the combat system).
    /// </summary>
    Meitou.Simulation.Dialogue.SquadMemory? _memory;

    /// <summary>
    /// The number of characters noticed (for the state hash).
    /// </summary>
    public int Count => _notices.Count + _pauses.Count;

    /// <summary>
    /// One tick: the characters in the lanes of the vehicles that hit characters and drive at <see cref="MinSpeed"/> or more, not held, are
    /// noticed and honked at, and a lane for each that steps out now is added to <paramref name="lanes"/>.
    /// </summary>
    public void Step(World world, IReadOnlyList<Vehicle> vehicles, List<CarrierLane> lanes)
    {
        _memory = world.SystemOf<Combat.CombatSystem>()?.Memory;
        (_stepped, _stepping) = (_stepping, _stepped);
        _stepping.Clear();
        foreach (var v in vehicles)
        {
            if (v.Definition.Impacts is null || v.Held || v.GroundSpeed < MinSpeed) continue;

            Sweep(world, v, lanes);
        }

        Pause(world);
        if (_notices.Count > 0) Forget(world.Tick - Ticks(world, RememberSeconds));
    }

    /// <summary>
    /// One vehicle's lane: from its back to <see cref="LookSeconds"/> and the reaction's of its ground speed ahead of its front (behind it
    /// while it backs), in slot order.
    /// </summary>
    void Sweep(World world, Vehicle v, List<CarrierLane> lanes)
    {
        var table = world.Characters;
        var half = v.Definition.Size / 2;
        var back = Quaternion.Conjugate(v.Rotation);
        float way = v.Speed >= 0 ? 1 : -1;
        float reach = v.GroundSpeed * (LookSeconds + ReactSeconds);
        float far = v.Definition.Radius + reach + 2 * HeightReach;
        int driver = table.TryResolveNext(v.Driver, out int seated) ? seated : -1;
        long react = Ticks(world, ReactSeconds);
        for (int s = 0; s < table.HighWater; s++)
        {
            ref var hot = ref table.Next[s];
            var offset = hot.Position - v.Position;
            if (!hot.Alive || hot.Dormant || offset.X * offset.X + offset.Z * offset.Z > far * far || !OnItsFeet(table.Cold(s))) continue;

            var cold = table.Cold(s)!;
            var key = (v.Id.Value, table.IdOf(s));
            _notices.TryGetValue(key, out var notice);
            float radius = Combat.CombatSteering.Radius(cold);
            var local = Vector3.Transform(offset, back);
            float ahead = local.Z * way - half.Z;
            float margin = notice is null ? 0 : notice.Stepping ? ClearMargin : KeepMargin;
            bool inside = MathF.Abs(local.Y) <= half.Y + HeightReach && ahead >= -radius && ahead <= reach + radius
                && MathF.Abs(local.X) <= half.X + radius + SideMargin + margin;
            if (notice is not null) notice.Stepping = false;
            if (!inside || Busy(world, hot, cold) || !Yields(world, s, cold, driver)) continue;

            if (notice is null) _notices[key] = notice = new Notice();
            notice.Seen = world.Tick;
            if (notice.Heard == long.MaxValue) notice.Heard = Hear(world, v, driver >= 0 && v.Definition.Horn is not null);
            if (notice.Heard == long.MaxValue || world.Tick - notice.Heard < react) continue;

            notice.Stepping = true;
            _stepping.Add(key.Item2);
            var side = Vector3.Transform(new Vector3(local.X < 0 ? -1 : 1, 0, 0), v.Rotation);
            var away = new Vector2(side.X, side.Z);
            if (away.LengthSquared() > 1e-6f) lanes.Add(Own(hot.Position, radius, Vector2.Normalize(away)));
        }
    }

    /// <summary>
    /// Whether the character could step: on its feet and free (not down, carried, seated, on a deck, held, caged or in a bed).
    /// </summary>
    static bool OnItsFeet(CharacterCold? cold) =>
        cold is { Riding: null, Aboard: null, Medical.Incapacitated: false, InSomething: Locks.HeldState.None } && cold.CarriedBy.IsNone
        && (cold.ModHold is null || cold.ModHold.By == PauseCarrier);

    /// <summary>
    /// Whether the character is left where it is: fighting, or standing at its work (at a machine, a building site, a patient, or at the post
    /// its package stands it at: a shop's counter, a guard's or a general node, a throne, a bench).
    /// </summary>
    static bool Busy(World world, in CharacterHot hot, CharacterCold cold)
    {
        if (cold.InCombat || cold.CombatRunning) return true;
        if (new Vector2(hot.Velocity.X, hot.Velocity.Z).LengthSquared() >= StillSpeed * StillSpeed) return false;

        var task = (Movement.CharacterTask)hot.Task;
        if (task is Movement.CharacterTask.Operate or Movement.CharacterTask.Build or Movement.CharacterTask.Dismantle
            or Movement.CharacterTask.DeliverMaterials or Movement.CharacterTask.Prospect or Movement.CharacterTask.Treat)
        {
            return true;
        }

        return cold.Running?.Row is TaskType.StandAtShopkeeperNode or TaskType.StandAtGuardNodeHomebuilding or TaskType.StandAtGeneralNode
            or TaskType.StandAtDefensiveNode or TaskType.StandAtBuildingGuardNode or TaskType.StandAtBuildingDefensiveNode or TaskType.StandAtNode
            or TaskType.StandAtGuardNodeHometownOutside or TaskType.StandAtGuardNodeHomebuildingIndoorsOnly or TaskType.SitOnThrone
            or TaskType.SitAround;
    }

    /// <summary>
    /// The pauses: one that stepped out last tick and no longer does stands still for <see cref="PauseSeconds"/> (held where it is); one
    /// stepping again, fighting, gone, held by something else or past its time goes on.
    /// </summary>
    void Pause(World world)
    {
        var table = world.Characters;
        foreach (var id in _stepped)
        {
            if (_stepping.Contains(id) || !table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { } cold) continue;
            if (cold.ModHold is not null && cold.ModHold.By != PauseCarrier) continue;

            var hold = cold.ModHold ?? new CharacterHold(PauseCarrier);
            cold.ModHold = hold;
            _pauses[id] = (hold, world.Tick + Ticks(world, PauseSeconds));
        }

        _ended.Clear();
        foreach (var (id, pause) in _pauses)
        {
            var cold = table.TryResolveNext(id, out int slot) ? table.Cold(slot) : null;
            bool held = cold?.ModHold == pause.Hold;
            if (held && world.Tick < pause.Until && !_stepping.Contains(id) && !cold!.InCombat && !cold.CombatRunning) continue;

            if (held) cold!.ModHold = null;
            _ended.Add(id);
        }

        foreach (var id in _ended) _pauses.Remove(id);
    }

    /// <summary>
    /// The tick a character noticed now hears the horn: this one while the horn sounds; else the driver sounds it now, unless the last one
    /// ended less than <see cref="GapSeconds"/> ago (not yet: <see cref="long.MaxValue"/>). A vehicle without a driver or a horn
    /// (<see cref="VehicleDefinition.Horn"/> null) is seen coming.
    /// </summary>
    static long Hear(World world, Vehicle v, bool driven)
    {
        if (!driven) return world.Tick;

        long since = v.HornTick < 0 ? long.MaxValue : world.Tick - v.HornTick;
        if (since < Ticks(world, HornSeconds)) return world.Tick;
        if (since < Ticks(world, HornSeconds + GapSeconds)) return long.MaxValue;

        v.HornTick = world.Tick;
        return world.Tick;
    }

    /// <summary>
    /// Whether the character in <paramref name="slot"/> makes way for the vehicle <paramref name="driver"/> drives (-1: nobody). One of the
    /// driver's faction does. Else one whose squad attacks neutrals on sight does not (the wild predators: their factions are neutral to
    /// everyone and they attack through their package's goal 21, ../MeitouClient/docs/game/animals.md), nor one that takes the driver for an
    /// enemy or that the driver takes for one (the game's enemy test: the squads' temporary enemies, else the factions' relations). The rest
    /// do: the neutral and friendly people and the peaceful animals.
    /// </summary>
    bool Yields(World world, int slot, CharacterCold cold, int driver)
    {
        var driving = driver >= 0 ? world.Characters.Cold(driver) : null;
        if (driving is not null && driving.Faction == cold.Faction) return true;
        if (AttacksNeutrals(world, cold)) return false;
        if (driving is null) return true;

        return !Enemy(world, slot, cold, driver, driving) && !Enemy(world, driver, driving, slot, cold);
    }

    /// <summary>
    /// Whether <paramref name="a"/> regards <paramref name="b"/> as an enemy (<see cref="Bodies.CharacterFacts.RegardsEnemy(World,
    /// Meitou.Simulation.Dialogue.SquadMemory?, Meitou.Data.Gameplay.FactionRelations?, int, CharacterCold, int, CharacterCold)"/>); in a
    /// world without relations only by the squads' memory.
    /// </summary>
    bool Enemy(World world, int a, CharacterCold ac, int b, CharacterCold bc) =>
        data?.Relations is { } relations
            ? Bodies.CharacterFacts.RegardsEnemy(world, _memory, relations, a, ac, b, bc)
            : Bodies.CharacterFacts.SquadMemoryEnemy(world, _memory, a, ac, b, bc) == true;

    /// <summary>
    /// Whether the character's squad's running package has the goal that attacks enemies and neutrals on sight, for any of its roles (a
    /// pack's leader has it, the pack follows).
    /// </summary>
    static bool AttacksNeutrals(World world, CharacterCold cold)
    {
        if (cold.SquadId < 0 || world.Squads.Find(cold.SquadId)?.Ai is not { } board) return false;

        foreach (var goals in board.Roles)
        {
            foreach (var goal in goals)
                if (goal.Task.Type == TaskType.AttackEnemiesAndNeutrals) return true;
        }

        return false;
    }

    /// <summary>
    /// A lane holding only the character of <paramref name="radius"/> at <paramref name="at"/>, within <see cref="Slack"/>, whose way out is
    /// <paramref name="away"/> (unit, X and Z): a point lane turned so that its right is that way, the character just right of its middle
    /// line (the engine's <c>CarrierLane.Ahead</c> adds the character's radius to the width and to both ends, taken out here).
    /// </summary>
    static CarrierLane Own(Vector3 at, float radius, Vector2 away)
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(-away.Y, away.X));
        var local = new Vector3(Slack, 0, Slack - radius);
        return new CarrierLane(at - Vector3.Transform(local, turn), turn, Vector3.Zero, 1, 2 * Slack - 2 * radius)
        {
            SideMargin = 2 * Slack - radius,
            HeightReach = Slack,
        };
    }

    /// <summary>
    /// Forgets the characters last in a lane before tick <paramref name="before"/>.
    /// </summary>
    void Forget(long before)
    {
        _stale.Clear();
        foreach (var (key, notice) in _notices)
            if (notice.Seen < before) _stale.Add(key);

        foreach (var key in _stale) _notices.Remove(key);
    }

    /// <summary>
    /// <paramref name="seconds"/> in ticks, rounded up.
    /// </summary>
    static long Ticks(World world, float seconds) => (long)MathF.Ceiling(seconds / world.TickSeconds - 1e-3f);
}
