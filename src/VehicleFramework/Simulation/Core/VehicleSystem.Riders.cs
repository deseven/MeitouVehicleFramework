using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Who sits in the seats: taking a seat and leaving it, when a rider gets out by itself, and how one comes off a vehicle that moves.
/// </summary>
public sealed partial class VehicleSystem
{
    /// <summary>
    /// Seats <paramref name="character"/> in seat <paramref name="seat"/> of vehicle <paramref name="id"/> at once (-1: the first free one in the
    /// seats' order); false when the vehicle or seat is gone or taken, or the character cannot sit (serial phases).
    /// </summary>
    public bool Seat(World world, VehicleId id, CharacterId character, int seat = -1)
    {
        bool seated = Seat(world, id, character, seat, tell: true);
        Changes();
        return seated;
    }

    /// <summary>
    /// <see cref="Seat(World, VehicleId, CharacterId, int)"/>, the listeners told only when <paramref name="tell"/> (not for a save's riders,
    /// who are put back as they sat: one who is down too).
    /// </summary>
    bool Seat(World world, VehicleId id, CharacterId character, int seat, bool tell)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (Find(id) is not { } v || !VehicleRiders.Usable(v)) return false;
        if (!world.Characters.TryResolveNext(character, out int slot)) return false;
        if (!(tell ? VehicleRiders.CanSit(world, slot) : VehicleRiders.CanBePut(world, slot) && world.Characters.Cold(slot)!.CarriedBy.IsNone)) return false;

        var cold = world.Characters.Cold(slot)!;
        if (seat < 0) seat = Enumerable.Range(0, v.Riders.Length).FirstOrDefault(s => v.Riders[s].IsNone && VehicleRiders.Takes(v, s, cold), -1);
        if (seat < 0 || seat >= v.Riders.Length || !v.Riders[seat].IsNone || !VehicleRiders.Takes(v, seat, cold)) return false;

