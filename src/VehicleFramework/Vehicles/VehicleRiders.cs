using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Characters in seats: seating one, keeping it at its seat as the vehicle moves, and putting it out beside the vehicle.
/// Serial phases only.
/// </summary>
internal static class VehicleRiders
{
    /// <summary>
    /// How far beside the body a character gets out (units past the body's side).
    /// </summary>
    const float OutGap = 6;
    /// <summary>
    /// The flat speeds (units per second) over which a still vehicle starts to count as moving for its seats' clips, and under which a moving
    /// one stops (<see cref="SeatDefinition.MovingClip"/>), and how long the other state must last before it counts (seconds): no flicker at
    /// walking pace or while a car rocks at a stop.
    /// </summary>
    const float MovingStartSpeed = 10, MovingStopSpeed = 5, MovingChangeSeconds = 0.5f;

    /// <summary>
    /// Whether <paramref name="v"/>'s seats can be used: not broken and not overturned; riders leave one that is not once
    /// it is slow, and nobody boards it until it is repaired or recovered. A balanced one that lies fallen can: taking a seat stands it up.
    /// </summary>
    public static bool Usable(Vehicle v) => !v.Broken && (!Overturned(v) || v.Definition.Balance is not null || v.Walk is { Fallen: true, Rises: true });

    /// <summary>
    /// Whether <paramref name="v"/> lies overturned: on its side or upside down (its up under <see cref="VehicleRecovery.UprightLeast"/>, the
    /// Recover row's limit). A walker on its feet never does: it leans with the hillside it stands on.
    /// </summary>
    public static bool Overturned(Vehicle v) => v.Walk is not { Fallen: false } && Vector3.Transform(Vector3.UnitY, v.Rotation).Y < VehicleRecovery.UprightLeast;

    /// <summary>
    /// Whether <paramref name="v"/> has rolled past its side (its up pointing below the horizon): an open seat's rider falls out
    /// (<see cref="SeatDefinition.Secured"/>).
    /// </summary>
    public static bool Upturned(Vehicle v) => Vector3.Transform(Vector3.UnitY, v.Rotation).Y < 0;

    /// <summary>
    /// The tilt past which one who is down falls out of an open seat (degrees from upright; the planners keep to slopes well under it).
    /// </summary>
    public const float LimpTilt = 45;
    static readonly float LimpUp = MathF.Cos(LimpTilt * MathF.PI / 180);

    /// <summary>
    /// Whether <paramref name="v"/> is tilted past <see cref="LimpTilt"/>.
    /// </summary>
    public static bool Tilted(Vehicle v) => Vector3.Transform(Vector3.UnitY, v.Rotation).Y < LimpUp;

    /// <summary>
    /// Whether <paramref name="cold"/> sits shut in: in a held seat (<see cref="SeatDefinition.Secured"/>, not a walking one), where nobody
    /// strikes it and it strikes nobody. Only reads: any thread outside the vehicles' own step.
    /// </summary>
    public static bool ShutIn(World world, CharacterCold cold) =>
        cold.Riding is { } seat && world.SystemOf<VehicleSystem>()?.Find(seat.Vehicle) is { } v
        && seat.Seat < v.Definition.Seats.Count && v.Definition.Seats[seat.Seat] is { Secured: true, Walks: false };

    /// <summary>
    /// A bolt about to land (<see cref="Meitou.Simulation.Combat.ICombatHitFilter"/>) on somebody aboard the same vehicle as its shooter (seated
    /// or on its deck), or a vehicle of its group (<see cref="VehicleCombat.Together"/>), that was not aimed at them flies on: a carried turret's
    /// muzzle sits among the other seats, and a bolt's deviation put it into a neighbour's body. An aimed one (an enemy boarder) lands, and so does one into an ally on foot, as in the game.
    /// </summary>
    public static void Crossfire(World world, ref Meitou.Simulation.Combat.PendingHit hit)
    {
        if (hit.Source != Meitou.Simulation.Combat.CombatHitSource.Projectile || hit.Intended) return;

        var table = world.Characters;
        if (!table.TryResolveNext(hit.Attacker, out int a) || !table.TryResolveNext(hit.Victim, out int d)) return;
        if (Aboard(table.Cold(a)) is not { } shooter || Aboard(table.Cold(d)) is not { } struck) return;
        if (shooter == struck || world.SystemOf<VehicleSystem>() is { } vehicles && vehicles.Find(shooter) is { } from && vehicles.Find(struck) is { } to
            && VehicleCombat.Together(from, to)) hit.Cancelled = true;
    }

