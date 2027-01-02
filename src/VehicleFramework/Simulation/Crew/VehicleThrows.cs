using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How a rider comes off a vehicle against its will: thrown out as it rolls over (<see cref="Roll"/>), to its low side as a balanced one falls
/// (<see cref="Tip"/>), falling from one in the air (<see cref="Drop"/>), taken by the water (<see cref="Swamped"/>). Each works out where it starts and how it moves;
/// <see cref="VehicleRiders.Throw"/> and <see cref="VehicleRiders.Release(World, Vehicle, int, int, CharacterCold, Vector3, Vector3, float)"/> do it. An order the vehicle is on ends with it (<see cref="VehicleSystem.Lost"/>).
/// </summary>
internal sealed class VehicleThrows(VehicleSystem vehicles, VehicleCrashes crashes)
{
    /// <summary>
    /// How far beside the body a rider thrown from an open seat in a rollover starts (units), and how fast it is pushed out from the body and up
    /// (units per second) on the motion the body has there.
    /// </summary>
    const float RollGap = 3, RollPush = 15, RollLift = 10;

    /// <summary>
    /// The squared horizontal length under which a direction away from the body is none.
    /// </summary>
    const float NoDirectionSquared = 1e-4f;

    /// <summary>
    /// Throws the rider of open seat <paramref name="seat"/> out of a vehicle rolling over: from <see cref="RollStart"/>,
    /// down for the crashes' <see cref="CrashDefinition.ThrownSeconds"/>, its ragdoll flung on at the body's motion there pushed out from the
    /// body and up.
    /// </summary>
    internal void Roll(World world, Vehicle v, int seat, int slot, CharacterCold cold)
    {
        var at = RollStart(world, v, seat);
        var away = at - v.Position;
        away.Y = 0;
        var outward = away.LengthSquared() > NoDirectionSquared ? Vector3.Normalize(away) : Vector3.UnitX;

        var body = vehicles.Scene!.Simulation.Bodies[v.Body];
        var motion = body.Velocity.Linear + Vector3.Cross(body.Velocity.Angular, at - body.Pose.Position);
        var fling = motion + outward * RollPush + new Vector3(0, RollLift, 0);
        vehicles.Lost(world, v, slot);
        VehicleRiders.Throw(world, v, seat, slot, cold, at, fling, FlightFalls.Down(world, at, fling.Y, v.Definition.Crashes.ThrownSeconds), LeaveReason.Thrown);
    }

    /// <summary>
    /// Where a rider thrown in a rollover starts: beside the body at its seat's height, on the seat's side, else the other side, the front or the
    /// back, the first over ground it could stand on (not in a rock or a tree's hole: ragdolls meet no foliage, as the original's), never under
    /// the ground; the seat's side when none is.
    /// </summary>
    static Vector3 RollStart(World world, Vehicle v, int seat)
    {
        var d = v.Definition;
        var place = d.Seats[seat];
        float side = d.Size.X / 2 + RollGap, end = d.Size.Z / 2 + RollGap, y = place.Position.Y;
        Span<Vector3> tries =
        [
            new(place.Side * side, y, place.Position.Z), new(-place.Side * side, y, place.Position.Z), new(0, y, end), new(0, y, -end),
        ];

        var walk = world.Walkability;
        foreach (var local in tries)
        {
            var at = v.Position + Vector3.Transform(local, v.Rotation);
            if (walk.TryStand(at.X, at.Z, v.Position.Y, out float ground)) return at with { Y = MathF.Max(at.Y, ground) };
        }

        var first = v.Position + Vector3.Transform(tries[0], v.Rotation);
        return first with { Y = MathF.Max(first.Y, walk.GroundHeight(first.X, first.Z, first.Y)) };
    }

