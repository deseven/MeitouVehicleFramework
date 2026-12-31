using System.Globalization;
using System.Numerics;
using Meitou.Data.Gameplay.Ai;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A seat held as a job (engine choice): a job of the framework's own type in the character's list
/// (<see cref="SeatJobOrder"/>, a seat of the seat picker chosen with Shift held), its target the seat (<see cref="Key"/>, the job's site). The
/// game's chooser runs it as any job: while the character sits in its seat the job runs; out of it (a fight, an order, a job higher in
/// its list) the job can run again once those are over, and the character walks back and sits down. A seat is one character's job: giving
/// it takes it from who had it. The chooser's contributor (<see cref="Ai.IJobSource"/>); serial phases.
/// </summary>
internal sealed class VehicleSeatJobs(VehicleSystem vehicles) : Ai.IJobSource
{
    /// <summary>
    /// The framework's job type (a task type number of its own, docs/modding.md "Mod jobs") and its name in the jobs list.
    /// </summary>
    public const TaskType Type = (TaskType)7301;
    public const string Name = "Vehicle seat";
    const string Prefix = "vehicle-seat:";
    /// <summary>
    /// How far from its vehicle a character still goes to its seat (units: the game's job range), how near the body's footprint it sits
    /// down, how far beside the body it walks to, and how long it waits after a walk that did not get there (seconds).
    /// </summary>
    const float Range = 6500, Reach = 12, WalkGap = 5, RetrySeconds = 3;
    /// <summary>
    /// Every this many ticks the retry times that have passed are dropped.
    /// </summary>
    const int RetryPurgeTicks = 600;

    readonly record struct Walk(CharacterId Character, VehicleId Vehicle, int Seat);

    /// <summary>
    /// The walks to a seat under way, in the order they started.
    /// </summary>
    readonly List<Walk> _walks = [];
    /// <summary>
    /// The tick before which a character whose walk failed does not set out again.
    /// </summary>
    readonly Dictionary<CharacterId, long> _retry = [];

    /// <summary>
    /// The walks under way (for the state hash).
    /// </summary>
    public int Count => _walks.Count;

    public static string Key(VehicleId vehicle, int seat) => string.Create(CultureInfo.InvariantCulture, $"{Prefix}{vehicle.Value}:{seat}");

    /// <summary>
    /// The vehicle and seat a job's site names; null when it is no seat's key.
    /// </summary>
    public static (VehicleId Vehicle, int Seat)? Parse(string? site)
    {
        if (site is null || !site.StartsWith(Prefix, StringComparison.Ordinal)) return null;

        var rest = site.AsSpan(Prefix.Length);
        int colon = rest.IndexOf(':');
        if (colon < 0 || !int.TryParse(rest[..colon], NumberStyles.Integer, CultureInfo.InvariantCulture, out int vehicle)
            || !int.TryParse(rest[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int seat))
            return null;

        return (new VehicleId(vehicle), seat);
    }

    /// <summary>
    /// The player's order: the first of <paramref name="who"/> that is a living character of the player's takes seat
    /// <paramref name="seat"/> of <paramref name="vehicle"/> as its job (in the place of a seat job it had), and whoever held that seat
    /// as a job loses it.
    /// </summary>
    public void Give(World world, IReadOnlyList<CharacterId> who, VehicleId vehicle, int seat)
    {
        if (vehicles.Find(vehicle) is not { Destroyed: false } v || seat < 0 || seat >= v.Riders.Length) return;

        var table = world.Characters;
        foreach (var id in who)
        {
            if (!table.TryResolveNext(id, out int slot) || !table.Next[slot].Alive || table.Cold(slot) is not { IsPlayer: true } cold) continue;
            if (!VehicleRiders.Takes(v, seat, cold)) continue;

            string key = Key(vehicle, seat);
            Take(world, key, slot);
            world.LastingIds.GetOrGive(id);   // the save names the holder by it
            _retry.Remove(id);
            // The switch comes on with a new job only: one given the job it has is told to go to its seat too.
            if (!Production.PermaJobs.GiveOffered(cold, Type, key)) Player.Orders.SetJobs(cold, true);
            return;
        }
    }

    /// <summary>
    /// Takes the job on the seat <paramref name="key"/> names from everyone but the character in <paramref name="keep"/>.
    /// </summary>
    static void Take(World world, string key, int keep)
    {
        var table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
            if (slot != keep && table.Cold(slot) is { Jobs.Count: > 0 } other) other.Jobs.RemoveAll(j => j.Type == Type && j.Site == key);
    }

    /// <summary>
    /// The seats of <paramref name="vehicle"/> somebody has as a job, each with its holder's slot.
    /// </summary>
    static IEnumerable<(int Seat, int Slot)> Posts(World world, Vehicle vehicle)
    {
        var table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (table.Cold(slot) is not { Jobs.Count: > 0 } cold) continue;

            foreach (var job in cold.Jobs)
                if (job.Type == Type && Parse(job.Site) is { } post && post.Vehicle == vehicle.Id && post.Seat < vehicle.Riders.Length)
                    yield return (post.Seat, slot);
        }
    }

