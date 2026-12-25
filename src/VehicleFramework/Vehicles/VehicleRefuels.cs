using System.Numerics;
using Meitou.Data.Gameplay.Ai;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Characters moving fuel by hand as fuel items (<see cref="VehicleFrameworkMod.Fuels"/>), always whole ones: pouring them into a vehicle's
/// tanks (its regular ones, then its transport ones) as far as their switches let them (<see cref="FuelTanks"/>; a
/// <see cref="RefuelVehicleOrder"/>), and drawing them, as the game's Fuel, out of the tanks that give fuel. A worker goes to the body's side (as
/// a repair does) and works there (the medic clip) with a bar over it, at the pace of the tank it stands at (<see cref="Pace"/>): an item goes in
/// or out once its time is done. It goes in only when the tanks have room for all of it, so tanks that lack less than <see cref="LeastMissing"/>
/// count as full, and an item bigger than their room is no fuel for them; drawing leaves the fraction of a litre in the tanks. A worker draws or
/// fetches until it carries what its target lacks or has no room for more, and comes back until the target is full or there is no more fuel.
/// <para>Takes-only tanks are filled from any fuel: in this order the fuel items the worker carries, the vehicle's own storage, another standing
/// vehicle's storage (fetched: the units it lacks) and last the nearest standing vehicle's giving tanks (a transport tank before regular ones as
/// near; the target's own too, so a vehicle's store feeds its other tanks), never from buildings or other containers (decided by the user).
/// Tanks with both switches on are filled only with spare fuel (<see cref="Work.Spare"/>): once no vehicle in range has takes-only room this
/// worker could fill, from fuel items or a gives-only tank, never from another both-on tank, so fuel never goes round.</para>
/// <para>A pool has one worker at a time (pouring into it, or fetching or drawing for it, or drawing from it), one per named built-in tank
/// where its chassis has several (<see cref="VehicleDefinition.BuiltInTanks"/>, <see cref="FuelTanks.Places"/>), unless it is shared
/// (<see cref="VehicleDefinition.FuelShared"/>, <see cref="VehicleDefinition.FuelCargoShared"/>; only there, on purpose): then any number at
/// once, each tick's items moved worker by worker in a fixed order, so a pool never goes under empty or over its limit. A character with the
/// framework's Refuelling job (<see cref="Type"/>, <see cref="RefuelJobOrder"/>) does the same by itself for the nearest standing vehicle in the
/// job's range with room it may work at and has fuel for. Not saved (the job itself is, in the character's list, by the engine). Serial phases.</para>
/// </summary>
internal sealed class VehicleRefuels(VehicleSystem vehicles) : Ai.IJobSource
{
    /// <summary>
    /// The framework's job type and its act-out's row (a task type number of its own, docs/modding.md "Mod jobs"), its name in the jobs
    /// list and on the HUD's Goal line (also the pouring bar's caption), and the site its jobs are given with (not a building: a load drops it,
    /// and the job needs none).
    /// </summary>
    public const TaskType Type = (TaskType)7303;
    public const string Name = "Refuelling";
    internal const string Site = "vehicle-refuel";
    /// <summary>
    /// The clip a worker plays while it pours or draws: the medic's, as a repairer's.
    /// </summary>
    const string WorkClip = "medic";
    /// <summary>
    /// Game seconds a worker takes to pour a litre into a tank or draw one from it: a regular one, and a shared one (decided by the user).
    /// </summary>
    public const float SecondsPerLitre = 1, SharedSecondsPerLitre = 0.5f;
    /// <summary>
    /// The litres a vehicle's tanks of a kind must lack to be refuelled, and hold to be drawn from: one unit of the game's Fuel.
    /// </summary>
    public const float LeastMissing = VehicleFrameworkMod.GameFuelLitres;
    /// <summary>
    /// How far the job looks for a vehicle to refuel and one to take fuel from (units, the game's job range), and how long a character
    /// whose walk failed waits (seconds).
    /// </summary>
    const float JobRange = 6500, RetrySeconds = 5;

    /// <summary>
    /// The pools and kinds of room a vehicle is refuelled in, in order: each pool's takes-only tanks, then each pool's both-on tanks.
    /// </summary>
    static readonly (FuelPool Pool, bool Spare)[] s_kinds = [(FuelPool.Tanks, false), (FuelPool.Cargo, false), (FuelPool.Tanks, true), (FuelPool.Cargo, true)];