    /// <summary>
    /// A balanced vehicle tilted past its fall tilt is down (<see cref="Vehicle.Down"/>): its riders are thrown to its low side, their
    /// ragdolls moving on as it moved at their seats, down for the crashes' <see cref="CrashDefinition.ThrownSeconds"/> and hurt by its speed
    /// (<see cref="VehicleCrashes.Fall"/>).
    /// </summary>
    internal void Tip(World world, Vehicle v)
    {
        if (v.Definition.Balance is not { } balance || v.Down || !VehicleBalance.Fallen(v.Definition, v.Rotation)) return;

        v.Down = true;
        var body = vehicles.Scene!.Simulation.Bodies[v.Body];
        var low = Vector3.Transform(Vector3.UnitY, v.Rotation) with { Y = 0 };
        low = low.LengthSquared() > NoDirectionSquared ? Vector3.Normalize(low) : Vector3.UnitX;
        for (int s = 0; s < v.Riders.Length; s++)
        {
            if (!world.Characters.TryResolveNext(v.Riders[s], out int slot) || world.Characters.Cold(slot) is not { Riding: { } riding } cold
                || riding.Vehicle != v.Id) continue;

            var at = v.Position + Vector3.Transform(v.Definition.Seats[s].Position, v.Rotation) + low * (v.Definition.Size.X / 2 + RollGap);
            at.Y = MathF.Max(at.Y, world.Walkability.GroundHeight(at.X, at.Z, at.Y));
            var fling = v.Held ? Vector3.Zero : body.Velocity.Linear + Vector3.Cross(body.Velocity.Angular, at - body.Pose.Position);
            vehicles.Lost(world, v, slot);
            crashes.Fall(world, v, balance, slot, cold, v.GroundSpeed);
            VehicleRiders.Throw(world, v, s, slot, cold, at, fling, FlightFalls.Down(world, at, fling.Y, v.Definition.Crashes.ThrownSeconds), LeaveReason.Tip);
        }
    }

    /// <summary>
    /// The rider of <paramref name="seat"/> leaves an air vehicle in the air: out of its seat and
    /// clear of the frame, beside the body on its seat's side at the seat's height, down for the crashes'
    /// <see cref="CrashDefinition.ThrownSeconds"/>, its ragdoll moving on as the vehicle moved, pushed out from it and up a little (as one
    /// thrown in a rollover), and hurt by the fall when it lands (<see cref="FlightFalls"/>); <paramref name="why"/> it left.
    /// </summary>
    internal void Drop(World world, Vehicle v, int seat, int slot, CharacterCold cold, LeaveReason why)
    {
        var place = v.Definition.Seats[seat];
        float side = place.Side == 0 ? -1 : place.Side;
        var at = v.Position + Vector3.Transform(place.Position with { X = side * (v.Definition.Size.X / 2 + RollGap) }, v.Rotation);
        var away = Vector3.Transform(new Vector3(side, 0, 0), v.Rotation) with { Y = 0 };
        var fling = v.Velocity + (away.LengthSquared() > NoDirectionSquared ? Vector3.Normalize(away) : Vector3.UnitX) * RollPush + new Vector3(0, RollLift, 0);
        var id = world.Characters.IdOf(slot);
        VehicleRiders.Throw(world, v, seat, slot, cold, at, fling, FlightFalls.Down(world, at, fling.Y, v.Definition.Crashes.ThrownSeconds), why);
        vehicles.Falls.Add(world, id, at, fling.Y);
    }

    /// <summary>
    /// Whether the rider of open seat <paramref name="seat"/> was taken out by the water (<see cref="VehicleRiders.Covered"/>): under it long
    /// enough, it is released beside the body at its seat as a ragdoll moving as the body moved it there (no push), down for the crashes'
    /// <see cref="CrashDefinition.ThrownSeconds"/>; the water does the rest.
    /// </summary>
    internal bool Swamped(World world, Vehicle v, int seat, int slot, CharacterCold cold)
    {
        var place = v.Definition.Seats[seat];
        var at = v.Position + Vector3.Transform(place.Position, v.Rotation);
        if (!VehicleRiders.Covered(world, v.Covered, seat, at, vehicles.WaterOf(world, v).At(at.X, at.Z).Height, VehicleRiders.SeatedCover)) return false;

        float side = place.Side == 0 ? -1 : place.Side;
        var start = v.Position + Vector3.Transform(place.Position with { X = side * (v.Definition.Size.X / 2 + RollGap) }, v.Rotation);
        start.Y = MathF.Max(start.Y, world.Walkability.TerrainHeight(start.X, start.Z));
        var body = vehicles.Scene!.Simulation.Bodies[v.Body];
        var motion = v.Held ? Vector3.Zero : body.Velocity.Linear + Vector3.Cross(body.Velocity.Angular, at - body.Pose.Position);
        vehicles.Lost(world, v, slot);
        VehicleRiders.Release(world, v, seat, slot, cold, start, motion, v.Definition.Crashes.ThrownSeconds);
        return true;
    }
}