    static VehicleId? Aboard(CharacterCold? cold) => cold?.Riding?.Vehicle ?? cold?.Deck?.Vehicle;

    /// <summary>
    /// Whether <paramref name="v"/> keeps its driver busy: under way or in the air, with somewhere to go, told to go, steered by the player or a mod,
    /// or being stopped.
    /// </summary>
    public static bool Driven(Vehicle v) =>
        VehicleExits.Moving(v) || v.Route.Goal is not null || v.Route.Steering || v.Stops || v.PlayerMove is not null || v.Claim is not null || VehicleCombat.Holds(v);

    /// <summary>
    /// Whether <paramref name="cold"/> may fight where it is. One who drives a vehicle that keeps it busy (<see cref="Driven"/>) does not,
    /// with any weapon: it fights once the vehicle stands, as the others do. One shut in a held seat (<see cref="ShutIn"/>) of a vehicle too
    /// fast to get out of fights only with a crossbow it may shoot (the ranged order; one who mans a turret has that, <see cref="Vehicle.Mans"/>): it strikes nobody
    /// from there and cannot get out to. Everyone else may: on foot, in an open seat, a walker, and any rider of a standing vehicle, who gets
    /// out for it (<see cref="VehicleExits.MayLeave"/>). Only reads: any thread outside the vehicles' own step.
    /// </summary>
    public static bool MayFight(World world, CharacterCold cold)
    {
        if (cold.Riding is not { } seat || world.SystemOf<VehicleSystem>()?.Find(seat.Vehicle) is not { } v) return true;
        if (seat.Seat >= v.Definition.Seats.Count || v.Definition.Seats[seat.Seat] is not { Walks: false } place) return true;
        if (v.Steers(seat.Seat) && Driven(v)) return false;
        // Under the combat AI, or told to keep out of fights, a held seat's rider stays in, as in one under way.
        if (!place.Secured || !VehicleExits.Moving(v) && !VehicleCombat.Holds(v) && !VehicleCombat.Kept(v)) return true;

        return v.Mans(seat.Seat) || cold.Fighter?.Crossbow is not null && Player.Orders.RangedMode(cold);
    }

    /// <summary>
    /// Whether the character in <paramref name="slot"/> may take a seat: alive, awake, on its own feet, not held, carried or carrying, and in no seat.
    /// </summary>
    public static bool CanSit(World world, int slot) =>
        world.Characters.Next[slot].Alive
        && world.Characters.Cold(slot) is { Riding: null, IsImprisoned: false, CarriedBy.IsNone: true, Carrying.IsNone: true } cold
        && cold.InSomething == Locks.HeldState.None && cold.Medical is not { Incapacitated: true };

    /// <summary>
    /// Whether the character in <paramref name="slot"/> may be put in a seat by another (<see cref="SeatBodyOrder"/>) or by a save: alive, awake
    /// or not, in no seat and not locked up or in a bed (a save's rider who was down still rests, <see cref="Rest"/>); who carries it is the
    /// caller's to look at.
    /// </summary>
    public static bool CanBePut(World world, int slot) =>
        world.Characters.Next[slot].Alive
        && world.Characters.Cold(slot) is { Riding: null, IsImprisoned: false, Medical: not { Dead: true } } cold
        && (cold.InSomething == Locks.HeldState.None || Resting(cold));

    /// <summary>
    /// Whether <paramref name="cold"/> rests as a seat's downed rider does: in the engine's bed state with no bed.
    /// </summary>
    static bool Resting(CharacterCold cold) => cold is { InSomething: Locks.HeldState.Bed, InWhat: null };

