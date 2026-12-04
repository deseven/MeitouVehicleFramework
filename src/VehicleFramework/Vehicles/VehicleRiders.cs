using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Characters in seats (README.md "Seats"): seating one, keeping it at its seat as the vehicle moves, and putting it out beside the vehicle.
/// Serial phases only.
/// </summary>
internal static class VehicleRiders
{
    /// <summary>
    /// How far beside the body a character gets out (units past the body's side).
    /// </summary>
    const float OutGap = 6;

    /// <summary>
    /// Whether <paramref name="v"/>'s seats can be used (README.md "Seats"): not broken and not overturned; riders leave one that is not once
    /// it is slow, and nobody boards it until it is repaired or recovered.
    /// </summary>
    public static bool Usable(Vehicle v) => !v.Broken && !Overturned(v);

    /// <summary>
    /// Whether <paramref name="v"/> lies overturned: on its side or upside down (its up under <see cref="VehicleRecovery.UprightLeast"/>, the
    /// Recover row's limit).
    /// </summary>
    public static bool Overturned(Vehicle v) => Vector3.Transform(Vector3.UnitY, v.Rotation).Y < VehicleRecovery.UprightLeast;

    /// <summary>
    /// Whether <paramref name="v"/> has rolled past its side (its up pointing below the horizon): an open seat's rider falls out
    /// (<see cref="SeatDefinition.Secured"/>).
    /// </summary>
    public static bool Upturned(Vehicle v) => Vector3.Transform(Vector3.UnitY, v.Rotation).Y < 0;

    /// <summary>
    /// Whether the character in <paramref name="slot"/> may take a seat: alive, awake, on its own feet, not held, carried or carrying, and in no seat.
    /// </summary>
    public static bool CanSit(World world, int slot) =>
        world.Characters.Next[slot].Alive
        && world.Characters.Cold(slot) is { Riding: null, IsImprisoned: false, CarriedBy.IsNone: true, Carrying.IsNone: true } cold
        && cold.InSomething == Locks.HeldState.None && cold.Medical is not { Incapacitated: true };

    /// <summary>
    /// Seats the character in <paramref name="slot"/> in seat <paramref name="seat"/> of <paramref name="v"/>: its orders and task end and it is put
    /// at the seat.
    /// </summary>
    public static void Seat(World world, Vehicle v, int seat, int slot)
    {
        var table = world.Characters;
        var cold = table.Cold(slot)!;
        if (table.Phase != TablePhase.Parallel) world.LastingIds.GetOrGive(table.IdOf(slot));   // the save names riders by it

        Player.PlayerOrders.Stop(world, slot, cold);
        v.Riders[seat] = table.IdOf(slot);
        v.SeatedAt[seat] = world.Tick;
        Hold(cold, v, seat);
        Keep(world, v, seat, slot);
    }

    /// <summary>
    /// Marks <paramref name="cold"/> as sitting in <paramref name="seat"/> of <paramref name="v"/>: the framework's seat, the engine's hold on it
    /// (its own movement stops) and the seat's clip; its turret, when the seat has one, comes with <see cref="Keep"/>.
    /// </summary>
    static void Hold(CharacterCold cold, Vehicle v, int seat)
    {
        cold.SetMod(new VehicleSeat(v.Id, seat));
        if (cold.ModHold?.By != v.Id.Carrier) cold.ModHold = new CharacterHold(v.Id.Carrier);
        // A walker plays no clip of the seat's: the game's own gait, for the speed it is moved at (README.md "Walking seats").
        cold.ModClip = v.Definition.Seats[seat].Walks ? null : new ModClip(v.Definition.Seats[seat].Clip, long.MaxValue);
        cold.CarriedTurret = null;

        // The engine finds a character's water state in its own movement step, which a held one skips: whoever swam to a boat kept the
        // swimmer's state on its seat (the swimming idle clip, no shooting from its turret). A seat is dry.
        cold.WaterState = 0;
    }

    /// <summary>
    /// Lets <paramref name="cold"/> go of its seat: no seat, hold, clip or turret.
    /// </summary>
    static void Release(CharacterCold cold)
    {
        cold.SetMod<VehicleSeat>(null);
        cold.ModHold = null;
        cold.ModClip = null;
        cold.CarriedTurret = null;
    }

    /// <summary>
    /// Puts the character in <paramref name="seat"/> of <paramref name="v"/> (its slot <paramref name="slot"/>, -1 when it is gone) out of the
    /// vehicle, on its feet beside it. A driver getting out drops the vehicle's goal: it brakes to a stop and waits for the next one's order.
    /// </summary>
    public static void Leave(World world, Vehicle v, int seat, int slot)
    {
        v.Riders[seat] = CharacterId.None;
        if (v.Definition.Drives(seat) && v.Driver.IsNone) v.Route.Set(null);   // the last who drove it
        if (slot < 0 || world.Characters.Cold(slot) is not { } cold) return;

        Release(cold);
        if (v.Definition.Seats[seat].Walks) return;   // it lets go where it stands

        ref var hot = ref world.Characters.Next[slot];
        hot.Position = OutPoint(world, v, seat);
        hot.Velocity = Vector3.Zero;
    }

