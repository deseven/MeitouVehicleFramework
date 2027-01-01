using System.Numerics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Player;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The player's orders to riders and the walks to a vehicle. Each tick's commands pass here before the systems take them:
/// a move order to a driver is its vehicle's (<see cref="PlayerMoves"/>) and goes no further for it; any other order makes a rider get out first and then carry it out
/// (once it may get out, <see cref="VehicleExits"/>);
/// an order to open a vehicle's storage or ammo store opens it for one of them wherever it is (<see cref="OpenStore"/>);
/// a <see cref="BoardOrder"/> sends its characters walking to the vehicle, and each takes a free seat once it gets there; a
/// <see cref="BoardCrewsOrder"/> sends those whose jobs its seats are to them (<see cref="BoardCrew"/>); a
/// <see cref="LeaveVehicleOrder"/> only gets its riders out; an attack (or shoot-at) order to one who works a weapon station is its stations'
/// target and keeps it seated, and one to whoever drives is the whole crew's and never gets the driver out (decided with the user:
/// <see cref="Attack"/>); a <see cref="SeatBodyOrder"/> sends one who carries somebody to put it in a seat. An order to a passenger of a closed deck walks it on the deck or is dropped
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
    /// The move orders on their way to the vehicles.
    /// </summary>
    public PlayerMoves Moves { get; } = new(vehicles);

    /// <summary>
    /// Whether somebody is on the way to a seat of <paramref name="vehicle"/>.
    /// </summary>
    public bool Boards(VehicleId vehicle) => _boarding.Exists(b => b.Vehicle == vehicle);

    /// <summary>
    /// The commands with the riders' orders taken out where the vehicle carries them (serial, with the table in its inputs phase): a driver's move
    /// goes to its vehicle, a stop stops it, a board order starts its walks; every other order to a rider gets it out of its seat first. An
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

        if (command is BoardCrewsOrder crews)
        {
            changed = true;
            foreach (var id in crews.Vehicles.Distinct())
                if (vehicles.Find(id) is { } v) BoardCrew(world, v);
            return null;
        }

        if (command is SeatJobOrder job)
        {
            changed = true;
            if (job.SeatIndex == SeatJobOrder.Each) GiveSeats(world, Recipients(world, job.Characters), job.Vehicle);
            else vehicles.SeatJobs.Give(world, Recipients(world, job.Characters), job.Vehicle, job.SeatIndex);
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

        if (command is RefuelVehicleOrder refuel)
        {
            changed = true;
            vehicles.Refuels.Order(world, Recipients(world, refuel.Characters), refuel.Vehicle);
            return null;
        }

        if (command is RefuelJobOrder refuelling)
        {
            changed = true;
            GiveJob(world, refuelling.Characters, Refill.Fuel);
            return null;
        }

        if (command is RefillVehicleOrder refill)
        {
            changed = true;
            vehicles.Refills.Order(world, Recipients(world, refill.Characters), refill.Vehicle);
            return null;
        }

        if (command is RefillJobOrder refilling)
        {
            changed = true;
            GiveJob(world, refilling.Characters, Refill.Boilers);
            return null;
        }

        if (command is StopVehicle halted)
        {
            changed = true;
            if (vehicles.Find(halted.Vehicle) is not { } v) return null;

            bool ordered = Ordered(v);
            if (v.PlayerMove is { Direct: false }) Moves.Withdraw(v);
            if (!ordered) return null;

            Stop(world, v);
            if (v.Flight is { Airborne: true, Mode: FlightMode.Land } flight) flight.LandAsked = true;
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
        if (command is Items.OpenContainerOrder open && VehicleReach.StoreOf(vehicles, open.Fixture) is { } store)
            return OpenStore(world, open, store, who, out changed);

        var driven = new List<CharacterId>();
        var moved = new List<Vehicle>();
        foreach (var id in who) Answer(world, command, id, who, driven, moved);
        if (command is MoveOrder move && moved.Count > 0)
        {
            // One of them at anchor keeps them all where they are (decided by the user), and so does one plugged in: their drivers stay, the order
            // goes nowhere.
            if (moved.Find(v => v.Tied) is { } tied) Refuse(world, tied, TiedText(tied));
            else Moves.Take(world, moved, move.Target);
        }
        if (driven.Count == 0) return command;

        changed = true;
        var keep = who.Where(id => !driven.Contains(id)).ToArray();
        return keep.Length == 0 ? null : OrderGiver.With(command, keep);
    }

    /// <summary>
    /// Gives the job of <paramref name="work"/> to those of the player's among <paramref name="named"/> (the selection when it names nobody).
    /// </summary>
    static void GiveJob(World world, IReadOnlyList<CharacterId> named, Refill work)
    {
        foreach (var id in Recipients(world, named))
            if (world.Characters.TryResolveNext(id, out int slot) && world.Characters.Next[slot].Alive && world.Characters.Cold(slot) is { IsPlayer: true } cold)
                Production.PermaJobs.GiveOffered(cold, work.Type, work.Site);
    }

    /// <summary>
    /// The order to open a store of <paramref name="v"/>, from whatever distance: it opens for one of <paramref name="who"/>
    /// (<see cref="VehicleReach.Opener"/>) where it is, the others left alone. Null when it is done here, else the order for that one, which the
    /// engine carries out at once (<see cref="VehicleReach.ByOrder"/>).
    /// </summary>
    Items.OpenContainerOrder? OpenStore(World world, Items.OpenContainerOrder open, Vehicle v, IReadOnlyList<CharacterId> who, out bool changed)
    {
        changed = false;
        var opener = VehicleReach.Opener(world, v, who);
        if (opener.IsNone || world.Players.SeatOf(open) is not { } seat) return open;

        changed = true;
        if (!VehicleReach.ByOrder(world, v, opener))
        {
            VehicleReach.Open(seat, opener, open.Fixture);
            return null;
        }

        Answer(world, open, opener, [opener], [], []);
        return open with { Characters = [opener] };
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
            vehicles.Drop(world, v, riding!.Seat, slot, table.Cold(slot)!, LeaveReason.Order);
            return;
        }

        if (v is null || VehicleExits.MayLeave(world, v, riding!.Seat, ordered: true))
        {
            vehicles.Unseat(world, id, LeaveReason.Order);
            return;
        }

        vehicles.Exits.Hold(world, id, v, null);
    }

    /// <summary>
    /// What an order means for one recipient: a walk to a seat and a held exit end; an attack may be the weapons'
    /// (<see cref="Attack"/>); a driver's stop goes to its vehicle and its move adds the
    /// vehicle to <paramref name="moved"/> (told together, <see cref="PlayerMoves.Take"/>), and a passenger
    /// whose driver the same order names stays seated (both added to <paramref name="driven"/>); a rider given anything else gets out, or, while
    /// its vehicle goes too fast, waits for it to slow down and then gets out and carries the order out (<see cref="VehicleExits"/>; also
    /// added).
    /// </summary>
    void Answer(World world, SimCommand command, CharacterId id, IReadOnlyList<CharacterId> who, List<CharacterId> driven, List<Vehicle> moved)
    {
        _boarding.RemoveAll(b => b.Character == id);
        vehicles.Exits.Forget(id);
        vehicles.Repairs.Forget(id);
        vehicles.StopFilling(world, id);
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

        // Its own vehicle's inventory or ammo store is opened from the seat: the order goes on, the rider stays.
        if (command is Items.OpenContainerOrder open && (VehicleInventories.Owner(open.Fixture) == v.Id || VehicleAmmo.Owner(open.Fixture) == v.Id)) return;

        bool drives = v.Steers(seat.Seat);
        if (Attacked(command) is { } target && Attack(world, v, seat.Seat, target, who))
        {
            driven.Add(id);
            return;
        }

        if (command is StopCommand) TakeBack(world, v, seat.Seat);

        bool steering = command is MoveOrder or StopCommand;
        bool led = steering && who.Any(v.DrivenBy);   // one who drives it is told the same: the others stay as they are
        if (drives && command is MoveOrder && Refusal(v) is { } why) Refuse(world, v, why);   // it goes nowhere, and its driver keeps the seat
        else if (drives && command is MoveOrder onto && VehicleDeckRoutes.OwnDeck(v, onto.Target) && v.PlayerMove is not { Direct: true })
        {
            // A point on its own deck is where the order sends the others (its riders and cars on their way aboard, one selection): it stays.
            // Steered by a held button it is steered on: that point stops it.
        }
        else if (drives && command is MoveOrder)
        {
            if (!moved.Contains(v)) moved.Add(v);   // several of a team told at once
        }
        else if (drives && command is StopCommand) Stop(world, v);
        else if (!VehicleExits.MayLeave(world, v, seat.Seat, ordered: true) && !led)
        {
            if (drives) Moves.Withdraw(v);
            vehicles.Exits.Hold(world, id, v, OrderGiver.With(command, [id]));
        }
        else if (!led)
        {
            VehicleRiders.Leave(world, v, seat.Seat, slot, LeaveReason.Order);
            return;
        }

        driven.Add(id);
    }

    /// <summary>
    /// The player's attack on <paramref name="target"/>, to the rider of <paramref name="seat"/>. To whoever drives it is the vehicle's: all its
    /// gunners take the target, and the driver stays with the vehicle as it was, also when nobody aboard can shoot (the player is told, once for
    /// all of <paramref name="who"/> that drive it). To a gunner it is that one's stations'. False: it is neither's, and goes on as any other order.
    /// </summary>
    static bool Attack(World world, Vehicle v, int seat, CharacterId target, IReadOnlyList<CharacterId> who)
    {
        if (!v.Steers(seat)) return VehicleWeapons.Order(world, v, seat, target);

        if (!VehicleWeapons.Order(world, v, target) && who.First(v.DrivenBy) == v.Riders[seat])
            world.Post(Texts.Tr("{1} can't attack: nobody aboard works an armed weapon.", v.Definition.Text(v.Definition.Name)));
        return true;
    }

    /// <summary>
    /// A stop takes back what an attack order to the same rider set (<see cref="Attack"/>).
    /// </summary>
    static void TakeBack(World world, Vehicle v, int seat)
    {
        if (v.Steers(seat)) VehicleWeapons.Order(world, v, CharacterId.None);
        else VehicleWeapons.Order(world, v, seat, CharacterId.None);
    }

    /// <summary>
    /// Why <paramref name="v"/> takes no move order now, as the player is told (null: it takes one).
    /// </summary>
    internal static string? Refusal(Vehicle v)
    {
        var d = v.Definition;
        return !d.Operable ? VehicleSystem.LacksText(d)
            : d.Powerless ? VehicleSystem.PowerlessText(d)
            : v is { Broken: true, Aloft: false } ? Texts.Tr("{1} is broken and needs repair.", d.Text(d.Name))
            : VehicleSystem.DryText(v);
    }

    /// <summary>
    /// Why <paramref name="v"/>, which is <see cref="Vehicle.Tied"/>, takes no move order, as the player is told.
    /// </summary>
    internal static string TiedText(Vehicle v) => VehicleAnchors.Holding(v)
        ? Texts.Tr("{1} lies at anchor: weigh the anchor first.", v.Definition.Text(v.Definition.Name))
        : Texts.Tr("{1} is plugged in: unplug it first.", v.Definition.Text(v.Definition.Name));

    /// <summary>
    /// Tells the player why <paramref name="v"/> takes no move order: once for all those of a button held down.
    /// </summary>
    internal static void Refuse(World world, Vehicle v, string why)
    {
        if (v.Route.SinceOrder >= VehicleRoute.SteerGap) world.Post(why);
        v.Route.SinceOrder = 0;
    }

    /// <summary>
    /// The player's stop: <paramref name="v"/>'s order ends where it is (<see cref="VehicleRoute.Halt"/>; <see cref="VehicleColumns"/> stops its
    /// column with it).
    /// </summary>
    void Stop(World world, Vehicle v)
    {
        Moves.Withdraw(v);
        v.Claim?.End(ClaimEnd.Ordered);
        v.Route.Halt(v);
        vehicles.Combat.Ordered(world, v);
    }

    /// <summary>
    /// Whether the player's stop would end something: a mod has <paramref name="v"/> (<see cref="VehicleClaim"/>), or a move order takes it
    /// somewhere now (planned, waiting for its turn, on any of its stages): not under direct control, nor while the combat AI drives it, nor yet
    /// by one just given (<see cref="PlayerMoves"/>).
    /// </summary>
    public static bool Ordered(Vehicle v) => v.Claim is not null || VehicleConvoys.UnderWay(v) && !v.Route.Steering && !VehicleCombat.Drives(v);

    /// <summary>
    /// The character the player's order attacks or shoots at (null: it is no such order). A fight the game starts for its character is left to
    /// the rules for any order: it always names its source or its cause, which the player's Attack All, not marked as picked either, does not.
    /// </summary>
    static CharacterId? Attacked(SimCommand command) => command switch
    {
        Combat.AttackOrder attack when attack.Picked || attack is { Source: null, Cause: null } => attack.Target,
        Combat.ShootAtOrder shoot => shoot.Target,
        _ => null,
    };

    /// <summary>
    /// Sends each character that can sit walking to a free seat of the vehicle, in the seats' order, the first to <paramref name="wanted"/> when it
    /// is free (-1: the first free one); one already in the vehicle moves to <paramref name="wanted"/> at once (it stays where it is without one);
    /// one in another vehicle gets out first; those beyond the seats stay. Nobody boards a broken or overturned vehicle (the player is told).
    /// </summary>
    void StartBoarding(World world, IReadOnlyList<CharacterId> who, VehicleId vehicle, int wanted)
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
    void BoardCrew(World world, Vehicle v)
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
        foreach (int seat in afoot) _boarding.RemoveAll(b => b.Character == table.IdOf(crew[seat]));
        for (int seat = 0; seat < crew.Length; seat++)
            if (crew[seat] >= 0) MoveOver(world, v, seat, crew[seat]);
        foreach (int seat in afoot)
            if ((Free(v, seat, CharacterId.None) ? seat : FreeSeat(world, v, crew[seat], crew)) is >= 0 and var to) Send(world, v, to, crew[seat]);
    }

    /// <summary>
    /// The character in <paramref name="slot"/>, if it sits in <paramref name="v"/>, stays aboard (a held exit ends) and moves over to its own
    /// <paramref name="seat"/> (<see cref="BoardCrew"/>); one who is down stays where it is.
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
    void GiveSeats(World world, IReadOnlyList<CharacterId> who, VehicleId vehicle)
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

        _boarding.RemoveAll(b => b.Character == id);
        _boarding.Add(new Boarding(id, v.Id, seat));
        if (deck is not null) VehicleDecks.WalkTo(world, deck, slot, cold, cold.Deck!, WalkPoint(v, seat));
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
    void StartPutting(World world, IReadOnlyList<CharacterId> who, VehicleId vehicle, int seat)
    {
        if (vehicles.Find(vehicle) is not { } v || !VehicleRiders.Usable(v) || seat < 0 || seat >= v.Riders.Length || !Free(v, seat, CharacterId.None)) return;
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
    /// The move orders that wait (<see cref="PlayerMoves"/>) and the walks to a seat, each tick (serial): a walker that got near enough sits; one that stopped walking elsewhere, can no longer sit, or whose
    /// vehicle or seat went, gives up.
    /// </summary>
    public void Step(World world)
    {
        Moves.Step(world);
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

    public void Forget(VehicleId vehicle)
    {
        _boarding.RemoveAll(b => b.Vehicle == vehicle);
        Moves.Forget(vehicle);
    }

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

        Moves.Hash(ref hasher);
    }
}
