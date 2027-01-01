using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Why a mod no longer has a vehicle (<see cref="VehicleClaim.Ended"/>).
/// </summary>
public enum ClaimEnd : byte
{
    /// <summary>
    /// It still has it.
    /// </summary>
    None,
    /// <summary>
    /// The mod gave it up (<see cref="VehicleClaim.Release"/>).
    /// </summary>
    Released,
    /// <summary>
    /// The player told the vehicle something else: a move, a stop, to get its driver out, a flight mode, or another mod's order. A mod acting
    /// by itself leaves it alone then.
    /// </summary>
    Ordered,
    /// <summary>
    /// It can't go on: broken, out of fuel, without a driver, at anchor, plugged in, lying on its side, removed.
    /// </summary>
    Unable,
    /// <summary>
    /// The mod used it no more (<see cref="VehicleClaim.LapseSeconds"/>).
    /// </summary>
    Lapsed,
}

/// <summary>
/// A mod's hold on a vehicle (<see cref="VehicleSystem.Claim"/>): its driver goes where the mod says, and the combat AI leaves it alone (its
/// gunners fight as ever). Who has a vehicle (user): the player's order before a mod, a mod before the combat AI; so any order of the player's
/// ends the claim, and so does a vehicle that can't go on. Every call says whether the claim still holds; once it doesn't, they do nothing.
/// <para>
/// While it holds the crew stays aboard, as on a move order, and the player's speed limit is kept. A claim not used for
/// <see cref="LapseSeconds"/> ends by itself, but for one on its way by <see cref="DriveTo"/>: the engine stops a mod's system that throws for
/// good, and its vehicle must not go on forever. However a claim ends, the vehicle stops, unless it has a new order.
/// </para>
/// <para>
/// Serial phases only. Not saved, as no driver's route is: after a load the mod claims the vehicle again, by its id, which stays.
/// </para>
/// </summary>
public sealed class VehicleClaim
{
    /// <summary>
    /// How long a claim holds without being used (seconds of game time).
    /// </summary>
    public const float LapseSeconds = 1;

    readonly World _world;
    readonly VehicleSystem _system;
    readonly Vehicle _vehicle;
    long _used;
    /// <summary>
    /// The goal it was sent to last, as the mod gave it (the route's own is moved to where the vehicle fits); null: steered or standing.
    /// </summary>
    Vector3? _goal;

    internal VehicleClaim(World world, VehicleSystem system, Vehicle vehicle) => (_world, _system, _vehicle, _used) = (world, system, vehicle, world.Tick);

    /// <summary>
    /// The vehicle claimed.
    /// </summary>
    public VehicleId Vehicle => _vehicle.Id;

    /// <summary>
    /// Why the claim ended (<see cref="ClaimEnd.None"/>: it holds).
    /// </summary>
    public ClaimEnd Ended { get; private set; }

    /// <summary>
    /// Whether it is still on its way by <see cref="DriveTo"/>, the search for that way included. False once it got there or gave up: where it
    /// stands tells which.
    /// </summary>
    public bool Driving => Ended == ClaimEnd.None && _goal is not null && _vehicle.Route is { Goal: not null } or { Final: not null };

    /// <summary>
    /// Drives it straight at <paramref name="point"/> at <paramref name="speed"/> (units per second, 10 units a metre; its definition's top speed
    /// or more: all it makes; 0: it stands), backing with <paramref name="reverse"/>. No way is searched and nothing is gone round but other
    /// vehicles; it slows for a turn and for rough ground. An aircraft flies at <paramref name="height"/> over the ground (units; null: the
    /// height the player set), taking off for it, and never backs. Holds until the next call: a mod that steers does it every tick.
    /// </summary>
    public bool Steer(Vector3 point, float speed, bool reverse = false, float? height = null)
    {
        if (!Use()) return false;
        if (!float.IsFinite(point.LengthSquared()) || float.IsNaN(speed) || height is { } asked && !float.IsFinite(asked)) return Stop();

        if (_goal is not null) Halt();
        _vehicle.Route.Steer(point, new TacticalSteer(MathF.Max(0, speed), reverse));
        if (_vehicle.Flight is { } flight) flight.Tactic = new FlightTactic(height ?? _vehicle.CruiseHeight);
        return true;
    }

    /// <summary>
    /// Sends it to <paramref name="goal"/> as a click of the player's does: its way is searched, it drives round what stands there, onto decks
    /// too, and an aircraft lands or hovers there by its flight mode. Given once; the same goal again only keeps the claim, also when the
    /// vehicle got there or gave up (<see cref="Driving"/>): after a <see cref="Stop"/> it sets off again.
    /// </summary>
    public bool DriveTo(Vector3 goal)
    {
        if (!Use()) return false;
        if (!float.IsFinite(goal.LengthSquared())) return Stop();
        if (_goal == goal) return true;

        _goal = goal;
        VehicleConvoys.Send(_world, _system, [_vehicle], goal, ++_system.LastConvoy);
        return true;
    }

    /// <summary>
    /// Stops it where it is (an aircraft hovers), the claim still held.
    /// </summary>
    public bool Stop()
    {
        if (!Use()) return false;

        // Once: a hull taking its way off would start over.
        if (_goal is not null || _vehicle.Route.Goal is not null) Halt();
        return true;
    }

    /// <summary>
    /// Gives it up: it stops, free for the player and the combat AI.
    /// </summary>
    public void Release() => End(ClaimEnd.Released);

    /// <summary>
    /// Whether the claim holds, which it then does for <see cref="LapseSeconds"/> more.
    /// </summary>
    bool Use()
    {
        if (Ended != ClaimEnd.None) return false;

        _used = _world.Tick;
        return true;
    }

    /// <summary>
    /// Each tick before anybody drives: ended when the vehicle can't go on (a player's driver is told why, but for a breakdown, which is told
    /// anyway) or the mod left it.
    /// </summary>
    internal void Step()
    {
        if (!_vehicle.Able)
        {
            End(ClaimEnd.Unable);
            if (!_vehicle.Broken && VehicleOrders.Refusal(_vehicle) is { } why) _system.Refuse(_world, _vehicle, why);
        }
        else if (Driving) _used = _world.Tick;
        else if ((_world.Tick - _used) * _world.TickSeconds > LapseSeconds) End(ClaimEnd.Lapsed);
    }

    /// <summary>
    /// Ends it for <paramref name="why"/>, the vehicle stopped; nothing for one that has ended.
    /// </summary>
    internal void End(ClaimEnd why)
    {
        if (Ended != ClaimEnd.None) return;

        Halt();
        (Ended, _vehicle.Claim) = (why, null);
    }

    /// <summary>
    /// Its way is over, and what it was sent by (<see cref="VehicleConvoys.Send"/>) with it: the column would drive it on.
    /// </summary>
    void Halt()
    {
        _goal = null;
        _system.Columns.Forget(_vehicle);
        _vehicle.Convoy = 0;
        _vehicle.Route.Halt(_vehicle);
    }

    internal void Hash(ref StateHasher hasher)
    {
        hasher.Add(_used);
        hasher.Add(_goal ?? Vector3.Zero);
        if (_vehicle.Route.Tactic is not { } steer) return;

        hasher.Add(steer.Speed);
        hasher.Add(steer.Reverse);
        hasher.Add(_vehicle.Flight?.Tactic?.Height ?? 0);
    }
}