    /// <summary>
    /// One worker's work: the vehicle and pool it fills and whether only with spare fuel (its both-on tanks), the vehicle it takes fuel from first
    /// and how (<see cref="From"/>: null its storage, else that pool drawn; <see cref="Source"/> none: what it carries or the target's storage),
    /// the seconds it has worked on its unit under way, whether it is the job's and the job's place in its list, and the point its move order goes to
    /// and whether the engine took that walk for arrived (<see cref="VehicleRepairs.Reached"/>).
    /// </summary>
    sealed class Job(CharacterId character, VehicleId target)
    {
        public CharacterId Character { get; } = character;
        public VehicleId Target { get; } = target;
        public FuelPool Pool;
        public bool Spare;
        public VehicleId Source;
        public FuelPool? From;
        public float Worked;
        public bool Listed;
        public int Index;
        public Vector3? Walked;
        public bool Arrived;
    }

    /// <summary>
    /// Where fuel for a target comes from: <see cref="VehicleId.None"/> (what the worker carries or the target's storage), a vehicle's storage
    /// (<see cref="From"/> null) or one of its pools drawn.
    /// </summary>
    readonly record struct Supply(VehicleId Vehicle, FuelPool? From)
    {
        public static Supply AtHand => new(VehicleId.None, null);
    }

    /// <summary>
    /// What a worker would do: fill <see cref="Pool"/> of <see cref="Target"/> (with <see cref="Spare"/>, its both-on tanks with spare fuel)
    /// from <see cref="Supply"/>.
    /// </summary>
    internal readonly record struct Work(Vehicle Target, FuelPool Pool, bool Spare, VehicleId Source, FuelPool? From);

    readonly List<Job> _jobs = [];
    /// <summary>
    /// The tick before which a character whose walk failed takes up no refuel by its job.
    /// </summary>
    readonly Dictionary<CharacterId, long> _retry = [];

    /// <summary>
    /// The workers (for the state hash).
    /// </summary>
    public int Count => _jobs.Count;

    static string Caption => Texts.Tr(Name);
    /// <summary>
    /// The drawing bar's caption.
    /// </summary>
    static string DrawCaption => Texts.Tr("Drawing fuel");

    /// <summary>
    /// What a player is told when there is no fuel for <paramref name="d"/>.
    /// </summary>
    internal static string NoFuelText(VehicleDefinition d) =>
        Texts.Tr("No fuel for {1}: none carried, in its storage or in a vehicle standing near.", d.Text(d.Name));

    /// <summary>
    /// What a player is told when a character has no room to carry the fuel it would fetch (the engine's own text).
    /// </summary>
    internal string NoRoomText => Loc.Tr("No room to carry {1}.", FuelItems.Make(vehicles.Factory).ShownName());

    /// <summary>
    /// What a player is told when the vehicle it ordered refuelled has a worker already.
    /// </summary>
    internal static string TakenText(VehicleDefinition d) => Texts.Tr("Somebody is refuelling {1} already.", d.Text(d.Name));

    /// <summary>
    /// What a player is told when <paramref name="d"/>'s tanks that lack fuel are switched not to take any.
    /// </summary>
    internal static string NoTakeText(VehicleDefinition d) => Texts.Tr("{1}'s tanks that lack fuel do not take fuel.", d.Text(d.Name));

    /// <summary>
    /// What a player is told when <paramref name="d"/>'s tanks that lack fuel take only spare fuel and another vehicle could still be refuelled.
    /// </summary>
    internal static string SpareText(VehicleDefinition d) =>
        Texts.Tr("{1}'s tanks that lack fuel take only spare fuel, and other vehicles still need it.", d.Text(d.Name));

    static bool Shared(VehicleDefinition d, FuelPool pool) => FuelTanks.Shared(d, pool);

    /// <summary>
    /// The seconds a litre takes at <paramref name="pool"/> of <paramref name="d"/>, poured into it or drawn from it.
    /// </summary>
    internal static float Pace(VehicleDefinition d, FuelPool pool) => Shared(d, pool) ? SharedSecondsPerLitre : SecondsPerLitre;

    /// <summary>
    /// The litres workers fill <paramref name="pool"/> of <paramref name="v"/> with: its takes-only tanks' room, with <paramref name="spare"/>
    /// its both-on tanks' instead (<see cref="FuelTanks.Room"/>); none under <see cref="LeastMissing"/> (they count as full) or in the regular
    /// tanks of a vehicle that needs no fuel.
    /// </summary>
    internal static float Room(Vehicle v, FuelPool pool, bool spare)
    {
        float room = pool == FuelPool.Tanks && !v.Definition.Fuelled ? 0 : FuelTanks.Room(v, pool, spare);
        return room >= LeastMissing ? room : 0;
    }

