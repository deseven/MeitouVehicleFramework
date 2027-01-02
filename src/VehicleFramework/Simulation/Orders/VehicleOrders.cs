using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Player;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The player's orders to riders. Each tick's commands pass here before the systems take them:
/// a move order to a driver is its vehicle's (<see cref="PlayerMoves"/>) and goes no further for it; any other order makes a rider get out first and then carry it out
/// (once it may get out, <see cref="VehicleExits"/>);
/// an order to open a vehicle's storage or ammo store opens it for one of them wherever it is (<see cref="OpenStore"/>);
/// a <see cref="BoardOrder"/>, a <see cref="BoardCrewsOrder"/> or a <see cref="SeatBodyOrder"/> sends its characters walking to a seat
/// (<see cref="VehicleBoarding"/>); a <see cref="LeaveVehicleOrder"/> only gets its riders out; an attack (or shoot-at) order to one who works a weapon station is its stations'
/// target and keeps it seated, and one to whoever drives is the whole crew's and never gets the driver out (decided with the user:
/// <see cref="Attack"/>). An order to a passenger of a closed deck walks it on the deck or is dropped
/// (<see cref="DeckOrders.Order"/>); a board order seats it at once.
/// </summary>
internal sealed class VehicleOrders(VehicleSystem vehicles)
{
    /// <summary>
    /// The move orders on their way to the vehicles.
    /// </summary>
    public PlayerMoves Moves { get; } = new(vehicles);

    /// <summary>
    /// The characters on their way to a seat.
    /// </summary>
    public VehicleBoarding Boarding { get; } = new(vehicles);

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
        changed = Given(world, command);
        if (changed) return null;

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
    /// Carries out a command of the framework's own to characters or to their vehicle (false: it is none).
    /// </summary>
    bool Given(World world, SimCommand command)
    {
        switch (command)
        {
            case BoardOrder board:
                Boarding.Start(world, Recipients(world, board.Characters), board.Vehicle, board.SeatIndex);
                return true;
            case BoardCrewsOrder crews:
                foreach (var id in crews.Vehicles.Distinct())
                    if (vehicles.Find(id) is { } v) Boarding.StartCrew(world, v);
                return true;
            case SeatJobOrder { SeatIndex: SeatJobOrder.Each } jobs:
                Boarding.GiveSeats(world, Recipients(world, jobs.Characters), jobs.Vehicle);
                return true;
            case SeatJobOrder job:
                vehicles.SeatJobs.Give(world, Recipients(world, job.Characters), job.Vehicle, job.SeatIndex);
                return true;
            case SeatBodyOrder put:
                Boarding.StartPutting(world, Recipients(world, put.Characters), put.Vehicle, put.SeatIndex);
                return true;
            case EngineerJobOrder engineer:
                foreach (var cold in Workers(world, engineer.Characters))
                    Production.PermaJobs.Give(cold, TaskType.JobBuilder, Production.PermaJob.Untargeted(TaskType.JobBuilder));
                return true;
            case RepairVehicleOrder repair:
                vehicles.Repairs.Order(world, Recipients(world, repair.Characters), repair.Vehicle);
                return true;
            case RefuelVehicleOrder refuel:
                vehicles.Refuels.Order(world, Recipients(world, refuel.Characters), refuel.Vehicle);
                return true;
            case RefuelJobOrder job:
                GiveJob(world, job.Characters, Refill.Fuel);
                return true;
            case RefillVehicleOrder refill:
                vehicles.Refills.Order(world, Recipients(world, refill.Characters), refill.Vehicle);
                return true;
            case RefillJobOrder job:
                GiveJob(world, job.Characters, Refill.Boilers);
                return true;
            case StopVehicle stop:
                if (vehicles.Find(stop.Vehicle) is { } stopped) Halt(world, stopped);
                return true;
            case LeaveVehicleOrder leave:
                foreach (var id in Recipients(world, leave.Characters)) Leave(world, id);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// The player's stop of <paramref name="v"/> itself, whoever drives it: what it was ordered to do ends, and one in the air set to land lands.
    /// </summary>
    void Halt(World world, Vehicle v)
    {
        bool ordered = Ordered(v);
        if (v.PlayerMove is { Direct: false }) Moves.Withdraw(v);
        if (!ordered) return;

        Stop(world, v);
        if (v.Flight is { Airborne: true, Mode: FlightMode.Land } flight) flight.LandAsked = true;
    }

    /// <summary>
    /// The player's living characters among <paramref name="named"/> (the selection when it names nobody): who can have a job.
    /// </summary>
    static IEnumerable<CharacterCold> Workers(World world, IReadOnlyList<CharacterId> named)
    {
        foreach (var id in Recipients(world, named))
            if (world.Characters.TryResolveNext(id, out int slot) && world.Characters.Next[slot].Alive && world.Characters.Cold(slot) is { IsPlayer: true } cold)
                yield return cold;
    }

    /// <summary>
    /// Gives the job of <paramref name="work"/> to those of the player's among <paramref name="named"/> (the selection when it names nobody).
    /// </summary>
    static void GiveJob(World world, IReadOnlyList<CharacterId> named, Refill work)
    {
        foreach (var cold in Workers(world, named)) Production.PermaJobs.GiveOffered(cold, work.Type, work.Site);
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
            vehicles.Throws.Drop(world, v, riding!.Seat, slot, table.Cold(slot)!, LeaveReason.Order);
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
        Boarding.Forget(id);
        vehicles.Exits.Forget(id);
        vehicles.Repairs.Forget(id);
        vehicles.StopFilling(world, id);
        if (!world.Characters.TryResolveNext(id, out int slot)) return;

        // On a closed deck: the order walks it there, or is dropped.
        if (world.Characters.Cold(slot) is { Deck: { } place } aboard && vehicles.Find(place.Vehicle) is { } deck)
        {
            if (DeckOrders.Order(world, deck, slot, aboard, place, command, who)) driven.Add(id);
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
        bool led = steering && who.Any(v.Head.DrivenBy);   // one who drives it, or its train, is told the same: the others stay as they are
        if (led && v.Towed)
        {
            driven.Add(id);
            return;
        }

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
    internal static string TiedText(Vehicle v)
    {
        string name = v.Definition.Text(v.Definition.Name);
        if (VehicleAnchors.Holding(v)) return Texts.Tr("{1} lies at anchor: weigh the anchor first.", name);
        if (v.Coupling is { Ahead.Definition: var ahead }) return Texts.Tr("{1} is attached to {2}: detach it first.", name, ahead.Text(ahead.Name));

        var plugged = (v.PluggedIn ?? v).Definition;
        return Texts.Tr("{1} is plugged in: unplug it first.", plugged.Text(plugged.Name));
    }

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
    /// The move orders that wait (<see cref="PlayerMoves"/>) and the walks to a seat (<see cref="VehicleBoarding"/>), each tick (serial).
    /// </summary>
    public void Step(World world)
    {
        Moves.Step(world);
        Boarding.Step(world);
    }

    public void Forget(VehicleId vehicle)
    {
        Boarding.Forget(vehicle);
        Moves.Forget(vehicle);
    }

    public void Hash(ref StateHasher hasher)
    {
        Boarding.Hash(ref hasher);
        Moves.Hash(ref hasher);
    }
}
