namespace VehicleFramework.Vehicles;

/// <summary>
/// The rules on getting out: nobody gets out of a vehicle going faster than <see cref="ExitSpeed"/>, and for
/// <see cref="GraceSeconds"/> after sitting down only the player's order gets a rider out (one getting in to flee is not pulled out by the fight
/// it flees; one still slow then is stuck and gets out to fight). A player's order that would get a rider out (any but the driving ones, a leave
/// order too) is held only while the vehicle is too fast, then the rider gets out and the order is given again; an order to the driver drops the
/// goal first, so the vehicle brakes. A passenger's order is held no longer than <see cref="OrderSeconds"/> (a vehicle rolling to its stop)
/// unless the vehicle stops for its driver's: one given on a long drive or in the air is dropped, not carried out at the journey's end. A leave
/// order waits however long. A rider in a fight stays seated meanwhile (<see cref="VehicleSystem"/>'s rider check). One gone, dead or carried off
/// still leaves at once; one who goes down while it waits loses its order and stays seated. A newer order to the rider replaces its held one. Not saved.
/// </summary>
internal sealed class VehicleExits
{
    /// <summary>
    /// The flat speed above which nobody gets out (units per second; 0.5 m/s).
    /// </summary>
    public const float ExitSpeed = 5;
    /// <summary>
    /// How long after sitting down a rider gets out only by the player's order (seconds).
    /// </summary>
    public const float GraceSeconds = 5;
    /// <summary>
    /// How long a passenger's order waits for a vehicle that does not stop for it (seconds).
    /// </summary>
    public const float OrderSeconds = 5;

    /// <summary>
    /// A rider waiting to get out of a vehicle, the order it carries out then (null: none, a leave order), whether it drives the vehicle
    /// (which stops for it) and the tick it was told.
    /// </summary>
    readonly record struct Held(CharacterId Character, VehicleId Vehicle, SimCommand? Order, bool Drives, long Since);

    /// <summary>
    /// The riders waiting to get out, in order of their orders.
    /// </summary>
    readonly List<Held> _held = [];

    /// <summary>
    /// The riders waiting to get out (for the state hash).
    /// </summary>
    public int Count => _held.Count;

    /// <summary>
    /// How long after its driver's last task the riders still stay for it (seconds): the tick an order ends and the one the combat AI takes
    /// the wheel are not the same, and a rider let out between them was out in the fight.
    /// </summary>
    public const float CommitSeconds = 1;

    /// <summary>
    /// Whether the driver of <paramref name="v"/> has a task now: told to go, going to its goal or standing for it (its turn in a column, the others, held
    /// up), taking its way off there (<see cref="Vehicle.Stops"/>), a mod having it (<see cref="VehicleClaim"/>), or the combat AI fighting it
    /// (<see cref="VehicleCombat.Holds"/>). One that is towed goes where the train's driver takes it.
    /// </summary>
    static bool Tasked(Vehicle v) => v.Head is var head
        && (head.Route.Goal is not null || head.Route.Final is not null || head.Stops || head.PlayerMove is not null || head.Claim is not null || VehicleCombat.Holds(head));

    /// <summary>
    /// Marks the tick if the driver of <paramref name="v"/> has a task (<see cref="Vehicle.CommittedTick"/>): every tick, before the riders are
    /// checked and after the driver drove.
    /// </summary>
    public static void Stamp(World world, Vehicle v)
    {
        if (Tasked(v)) v.CommittedTick = world.Tick;
    }

    /// <summary>
    /// Whether the driver of <paramref name="v"/> is still after an order: it has a task (<see cref="Tasked"/>) or had one less than
    /// <see cref="CommitSeconds"/> ago. The driver decides: until it has stopped there or gives up, nobody gets out for a reason of their own (a
    /// fight, a job, a repair), only by the player's order.
    /// </summary>
    public static bool Committed(World world, Vehicle v) =>
        Tasked(v) || Lingers(world, v);

    /// <summary>
    /// Whether the driver's last task ended less than <see cref="CommitSeconds"/> ago.
    /// </summary>
    public static bool Lingers(World world, Vehicle v) =>
        v.CommittedTick != long.MinValue && world.Tick - v.CommittedTick < CommitSeconds / world.TickSeconds;

    public static bool Moving(Vehicle v) => (!v.Held || v.Paused) && v.GroundSpeed > ExitSpeed || v.Airborne;