    /// <summary>
    /// Whether <paramref name="v"/> is refuelled now: it stands (<see cref="VehicleRepairs.Standing"/>: no wreck, going nowhere, not under
    /// water; its engine may run) and workers fill one of its pools (<see cref="Room"/>). The one rule for the menu and the order.
    /// </summary>
    internal static bool Refuelable(Vehicle v) => VehicleRepairs.Standing(v) && s_kinds.Any(k => Room(v, k.Pool, k.Spare) > 0);

    /// <summary>
    /// Whether a tank of <paramref name="v"/> lacks at least <see cref="LeastMissing"/>, whatever its switches.
    /// </summary>
    static bool Lacks(Vehicle v) => FuelTanks.Of(v)
        .Any(t => (v.Definition.Fuelled || t.Pool == FuelPool.Cargo) && t.Capacity - FuelTanks.Litres(v, t) >= LeastMissing);

    /// <summary>
    /// Whether <paramref name="job"/>'s worker goes on filling <paramref name="v"/>: it still stands and its pool has room for it.
    /// </summary>
    static bool Fills(Job job, Vehicle v) => VehicleRepairs.Standing(v) && Room(v, job.Pool, job.Spare) > 0;

    /// <summary>
    /// Whether somebody other than <paramref name="character"/> works at <paramref name="pool"/> of <paramref name="v"/> (fills it, fetches or
    /// draws for it, or draws from it) as many as it takes at once (<see cref="FuelTanks.Places"/>).
    /// </summary>
    bool Claimed(Vehicle v, FuelPool pool, CharacterId character) => !Shared(v.Definition, pool)
        && _jobs.Count(j => j.Character != character && (j.Target == v.Id && j.Pool == pool || j.Source == v.Id && j.From == pool))
            >= FuelTanks.Places(v.Definition, pool);

    /// <summary>
    /// The first fuel item in <paramref name="inventory"/> (its backpack's too) that goes whole into <paramref name="room"/> litres and that
    /// <paramref name="carrier"/>, when given, has room to carry; null: none.
    /// </summary>
    Items.ItemInstance? FuelIn(Items.Inventory inventory, float room, Items.Inventory? carrier = null) => inventory.Searched(false)
        .FirstOrDefault(i => vehicles.Fuels.TryGetValue(i.Record, out float litres) && litres <= room && carrier?.HasRoomFor(i) != false);

    /// <summary>
    /// What is left of <paramref name="room"/> litres once the fuel items of <paramref name="inventory"/> that fit are poured into them.
    /// </summary>
    float Left(Items.Inventory inventory, float room)
    {
        foreach (var item in inventory.Searched(false))
            if (vehicles.Fuels.TryGetValue(item.Record, out float litres)) room -= litres * MathF.Min(item.Quantity, MathF.Floor(room / litres));
        return room;
    }

    /// <summary>
    /// The fuel item the worker pours next into <paramref name="room"/> litres of <paramref name="target"/> and where it lies: what it carries
    /// before the vehicle's own storage; null: none.
    /// </summary>
    (Items.ItemInstance Item, Items.Inventory From)? Pourable(CharacterCold cold, Vehicle target, float room)
    {
        if (cold.Inventory is { } own && FuelIn(own, room) is { } carried) return (carried, own);
        foreach (var storage in target.Inventories)
            if (FuelIn(storage, room) is { } stored) return (stored, storage);

        return null;
    }

    /// <summary>
    /// Whether <paramref name="v"/> stands and its storage has a fuel item for <paramref name="room"/> litres that <paramref name="carrier"/> takes.
    /// </summary>
    bool HasFuel(Vehicle v, float room, Items.Inventory carrier) =>
        VehicleRepairs.Standing(v) && v.Inventories.Any(i => FuelIn(i, room, carrier) is not null);

    /// <summary>
    /// Whether <paramref name="cold"/>'s inventory takes a unit of the game's Fuel.
    /// </summary>
    bool Carries(CharacterCold cold) => cold.Inventory?.HasRoomFor(FuelItems.Make(vehicles.Factory)) == true;

    /// <summary>
    /// Whether <paramref name="character"/> may draw from <paramref name="pool"/> of <paramref name="v"/> now, for a target's takes-only room or
    /// with <paramref name="spare"/> a both-on tank's: it stands, its giving tanks hold at least <see cref="LeastMissing"/> (for spare room its
    /// gives-only ones, <see cref="FuelTanks.Drawable"/>) and nobody else works at it while it takes one worker at a time.
    /// </summary>
    bool MayDraw(Vehicle v, FuelPool pool, CharacterId character, bool spare) =>
        VehicleRepairs.Standing(v) && FuelTanks.Drawable(v, pool, spare) >= LeastMissing && !Claimed(v, pool, character);