    /// <summary>
    /// One who is down in a seat rests there as the engine's bed occupant does (<paramref name="on"/>; off: no more): the engine makes every
    /// other downed character a ragdoll, which falls out of its seat, and poses one in a bed by its held clip, which is the seat's. It is
    /// in no bed (<c>InWhat</c> stays null), so the engine's own way out of a bed (an order, somebody lifting it) only clears the state.
    /// </summary>
    public static void Rest(CharacterCold cold, bool on)
    {
        if (on && cold.InSomething == Locks.HeldState.None) cold.InSomething = Locks.HeldState.Bed;
        else if (!on && Resting(cold)) cold.InSomething = Locks.HeldState.None;
    }

    /// <summary>
    /// Whether <paramref name="cold"/> is an animal: it has only the seats that take one (<see cref="SeatDefinition.Animals"/>) and does nothing from them.
    /// </summary>
    public static bool Animal(CharacterCold cold) => Meitou.Simulation.Factions.SquadRegistry.IsAnimal(cold);

    /// <summary>
    /// Whether <paramref name="seat"/> of <paramref name="v"/> takes <paramref name="cold"/>: any seat a person, an animal only one for animals.
    /// </summary>
    public static bool Takes(Vehicle v, int seat, CharacterCold cold) => !Animal(cold) || v.Definition.Seats[seat].Animals;

    /// <summary>
    /// Whether <paramref name="cold"/> does anything from a seat (drives, mans its turret, paddles): a person who is not down.
    /// </summary>
    public static bool Acts(CharacterCold cold) => !Animal(cold) && cold.Medical is not { Incapacitated: true };

    /// <summary>
    /// Whether a rider who is down stays in <paramref name="seat"/> of <paramref name="v"/>: in any seat but a walking one, which holds
    /// nobody (<see cref="Rest"/>).
    /// </summary>
    public static bool KeepsDown(Vehicle v, int seat) => !v.Definition.Seats[seat].Walks;

    /// <summary>
    /// Seats the character in <paramref name="slot"/> in seat <paramref name="seat"/> of <paramref name="v"/>: a balanced one that lies fallen is
    /// stood up first, the character's orders and task end and it is put at the seat; the listeners are told when <paramref name="tell"/> (not for a save's riders).
    /// </summary>
    public static void Seat(World world, Vehicle v, int seat, int slot, bool tell = true)
    {
        if (v.Down) world.SystemOf<VehicleSystem>()?.Raise(world, v);

        var table = world.Characters;
        var cold = table.Cold(slot)!;
        if (table.Phase != TablePhase.Parallel) world.LastingIds.GetOrGive(table.IdOf(slot));   // the save names riders by it

        Player.PlayerOrders.Stop(world, slot, cold);
        v.Riders[seat] = table.IdOf(slot);
        v.SeatedAt[seat] = world.Tick;
        v.Passive[seat] = !Acts(cold);
        Hold(world, cold, v, seat);
        Rest(cold, cold.Medical is { Incapacitated: true } && KeepsDown(v, seat));
        Keep(world, v, seat, slot);
        if (CombatTrace.On) CombatTrace.Seat(world, v, seat, v.Riders[seat], slot, null);
        if (tell) Listeners(world)?.Boarded(world, v.Id, v.Riders[seat], seat);
    }

    /// <summary>
    /// The listeners of the world's vehicles.
    /// </summary>
    static VehicleListeners? Listeners(World world) => world.SystemOf<VehicleSystem>()?.Listeners;

    /// <summary>
    /// Marks <paramref name="cold"/> as sitting in <paramref name="seat"/> of <paramref name="v"/>: the framework's seat, the engine's hold on it
    /// (its own movement stops) and the seat's clip, an animal's its own (<see cref="Ride"/>); a weapon station it works is the weapons' step's
    /// (<see cref="VehicleWeapons"/>).
    /// </summary>
    static void Hold(World world, CharacterCold cold, Vehicle v, int seat)
    {
        cold.SetMod(new VehicleSeat(v.Id, seat));
        if (cold.ModHold?.By != v.Id.Carrier) cold.ModHold = new CharacterHold(v.Id.Carrier);
        // A walker plays no clip of the seat's: the game's own gait, for the speed it is moved at.
        cold.ModClip = v.Definition.Seats[seat].Walks ? null : new ModClip(ClipOf(v, v.Definition.Seats[seat]), long.MaxValue);
        Ride(cold, !v.Definition.Seats[seat].Walks && HasRide(world, cold));

        // The engine finds a character's water state in its own movement step, which a held one skips: whoever swam to a boat kept the
        // swimmer's state on its seat (the swimming idle clip, no shooting from its turret). A seat is dry.
        cold.WaterState = 0;
    }

