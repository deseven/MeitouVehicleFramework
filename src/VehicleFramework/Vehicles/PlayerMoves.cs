using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A move order of the player's to the vehicles it moves, as long as it waits or they are under direct control by it (<see cref="PlayerMoves"/>).
/// </summary>
internal sealed class PlayerMove(IEnumerable<Vehicle> vehicles)
{
    public readonly List<Vehicle> Vehicles = [.. vehicles];
    /// <summary>
    /// The point the last of the button's orders named.
    /// </summary>
    public Vector3 Target;
    /// <summary>
    /// The player's seconds (<see cref="VehicleSystem.ClockSpeed"/>) since the first and since the last of the button's orders.
    /// </summary>
    public float Age, Quiet;
    /// <summary>
    /// Whether it is a held button: its vehicles are under direct control (<see cref="VehicleRoute.Steering"/>). Else it waits.
    /// </summary>
    public bool Direct;
}

/// <summary>
/// The player's move orders on their way to the vehicles. The game gives them as long as the right button is down, one a tick, so a click is
/// some in a row too, and which it is shows only later (decided with the user): until then nothing is planned nor steered, and the vehicles go on
/// with what they were doing. No more orders for <see cref="ClickSeconds"/>: a click, planned and driven as a whole
/// (<see cref="VehicleConvoys.Send"/>). Still coming after <see cref="HoldSeconds"/>: direct control, nothing planned any more, for as long as
/// they come; none for <see cref="ClickSeconds"/> and the vehicles stop, but pressed again within <see cref="VehicleRoute.SteerGap"/> it goes on without a new wait. Only the combat AI lets go of its vehicle
/// at the first order (<see cref="VehicleCombat.Sent"/>). Serial; not saved.
/// </summary>
internal sealed class PlayerMoves(VehicleSystem vehicles)
{
    /// <summary>
    /// How long no order of a button must have come for it to be let go, and how long they must have come for it to be held (the player's
    /// seconds, <see cref="VehicleSystem.ClockSpeed"/>).
    /// </summary>
    public const float ClickSeconds = 0.15f, HoldSeconds = 0.5f;

    /// <summary>
    /// The moves, in the order they came.
    /// </summary>
    readonly List<PlayerMove> _moves = [];

    /// <summary>
    /// A move order to <paramref name="moved"/>, all of them able to go.
    /// </summary>
    public void Take(World world, IReadOnlyList<Vehicle> moved, Vector3 target)
    {
        foreach (var v in moved)
        {
            v.Route.SinceOrder = 0;
            vehicles.Combat.Sent(world, v);
        }

        bool direct = moved.All(v => v.PlayerMove is { Direct: true });
        if (moved[0].PlayerMove is not { } move || move.Vehicles.Count != moved.Count || !moved.All(move.Vehicles.Contains))
        {
            foreach (var v in moved) Withdraw(v);
            move = new PlayerMove(moved) { Direct = direct };
            foreach (var v in moved) v.PlayerMove = move;
            _moves.Add(move);
        }

        (move.Target, move.Quiet) = (target, 0);
        move.Direct |= move.Age >= HoldSeconds;
        if (!move.Direct) return;

        foreach (var v in moved) v.Claim?.End(ClaimEnd.Ordered);
        VehicleConvoys.Send(world, vehicles, moved, target, ++vehicles.LastConvoy, steer: true);
        VehicleBoiler.Tell(world, moved, together: false);
    }

    /// <summary>
    /// The clicks carried out and the buttons let go, each tick.
    /// </summary>
    public void Step(World world)
    {
        float dt = vehicles.PlayerSeconds(world);
        for (int k = 0; k < _moves.Count;)
        {
            var move = _moves[k];
            (move.Age, move.Quiet) = (move.Age + dt, move.Quiet + dt);
            if (move.Quiet < (move.Direct ? VehicleRoute.SteerGap : ClickSeconds))
            {
                k++;
                continue;
            }

            _moves.RemoveAt(k);
            foreach (var v in move.Vehicles) v.PlayerMove = null;
            if (!move.Direct) Drive(world, move);
        }
    }

    /// <summary>
    /// Sends <paramref name="move"/>'s vehicles off, but for those that lost their driver or their means to go while it waited.
    /// </summary>
    void Drive(World world, PlayerMove move)
    {
        var moved = new List<Vehicle>();
        foreach (var v in move.Vehicles)
        {
            if (v.Destroyed || v.Driver.IsNone) continue;

            if (VehicleOrders.Refusal(v) is { } why) world.Post(why);
            else moved.Add(v);
        }

        if (moved.Find(v => v.Tied) is { } tied)
        {
            world.Post(VehicleOrders.TiedText(tied));
            return;
        }

        foreach (var v in moved) v.Claim?.End(ClaimEnd.Ordered);
        if (moved.Count == 0) return;

        VehicleConvoys.Send(world, vehicles, moved, move.Target, ++vehicles.LastConvoy);
        VehicleBoiler.Tell(world, moved, together: true);
    }

    /// <summary>
    /// Takes <paramref name="v"/> out of the move it waits for or is steered by (stopped, told something else, gone).
    /// </summary>
    public void Withdraw(Vehicle v)
    {
        if (v.PlayerMove is not { } move) return;

        v.PlayerMove = null;
        move.Vehicles.Remove(v);
        if (move.Vehicles.Count == 0) _moves.Remove(move);
    }

    /// <summary>
    /// Takes the vehicle <paramref name="id"/> out of its move: it was removed.
    /// </summary>
    public void Forget(VehicleId id)
    {
        if (_moves.SelectMany(m => m.Vehicles).FirstOrDefault(v => v.Id == id) is { } gone) Withdraw(gone);
    }

    public void Hash(ref StateHasher hasher)
    {
        hasher.Add(_moves.Count);
        foreach (var move in _moves)
        {
            foreach (var v in move.Vehicles) hasher.Add(v.Id.Value);
            hasher.Add(move.Target);
            hasher.Add(move.Age);
            hasher.Add(move.Quiet);
            hasher.Add(move.Direct);
        }
    }
}