    /// <summary>
    /// Whether the rider of <paramref name="seat"/> may get out of <paramref name="v"/> now: the vehicle slow enough and, but for the player's
    /// order (<paramref name="ordered"/>), the rider seated longer than <see cref="GraceSeconds"/>, the driver after no order
    /// (<see cref="Committed"/>) and, a driver, not driving under direct control (<see cref="VehicleRoute.Steering"/>: the player has the
    /// wheel, however slow the vehicle is) nor drawing water (<see cref="VehicleWater"/>, which a job would cut short). Every way out but the
    /// player's order and being thrown asks this.
    /// </summary>
    public static bool MayLeave(World world, Vehicle v, int seat, bool ordered) =>
        !Moving(v) && (ordered || world.Tick - v.SeatedAt[seat] >= GraceSeconds / world.TickSeconds && !Committed(world, v) && !((v.Route.Steering || v.DrawsWater) && v.Steers(seat)));

    /// <summary>
    /// Holds <paramref name="character"/>, riding <paramref name="v"/>, by the player's order until it may get out (<see cref="MayLeave"/>), then
    /// gets it out and gives it <paramref name="order"/> (null: none, a leave order); a driver's vehicle drops its goal.
    /// </summary>
    public void Hold(World world, CharacterId character, Vehicle v, SimCommand? order)
    {
        Forget(character);
        bool drives = world.Characters.TryResolveNext(character, out int slot) && world.Characters.Cold(slot)?.Riding is { } seat
            && v.Steers(seat.Seat);
        _held.Add(new Held(character, v.Id, order, drives, world.Tick));
        if (drives)
        {
            v.Claim?.End(ClaimEnd.Ordered);
            v.Route.Halt(v);

            // One in the air lands first.
            if (v.Flight is { Airborne: true } flight) flight.LandAsked = true;
        }
    }

    /// <summary>
    /// Whether one of the player's riders waits to get out of <paramref name="vehicle"/> by the player's order.
    /// </summary>
    public bool Waiting(World world, VehicleId vehicle)
    {
        foreach (var h in _held)
            if (h.Vehicle == vehicle && world.Characters.TryResolveNext(h.Character, out int slot) && world.Characters.Cold(slot) is { IsPlayer: true })
                return true;

        return false;
    }

    /// <summary>
    /// Drops the held exit of <paramref name="character"/> (a newer order replaces it).
    /// </summary>
    public void Forget(CharacterId character) => _held.RemoveAll(h => h.Character == character);

    /// <summary>
    /// Drops the held exits from <paramref name="vehicle"/> (it was removed: its riders are out).
    /// </summary>
    public void Forget(VehicleId vehicle) => _held.RemoveAll(h => h.Vehicle == vehicle);

    /// <summary>
    /// Each held rider that may get out now (<see cref="MayLeave"/>) does and its order is given again at the next tick; one no longer in that
    /// vehicle is dropped, and so is a passenger's order that waited <see cref="OrderSeconds"/> for a vehicle no driver's held exit stops
    /// (serial phases).
    /// </summary>
    public void Step(World world, VehicleSystem vehicles)
    {
        var table = world.Characters;
        for (int k = 0; k < _held.Count;)
        {
            var h = _held[k];
            int seat = table.TryResolveNext(h.Character, out int slot) && table.Cold(slot)?.Riding is { } riding && riding.Vehicle == h.Vehicle
                ? riding.Seat
                : -1;
            var v = seat >= 0 ? vehicles.Find(h.Vehicle) : null;
            // One who went down while it waited takes no order: it stays seated until somebody carries it out.
            if (v is not null && table.Cold(slot) is { Medical.Incapacitated: true })
            {
                _held.RemoveAt(k);
                continue;
            }

            if (v is not null && !MayLeave(world, v, seat, ordered: true))
            {
                bool lapsed = h is { Order: not null, Drives: false } && world.Tick - h.Since >= OrderSeconds / world.TickSeconds
                    && !_held.Exists(o => o.Vehicle == v.Head.Id && o.Drives);
                if (lapsed) _held.RemoveAt(k);
                else k++;
                continue;
            }

            _held.RemoveAt(k);
            if (v is null) continue;

            VehicleRiders.Leave(world, v, seat, slot, table.Cold(slot) is { IsPlayer: true } ? LeaveReason.Order : LeaveReason.Woke);
            if (h.Order is { } order) world.Defer(order with { Tick = world.Tick + 1 });
        }
    }
}