    /// <summary>
    /// Lets <paramref name="cold"/> go of its seat: no seat, hold, clip or weapon.
    /// </summary>
    static void Release(CharacterCold cold)
    {
        Rest(cold, false);
        cold.SetMod<VehicleSeat>(null);
        cold.ModHold = null;
        cold.ModClip = null;
        Ride(cold, false);
        VehicleWeapons.Left(cold);
    }

    /// <summary>
    /// An animal sits by its <see cref="SeatDefinition.AnimalClip"/> (<paramref name="on"/>; off: no more). The engine plays a mod's clip
    /// (<c>ModClip</c>) on people only; an animal plays one of its own records, as its job's clip.
    /// </summary>
    static void Ride(CharacterCold cold, bool on)
    {
        if (on) cold.ActionClip = SeatDefinition.AnimalClip;
        else if (Rides(cold)) cold.ActionClip = null;
    }

    /// <summary>
    /// Whether <paramref name="cold"/> sits by a clip of its own (<see cref="Ride"/>), on the cushion instead of with its feet at the seat's point.
    /// </summary>
    static bool Rides(CharacterCold cold) => cold.ActionClip == SeatDefinition.AnimalClip;

    /// <summary>
    /// Whether <paramref name="cold"/> is an animal with a riding clip among its records.
    /// </summary>
    static bool HasRide(World world, CharacterCold cold) =>
        Animal(cold) && world.SystemOf<Movement.AnimationSystem>()?.Library.Animal(cold.RecordId) is { } clips
        && clips.Actions.Any(a => a.Name == SeatDefinition.AnimalClip);

    /// <summary>
    /// Puts the character in <paramref name="seat"/> of <paramref name="v"/> (its slot <paramref name="slot"/>, -1 when it is gone) out of the
    /// vehicle, on its feet beside it, for <paramref name="why"/>. A driver getting out drops the vehicle's goal: it brakes to a stop and waits
    /// for the next one's order, and, getting out by itself, sees to the engine (<see cref="VehicleEngines.GetOut"/>).
    /// </summary>
    public static void Leave(World world, Vehicle v, int seat, int slot, LeaveReason why)
    {
        if (why is not (LeaveReason.Gone or LeaveReason.Down)) VehicleEngines.GetOut(v, seat);
        var rider = Out(world, v, seat, slot, why);
        Listeners(world)?.Left(world, v.Id, rider, seat);
    }

    /// <summary>
    /// <see cref="Leave"/> without telling the listeners; the rider that was in the seat.
    /// </summary>
    static CharacterId Out(World world, Vehicle v, int seat, int slot, LeaveReason why)
    {
        var rider = v.Riders[seat];
        if (CombatTrace.On) CombatTrace.Seat(world, v, seat, rider, slot, why);
        v.Riders[seat] = CharacterId.None;
        (v.Passive[seat], v.Covered[seat]) = (false, 0);
        VehicleShelter.Set(world, v, seat, slot < 0 ? CharacterId.None : rider, false);
        world.SystemOf<VehicleSystem>()?.SeatJobs.Left(world, rider);
        if (v.Definition.Drives(seat) && v.Driver.IsNone)   // the last who drove it
        {
            // Nobody gets out for a reason of their own while a mod has it (VehicleExits.Committed): this one was told to.
            if (why is LeaveReason.Order or LeaveReason.Reseat or LeaveReason.Refuel or LeaveReason.Repair or LeaveReason.SeatJob) v.Claim?.End(ClaimEnd.Ordered);
            v.Route.Set(null);
        }

        if (slot < 0 || world.Characters.Cold(slot) is not { } cold) return rider;

        Release(cold);
        if (v.Definition.Seats[seat].Walks) return rider;   // it lets go where it stands

        ref var hot = ref world.Characters.Next[slot];
        var at = OutPoint(world, v, seat);
        // Out of a vehicle sunk under the water (a wreck), or beside it in the sea: at the surface, not on the bed under it.
        hot.Position = !v.Airborne && v.Carrier is null && at.Y <= WaterLevel + Bodies.Speed.WaterSlack && Deep(world, at) ? at with { Y = WaterLevel } : at;
        hot.Velocity = Vector3.Zero;
        return rider;
    }

