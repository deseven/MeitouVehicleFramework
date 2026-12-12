using System.Numerics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Player;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The player's orders to riders and the walks to a vehicle. Each tick's commands pass here before the systems take them:
/// a move order to a driver becomes its vehicle's goal and goes no further for it; any other order makes a rider get out first and then carry it out
/// (once it may get out, <see cref="VehicleExits"/>);
/// a <see cref="BoardOrder"/> sends its characters walking to the vehicle, and each takes a free seat once it gets there; a
/// <see cref="LeaveVehicleOrder"/> only gets its riders out; a <see cref="SeatBodyOrder"/> sends one who carries somebody to put it in a seat. An order to a passenger of a closed deck walks it on the deck or is dropped
/// (<see cref="VehicleDecks.Order"/>); a board order seats it at once.
/// </summary>
internal sealed class VehicleOrders(VehicleSystem vehicles)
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
    /// The characters on their way to a seat (for the state hash).
    /// </summary>
    public int BoardingCount => _boarding.Count;

    /// <summary>
    /// The commands with the riders' orders taken out where the vehicle carries them (serial, with the table in its inputs phase): a driver's move
    /// becomes its vehicle's goal, a stop stops it, a board order starts its walks; every other order to a rider gets it out of its seat first. An
    /// order naming nobody (the selection) is only looked into while no selection or squad command came before it in the batch.
    /// </summary>
    public IReadOnlyList<SimCommand> Take(World world, IReadOnlyList<SimCommand> commands)
    {
        List<SimCommand>? kept = null;
        bool selectionChanged = false;
        for (int k = 0; k < commands.Count; k++)
        {
            var command = commands[k];
            if (command is SelectCommand or SquadCommand) selectionChanged = true;
            var given = TakeOne(world, command, selectionChanged, out bool changed);
            if (changed && kept is null) kept = [.. commands.Take(k)];
            if (given is not null) kept?.Add(given);
        }

        return kept ?? commands;
    }

    /// <summary>
    /// One command after the riders' share is taken (<paramref name="changed"/> when it differs): itself, the order without the drivers it moved,
    /// or null when nothing is left of it.
    /// </summary>
    SimCommand? TakeOne(World world, SimCommand command, bool selectionChanged, out bool changed)
    {
        changed = false;
        if (command is BoardOrder board)
        {
            changed = true;
            StartBoarding(world, Recipients(world, board.Characters), board.Vehicle, board.SeatIndex);
            return null;
        }

        if (command is SeatJobOrder job)
        {
            changed = true;
            vehicles.SeatJobs.Give(world, Recipients(world, job.Characters), job.Vehicle, job.SeatIndex);
            return null;
        }

        if (command is SeatBodyOrder put)
        {
            changed = true;
            StartPutting(world, Recipients(world, put.Characters), put.Vehicle, put.SeatIndex);
            return null;
        }

        if (command is EngineerJobOrder engineer)
        {
            changed = true;
            foreach (var id in Recipients(world, engineer.Characters))
                if (world.Characters.TryResolveNext(id, out int slot) && world.Characters.Next[slot].Alive && world.Characters.Cold(slot) is { IsPlayer: true } cold)
                    Production.PermaJobs.Give(cold, TaskType.JobBuilder, Production.PermaJob.Untargeted(TaskType.JobBuilder));
            return null;
        }

        if (command is RepairVehicleOrder repair)
        {
            changed = true;
            vehicles.Repairs.Order(world, Recipients(world, repair.Characters), repair.Vehicle);
            return null;
        }

        if (command is LeaveVehicleOrder leave)
        {
            changed = true;
            foreach (var id in Recipients(world, leave.Characters)) Leave(world, id);
            return null;
        }

        var named = command is StopCommand stop ? stop.Characters : OrderGiver.Ordered(command);
        if (named is null || named.Count == 0 && selectionChanged) return command;

        var who = Recipients(world, named);
        var driven = new List<CharacterId>();
        var moved = new List<Vehicle>();
        foreach (var id in who) Answer(world, command, id, who, driven, moved);
        if (command is MoveOrder move && moved.Count > 0) VehicleConvoys.Send(world, vehicles, moved, move.Target, ++vehicles.LastConvoy);
        if (driven.Count == 0) return command;

        changed = true;
        var keep = who.Where(id => !driven.Contains(id)).ToArray();
        return keep.Length == 0 ? null : OrderGiver.With(command, keep);
    }

    /// <summary>
    /// The characters an order names, or the selection when it names nobody.
    /// </summary>
    static IReadOnlyList<CharacterId> Recipients(World world, IReadOnlyList<CharacterId> named) =>
        named.Count > 0 ? named : [.. world.Player.Selection];

    /// <summary>
    /// A leave order's rider gets out, or waits for its vehicle to slow down (<see cref="VehicleExits"/>).
    /// </summary>
    void Leave(World world, CharacterId id)
    {
        vehicles.Exits.Forget(id);
        var table = world.Characters;
        var riding = table.TryResolveNext(id, out int slot) ? table.Cold(slot)?.Riding : null;
        var v = riding is { } r ? vehicles.Find(r.Vehicle) : null;
        if (v is not null && table.Cold(slot) is { Medical.Incapacitated: true }) return;   // one who is down is carried out, not told

        // Out of one in the air at once, as told: the rider falls (and with nobody at its controls, so does the vehicle).
        // Not off a deck: its rider waits for the landing, as for any other order.
        if (v is { Aloft: true, Definition.Deck: null })
        {
            vehicles.Drop(world, v, riding!.Seat, slot, table.Cold(slot)!);
            return;
        }

        if (v is null || VehicleExits.MayLeave(world, v, riding!.Seat, ordered: true))
        {
            vehicles.Unseat(world, id);
            return;
        }

        vehicles.Exits.Hold(world, id, v, null);
    }

    /// <summary>
    /// What an order means for one recipient: a walk to a seat and a held exit end; a driver's stop goes to its vehicle and its move adds the
    /// vehicle to <paramref name="moved"/> (sent together, <see cref="VehicleConvoys.Send"/>), and a passenger
    /// whose driver the same order names stays seated (both added to <paramref name="driven"/>); a rider given anything else gets out, or, while
    /// its vehicle goes too fast, waits for it to slow down and then gets out and carries the order out (<see cref="VehicleExits"/>; also
    /// added).
    /// </summary>
    void Answer(World world, SimCommand command, CharacterId id, IReadOnlyList<CharacterId> who, List<CharacterId> driven, List<Vehicle> moved)
    {
        _boarding.RemoveAll(b => b.Character == id);
        vehicles.Exits.Forget(id);
        vehicles.Repairs.Forget(id);
        if (!world.Characters.TryResolveNext(id, out int slot)) return;

        // On a closed deck: the order walks it there, or is dropped.
        if (world.Characters.Cold(slot) is { Deck: { } place } aboard && vehicles.Find(place.Vehicle) is { } deck)
        {
            if (VehicleDecks.Order(world, deck, slot, aboard, place, command, who)) driven.Add(id);
            return;
        }

        if (world.Characters.Cold(slot)?.Riding is not { } seat) return;
        if (vehicles.Find(seat.Vehicle) is not { } v) return;

        // One who is down in its seat does nothing with an order, and stays.
        if (world.Characters.Cold(slot) is { Medical.Incapacitated: true })
        {
            driven.Add(id);
            return;
        }

        // Its own vehicle's inventory is opened from the seat: the order goes on, the rider stays.
        if (command is Items.OpenContainerOrder open && VehicleInventories.Owner(open.Fixture) == v.Id) return;

        bool drives = v.Steers(seat.Seat);
        bool steering = command is MoveOrder or StopCommand;
        bool led = steering && who.Any(v.DrivenBy);   // one who drives it is told the same: the others stay as they are
        if (drives && command is MoveOrder && !v.Definition.Operable)
        {
            // It goes nowhere, and its driver keeps the seat.
            var d = v.Definition;
            world.Post(Texts.Tr("{1} can't move without: {2}.", d.Text(d.Name), string.Join(", ", d.Missing.Select(s => d.Text(s.Name.Length > 0 ? s.Name : s.Id)))));
        }
        else if (drives && command is MoveOrder && v.Definition.Powerless) world.Post(VehicleSystem.PowerlessText(v.Definition));
        else if (drives && command is MoveOrder)
        {
            if (!moved.Contains(v)) moved.Add(v);   // several of a team told at once
        }
        else if (drives && command is StopCommand) v.Route.Set(null);
        else if (!VehicleExits.MayLeave(world, v, seat.Seat, ordered: true) && !led)
            vehicles.Exits.Hold(world, id, v, OrderGiver.With(command, [id]));
        else if (!led)
        {
            VehicleRiders.Leave(world, v, seat.Seat, slot);
            return;
        }

        driven.Add(id);
    }

    /// <summary>
    /// Sends each character that can sit walking to a free seat of the vehicle, in the seats' order, the first to <paramref name="wanted"/> when it
    /// is free (-1: the first free one); one already in the vehicle moves to <paramref name="wanted"/> at once (it stays where it is without one);
    /// one in another vehicle gets out first; those beyond the seats stay. Nobody boards a broken or overturned vehicle (the player is told).
    /// </summary>
    void StartBoarding(World world, IReadOnlyList<CharacterId> who, VehicleId vehicle, int wanted)
    {
        if (vehicles.Find(vehicle) is not { } v) return;
        if (!VehicleRiders.Usable(v))
        {
            world.Post(v.Broken
                ? Texts.Tr("{1} can't be boarded until it is repaired.", v.Definition.Text(v.Definition.Name))
                : Texts.Tr("{1} can't be boarded while it lies overturned.", v.Definition.Text(v.Definition.Name)));
            return;
        }

        var table = world.Characters;
        foreach (var id in who)
        {
            if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { } cold) continue;

            int asked = wanted >= 0 && wanted < v.Riders.Length && Free(v, wanted) && VehicleRiders.Takes(v, wanted, cold) ? wanted : -1;
            wanted = -1;   // only the first character's choice
            if (cold.Riding is { } riding && riding.Vehicle == v.Id)
            {
                if (asked >= 0) VehicleRiders.Switch(world, v, asked, slot);
                continue;
            }

            if (cold.Riding is { } other && vehicles.Find(other.Vehicle) is { } old) VehicleRiders.Leave(world, old, other.Seat, slot);
            // A passenger of another deck stays on it, unless the vehicle is parked on that deck: it walks to it there.
            var deck = cold.Deck is { } place && place.Vehicle != v.Id ? vehicles.Find(place.Vehicle) : null;
            if (cold.Deck is { } aboard && aboard.Vehicle != v.Id && v.Carrier?.Vehicle != deck?.Id) continue;
            if (!VehicleRiders.CanSit(world, slot) || (asked >= 0 ? asked : FreeSeat(v, cold)) is not (>= 0 and var seat)) continue;

            // A passenger of this deck sits down at once (its seats are on the deck).
            if (cold.Deck is not null && deck is null)
            {
                VehicleDecks.Leave(world, v, slot, id);
                VehicleRiders.Seat(world, v, seat, slot);
                continue;
            }

            _boarding.RemoveAll(b => b.Character == id);
            _boarding.Add(new Boarding(id, v.Id, seat));
            if (deck is not null) VehicleDecks.WalkTo(world, deck, slot, cold, cold.Deck!, WalkPoint(v, seat));
            else world.GiveOrder(id, TaskType.MoveCusOrdered, point: WalkPoint(v, seat));
        }
    }

    /// <summary>
    /// The first seat nobody sits in nor walks to that takes <paramref name="cold"/>, in the seats' order (-1: none).
    /// </summary>
    int FreeSeat(Vehicle v, CharacterCold cold)
    {
        for (int s = 0; s < v.Riders.Length; s++)
            if (Free(v, s) && VehicleRiders.Takes(v, s, cold)) return s;

        return -1;
    }

    /// <summary>
    /// The first of <paramref name="who"/> that carries somebody <paramref name="seat"/> takes walks to the vehicle with it, to put it there
    /// (at once when it stands at the vehicle). Nobody is put in a broken or overturned vehicle, nor in a walking seat.
    /// </summary>
    void StartPutting(World world, IReadOnlyList<CharacterId> who, VehicleId vehicle, int seat)
    {
        if (vehicles.Find(vehicle) is not { } v || !VehicleRiders.Usable(v) || seat < 0 || seat >= v.Riders.Length || !Free(v, seat)) return;
        if (v.Definition.Seats[seat].Walks) return;

        var table = world.Characters;
        foreach (var id in who)
        {
            if (!table.TryResolveNext(id, out int slot) || Carried(world, v, seat, slot) < 0) continue;

            _boarding.RemoveAll(b => b.Character == id);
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

    bool Free(Vehicle v, int seat) => v.Riders[seat].IsNone && !_boarding.Any(b => b.Vehicle == v.Id && b.Seat == seat);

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
    /// The walks to a seat, each tick (serial): a walker that got near enough sits; one that stopped walking elsewhere, can no longer sit, or whose
    /// vehicle or seat went, gives up.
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