    /// <summary>
    /// Where fuel for <paramref name="pool"/> of <paramref name="target"/> (with <paramref name="spare"/>, its both-on tanks) comes from for
    /// <paramref name="character"/> at <paramref name="at"/> (see the type): at hand, else the nearest of each kind within
    /// <see cref="JobRange"/> in its turn (none from a closed deck, none it has no room to carry; the target's own giving tanks among them: they are
    /// never the ones it fills); null: none to be had.
    /// </summary>
    Supply? Source(Vector3 at, CharacterCold cold, CharacterId character, Vehicle target, FuelPool pool, bool spare)
    {
        float room = Room(target, pool, spare);
        if (Pourable(cold, target, room) is not null) return Supply.AtHand;
        if (cold.Deck is not null || cold.Inventory is not { } own) return null;

        if (Nearest(at, v => v != target && HasFuel(v, room, own)) is { } store) return new Supply(store.Id, null);
        if (!Carries(cold)) return null;

        Supply? best = null;
        float nearest = JobRange * JobRange;
        foreach (var v in vehicles.All)
        {
            float d = Vector3.DistanceSquared(at, v.Position);
            foreach (var from in (FuelPool[])[FuelPool.Cargo, FuelPool.Tanks])
            {
                if (d >= nearest || !MayDraw(v, from, character, spare)) continue;

                (best, nearest) = (new Supply(v.Id, from), d);
            }
        }

        return best;
    }

    /// <summary>
    /// The nearest vehicle to <paramref name="at"/> within <see cref="JobRange"/> that <paramref name="takes"/>; null: none.
    /// </summary>
    Vehicle? Nearest(Vector3 at, Func<Vehicle, bool> takes)
    {
        Vehicle? best = null;
        float nearest = JobRange * JobRange;
        foreach (var v in vehicles.All)
        {
            float d = Vector3.DistanceSquared(at, v.Position);
            if (d >= nearest || !takes(v)) continue;

            (best, nearest) = (v, d);
        }

        return best;
    }

    /// <summary>
    /// What <paramref name="character"/> at <paramref name="at"/> would fill of <paramref name="v"/> in <paramref name="kind"/>, from where; null:
    /// it has too little room, somebody else works at it or there is no fuel for it.
    /// </summary>
    Work? Fill(Vector3 at, CharacterCold cold, CharacterId character, Vehicle v, (FuelPool Pool, bool Spare) kind) =>
        Room(v, kind.Pool, kind.Spare) == 0 || Claimed(v, kind.Pool, character)
            || Source(at, cold, character, v, kind.Pool, kind.Spare) is not { } source
            ? null
            : new Work(v, kind.Pool, kind.Spare, source.Vehicle, source.From);

    /// <summary>
    /// The nearest standing vehicle within <paramref name="range"/> (<paramref name="only"/>: that one alone, wherever it is) that
    /// <paramref name="character"/> would refuel, its takes-only room or with <paramref name="spare"/> its both-on room, its tanks before its fuel
    /// cargo; null: none.
    /// </summary>
    Work? Nearest(Vector3 at, CharacterCold cold, CharacterId character, bool spare, Vehicle? only = null)
    {
        Work? best = null;
        float nearest = JobRange * JobRange;
        foreach (var v in only is null ? vehicles.All : [only])
        {
            float d = only is null ? Vector3.DistanceSquared(at, v.Position) : 0;
            if (d >= nearest || !VehicleRepairs.Standing(v)) continue;

            foreach (var kind in s_kinds)
                if (kind.Spare == spare && Fill(at, cold, character, v, kind) is { } work)
                {
                    (best, nearest) = (work, d);
                    break;
                }
        }

        return best;
    }

    /// <summary>
    /// What <paramref name="character"/> at <paramref name="at"/> does for a Refuel order on <paramref name="v"/>: the first kind of room (see
    /// <see cref="s_kinds"/>) it may fill and has fuel for, its both-on room only while no vehicle in range has takes-only room it could fill;
    /// null with <paramref name="why"/> the player's reason (null: nothing lacking to tell of).
    /// </summary>
    Work? OrderWork(Vector3 at, CharacterCold cold, CharacterId character, Vehicle v, out string? why)
    {
        why = null;
        if (!VehicleRepairs.Standing(v)) return null;

        bool taken = false, dry = false, needed = false;
        bool? others = null;
        foreach (var kind in s_kinds)
        {
            if (Room(v, kind.Pool, kind.Spare) == 0) continue;
            if (Claimed(v, kind.Pool, character))
            {
                taken = true;
                continue;
            }
            if (kind.Spare && (others ??= Nearest(at, cold, character, spare: false) is not null))
            {
                needed = true;
                continue;
            }
            if (Fill(at, cold, character, v, kind) is { } work) return work;

            dry = true;
        }

        var d = v.Definition;
        why = taken ? TakenText(d) : dry ? Carries(cold) ? NoFuelText(d) : NoRoomText : needed ? SpareText(d) : Lacks(v) ? NoTakeText(d) : null;
        return null;
    }