    const float WaterLevel = Meitou.Data.World.WorldWater.Height;

    /// <summary>
    /// Whether the water at <paramref name="at"/> is deeper than anyone stands in (<see cref="Bodies.Speed.DeepWaterDepth"/>): one there swims.
    /// </summary>
    static bool Deep(World world, Vector3 at) => WaterLevel - world.Walkability.WaterBed(at.X, at.Z, WaterLevel) >= Bodies.Speed.DeepWaterDepth;

    /// <summary>
    /// Throws the rider in <paramref name="seat"/> (its slot <paramref name="slot"/>) out of <paramref name="v"/>: out
    /// of its seat, put at <paramref name="at"/> and down for at least <paramref name="seconds"/> (one down already stays so), its ragdoll flung
    /// on at <paramref name="fling"/> once it starts; <paramref name="why"/> it was thrown. Into deep water as onto land, a swimmer too (decided
    /// by the user: one put beside the hull, still and awake, was tried and taken out). There it may plunge to the bed before it comes up: the
    /// engine hardly buoys a swimmer's ragdoll, which is not worked around.
    /// </summary>
    public static void Throw(World world, Vehicle v, int seat, int slot, CharacterCold cold, Vector3 at, Vector3 fling, float seconds, LeaveReason why)
    {
        var rider = Out(world, v, seat, slot, why);
        if (CombatTrace.On) CombatTrace.Harmed(world, slot, CombatTrace.Harm.Thrown);
        world.Characters.Next[slot].Position = at;
        if (cold.Medical is { Incapacitated: false } medical && seconds > 0)
        {
            medical.KnockOut(seconds);
            Ai.TaskStart.Stand(world.Characters, slot);
        }

        cold.Launch = fling;
        Listeners(world)?.Left(world, v.Id, rider, seat);
    }

    /// <summary>
    /// How deep under the water the point of a seat (<see cref="SeatedCover"/>) or of a deck where one stands (<see cref="StandingCover"/>) must
    /// lie for its rider to count as covered by it (units: about the chest of one sitting, the waist of one standing; wet feet or a lap are not),
    /// and how long it must stay so (seconds: a crest breaking over a low boat's bench for a moment is not). Set so that the roughest sea
    /// leaves a low open boat's crew aboard (<c>SwampTests</c>): don't lower them without that test.
    /// </summary>
    public const float SeatedCover = 6, StandingCover = 10, CoverSeconds = 0.5f;

    /// <summary>
    /// Counts a tick in <paramref name="ticks"/>[<paramref name="i"/>] for one whose point <paramref name="at"/> lies deeper than
    /// <paramref name="cover"/> under the water's <paramref name="surface"/> there (reset when it does not): whether it has been so for
    /// <see cref="CoverSeconds"/>. One in an open seat or on a deck so covered is taken out by the water (decided by the user).
    /// </summary>
    public static bool Covered(World world, int[] ticks, int i, Vector3 at, float surface, float cover)
    {
        ticks[i] = surface - at.Y > cover ? ticks[i] + 1 : 0;
        return ticks[i] * world.TickSeconds >= CoverSeconds;
    }

    /// <summary>
    /// The rider in <paramref name="seat"/> (its slot <paramref name="slot"/>) of <paramref name="v"/> let go by the water: out of its seat,
    /// put at <paramref name="at"/> and down for at least <paramref name="seconds"/> (one down already stays so), its ragdoll going on at
    /// <paramref name="motion"/>, the speed it had in its seat, with no push of its own: thrown (<see cref="Throw"/>) with nothing added.
    /// </summary>
    public static void Release(World world, Vehicle v, int seat, int slot, CharacterCold cold, Vector3 at, Vector3 motion, float seconds)
    {
        v.Covered[seat] = 0;
        Throw(world, v, seat, slot, cold, at, motion, seconds, LeaveReason.Swamped);
    }

