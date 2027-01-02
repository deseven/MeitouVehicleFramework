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
/// <para>Water and carbon are moved in the same way, as a work of their own (<see cref="Refill.Boilers"/>: a <see cref="RefillVehicleOrder"/>, or the
/// job a <see cref="RefillJobOrder"/> gives): what is said here of fuel and its tanks goes for them, each with its own items and pace
/// (<see cref="Goods"/>), what a vehicle lacks most of first. Neither work touches the other's stores, and a vehicle that draws its own water
/// (<see cref="VehicleWater"/>) is brought none. One pair of hands: work begun drops the worker's other one, and its repair.</para>
/// </summary>
internal sealed class VehicleRefuels : Ai.IJobSource
{
    /// <summary>
    /// The Refuelling job's type, name (also the pouring bar's caption) and site (<see cref="Refill"/>).
    /// </summary>
    public const TaskType Type = (TaskType)7303;
    public const string Name = "Refuelling";
    internal const string Site = "vehicle-refuel";
    /// <summary>
    /// Game seconds a worker takes to pour a litre of fuel into a tank or draw one from it: a regular one, and a shared one (decided by the user),
    /// which takes the other goods faster by the same share.
    /// </summary>
    public const float SecondsPerLitre = 1, SharedSecondsPerLitre = 0.5f;
    /// <summary>
    /// The litres a vehicle's tanks of a kind must lack to be refuelled, and hold to be drawn from: one unit of the game's Fuel.
    /// </summary>
    public const float LeastMissing = VehicleFrameworkMod.GameFuelLitres;
    /// <summary>
    /// One worker's work: the vehicle and pool it fills and whether only with spare fuel (its both-on tanks), the vehicle it takes fuel from first
    /// and how (<see cref="From"/>: null its storage, else that pool drawn; <see cref="Source"/> none: what it carries or the target's storage),
    /// the seconds it has worked on its unit under way, whether it is the job's and the job's place in its list, and the point its move order goes to
    /// and whether the engine took that walk for arrived (<see cref="VehicleWorkers.Reached"/>).
    /// </summary>
    internal sealed class Job(CharacterId character, VehicleId target)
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

        /// <summary>
        /// The vehicle it goes to now: the one it takes fuel from first, then the one it fills.
        /// </summary>
        public VehicleId Goal => Source.IsNone ? Target : Source;

        public void Take(Work work) => (Pool, Spare, Source, From) = (work.Pool, work.Spare, work.Source, work.From);