    static VehicleId Goal(Job job) => job.Source.IsNone ? job.Target : job.Source;

    static void Assign(Job job, Work work) => (job.Pool, job.Spare, job.Source, job.From) = (work.Pool, work.Spare, work.Source, work.From);

    /// <summary>
    /// The player's Refuel: each of <paramref name="who"/> not seated sets out to refuel <paramref name="vehicle"/> as far as it may
    /// (<see cref="OrderWork"/>; a pool taken by another worker is left to it unless it is shared); the others keep what they do. With nobody
    /// set out, the player is told why.
    /// </summary>
    public void Order(World world, IReadOnlyList<CharacterId> who, VehicleId vehicle)
    {
        if (vehicles.Find(vehicle) is not { } v) return;

        foreach (var id in who) Forget(world, id);
        var table = world.Characters;
        string? why = null;
        bool started = false;
        foreach (var id in who)
        {
            if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { Riding: null } cold) continue;

            if (OrderWork(table.Next[slot].Position, cold, id, v, out string? reason) is not { } work)
            {
                why ??= reason;
                continue;
            }

            // One pair of hands: a refuelling replaces a repair under way.
            vehicles.Repairs.Forget(id);
            var job = new Job(id, v.Id);
            Assign(job, work);
            _jobs.Add(job);
            var goal = vehicles.Find(Goal(job))!;
            job.Walked = VehicleRepairs.Send(world, id, goal, table.Next[slot].Position, cold);
            started = true;
        }