    /// <summary>
    /// Throws the rider in <paramref name="seat"/> (its slot <paramref name="slot"/>) out of <paramref name="v"/> (README.md "Seats", "Crashes"): out
    /// of its seat, put at <paramref name="at"/> and down for at least <paramref name="seconds"/> (one down already stays so), its ragdoll flung
    /// on at <paramref name="fling"/> once it starts.
    /// </summary>
    public static void Throw(World world, Vehicle v, int seat, int slot, CharacterCold cold, Vector3 at, Vector3 fling, float seconds)
    {
        Leave(world, v, seat, slot);
        world.Characters.Next[slot].Position = at;
        if (cold.Medical is { Incapacitated: false } medical && seconds > 0)
        {
            medical.KnockOut(seconds);
            Ai.TaskStart.Stand(world.Characters, slot);
        }

        cold.Launch = fling;
    }

    /// <summary>
    /// Moves the rider in <paramref name="slot"/> from its seat to the free seat <paramref name="seat"/> of the same vehicle, at once; a driver
    /// moving to another seat drops the goal, as one getting out does.
    /// </summary>
    public static void Switch(World world, Vehicle v, int seat, int slot)
    {
        var cold = world.Characters.Cold(slot)!;
        if (cold.Riding is not { } riding || riding.Vehicle != v.Id || riding.Seat == seat) return;

        v.Riders[riding.Seat] = CharacterId.None;
        if (v.Definition.Drives(riding.Seat) && !v.Definition.Drives(seat) && v.Driver.IsNone) v.Route.Set(null);
        v.Riders[seat] = world.Characters.IdOf(slot);
        v.SeatedAt[seat] = v.SeatedAt[riding.Seat];
        Hold(cold, v, seat);
        Keep(world, v, seat, slot);
    }

    /// <summary>
    /// Keeps the rider in <paramref name="slot"/> at its seat, facing the vehicle's way, not moving of its own.
    /// </summary>
    public static void Keep(World world, Vehicle v, int seat, int slot)
    {
        if (v.Definition.Seats[seat].Walks)
        {
            Walk(world, v, seat, slot);
            return;
        }

        ref var hot = ref world.Characters.Next[slot];
        hot.Position = v.Position + Vector3.Transform(v.Definition.Seats[seat].Position, v.Rotation);
        hot.Yaw = v.Yaw;
        hot.Velocity = Vector3.Zero;
        if (world.Characters.Cold(slot) is not { ModHold: { } hold } cold) return;

        hold.Lean = Lean(v);
        Aim(cold, v, seat);
    }

    /// <summary>
    /// Puts the walker in <paramref name="slot"/> at its place by <paramref name="v"/> (README.md "Walking seats"): on the ground under the
    /// seat's point, upright, facing the vehicle's way and moving as the vehicle does over the ground, which is what its gait is played for.
    /// Writes that character only and reads the vehicle as its last step left it: safe in a parallel phase.
    /// </summary>
    public static void Walk(World world, Vehicle v, int seat, int slot)
    {
        ref var hot = ref world.Characters.Next[slot];
        var at = v.Position + Vector3.Transform(v.Definition.Seats[seat].Position, v.Rotation);
        hot.Position = at with { Y = world.Walkability.GroundHeight(at.X, at.Z, at.Y) };
        hot.Yaw = v.Yaw;
        hot.Velocity = v.Held && !v.Paused ? Vector3.Zero : v.Velocity with { Y = 0 };
        if (world.Characters.Cold(slot) is { ModHold: { } hold }) hold.Lean = null;
    }

    /// <summary>
    /// The vehicle's tilt without its yaw (its turn = this after the yaw about up its riders face), what its riders lean by when drawn.
    /// </summary>
    static Quaternion Lean(Vehicle v) => v.Rotation * Quaternion.Conjugate(Quaternion.CreateFromAxisAngle(Vector3.UnitY, v.Yaw));

    /// <summary>
    /// A turret seat's turret put where the vehicle has it now (<see cref="TurretSeat"/>), keyed by the vehicle and the seat, as its rider's to
    /// man; nothing for an ordinary seat.
    /// </summary>
    static void Aim(CharacterCold cold, Vehicle v, int seat)
    {
        if (v.Definition.Seats[seat].Turret is not { } turret) return;

        var manned = cold.CarriedTurret ??= new CarriedTurret(TurretSeat.Key(v.Id, seat), turret.Building);
        manned.Position = v.Position + Vector3.Transform(turret.Position, v.Rotation);
        manned.Yaw = v.Yaw + turret.Yaw;
    }

    /// <summary>
    /// Where a rider gets out: at its seat's exit when it has one (on a deck it stands on as the vehicle is turned), else beside the body on its
    /// seat's side, else the other side, the front or the back, at the first spot it can stand on; the ground beside its side when none.
    /// </summary>
    static Vector3 OutPoint(World world, Vehicle v, int seat)
    {
        var definition = v.Definition;
        var place = definition.Seats[seat];
        if (place.Exit is { } exit) return v.Position + Vector3.Transform(exit, v.Rotation);

        float side = definition.Size.X / 2 + OutGap, end = definition.Size.Z / 2 + OutGap;
        Span<Vector3> tries =
        [
            new(place.Side * side, 0, place.Position.Z), new(-place.Side * side, 0, place.Position.Z), new(0, 0, end), new(0, 0, -end),
        ];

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
}