        public void TakeFrom(FillSearch.Origin origin) => (Source, From) = (origin.Vehicle, origin.From);
    }

    /// <summary>
    /// What a worker would do: fill <see cref="Pool"/> of <see cref="Target"/> (with <see cref="Spare"/>, its both-on tanks with spare fuel)
    /// from <see cref="Source"/> (<see cref="FillSearch.Origin"/>).
    /// </summary>
    internal readonly record struct Work(Vehicle Target, FuelPool Pool, bool Spare, VehicleId Source, FuelPool? From);

    readonly VehicleSystem _vehicles;
    readonly Refill _refill;
    readonly List<Job> _jobs = [];
    readonly FillSearch _search;
    /// <summary>
    /// Those whose walk to a vehicle failed just now: they take up no refuel by their job.
    /// </summary>
    readonly JobPauses _pauses = new();

    public VehicleRefuels(VehicleSystem vehicles, Refill refill)
    {
        (_vehicles, _refill) = (vehicles, refill);
        _search = new FillSearch(vehicles, refill, _jobs);
    }

    /// <summary>
    /// The workers (for the state hash).
    /// </summary>
    public int Count => _jobs.Count;

    /// <summary>
    /// What a player is told when there is no fuel for <paramref name="d"/>.
    /// </summary>
    internal static string NoFuelText(VehicleDefinition d) =>
        Texts.Tr("No fuel for {1}: none carried, in its storage or in a vehicle standing near.", d.Text(d.Name));

    /// <summary>
    /// What a player is told when a character has no room to carry the fuel it would fetch (the engine's own text).
    /// </summary>
    internal string NoRoomText => _search.NoRoom(Supply.Fuel);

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

    /// <summary>
    /// The seconds a litre (a kilogram) takes at <paramref name="pool"/> of <paramref name="d"/>, poured into it or drawn from it.
    /// </summary>
    internal static float Pace(VehicleDefinition d, FuelPool pool) =>
        Goods.Of(pool).Seconds * (FuelTanks.Shared(d, pool) ? SharedSecondsPerLitre / SecondsPerLitre : 1);

    /// <summary>
    /// Whether <paramref name="v"/> is refuelled now: it stands (<see cref="VehicleWorkers.Standing"/>: no wreck, going nowhere, not under
    /// water; its engine may run) and workers fill one of its pools (<see cref="FillSearch.Room"/>). The one rule for the menu and the order.
    /// </summary>
    internal static bool Refuelable(Vehicle v) => Fillable(v, Refill.Fuel);

    /// <summary>
    /// <see cref="Refuelable"/> for water and carbon.
    /// </summary>
    internal static bool Refillable(Vehicle v) => Fillable(v, Refill.Boilers);

    static bool Fillable(Vehicle v, Refill refill) =>
        VehicleWorkers.Standing(v) && refill.Pools.Any(pool => FillSearch.Room(v, pool, false) > 0 || FillSearch.Room(v, pool, true) > 0);

    /// <summary>
    /// Whether <paramref name="job"/>'s worker goes on filling <paramref name="v"/>: it still stands and its pool has room for it.
    /// </summary>
    static bool Fills(Job job, Vehicle v) => VehicleWorkers.Standing(v) && FillSearch.Room(v, job.Pool, job.Spare) > 0;

    /// <summary>
    /// The player's Refuel: each of <paramref name="who"/> not seated sets out to refuel <paramref name="vehicle"/> as far as it may
    /// (<see cref="FillSearch.OrderWork"/>; a pool taken by another worker is left to it unless it is shared); the others keep what they do. With nobody
    /// set out, the player is told why.
    /// </summary>
    public void Order(World world, IReadOnlyList<CharacterId> who, VehicleId vehicle)
    {
        if (_vehicles.Find(vehicle) is not { } v) return;

        foreach (var id in who) Forget(world, id);
        var table = world.Characters;
        string? why = null;
        bool started = false;
        foreach (var id in who)
        {
            if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { Riding: null } cold) continue;

            if (_search.OrderWork(table.Next[slot].Position, cold, id, v, out string? reason) is not { } work)
            {
                why ??= reason;
                continue;
            }

            FreeHands(world, id);
            var job = new Job(id, v.Id);
            job.Take(work);
            _jobs.Add(job);
            var goal = _vehicles.Find(job.Goal)!;
            job.Walked = VehicleWorkers.Send(world, id, goal, table.Next[slot].Position, cold);
            started = true;
        }

        if (!started && why is not null) world.Post(why);
    }

    /// <summary>
    /// One pair of hands: what this work replaces of <paramref name="character"/>'s, a repair or the other work (<see cref="Refill"/>).
    /// </summary>
    void FreeHands(World world, CharacterId character)
    {
        _vehicles.Repairs.Forget(character);
        (this == _vehicles.Refuels ? _vehicles.Refills : _vehicles.Refuels).Forget(world, character);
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
        _pauses.Purge(world);
        var table = world.Characters;
        for (int k = _jobs.Count - 1; k >= 0; k--)
        {
            var job = _jobs[k];
            if (!table.TryResolveNext(job.Character, out int slot) || table.Cold(slot) is not { } cold)
            {
                _jobs.RemoveAt(k);
                continue;
            }

            if (cold.Riding is not null || !table.Next[slot].Alive || cold.Medical is { Incapacitated: true } || _vehicles.Find(job.Target) is not { } target)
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
                if (_search.Source(at, cold, job.Character, target, job.Pool, job.Spare) is { } again) job.TakeFrom(again);
                else
                {
                    End(k, cold);
                    continue;
                }

                Walk(world, k, job, slot, cold, _vehicles.Find(job.Goal)!);
                continue;
            }

            bool near = VehicleWorkers.Reached(world, slot, cold, _vehicles.Find(job.Goal)!, job.Walked, ref job.Arrived);
            if (job.Listed)
            {
                // The job's task (its walk, then its stand at the work): replaced by anything else, it ends.
                bool own = Tasked(cold) && !cold.InCombat;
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
    /// Whether the character's task is this work's job.
    /// </summary>
    bool Tasked(CharacterCold cold) => cold.Running is { Source: Ai.TaskSource.Job } run && run.Row == _refill.Type;

    /// <summary>
    /// An order's worker done with one kind of room goes on with the next the vehicle lacks (<see cref="FillSearch.OrderWork"/>); false: nothing more (the
    /// job's worker picks again by the job).
    /// </summary>
    bool Next(World world, int k, Job job, int slot, CharacterCold cold, Vehicle target)
    {
        if (job.Listed || _search.OrderWork(world.Characters.Next[slot].Position, cold, job.Character, target, out _) is not { } work) return false;

        job.Take(work);
        Walk(world, k, job, slot, cold, _vehicles.Find(job.Goal)!);
        return true;
    }

    /// <summary>
    /// Whether the vehicle <paramref name="job"/> takes fuel from still has some for <paramref name="target"/> that its worker can carry: fuel
    /// items in its storage, or fuel to draw in its giving tanks.
    /// </summary>
    bool Supplies(Job job, CharacterCold cold, Vehicle target) => _vehicles.Find(job.Source) is { } from && cold.Inventory is { } own
        && (job.From is { } pool ? _search.MayDraw(from, pool, job.Character, job.Spare) : _search.HasFuel(from, job.Pool, FillSearch.Room(target, job.Pool, job.Spare), own));

    /// <summary>
    /// A tick at the vehicle it walked to: fuel items fetched from its storage (at once), drawn from its pool, or poured.
    /// </summary>
    void Act(World world, int k, Job job, int slot, CharacterCold cold, Vehicle target)
    {
        job.Worked += world.TickSeconds;
        if (job.Source.IsNone) Pour(world, k, job, slot, cold, target);
        else if (job.From is { } pool) Draw(world, k, job, slot, cold, _vehicles.Find(job.Source)!, pool, target);
        else
        {
            Fetch(cold.Inventory!, _vehicles.Find(job.Source)!, job.Pool, FillSearch.Room(target, job.Pool, job.Spare));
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
        if (VehicleWorkers.Near(to, at, cold)) return;

        Idle(job, cold);
        if (!job.Listed)
        {
            job.Walked = VehicleWorkers.Send(world, job.Character, to, at, cold);
            return;
        }

        if (!VehicleWorkers.Begin(world, slot, cold, to, _refill.Type, job.Index)) Drop(world, k, cold, failed: true);
    }

    /// <summary>
    /// Takes items for <paramref name="pool"/> from <paramref name="from"/>'s storage into <paramref name="own"/>, a unit at a time, until those
    /// carried fill <paramref name="room"/> litres or it has no room for more.
    /// </summary>
    void Fetch(Items.Inventory own, Vehicle from, FuelPool pool, float room)
    {
        float left = _search.Left(own, pool, room);
        foreach (var storage in from.Inventories)
            while (_search.FuelIn(storage, pool, left, own) is { } item && own.Add(item.WithQuantity(1)))
            {
                left -= _search.Worth(pool)[item.Record];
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
    /// <paramref name="target"/>: units of the game's Fuel (its Water, its Carbon), as long as the tanks hold a whole one, the target lacks more than
    /// the worker carries and its inventory takes another; then it pours them.
    /// </summary>
    void Draw(World world, int k, Job job, int slot, CharacterCold cold, Vehicle from, FuelPool pool, Vehicle target)
    {
        var goods = Goods.Of(job.Pool);
        var own = cold.Inventory!;
        float unit = goods.Unit, room = FillSearch.Room(target, job.Pool, job.Spare), pace = Pace(from.Definition, pool);
        while (FuelTanks.Drawable(from, pool, job.Spare) >= unit && _search.Left(own, job.Pool, room) >= unit && _search.Carries(cold, goods.Supply))
        {
            if (!Done(job, unit * pace))
            {
                Show(world, job, slot, cold, from, target, _refill.Drawing(job.Pool), room - _search.Left(own, job.Pool, room) + job.Worked / pace);
                return;
            }
            if (!own.Add(FuelItems.Make(_vehicles.Factory, goods.Supply))) break;

            FuelTanks.Draw(from, pool, job.Spare, unit, world.Tick);
        }

        Deliver(world, k, job, slot, cold, target);
    }

    /// <summary>
    /// The worker takes what it carries to <paramref name="target"/>; with nothing for it, its work ends: it would only walk back and forth.
    /// </summary>
    void Deliver(World world, int k, Job job, int slot, CharacterCold cold, Vehicle target)
    {
        if (_search.FuelIn(cold.Inventory!, job.Pool, FillSearch.Room(target, job.Pool, job.Spare)) is null)
        {
            Drop(world, k, cold, failed: job.Listed);
            return;
        }

        bool there = job.Source == target.Id;
        job.TakeFrom(FillSearch.Origin.AtHand);
        if (!there) Walk(world, k, job, slot, cold, target);
    }

    /// <summary>
    /// One tick's pouring into the tanks the job fills (<see cref="FuelTanks.Pour"/>). With them full or nothing left to pour, the worker takes
    /// fuel from wherever there is more, or goes on with what else the vehicle lacks, or is done.
    /// </summary>
    void Pour(World world, int k, Job job, int slot, CharacterCold cold, Vehicle target)
    {
        float pace = Pace(target.Definition, job.Pool);
        while (_search.Pourable(cold, target, job.Pool, FillSearch.Room(target, job.Pool, job.Spare)) is var (item, from))
        {
            float litres = _search.Worth(job.Pool)[item.Record];
            if (!Done(job, litres * pace))
            {
                Show(world, job, slot, cold, target, target, _refill.Pouring(job.Pool), job.Worked / pace);
                return;
            }

            from.RemoveOne(item);
            FuelTanks.Pour(target, job.Pool, job.Spare, litres, world.Tick);
        }

        if (Fills(job, target) && _search.Source(world.Characters.Next[slot].Position, cold, job.Character, target, job.Pool, job.Spare) is { } next)
        {
            job.TakeFrom(next);
            if (next.Vehicle != target.Id) Walk(world, k, job, slot, cold, _vehicles.Find(next.Vehicle)!);
        }
        else if (!Next(world, k, job, slot, cold, target)) End(k, cold);
    }

    /// <summary>
    /// The worker shown at its work at <paramref name="at"/>: the clip, facing the body, and the bar with how full the tanks it fills are with the
    /// <paramref name="coming"/> litres (what it carries for them while it draws, and its unit under way by its time, so the bar runs evenly).
    /// </summary>
    static void Show(World world, Job job, int slot, CharacterCold cold, Vehicle at, Vehicle target, string caption, float coming)
    {
        VehicleWorkers.Pose(world, slot, cold, at);
        var tanks = FuelTanks.Filled(target, job.Pool, job.Spare).ToList();
        float capacity = tanks.Sum(t => t.Capacity);
        cold.ModTaskBar = new TaskBar(caption, capacity > 0 ? Math.Clamp((tanks.Sum(t => FuelTanks.Litres(target, t)) + coming) / capacity, 0, 1) : 1);
    }

    /// <summary>
    /// Not working this tick: the bar goes, and a unit under way starts again.
    /// </summary>
    void Idle(Job job, CharacterCold cold)
    {
        job.Worked = 0;
        Unbar(cold);
    }

    void Unbar(CharacterCold cold)
    {
        if (cold.ModTaskBar is { } bar && _refill.Pools.Any(pool => bar.Text == _refill.Pouring(pool) || bar.Text == _refill.Drawing(pool))) cold.ModTaskBar = null;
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
        if (failed) _pauses.Begin(world, _jobs[k].Character, VehicleWorkers.RetrySeconds);
        End(k, cold);
    }

    /// <summary>
    /// What the job of the character in <paramref name="slot"/> does next (<see cref="FillSearch.Pick"/>); null: nothing.
    /// </summary>
    internal Work? Pick(World world, int slot, CharacterCold cold) => _search.Pick(world, slot, cold);

    /// <summary>
    /// Whether the job <paramref name="k"/> of the character in <paramref name="slot"/> can run: on its feet (or in a seat it may
    /// leave), not waiting after a failed walk, and something picked (<see cref="Pick"/>); it runs while the character's task is that job's.
    /// </summary>
    public Ai.DecisionCheck CanRun(World world, int slot, int k)
    {
        var table = world.Characters;
        var cold = table.Cold(slot)!;
        if (cold.Jobs[k].Type != _refill.Type) return Ai.DecisionCheck.No("not this job");
        if (VehicleWorkers.Unfit(world, slot, cold) is { } unfit) return Ai.DecisionCheck.No(unfit);

        var id = table.IdOf(slot);
        if (_jobs.Exists(j => j.Character == id && j.Listed) && Tasked(cold) && cold.Running!.Job == k)
            return Ai.DecisionCheck.Runs;
        if (VehicleWorkers.Kept(world, _vehicles, id, cold, _pauses) is { } kept) return Ai.DecisionCheck.No(kept);

        return Pick(world, slot, cold) is null ? Ai.DecisionCheck.No("no vehicle to fill") : Ai.DecisionCheck.Run;
    }

    /// <summary>
    /// Starts the job <paramref name="k"/> of the character in <paramref name="slot"/>, after <see cref="CanRun"/>: out of its seat,
    /// it walks as the job's task to where its work begins, or stands to its work there.
    /// </summary>
    public void Start(World world, int slot, int k)
    {
        var table = world.Characters;
        var cold = table.Cold(slot)!;
        var id = table.IdOf(slot);
        if (_jobs.Exists(j => j.Character == id && j.Listed) && Tasked(cold)) return;
        if (Pick(world, slot, cold) is not { } pick) return;

        Forget(world, id);
        FreeHands(world, id);
        VehicleWorkers.GetUp(world, _vehicles, slot, cold, LeaveReason.Refuel);
        var job = new Job(id, pick.Target.Id) { Listed = true, Index = k };
        job.Take(pick);
        if (VehicleWorkers.Begin(world, slot, cold, _vehicles.Find(job.Goal)!, _refill.Type, k)) _jobs.Add(job);
        else _pauses.Begin(world, id, VehicleWorkers.RetrySeconds);
    }
}