    /// <summary>
    /// The holders of the seat jobs of <paramref name="vehicle"/> by seat, for the save (none: nobody).
    /// </summary>
    public static LastingId[] Holders(World world, Vehicle vehicle)
    {
        var holders = new LastingId[vehicle.Riders.Length];
        foreach (var (seat, slot) in Posts(world, vehicle)) holders[seat] = world.Characters.Cold(slot)!.LastingId;
        return holders;
    }

    /// <summary>
    /// The slots of the living holders of the seat jobs of <paramref name="vehicle"/>, by seat (-1: nobody).
    /// </summary>
    public static int[] Crew(World world, Vehicle vehicle)
    {
        var crew = new int[vehicle.Riders.Length];
        Array.Fill(crew, -1);
        foreach (var (seat, slot) in Posts(world, vehicle))
            if (world.Characters.Next[slot].Alive) crew[seat] = slot;
        return crew;
    }

    /// <summary>
    /// After a load: each of <paramref name="holders"/> (by seat) that is in the world has its seat job, which the save kept without its
    /// target, named <paramref name="vehicle"/>'s seat again.
    /// </summary>
    public static void Restore(World world, Vehicle vehicle, LastingId[] holders)
    {
        for (int seat = 0; seat < holders.Length && seat < vehicle.Riders.Length; seat++)
        {
            if (!world.Characters.TryResolveNext(world.LastingIds.Find(holders[seat]), out int slot)) continue;

            var jobs = world.Characters.Cold(slot)!.Jobs;
            int at = jobs.FindIndex(j => j.Type == Type && j.Site is null);
            if (at >= 0) jobs[at] = jobs[at] with { Site = Key(vehicle.Id, seat) };
        }
    }

    /// <summary>
    /// Whether the character's seat job can run: it sits in its seat or walks to it (it runs), or its seat is free, its vehicle usable
    /// and within <see cref="Range"/>, and it can get there (out of another vehicle only once that one lets it out).
    /// </summary>
    public Ai.DecisionCheck CanRun(World world, int slot, int k)
    {
        var table = world.Characters;
        var cold = table.Cold(slot)!;
        if (Parse(cold.Jobs[k].Site) is not { } post || vehicles.Find(post.Vehicle) is not { } v) return Ai.DecisionCheck.No("its vehicle is gone");
        if (cold.Riding is { } seated && seated.Vehicle == v.Id && seated.Seat == post.Seat) return Ai.DecisionCheck.Runs;
        if (!VehicleRiders.Usable(v) || post.Seat >= v.Riders.Length) return Ai.DecisionCheck.No("its vehicle can't be boarded");
        // One who took the wheel (the combat AI's takeover) keeps it while its driving is wanted: moving back to its own seat left nobody
        // driving, the AI let go and the takeover came again, dozens of times a fight.
        if (cold.Riding is { } over && over.Vehicle == v.Id && v.Steers(over.Seat) && VehicleExits.Committed(world, v))
            return Ai.DecisionCheck.No("it drives its vehicle");
        if (!v.Riders[post.Seat].IsNone) return Ai.DecisionCheck.No("its seat is taken");
        if (!VehicleRiders.Takes(v, post.Seat, cold)) return Ai.DecisionCheck.No("its seat takes no animal");
        if (!Able(world, slot, cold, v)) return Ai.DecisionCheck.No("it can't get to its seat now");

        var id = table.IdOf(slot);
        if (_walks.Exists(w => w.Character == id) && cold.Running is { Source: Ai.TaskSource.Job, Row: Type } run && run.Job == k)
            return Ai.DecisionCheck.Runs;
        if (_retry.TryGetValue(id, out long until) && world.Tick < until) return Ai.DecisionCheck.No("it left a vehicle or failed to reach its seat just now");

        return Vector3.DistanceSquared(table.Next[slot].Position, v.Position) <= Range * Range
            ? Ai.DecisionCheck.Run
            : Ai.DecisionCheck.No("its vehicle is too far");
    }

    /// <summary>
    /// Whether the character can set out for a seat of <paramref name="v"/>: on its feet and free, or in a seat it may leave now (of
    /// <paramref name="v"/>: it only moves over), and on no other vehicle's closed deck.
    /// </summary>
    bool Able(World world, int slot, CharacterCold cold, Vehicle v)
    {
        if (cold.Deck is { } place && place.Vehicle != v.Id) return false;
        if (cold.Riding is not { } riding) return VehicleRiders.CanSit(world, slot);
        if (riding.Vehicle == v.Id) return true;

        return vehicles.Find(riding.Vehicle) is not { } other || VehicleExits.MayLeave(world, other, riding.Seat, ordered: false);
    }