        if (!started && why is not null) world.Post(why);
    }

    /// <summary>
    /// Drops <paramref name="character"/>'s work (another order replaces it): what it poured is in the tanks, what it drew in its items, a
    /// unit under way where it was.
    /// </summary>
    public void Forget(World world, CharacterId character)
    {
        if (_jobs.RemoveAll(j => j.Character == character) > 0 && world.Characters.TryResolveNext(character, out int slot)
            && world.Characters.Cold(slot) is { } cold)
            Unbar(cold);
    }

    /// <summary>
    /// Each worker's tick, in the list's fixed order: at the vehicle it takes fuel from it fetches or draws, at the one it fills it pours; on its
    /// way it waits; else, or when its pool has no room for it, its vehicle stands no more or is gone, its work ends (an order's goes on with
    /// what else the vehicle lacks).
    /// </summary>
    public void Step(World world)
    {
        var table = world.Characters;
        for (int k = _jobs.Count - 1; k >= 0; k--)
        {
            var job = _jobs[k];
            if (!table.TryResolveNext(job.Character, out int slot) || table.Cold(slot) is not { } cold)
            {
                _jobs.RemoveAt(k);
                continue;
            }

            if (cold.Riding is not null || !table.Next[slot].Alive || cold.Medical is { Incapacitated: true } || vehicles.Find(job.Target) is not { } target)
            {
                End(k, cold);
                continue;
            }

            if (!Fills(job, target))
            {
                if (!Next(world, k, job, slot, cold, target)) End(k, cold);
                continue;
            }

            var at = table.Next[slot].Position;
            // The vehicle it was to take fuel from went or has nothing for it now: what it carries, else from wherever there is fuel now, or not at all.
            if (!job.Source.IsNone && !Supplies(job, cold, target))
            {
                if (Source(at, cold, job.Character, target, job.Pool, job.Spare) is { } again) (job.Source, job.From) = (again.Vehicle, again.From);
                else
                {
                    End(k, cold);
                    continue;
                }

                Walk(world, k, job, slot, cold, vehicles.Find(Goal(job))!);
                continue;
            }

            bool near = VehicleRepairs.Reached(world, slot, cold, vehicles.Find(Goal(job))!, job.Walked, ref job.Arrived);
            if (job.Listed)
            {
                // The job's task (its walk, then its stand at the work): replaced by anything else, it ends.
                bool own = cold.Running is { Source: Ai.TaskSource.Job, Row: Type } && !cold.InCombat;
                if (own && near) Act(world, k, job, slot, cold, target);
                else if (!own || (Movement.CharacterTask)table.Next[slot].Task != Movement.CharacterTask.GoTo) Drop(world, k, cold, failed: own && !near);
                else Idle(job, cold);
            }
            else if (cold.InCombat) End(k, cold);
            else if (near) Act(world, k, job, slot, cold, target);
            else if (cold.Running is not { Row: TaskType.MoveCusOrdered }) End(k, cold);
            else Idle(job, cold);
        }
    }

    /// <summary>
    /// An order's worker done with one kind of room goes on with the next the vehicle lacks (<see cref="OrderWork"/>); false: nothing more (the
    /// job's worker picks again by the job).
    /// </summary>
    bool Next(World world, int k, Job job, int slot, CharacterCold cold, Vehicle target)
    {
        if (job.Listed || OrderWork(world.Characters.Next[slot].Position, cold, job.Character, target, out _) is not { } work) return false;

        Assign(job, work);
        Walk(world, k, job, slot, cold, vehicles.Find(Goal(job))!);
        return true;
    }

    /// <summary>
    /// Whether the vehicle <paramref name="job"/> takes fuel from still has some for <paramref name="target"/> that its worker can carry: fuel
    /// items in its storage, or fuel to draw in its giving tanks.
    /// </summary>
    bool Supplies(Job job, CharacterCold cold, Vehicle target) => vehicles.Find(job.Source) is { } from && cold.Inventory is { } own
        && (job.From is { } pool ? MayDraw(from, pool, job.Character, job.Spare) : HasFuel(from, Room(target, job.Pool, job.Spare), own));

    /// <summary>
    /// A tick at the vehicle it walked to: fuel items fetched from its storage (at once), drawn from its pool, or poured.
    /// </summary>
    void Act(World world, int k, Job job, int slot, CharacterCold cold, Vehicle target)
    {
        job.Worked += world.TickSeconds;
        if (job.Source.IsNone) Pour(world, k, job, slot, cold, target);
        else if (job.From is { } pool) Draw(world, k, job, slot, cold, vehicles.Find(job.Source)!, pool, target);
        else
        {
            Fetch(cold.Inventory!, vehicles.Find(job.Source)!, Room(target, job.Pool, job.Spare));
            Deliver(world, k, job, slot, cold, target);
        }
    }

    /// <summary>
    /// Sends the worker to <paramref name="to"/>'s side unless it is there: an order's by a move order, the job's as its task.
    /// </summary>
    void Walk(World world, int k, Job job, int slot, CharacterCold cold, Vehicle to)
    {
        (job.Walked, job.Arrived) = (null, false);
        var at = world.Characters.Next[slot].Position;
        if (VehicleRepairs.Near(to, at, cold)) return;

        Idle(job, cold);
        if (!job.Listed)
        {
            job.Walked = VehicleRepairs.Send(world, job.Character, to, at, cold);
            return;
        }

        var point = VehicleRepairs.WalkPoint(to, at);
        if (Ai.TaskStart.Start(world, slot, new Ai.TaskRequest(Movement.CharacterTask.GoTo, Type, Ai.TaskSource.Job) { Job = job.Index, Goal = new Vector2(point.X, point.Z) })
            != Ai.StartResult.Started)
            Drop(world, k, cold, failed: true);
    }

    /// <summary>
    /// Takes fuel items from <paramref name="from"/>'s storage into <paramref name="own"/>, a unit at a time, until those carried fill
    /// <paramref name="room"/> litres or it has no room for more.
    /// </summary>
    void Fetch(Items.Inventory own, Vehicle from, float room)
    {
        float left = Left(own, room);
        foreach (var storage in from.Inventories)
            while (FuelIn(storage, left, own) is { } item && own.Add(item.WithQuantity(1)))
            {
                left -= vehicles.Fuels[item.Record];
                storage.RemoveOne(item);
            }
    }

    /// <summary>
    /// Whether a unit that takes <paramref name="seconds"/> is done: the time worked covers it, and what is left over goes toward the next, so the
    /// pace holds at any tick length.
    /// </summary>
    static bool Done(Job job, float seconds)
    {
        if (job.Worked < seconds) return false;

        job.Worked -= seconds;
        return true;
    }

    /// <summary>
    /// One tick's drawing from the giving tanks of <paramref name="pool"/> of <paramref name="from"/> for <paramref name="job"/>'s room in
    /// <paramref name="target"/>: units of the game's Fuel, as long as the tanks hold a whole one, the target lacks more than the worker carries
    /// and its inventory takes another; then it pours them.
    /// </summary>
    void Draw(World world, int k, Job job, int slot, CharacterCold cold, Vehicle from, FuelPool pool, Vehicle target)
    {
        const float unit = VehicleFrameworkMod.GameFuelLitres;
        var own = cold.Inventory!;
        float room = Room(target, job.Pool, job.Spare), pace = Pace(from.Definition, pool);
        while (FuelTanks.Drawable(from, pool, job.Spare) >= unit && Left(own, room) >= unit && Carries(cold))
        {
            if (!Done(job, unit * pace))
            {
                Show(world, job, slot, cold, from, target, DrawCaption, room - Left(own, room) + job.Worked / pace);
                return;
            }
            if (!own.Add(FuelItems.Make(vehicles.Factory))) break;

            FuelTanks.Draw(from, pool, job.Spare, unit, world.Tick);
        }

        Deliver(world, k, job, slot, cold, target);
    }

    /// <summary>
    /// The worker takes what it carries to <paramref name="target"/>; with nothing for it, its work ends: it would only walk back and forth.
    /// </summary>
    void Deliver(World world, int k, Job job, int slot, CharacterCold cold, Vehicle target)
    {
        if (FuelIn(cold.Inventory!, Room(target, job.Pool, job.Spare)) is null)
        {
            Drop(world, k, cold, failed: job.Listed);
            return;
        }

        bool there = job.Source == target.Id;
        (job.Source, job.From) = (VehicleId.None, null);
        if (!there) Walk(world, k, job, slot, cold, target);
    }

    /// <summary>
    /// One tick's pouring into the tanks the job fills (<see cref="FuelTanks.Pour"/>). With them full or nothing left to pour, the worker takes
    /// fuel from wherever there is more, or goes on with what else the vehicle lacks, or is done.
    /// </summary>
    void Pour(World world, int k, Job job, int slot, CharacterCold cold, Vehicle target)
    {
        float pace = Pace(target.Definition, job.Pool);
        while (Pourable(cold, target, Room(target, job.Pool, job.Spare)) is var (item, from))
        {
            float litres = vehicles.Fuels[item.Record];
            if (!Done(job, litres * pace))
            {
                Show(world, job, slot, cold, target, target, Caption, job.Worked / pace);
                return;
            }

            from.RemoveOne(item);
            FuelTanks.Pour(target, job.Pool, job.Spare, litres, world.Tick);
        }

        if (Fills(job, target) && Source(world.Characters.Next[slot].Position, cold, job.Character, target, job.Pool, job.Spare) is { } next)
        {
            (job.Source, job.From) = (next.Vehicle, next.From);
            if (next.Vehicle != target.Id) Walk(world, k, job, slot, cold, vehicles.Find(next.Vehicle)!);
        }
        else if (!Next(world, k, job, slot, cold, target)) End(k, cold);
    }

    /// <summary>
    /// The worker shown at its work at <paramref name="at"/>: the clip, facing the body, and the bar with how full the tanks it fills are with the
    /// <paramref name="coming"/> litres (what it carries for them while it draws, and its unit under way by its time, so the bar runs evenly).
    /// </summary>
    static void Show(World world, Job job, int slot, CharacterCold cold, Vehicle at, Vehicle target, string caption, float coming)
    {
        Face(world, slot, cold, at);
        var tanks = FuelTanks.Filled(target, job.Pool, job.Spare).ToList();
        float capacity = tanks.Sum(t => t.Capacity);
        cold.ModTaskBar = new TaskBar(caption, capacity > 0 ? Math.Clamp((tanks.Sum(t => FuelTanks.Litres(target, t)) + coming) / capacity, 0, 1) : 1);
    }

    /// <summary>
    /// The work clip, facing <paramref name="v"/>'s body.
    /// </summary>
    static void Face(World world, int slot, CharacterCold cold, Vehicle v)
    {
        ref var hot = ref world.Characters.Next[slot];
        cold.ModClip = new ModClip(WorkClip, world.Tick);
        var face = new Vector2(v.Position.X - hot.Position.X, v.Position.Z - hot.Position.Z);
        if (cold.Deck is null && face.LengthSquared() > 1e-4f) hot.Yaw = MathF.Atan2(face.X, face.Y);
    }

    /// <summary>
    /// Not working this tick: the bar goes, and a unit under way starts again.
    /// </summary>
    static void Idle(Job job, CharacterCold cold)
    {
        job.Worked = 0;
        Unbar(cold);
    }

    static void Unbar(CharacterCold cold)
    {
        if (cold.ModTaskBar is { } bar && (bar.Text == Caption || bar.Text == DrawCaption)) cold.ModTaskBar = null;
    }

    void End(int k, CharacterCold cold)
    {
        Unbar(cold);
        _jobs.RemoveAt(k);
    }

    /// <summary>
    /// Ends work <paramref name="k"/>; one of the job whose walk <paramref name="failed"/> waits before the next.
    /// </summary>
    void Drop(World world, int k, CharacterCold cold, bool failed)
    {
        if (failed) _retry[_jobs[k].Character] = world.Tick + (long)(RetrySeconds / world.TickSeconds);
        End(k, cold);
    }

    /// <summary>
    /// What the Refuelling job of the character in <paramref name="slot"/> does next: the nearest standing vehicle within <see cref="JobRange"/>
    /// with takes-only room it may work at (<see cref="Claimed"/>) and has fuel for (<see cref="Source"/>); with none, the nearest with both-on
    /// room the same way, which is filled only with spare fuel. On a closed deck, only that deck's vehicle. Null: nothing.
    /// </summary>
    internal Work? Pick(World world, int slot, CharacterCold cold)
    {
        var at = world.Characters.Next[slot].Position;
        var id = world.Characters.IdOf(slot);
        var only = cold.Deck is { } place ? vehicles.Find(place.Vehicle) : null;
        if (cold.Deck is not null && only is null) return null;

        return Nearest(at, cold, id, spare: false, only) ?? Nearest(at, cold, id, spare: true, only);
    }

    /// <summary>
    /// Whether the Refuelling job <paramref name="k"/> of the character in <paramref name="slot"/> can run: on its feet (or in a seat it may
    /// leave), not waiting after a failed walk, and something picked (<see cref="Pick"/>); it runs while the character's task is that job's.
    /// </summary>
    public Ai.DecisionCheck CanRun(World world, int slot, int k)
    {
        var table = world.Characters;
        var cold = table.Cold(slot)!;
        if (cold.Jobs[k].Type != Type) return Ai.DecisionCheck.No("not the Refuelling job");
        if (!table.Next[slot].Alive || cold.Medical is { Incapacitated: true }) return Ai.DecisionCheck.No("down");
        if (!cold.CarriedBy.IsNone || !cold.Carrying.IsNone || cold.IsImprisoned || cold.InSomething != Locks.HeldState.None)
            return Ai.DecisionCheck.No("carried, carrying or held");

        var id = table.IdOf(slot);
        if (_jobs.Exists(j => j.Character == id && j.Listed) && cold.Running is { Source: Ai.TaskSource.Job, Row: Type } run && run.Job == k)
            return Ai.DecisionCheck.Runs;
        if (_retry.TryGetValue(id, out long until) && world.Tick < until) return Ai.DecisionCheck.No("its walk to a vehicle failed just now");
        if (cold.Riding is { } seat && (vehicles.Find(seat.Vehicle) is not { } ridden || !VehicleExits.MayLeave(world, ridden, seat.Seat, ordered: false)))
            return Ai.DecisionCheck.No("it can't leave its seat now");

        return Pick(world, slot, cold) is null ? Ai.DecisionCheck.No("no vehicle to refuel") : Ai.DecisionCheck.Run;
    }

    /// <summary>
    /// Starts the Refuelling job <paramref name="k"/> of the character in <paramref name="slot"/>, after <see cref="CanRun"/>: out of its seat,
    /// it walks as the job's task to where its work begins, or stands to its work there.
    /// </summary>
    public void Start(World world, int slot, int k)
    {
        var table = world.Characters;
        var cold = table.Cold(slot)!;
        var id = table.IdOf(slot);
        if (_jobs.Exists(j => j.Character == id && j.Listed) && cold.Running is { Source: Ai.TaskSource.Job, Row: Type }) return;
        if (Pick(world, slot, cold) is not { } pick) return;

        Forget(world, id);
        vehicles.Repairs.Forget(id);
        if (cold.Riding is { } seat && vehicles.Find(seat.Vehicle) is { } ridden) VehicleRiders.Leave(world, ridden, seat.Seat, slot, LeaveReason.Refuel);

        var job = new Job(id, pick.Target.Id) { Listed = true, Index = k };
        Assign(job, pick);
        var goal = vehicles.Find(Goal(job))!;
        var at = table.Next[slot].Position;
        var to = VehicleRepairs.WalkPoint(goal, at);
        var request = VehicleRepairs.Near(goal, at, cold)
            ? new Ai.TaskRequest(Movement.CharacterTask.Idle, Type, Ai.TaskSource.Job) { Job = k }
            : new Ai.TaskRequest(Movement.CharacterTask.GoTo, Type, Ai.TaskSource.Job) { Job = k, Goal = new Vector2(to.X, to.Z) };
        if (Ai.TaskStart.Start(world, slot, request) == Ai.StartResult.Started) _jobs.Add(job);
        else _retry[id] = world.Tick + (long)(RetrySeconds / world.TickSeconds);
    }
}