    /// <summary>
    /// Moves the rider in <paramref name="slot"/> from its seat to the free seat <paramref name="seat"/> of the same vehicle, at once; a driver
    /// moving to another seat drops the goal and sees to the engine, as one getting out does. The listeners are told it left its seat and took the other.
    /// </summary>
    public static void Switch(World world, Vehicle v, int seat, int slot)
    {
        var cold = world.Characters.Cold(slot)!;
        if (cold.Riding is not { } riding || riding.Vehicle != v.Id || riding.Seat == seat) return;

        int from = riding.Seat;
        VehicleEngines.GetOut(v, from);
        v.Riders[from] = CharacterId.None;
        (v.Passive[seat], v.Passive[from], v.Covered[from]) = (v.Passive[from], false, 0);
        VehicleShelter.Set(world, v, from, world.Characters.IdOf(slot), false);
        if (v.Definition.Drives(from) && !v.Definition.Drives(seat) && v.Driver.IsNone)
        {
            v.Claim?.End(ClaimEnd.Ordered);
            v.Route.Set(null);
        }

        v.Riders[seat] = world.Characters.IdOf(slot);
        v.SeatedAt[seat] = v.SeatedAt[from];
        Hold(world, cold, v, seat);
        Keep(world, v, seat, slot);
        if (CombatTrace.On) CombatTrace.Seat(world, v, from, v.Riders[seat], slot, LeaveReason.Switch);
        if (CombatTrace.On) CombatTrace.Seat(world, v, seat, v.Riders[seat], slot, null);
        if (Listeners(world) is { } listeners)
        {
            listeners.Left(world, v.Id, v.Riders[seat], from);
            listeners.Boarded(world, v.Id, v.Riders[seat], seat);
        }
    }

    /// <summary>
    /// Swaps the riders of seats <paramref name="a"/> and <paramref name="b"/> of <paramref name="v"/> (neither a walking seat), at once: each
    /// takes the other's seat as it is, one who is down included (it rests where it is put, <see cref="Rest"/>). The listeners are told both
    /// left and took the other seat.
    /// </summary>
    public static void Exchange(World world, Vehicle v, int a, int b)
    {
        var table = world.Characters;
        if (!table.TryResolveNext(v.Riders[a], out int sa) || !table.TryResolveNext(v.Riders[b], out int sb)) return;

        var (ida, idb) = (v.Riders[a], v.Riders[b]);
        VehicleShelter.Set(world, v, a, ida, false);
        VehicleShelter.Set(world, v, b, idb, false);
        (v.Riders[a], v.Riders[b]) = (idb, ida);
        (v.Passive[a], v.Passive[b]) = (v.Passive[b], v.Passive[a]);
        (v.SeatedAt[a], v.SeatedAt[b]) = (v.SeatedAt[b], v.SeatedAt[a]);
        foreach (var (seat, slot) in new[] { (a, sb), (b, sa) })
        {
            var cold = table.Cold(slot)!;
            Hold(world, cold, v, seat);
            Rest(cold, cold.Medical is { Incapacitated: true } && KeepsDown(v, seat));
            Keep(world, v, seat, slot);
            if (CombatTrace.On) CombatTrace.Seat(world, v, seat == a ? b : a, v.Riders[seat], slot, LeaveReason.Switch);
            if (CombatTrace.On) CombatTrace.Seat(world, v, seat, v.Riders[seat], slot, null);
        }

        if (Listeners(world) is not { } listeners) return;

        listeners.Left(world, v.Id, ida, a);
        listeners.Left(world, v.Id, idb, b);
        listeners.Boarded(world, v.Id, idb, a);
        listeners.Boarded(world, v.Id, ida, b);
    }

