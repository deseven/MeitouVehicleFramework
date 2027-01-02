using System.Numerics;
using Meitou.Data.Gameplay.Ai;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The walks to a seat that the player ordered (<see cref="VehicleOrders"/>): who is sent to which seat, and what happens when they get there: they sit down, or
/// put the one they carry in it. A passenger of the vehicle's own deck is seated at once.
/// </summary>
internal sealed class VehicleBoarding(VehicleSystem vehicles)
{
    /// <summary>
    /// How near the body's side a walker must come to get in (units past the body's footprint circle).
    /// </summary>
    const float BoardReach = 12;
    /// <summary>
    /// How far beside the body a walker is sent to get in.
    /// </summary>
    const float WalkGap = 5;

    /// <summary>
    /// A walk to a seat; <paramref name="Puts"/>: the walker puts the one it carries in the seat and stays out.
    /// </summary>
    readonly record struct Boarding(CharacterId Character, VehicleId Vehicle, int Seat, bool Puts = false);

    /// <summary>
    /// The characters on their way to a seat, in order of their orders.
    /// </summary>
    readonly List<Boarding> _boarding = [];

    /// <summary>
    /// Whether somebody is on the way to a seat of <paramref name="vehicle"/>.
    /// </summary>
    public bool Boards(VehicleId vehicle) => _boarding.Exists(b => b.Vehicle == vehicle);