        VehicleRiders.Seat(world, v, seat, slot, tell);
        return true;
    }

    /// <summary>
    /// Puts <paramref name="character"/> out of its seat, beside its vehicle (serial phases); false when it sits in none.
    /// </summary>
    public bool Unseat(World world, CharacterId character)
    {
        bool unseated = Unseat(world, character, LeaveReason.Other);
        Changes();
        return unseated;
    }

    /// <summary>
    /// <see cref="Unseat(World, CharacterId)"/> for <paramref name="why"/>.
    /// </summary>
    internal bool Unseat(World world, CharacterId character, LeaveReason why)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!world.Characters.TryResolveNext(character, out int slot) || world.Characters.Cold(slot)?.Riding is not { } riding) return false;
        if (Find(riding.Vehicle) is not { } v) return false;

        VehicleRiders.Leave(world, v, riding.Seat, slot, why);
        return true;
    }

    /// <summary>
    /// The tilt of vehicle <paramref name="id"/> without its yaw (its turn = this after the yaw about up its riders face), what its riders lean by; null when it is gone.
    /// </summary>
    public Quaternion? LeanOf(VehicleId id) =>
        Find(id) is { } v ? v.Rotation * Quaternion.Conjugate(Quaternion.CreateFromAxisAngle(Vector3.UnitY, v.Yaw)) : null;

    public void HitLanding(World world, ref Combat.PendingHit hit)
    {
        VehicleSieges.Shut(world, ref hit);
        if (!hit.Cancelled) VehicleRiders.Crossfire(world, ref hit);
    }

    /// <summary>
    /// Whether a fighter may take on a target (the engine's ask, on any thread): while a station's operator chooses its target, only one of
    /// its stations can bear on (<see cref="VehicleWeapons.Bearable"/>); else not a rider who may not fight where it sits
    /// (<see cref="VehicleRiders.MayFight"/>).
    /// </summary>
    public bool Allows(World world, in Combat.EngageAsk ask)
    {
        if (_weapons.Bearable(world, ask) is { } bearable) return bearable;
        if (!world.Characters.TryResolveNext(ask.Attacker, out int slot) || world.Characters.Cold(slot) is not { } cold) return true;

        // A target choice of one at a weapon station is the station's (the game's turret choice asks in the operator's name): a driver
        // starts no fight of its own, so no other choice of its comes here while it drives.
        return ask.Kind == Meitou.Simulation.Combat.EngageKind.Choice && cold.Riding is { } seat && Find(seat.Vehicle) is { } v && v.Mans(seat.Seat)
            || VehicleRiders.MayFight(world, cold);
    }

    /// <summary>
    /// A rider that is gone, dead or carried off leaves its seat at once (a gone one's seat is freed); one who is down stays where it sits
    /// (<see cref="VehicleRiders.KeepsDown"/>; out of a walking seat it leaves too) and does
    /// nothing there, as an animal (<see cref="Vehicle.Passive"/>). One in an open seat
    /// (<see cref="SeatDefinition.Secured"/>) is thrown out once the vehicle rolls past its side, one who is down there already past
    /// <see cref="VehicleRiders.LimpTilt"/> (<see cref="VehicleThrows.Roll"/>); every other rider of a vehicle
    /// that broke or lies overturned (<see cref="VehicleRiders.Usable"/>) stays seated while it still slides or tumbles and gets out once it is
    /// slower than <see cref="VehicleExits.ExitSpeed"/>. One in a fight gets out once it may (<see cref="VehicleExits.MayLeave"/>: the vehicle slow
    /// and the rider past its boarding grace), but one who works a weapon station (<see cref="Vehicle.Mans"/>) fights from it, and one whose
    /// vehicle is told to keep out of fights (<see cref="VehicleCombat.Kept"/>) stays. One the chooser started on another job
    /// of its list gets out so too. One who may not fight where it sits (<see cref="VehicleRiders.MayFight"/>: a busy driver, one shut in without a crossbow
    /// while the vehicle is under way) stops fighting. One not the player's who comes to in its seat gets out once it may.
    /// </summary>
    void CheckRiders(World world, Vehicle v)
    {
        var table = world.Characters;
        bool wrecked = !VehicleRiders.Usable(v) && v.GroundSpeed <= VehicleExits.ExitSpeed && !v.Airborne;
        bool upturned = VehicleRiders.Upturned(v), tilted = VehicleRiders.Tilted(v);
        for (int s = 0; s < v.Riders.Length; s++)
        {
            if (v.Riders[s].IsNone) continue;

            bool found = table.TryResolveNext(v.Riders[s], out int slot);
            var cold = found ? table.Cold(slot) : null;
            bool mine = cold is { Riding: { } r, CarriedBy.IsNone: true } && r.Vehicle == v.Id && r.Seat == s && table.Next[slot].Alive;
            bool down = mine && cold!.Medical is { Incapacitated: true };
            bool seated = mine && (!down || cold!.Medical is { Dead: false } && VehicleRiders.KeepsDown(v, s));
            var place = v.Definition.Seats[s];
            if (seated) Settle(world, v, s, cold!);
            if (seated && !place.Secured && Throws.Swamped(world, v, s, slot, cold!)) continue;
            if (seated && !place.Secured && (upturned || down && tilted))
            {
                Throws.Roll(world, v, s, slot, cold!);
                continue;
            }

            // A fight it may no longer go on with from its seat (its vehicle set off) ends: it starts none there either.
            if (seated && !down && cold!.InCombat && table.Next[slot].Task == (byte)Movement.CharacterTask.Attack && !VehicleRiders.MayFight(world, cold))
                Ai.TaskStart.Stand(table, slot);

            bool gunner = v.Mans(s);
            // One whose list has a job to do elsewhere (not its seat's) gets out for it as for a fight, once it may.
            bool called = seated && !down && cold!.Running is { Source: Ai.TaskSource.Job, Implicit: false } job && job.Row != VehicleSeatJobs.Type;
            bool fights = seated && !down && cold!.InCombat && !gunner && !VehicleCombat.Kept(v);
            if (fights && v.Steers(s)) VehicleWater.Stop(v);
            // Nobody gets out to fight or for a job while the driver is after an order, the combat AI's included (MayLeave).
            bool leaves = (called || fights) && VehicleExits.MayLeave(world, v, s, ordered: false);
            bool stays = !wrecked && seated && !leaves;
            if (stays) continue;

            // Out of one in the air (dead): it falls from its seat.
            int own = found && cold?.Riding?.Vehicle == v.Id ? slot : -1;
            var why = !mine ? LeaveReason.Gone : !seated ? LeaveReason.Down : !leaves ? LeaveReason.Wrecked : called ? LeaveReason.Job : LeaveReason.Fight;
            if (own >= 0 && v.Aloft) Throws.Drop(world, v, s, own, cold!, why);
            else VehicleRiders.Leave(world, v, s, own, why);
        }
    }

    /// <summary>
    /// What the rider of <paramref name="seat"/> is there now: whether it does anything from it (<see cref="Vehicle.Passive"/>; the last who
    /// drove going down drops the goal, and one not the player's who comes to gets out once it may) and whether the seat keeps the weather off
    /// it (<see cref="VehicleShelter"/>; a component may have closed or opened it).
    /// </summary>
    void Settle(World world, Vehicle v, int seat, CharacterCold cold)
    {
        var place = v.Definition.Seats[seat];
        VehicleShelter.Set(world, v, seat, v.Riders[seat], place is { Sheltered: true, Walks: false });
        bool passive = !VehicleRiders.Acts(cold);
        VehicleRiders.Rest(cold, cold.Medical is { Incapacitated: true } && VehicleRiders.KeepsDown(v, seat));
        if (passive == v.Passive[seat]) return;

        v.Passive[seat] = passive;
        if (passive && v.Definition.Drives(seat) && v.Driver.IsNone) v.Route.Set(null);
        if (!passive && !cold.IsPlayer) Exits.Hold(world, v.Riders[seat], v, null);
    }

    internal FlightFalls Falls { get; } = new();

    /// <summary>
    /// The water as <paramref name="v"/>'s riders meet it: a hull's with its share of the waves (as its own forces read it), flat at the world's
    /// level for anything else.
    /// </summary>
    internal HullSea.Water WaterOf(World world, Vehicle v) =>
        v.Definition.Medium == VehicleMedium.Water ? HullSea.For(v, Waves, world.Tick, world.TickSeconds) : HullSea.Water.Flat;
}