    /// <summary>
    /// Keeps the rider in <paramref name="slot"/> at its seat, facing the seat's way, not moving of its own, holding the seat's clip for
    /// whether the vehicle moves.
    /// </summary>
    public static void Keep(World world, Vehicle v, int seat, int slot)
    {
        var place = v.Definition.Seats[seat];
        if (place.Walks)
        {
            Walk(world, v, seat, slot);
            return;
        }

        ref var hot = ref world.Characters.Next[slot];
        var cold = world.Characters.Cold(slot);
        var at = cold is not null && Rides(cold) ? place.Position + new Vector3(0, place.Cushion, 0) : place.Position;
        hot.Position = v.Position + Vector3.Transform(at, v.Rotation);
        hot.Yaw = Facing(v, place.Yaw);
        hot.Velocity = Vector3.Zero;
        if (cold is not { ModHold: { } hold }) return;

        hold.Lean = Lean(v, place.Yaw, place.Pitch);
        if (place.MovingClip is not null && ClipOf(v, place) is var clip && cold.ModClip?.Name != clip) cold.ModClip = new ModClip(clip, long.MaxValue);
    }

    /// <summary>
    /// The clip a seat's rider holds now: its moving one while the vehicle moves (<see cref="Vehicle.Moving"/>), else its own.
    /// </summary>
    static string ClipOf(Vehicle v, SeatDefinition place) => v.Moving && place.MovingClip is { } moving ? moving : place.Clip;

    /// <summary>
    /// Whether <paramref name="v"/> moves for its seats' clips, found after its step (serial): in the air or about to be, or over
    /// <see cref="MovingStartSpeed"/> over the ground, until it is on the ground under <see cref="MovingStopSpeed"/>; each change only once the
    /// other state has lasted <see cref="MovingChangeSeconds"/>. At its first step (spawned or loaded) it is taken as it is.
    /// </summary>
    public static void Track(World world, Vehicle v)
    {
        bool moves = v.Airborne || v.GroundSpeed > (v.Moving ? MovingStopSpeed : MovingStartSpeed);
        if (!v.MovingKnown)
        {
            (v.Moving, v.MovingKnown, v.MovingAgainst) = (v.Airborne || v.GroundSpeed > MovingStartSpeed, true, 0);
            return;
        }

        v.MovingAgainst = moves == v.Moving ? 0 : v.MovingAgainst + 1;
        if (v.MovingAgainst * world.TickSeconds < MovingChangeSeconds) return;

        (v.Moving, v.MovingAgainst) = (moves, 0);
    }

    /// <summary>
    /// Puts the walker in <paramref name="slot"/> at its place by <paramref name="v"/>: on the ground under the
    /// seat's point, upright, facing the vehicle's way and moving as the vehicle does over the ground, which is what its gait is played for.
    /// Writes that character only and reads the vehicle as its last step left it: safe in a parallel phase.
    /// </summary>
    public static void Walk(World world, Vehicle v, int seat, int slot)
    {
        ref var hot = ref world.Characters.Next[slot];
        var at = v.Position + Vector3.Transform(v.Definition.Seats[seat].Position, v.Rotation);
        hot.Position = at with { Y = world.Walkability.GroundHeight(at.X, at.Z, at.Y) };
        hot.Yaw = Facing(v, v.Definition.Seats[seat].Yaw);
        hot.Velocity = v.Held && !v.Paused ? Vector3.Zero : v.Velocity with { Y = 0 };
        if (world.Characters.Cold(slot) is { ModHold: { } hold }) hold.Lean = null;
    }

    /// <summary>
    /// The way the rider of a seat turned by <paramref name="seatYaw"/> faces: the vehicle's yaw and the seat's, within a turn.
    /// </summary>
    static float Facing(Vehicle v, float seatYaw)
    {
        if (seatYaw == 0) return v.Yaw;

        float yaw = MathF.IEEERemainder(v.Yaw + seatYaw, MathF.Tau);
        return yaw <= -MathF.PI ? yaw + MathF.Tau : yaw;
    }