    /// <summary>
    /// Starts the job: the character moves over in its vehicle, sits down when it stands at it (or on its deck), or walks to its
    /// seat's side as the job's task; a walk that cannot start is tried again after <see cref="RetrySeconds"/>.
    /// </summary>
    public void Start(World world, int slot, int k)
    {
        var table = world.Characters;
        var cold = table.Cold(slot)!;
        var id = table.IdOf(slot);
        if (Parse(cold.Jobs[k].Site) is not { } post || vehicles.Find(post.Vehicle) is not { } v || !v.Riders[post.Seat].IsNone) return;

        _walks.RemoveAll(w => w.Character == id);
        if (cold.Riding is { } riding)
        {
            if (riding.Vehicle == v.Id)
            {
                VehicleRiders.Switch(world, v, post.Seat, slot);
                return;
            }

            if (vehicles.Find(riding.Vehicle) is { } other) VehicleRiders.Leave(world, other, riding.Seat, slot, LeaveReason.SeatJob);
        }

        if (cold.Deck is not null) VehicleDecks.Leave(world, v, slot, id);
        else if (!Near(table.Next[slot].Position, v))
        {
            var to = WalkPoint(v, post.Seat);
            var request = new Ai.TaskRequest(Movement.CharacterTask.GoTo, Type, Ai.TaskSource.Job) { Goal = new Vector2(to.X, to.Z), Job = k };
            if (Ai.TaskStart.Start(world, slot, request) == Ai.StartResult.Started) _walks.Add(new Walk(id, v.Id, post.Seat));
            else _retry[id] = world.Tick + (long)(RetrySeconds / world.TickSeconds);
            return;
        }

        if (VehicleRiders.CanSit(world, slot)) VehicleRiders.Seat(world, v, post.Seat, slot);
    }

    /// <summary>
    /// The walks, each tick: a walker that got near enough sits down; one whose walk ended elsewhere or was replaced, who can no
    /// longer sit, or whose vehicle or seat went, gives up (the chooser starts the job again when it can run).
    /// </summary>
    public void Step(World world)
    {
        var table = world.Characters;
        for (int k = _walks.Count - 1; k >= 0; k--)
        {
            var w = _walks[k];
            bool found = table.TryResolveNext(w.Character, out int slot);
            bool open = found && vehicles.Find(w.Vehicle) is { } v && VehicleRiders.Usable(v) && w.Seat < v.Riders.Length && v.Riders[w.Seat].IsNone
                && VehicleRiders.CanSit(world, slot);
            if (open && Near(table.Next[slot].Position, vehicles.Find(w.Vehicle)!)) VehicleRiders.Seat(world, vehicles.Find(w.Vehicle)!, w.Seat, slot);
            else if (open && table.Cold(slot)!.Running is { Source: Ai.TaskSource.Job, Row: Type }) continue;
            else if (found) _retry[w.Character] = world.Tick + (long)(RetrySeconds / world.TickSeconds);

            _walks.RemoveAt(k);
        }

        if (world.Tick % RetryPurgeTicks == 0)
            foreach (var id in _retry.Where(r => r.Value <= world.Tick).Select(r => r.Key).ToArray()) _retry.Remove(id);
    }

    /// <summary>
    /// A character left a vehicle's seat: no seat job runs for it for <see cref="RetrySeconds"/>, so one who gets out is not walked
    /// straight back in (a job given by hand meanwhile runs at once, <see cref="Give"/>).
    /// </summary>
    public void Left(World world, CharacterId character) => _retry[character] = world.Tick + (long)(RetrySeconds / world.TickSeconds);

    public void Forget(VehicleId vehicle) => _walks.RemoveAll(w => w.Vehicle == vehicle);

    /// <summary>
    /// Whether a point is within reach of getting into the vehicle (X and Z, past its footprint circle by <see cref="Reach"/>).
    /// </summary>
    static bool Near(Vector3 at, Vehicle v) =>
        Vector2.Distance(new Vector2(at.X, at.Z), new Vector2(v.Position.X, v.Position.Z)) < v.Definition.Radius + Reach;

    /// <summary>
    /// The point beside the body a walker to <paramref name="seat"/> goes to (the seat's side; a walking seat's own place).
    /// </summary>
    static Vector3 WalkPoint(Vehicle v, int seat)
    {
        var place = v.Definition.Seats[seat];
        if (place.Walks) return v.Position + Vector3.Transform(place.Position, v.Rotation);

        float side = place.Side == 0 ? -1 : place.Side;
        return v.Position + Vector3.Transform(new Vector3(side * (v.Definition.Size.X / 2 + WalkGap), 0, place.Position.Z), v.Rotation);
    }
}