    /// <summary>
    /// Sends each character that can sit walking to a free seat of the vehicle, in the seats' order, the first to <paramref name="wanted"/> when it
    /// is free (-1: the first free one); one already in the vehicle moves to <paramref name="wanted"/> at once (it stays where it is without one);
    /// one in another vehicle gets out first; those beyond the seats stay. Nobody boards a broken or overturned vehicle (the player is told).
    /// </summary>
    public void Start(World world, IReadOnlyList<CharacterId> who, VehicleId vehicle, int wanted)
    {
        if (vehicles.Find(vehicle) is not { } v) return;
        if (Barred(v) is { } why)
        {
            world.Post(why);
            return;
        }

        var table = world.Characters;
        foreach (var id in who)
        {
            if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { } cold) continue;

            int asked = wanted >= 0 && wanted < v.Riders.Length && Free(v, wanted, id) && VehicleRiders.Takes(v, wanted, cold) ? wanted : -1;
            wanted = -1;   // only the first character's choice
            if (cold.Riding is { } riding && riding.Vehicle == v.Id)
            {
                if (asked >= 0) VehicleRiders.Switch(world, v, asked, slot);
                continue;
            }

            if (cold.Riding is { } other && vehicles.Find(other.Vehicle) is { } old) VehicleRiders.Leave(world, old, other.Seat, slot, LeaveReason.Reseat);
            if (Reaches(world, v, slot) && (asked >= 0 ? asked : FreeSeat(world, v, slot)) is >= 0 and var seat) Send(world, v, seat, slot);
        }
    }

    /// <summary>
    /// Sends everybody on foot who has a seat of <paramref name="v"/> as a job to it, from any distance and whether their Jobs switch is on or off:
    /// it is an order, no job run by the game's chooser (<see cref="VehicleSeatJobs"/>). One whose seat somebody else has goes to the first free one that
    /// is nobody's job, one in another vehicle stays there. One aboard moves over to its own seat if that is free, unless its driving is wanted
    /// (<see cref="VehicleExits.Committed"/>). Nobody boards a broken or overturned vehicle (the player is told).
    /// </summary>
    public void StartCrew(World world, Vehicle v)
    {
        var table = world.Characters;
        int[] crew = VehicleSeatJobs.Crew(world, v);
        int[] afoot = [.. Enumerable.Range(0, crew.Length).Where(s => crew[s] >= 0 && Reaches(world, v, crew[s]))];
        if (Barred(v) is { } why)
        {
            if (afoot.Length > 0) world.Post(why);
            return;
        }

        // None of them holds another's seat by the walk it was on.
        foreach (int seat in afoot) Forget(table.IdOf(crew[seat]));
        for (int seat = 0; seat < crew.Length; seat++)
            if (crew[seat] >= 0) MoveOver(world, v, seat, crew[seat]);
        foreach (int seat in afoot)
            if ((Free(v, seat, CharacterId.None) ? seat : FreeSeat(world, v, crew[seat], crew)) is >= 0 and var to) Send(world, v, to, crew[seat]);
    }

    /// <summary>
    /// The character in <paramref name="slot"/>, if it sits in <paramref name="v"/>, stays aboard (a held exit ends) and moves over to its own
    /// <paramref name="seat"/> (<see cref="StartCrew"/>); one who is down stays where it is.
    /// </summary>
    void MoveOver(World world, Vehicle v, int seat, int slot)
    {
        if (world.Characters.Cold(slot) is not { Riding: { } riding, Medical: not { Incapacitated: true } } || riding.Vehicle != v.Id) return;

        vehicles.Exits.Forget(world.Characters.IdOf(slot));
        bool drives = v.Steers(riding.Seat) && VehicleExits.Committed(world, v);
        if (!drives && Free(v, seat, CharacterId.None)) VehicleRiders.Switch(world, v, seat, slot);
    }

    /// <summary>
    /// Gives each of <paramref name="who"/> a seat of <paramref name="vehicle"/> as a job (<see cref="SeatJobOrder.Each"/>).
    /// </summary>
    public void GiveSeats(World world, IReadOnlyList<CharacterId> who, VehicleId vehicle)
    {
        if (vehicles.Find(vehicle) is not { Destroyed: false } v) return;

        foreach (var id in who)
            if (world.Characters.TryResolveNext(id, out int slot) && SeatFor(world, v, slot) is >= 0 and var seat)
                vehicles.SeatJobs.Give(world, [id], vehicle, seat);
    }

    /// <summary>
    /// The seat of <paramref name="v"/> the character in <paramref name="slot"/> gets as a job when none is asked for: the one it has, else the one
    /// it sits in or walks to, else the first free one; none that is somebody else's job (-1: no seat).
    /// </summary>
    int SeatFor(World world, Vehicle v, int slot)
    {
        int[] crew = VehicleSeatJobs.Crew(world, v);
        int held = Array.IndexOf(crew, slot);
        if (held >= 0) return held;

        var id = world.Characters.IdOf(slot);
        int own = Array.IndexOf(v.Riders, id);
        int walk = _boarding.FindIndex(b => b.Character == id && b.Vehicle == v.Id && !b.Puts);
        if (own < 0 && walk >= 0) own = _boarding[walk].Seat;
        return own >= 0 && crew[own] < 0 ? own : FreeSeat(world, v, slot, crew);
    }

    /// <summary>
    /// Why nobody can board <paramref name="v"/> now, as the player is told (null: they can, <see cref="VehicleRiders.Usable"/>).
    /// </summary>
    static string? Barred(Vehicle v) =>
        VehicleRiders.Usable(v) ? null
        : v.Broken ? Texts.Tr("{1} can't be boarded until it is repaired.", v.Definition.Text(v.Definition.Name))
        : Texts.Tr("{1} can't be boarded while it lies overturned.", v.Definition.Text(v.Definition.Name));

    /// <summary>
    /// Whether the character in <paramref name="slot"/> can set out for a seat of <paramref name="v"/>: free, on its feet, in no seat, and not on another
    /// vehicle's deck, unless <paramref name="v"/> is parked there (it walks to it over that deck).
    /// </summary>
    bool Reaches(World world, Vehicle v, int slot) =>
        VehicleRiders.CanSit(world, slot) && (OtherDeck(v, world.Characters.Cold(slot)!) is not { } deck || v.Carrier?.Vehicle == deck.Id);

    /// <summary>
    /// The vehicle on whose closed deck <paramref name="cold"/> stands (null: on none, or on <paramref name="v"/>'s own).
    /// </summary>
    Vehicle? OtherDeck(Vehicle v, CharacterCold cold) => cold.Deck is { } place && place.Vehicle != v.Id ? vehicles.Find(place.Vehicle) : null;

    /// <summary>
    /// The character in <paramref name="slot"/> sets out for <paramref name="seat"/> of <paramref name="v"/>; a passenger of its deck sits down at
    /// once (its seats are on the deck).
    /// </summary>
    void Send(World world, Vehicle v, int seat, int slot)
    {
        var id = world.Characters.IdOf(slot);
        var cold = world.Characters.Cold(slot)!;
        var deck = OtherDeck(v, cold);
        if (cold.Deck is not null && deck is null)
        {
            VehicleDecks.Leave(world, v, slot, id);
            VehicleRiders.Seat(world, v, seat, slot);
            return;
        }

        Forget(id);
        _boarding.Add(new Boarding(id, v.Id, seat));
        if (deck is not null) DeckWalks.WalkTo(world, deck, slot, cold, cold.Deck!, WalkPoint(v, seat));
        else world.GiveOrder(id, TaskType.MoveCusOrdered, point: WalkPoint(v, seat));
    }

    /// <summary>
    /// The first seat, in the seats' order, that is free for the character in <paramref name="slot"/> and takes it, and with <paramref name="crew"/>
    /// (<see cref="VehicleSeatJobs.Crew"/>) is nobody's job (-1: none).
    /// </summary>
    int FreeSeat(World world, Vehicle v, int slot, int[]? crew = null)
    {
        var id = world.Characters.IdOf(slot);
        var cold = world.Characters.Cold(slot)!;
        for (int s = 0; s < v.Riders.Length; s++)
            if (Free(v, s, id) && VehicleRiders.Takes(v, s, cold) && (crew is null || crew[s] < 0)) return s;

        return -1;
    }

    /// <summary>
    /// The first of <paramref name="who"/> that carries somebody <paramref name="seat"/> takes walks to the vehicle with it, to put it there
    /// (at once when it stands at the vehicle). Nobody is put in a broken or overturned vehicle, nor in a walking seat.
    /// </summary>
    public void StartPutting(World world, IReadOnlyList<CharacterId> who, VehicleId vehicle, int seat)
    {
        if (vehicles.Find(vehicle) is not { } v || !VehicleRiders.Usable(v) || seat < 0 || seat >= v.Riders.Length || !Free(v, seat, CharacterId.None)) return;
        if (v.Definition.Seats[seat].Walks) return;

        var table = world.Characters;
        foreach (var id in who)
        {
            if (!table.TryResolveNext(id, out int slot) || Carried(world, v, seat, slot) < 0) continue;

            Forget(id);
            _boarding.Add(new Boarding(id, v.Id, seat, Puts: true));
            if (!Near(table.Next[slot].Position, v)) world.GiveOrder(id, TaskType.MoveCusOrdered, point: WalkPoint(v, seat));
            return;
        }
    }

    /// <summary>
    /// The slot of the one the character in <paramref name="slot"/> carries, when it can put it in <paramref name="seat"/> of
    /// <paramref name="v"/> (-1: it is down itself, carries nobody, or nobody the seat takes).
    /// </summary>
    static int Carried(World world, Vehicle v, int seat, int slot)
    {
        var table = world.Characters;
        if (!table.Next[slot].Alive || table.Cold(slot) is not { Riding: null, Carrying.IsNone: false, Medical: not { Incapacitated: true } } cold) return -1;
        if (!table.TryResolveNext(cold.Carrying, out int body) || !VehicleRiders.CanBePut(world, body)) return -1;

        return VehicleRiders.Takes(v, seat, table.Cold(body)!) ? body : -1;
    }

    /// <summary>
    /// Whether nobody sits in <paramref name="seat"/> nor walks to it, <paramref name="who"/> aside: told to board twice, one keeps the seat it is on its way to.
    /// </summary>
    bool Free(Vehicle v, int seat, CharacterId who) =>
        v.Riders[seat].IsNone && !_boarding.Exists(b => b.Vehicle == v.Id && b.Seat == seat && b.Character != who);

    /// <summary>
    /// The point beside the body a walker to <paramref name="seat"/> is sent to (the seat's side).
    /// </summary>
    static Vector3 WalkPoint(Vehicle v, int seat)
    {
        var place = v.Definition.Seats[seat];
        if (place.Walks) return v.Position + Vector3.Transform(place.Position, v.Rotation);   // where it stands

        var local = new Vector3(place.Side * (v.Definition.Size.X / 2 + WalkGap), 0, place.Position.Z);
        // One that lies fallen: beside where it will stand.
        var turn = v.Down ? Quaternion.CreateFromAxisAngle(Vector3.UnitY, VehicleRecovery.Heading(v.Rotation)) : v.Rotation;
        return v.Position + Vector3.Transform(local, turn);
    }

    /// <summary>
    /// The walks, each tick (serial): a walker that got near enough sits; one that stopped walking elsewhere, can no longer sit, or whose vehicle or seat
    /// went, gives up.
    /// </summary>
    public void Step(World world)
    {
        var table = world.Characters;
        for (int k = _boarding.Count - 1; k >= 0; k--)
        {
            var b = _boarding[k];
            bool found = table.TryResolveNext(b.Character, out int slot);
            if (!found || vehicles.Find(b.Vehicle) is not { } v || !VehicleRiders.Usable(v) || b.Seat >= v.Riders.Length || !v.Riders[b.Seat].IsNone
                || !(b.Puts ? Carried(world, v, b.Seat, slot) >= 0 : VehicleRiders.CanSit(world, slot)))
            {
                _boarding.RemoveAt(k);
                continue;
            }

            var cold = table.Cold(slot)!;
            if (Near(table.Next[slot].Position, v))
            {
                if (b.Puts) Put(world, v, b.Seat, slot);
                else Sit(world, v, b.Seat, slot, cold);
            }
            else if (cold.Running is { Row: TaskType.MoveCusOrdered } || cold.Deck is { Goal: not null }) continue;

            _boarding.RemoveAt(k);
        }
    }

    /// <summary>
    /// The walker in <paramref name="slot"/> takes <paramref name="seat"/> of <paramref name="v"/>; one that walked over the deck the vehicle
    /// is parked on leaves that deck.
    /// </summary>
    void Sit(World world, Vehicle v, int seat, int slot, CharacterCold cold)
    {
        if (cold.Deck is { } place && vehicles.Find(place.Vehicle) is { } deck) VehicleDecks.Leave(world, deck, slot, world.Characters.IdOf(slot));
        VehicleRiders.Seat(world, v, seat, slot);
    }

    /// <summary>
    /// The character in <paramref name="slot"/> lets go of the one it carries, who is put in <paramref name="seat"/> of <paramref name="v"/>;
    /// the carrier stops where it stands.
    /// </summary>
    static void Put(World world, Vehicle v, int seat, int slot)
    {
        int body = Carried(world, v, seat, slot);
        if (body < 0 || world.SystemOf<Meitou.Simulation.Carrying.CarrySystem>() is not { } carry || !carry.LetGo(world, slot)) return;

        Ai.TaskStart.Stand(world.Characters, slot);
        VehicleRiders.Seat(world, v, seat, body);
    }

    /// <summary>
    /// Whether a point is within reach of getting into the vehicle (X and Z, past its footprint circle by <see cref="BoardReach"/>).
    /// </summary>
    static bool Near(Vector3 at, Vehicle v) =>
        Vector2.Distance(new Vector2(at.X, at.Z), new Vector2(v.Position.X, v.Position.Z)) < v.Definition.Radius + BoardReach;

    public void Forget(CharacterId character) => _boarding.RemoveAll(b => b.Character == character);

    public void Forget(VehicleId vehicle) => _boarding.RemoveAll(b => b.Vehicle == vehicle);

    public void Hash(ref StateHasher hasher)
    {
        hasher.Add(_boarding.Count);
        foreach (var b in _boarding)
        {
            hasher.Add(b.Character);
            hasher.Add(b.Vehicle.Value);
            hasher.Add(b.Seat);
            hasher.Add(b.Puts);
        }
    }
}