    /// <summary>
    /// What the rider of a seat turned by <paramref name="seatYaw"/> and leaning forward by <paramref name="seatPitch"/> leans by when
    /// drawn: the seat's turn in the vehicle without the yaw it faces (<see cref="Facing"/>; its turn = this after that yaw about up).
    /// For a level seat facing ahead, the vehicle's tilt.
    /// </summary>
    static Quaternion Lean(Vehicle v, float seatYaw, float seatPitch)
    {
        var turn = seatYaw == 0 ? v.Rotation : v.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitY, seatYaw);
        if (seatPitch != 0) turn *= Quaternion.CreateFromAxisAngle(Vector3.UnitX, seatPitch);

        return turn * Quaternion.Conjugate(Quaternion.CreateFromAxisAngle(Vector3.UnitY, Facing(v, seatYaw)));
    }

    /// <summary>
    /// Where a rider gets out: at its seat's exit when it has one (on a deck it stands on as the vehicle is turned), else beside the body on its
    /// seat's side, else the other side, the front or the back, at the first spot it can stand on; the ground beside its side when none.
    /// </summary>
    static Vector3 OutPoint(World world, Vehicle v, int seat)
    {
        var definition = v.Definition;
        var place = definition.Seats[seat];
        var carrier = v.Carrier is { } mount ? world.SystemOf<VehicleSystem>()?.Find(mount.Vehicle) : null;
        if (carrier is not null && !VehicleDecks.Carries(carrier)) carrier = null;
        if (place.Exit is { } exit) return OnDeck(world, carrier, v.Position + Vector3.Transform(exit, v.Rotation));

        float side = definition.Size.X / 2 + OutGap, end = definition.Size.Z / 2 + OutGap;
        // A walker's feet may stand out past its body: out past them, or the next step lands on whoever got out.
        if (v.Walk is { } stance && definition.Walker is { } walker && stance.Legs.Length == walker.Legs.Count)
        {
            var back = Quaternion.Conjugate(v.Rotation);
            for (int i = 0; i < stance.Legs.Length; i++)
            {
                var foot = Vector3.Transform(stance.Legs[i].Foot - v.Position, back);
                float sole = MathF.Max(walker.Legs[i].Sole.X, walker.Legs[i].Sole.Y) / 2 + OutGap;
                side = MathF.Max(side, MathF.Abs(foot.X) + sole);
                end = MathF.Max(end, MathF.Abs(foot.Z) + sole);
            }
        }

        Span<Vector3> tries =
        [
            new(place.Side * side, 0, place.Position.Z), new(-place.Side * side, 0, place.Position.Z), new(0, 0, end), new(0, 0, -end),
        ];

        // Parked on a closed deck (no part of the navmesh): beside it on that deck.
        if (carrier is not null)
        {
            foreach (var local in tries)
            {
                var at = v.Position + Vector3.Transform(local, v.Rotation);
                if (VehicleDecks.Stands(world, carrier, at)) return OnDeck(world, carrier, at);
            }

            return OnDeck(world, carrier, v.Position + Vector3.Transform(tries[0], v.Rotation));
        }

        // By its origin's height, else by what it stands on: on a roof the floor under a tall one's wheels is too far under its
        // origin to step down to, and its riders were put on the ground under the building.
        var walk = world.Walkability;
        foreach (float height in (ReadOnlySpan<float>)[v.Position.Y, v.Position.Y + FlightSpots.Bottom(definition)])
        {
            foreach (var local in tries)
            {
                var at = v.Position + Vector3.Transform(local, v.Rotation);
                if (walk.TryStand(at.X, at.Z, height, out float y)) return at with { Y = y };
            }
        }

        var beside = v.Position + Vector3.Transform(tries[0], v.Rotation);
        return beside with { Y = walk.GroundHeight(beside.X, beside.Z, v.Position.Y) };
    }

    /// <summary>
    /// <paramref name="at"/> as it is, or with a <paramref name="carrier"/> the place on its deck nearest it where one may stand (a rider who
    /// gets out of a vehicle parked on a closed deck stands on that deck and is taken aboard it).
    /// </summary>
    static Vector3 OnDeck(World world, Vehicle? carrier, Vector3 at) =>
        carrier is null ? at : carrier.Position + Vector3.Transform(VehicleDecks.Spot(world, carrier, at, OutGap), carrier.Rotation);
}
