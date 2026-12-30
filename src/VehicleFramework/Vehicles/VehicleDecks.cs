using System.Numerics;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Movement;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where a deck passenger stands on its vehicle's deck (<see cref="CharacterCold.Aboard"/>, <see cref="VehicleDecks"/>).
/// </summary>
public sealed class DeckPlace(VehicleId vehicle, Vector3 local, float yaw) : CarrierPlace(vehicle.Carrier)
{
    public VehicleId Vehicle { get; } = vehicle;
    /// <summary>
    /// Where it stands in the vehicle's space (its feet, on the deck's height).
    /// </summary>
    public Vector3 Local { get; set; } = local;
    /// <summary>
    /// Where on the deck it walks to (the vehicle's space), or null when it stands.
    /// </summary>
    public Vector3? Goal { get; set; }
    /// <summary>
    /// The vehicle's yaw when it was last carried, so it turns with the vehicle.
    /// </summary>
    public float Yaw { get; set; } = yaw;
    /// <summary>
    /// The world goal of its own walk (a job's, a task's) it walks to over the deck (<see cref="VehicleDecks"/>), or null.
    /// </summary>
    public Vector2? PathGoal { get; set; }
    /// <summary>
    /// The cage on the deck it takes the one it carries to, or goes to lock, by the player's order (<see cref="VehicleDecks"/>), or null. Not saved, as
    /// the order's walk.
    /// </summary>
    public string? Cage { get; set; }
    /// <summary>
    /// The seconds it has worked at locking <see cref="Cage"/> (null: it puts the one it carries in).
    /// </summary>
    public float? LockWork { get; set; }
    /// <summary>
    /// Whether the tilt threw it and it is held at its place until its ragdoll starts (<see cref="VehicleDecks"/>).
    /// </summary>
    public bool Thrown { get; set; }
    /// <summary>
    /// The speed a crash flung it at (kept while it waits for its ragdoll; null: the deck's own speed there, as the tilt throws).
    /// </summary>
    public Vector3? Fling { get; set; }
    /// <summary>
    /// Whether it lies in a bed the vehicle carries: <see cref="Local"/> is where the bed has it, and it takes no step of its own.
    /// </summary>
    public bool Abed { get; set; }
    /// <summary>
    /// The ticks it has stood under the water (<see cref="VehicleRiders.Covered"/>). Not saved, as a passenger's place is not.
    /// </summary>
    public int[] Covered { get; } = [0];
}

/// <summary>
/// Where a building carried on a vehicle's deck stands there (<see cref="Construction.BuildSite.Mount"/>): its
/// place and turn in the vehicle's space.
/// </summary>
public sealed record DeckMount(VehicleId Vehicle, Vector3 Local, Quaternion Turn);

/// <summary>
/// The characters on a closed deck. A vehicle with a deck and a ramp that is not open (its ramp not fully down,
/// <see cref="VehicleDeckNav.Open"/>) takes everyone standing on its deck aboard: it carries them in its own space, they walk only on the deck (its
/// rectangle less their footprint, out of its other body boxes), round what stands on it and apart from each other (<see cref="DeckFloor"/>), and
/// the player's move orders to them walk them there. Once the deck is open again
/// and the navmesh has it where they stand, they walk on it as anyone does. A tilt past the deck's limit knocks everyone aboard out and throws them
/// at the speed the vehicle moves them; a passenger downed, dead, carried or seated otherwise is no longer carried here: a body lying on the
/// deck rides it as a ragdoll (<see cref="VehicleObstacles"/>), and is taken aboard again once it is up. Not saved: those standing on a closed deck
/// are taken aboard again.
/// </summary>
internal static class VehicleDecks
{
    /// <summary>
    /// How near its goal a passenger stops (units), and how near the navmesh's height under it a passenger on an open deck must be to leave.
    /// </summary>
    const float Arrive = 0.5f, NavSlack = 3;
    /// <summary>
    /// How far off the deck a passenger's own walk may end and still be walked to (its nearest point on the deck; units).
    /// </summary>
    const float OffDeck = 20;
    /// <summary>
    /// How far above or below a deck's height a point counts as over it for <see cref="Over"/> (units: a body lying on it).
    /// </summary>
    const float OverReach = 20;
    /// <summary>
    /// The distance (units) under which a passenger counts as at its goal and has no direction to walk in.
    /// </summary>
    const float MinDistance = 1e-4f;
    /// <summary>
    /// How deep under a floor, or in the ground, something is more than unevenly put there (units).
    /// </summary>
    internal const float Sunk = 2;

    #region Boarding and leaving

    /// <summary>
    /// Before the step (serial): a closed deck takes those standing on it aboard (and as it closes cuts off the walks to it from outside); an open
    /// one lets go of those the navmesh holds.
    /// </summary>
    public static void Gather(World world, Vehicle v)
    {
        if (v.Definition is not { Deck: { } deck, Ramp: not null } || Awash(v)) return;

        if (v.DeckOpen) LetGo(world, v);
        else TakeAboard(world, v, deck);
        if (!v.DeckClosed && !v.DeckOpen) CutOff(world, v);
    }

    /// <summary>
    /// Whether the point <paramref name="local"/> of the space of a vehicle of <paramref name="d"/> is in its hull under the deck. Nothing gets
    /// there but over a load: it stood on the deck the vehicle had when it was saved, and its mod has made that higher since.
    /// </summary>
    internal static bool InHull(VehicleDefinition d, Vector3 local) =>
        d.Deck?.FloorAt(new Vector2(local.X, local.Z)) is { } floor && local.Y < floor - Sunk && local.Y >= -d.Size.Y / 2;

    /// <summary>
    /// Right after a load, <paramref name="v"/> lifted from <paramref name="was"/> or not (<see cref="VehicleFitting.Lift"/>): everyone on its deck
    /// goes along, and who is in its hull (<see cref="InHull"/>) comes up on the deck.
    /// </summary>
    internal static void Lift(World world, Vehicle v, Vector3 was)
    {
        if (v.Definition.Deck is not { } deck) return;

        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            var hot = table.Previous[s];
            if (!hot.Alive) continue;

            var local = Local(v, hot.Position + v.Position - was);
            if (InHull(v.Definition, local)) local.Y = Floor(deck, local);
            else if (v.Position == was || !deck.Holds(local, OverReach)) continue;

            table.Place(s, v.Position + Vector3.Transform(local, v.Rotation), hot.Yaw, (CharacterTask)hot.Task);
        }
    }

    /// <summary>
    /// Those outside <paramref name="v"/>'s deck walking to a place over it as it closes give the walk up (they would walk under it).
    /// </summary>
    static void CutOff(World world, Vehicle v)
    {
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            ref var hot = ref table.Next[s];
            if (!hot.Alive || ((MoveFlags)hot.Flags & MoveFlags.AnyPath) == 0 || table.Cold(s) is not { Deck: null }) continue;
            if (!Over(v, v.Definition.Deck!, hot.Goal)) continue;

            MovementSystem.FailWalk(world, s);
        }
    }

    /// <summary>
    /// Everyone standing on the deck who is free to walk comes aboard, their walk elsewhere stopped (not one at work on the deck's own buildings),
    /// and so does whoever lies in a bed built on it.
    /// </summary>
    static void TakeAboard(World world, Vehicle v, DeckDefinition deck)
    {
        var table = world.Characters;
        float reach = v.Definition.Radius;
        for (int s = 0; s < table.HighWater; s++)
        {
            ref var hot = ref table.Next[s];
            if (!hot.Alive || table.Cold(s) is not { Deck: null } cold) continue;

            // One lying in a bed of the deck comes aboard as it lies (Lie takes its place from where the engine laid it).
            bool abed = Abed(world, v, cold);
            if (!abed && !Free(cold)) continue;
            if (Vector2.Distance(new(hot.Position.X, hot.Position.Z), new(v.Position.X, v.Position.Z)) > reach) continue;

            var local = Local(v, hot.Position);
            if (!abed && !deck.Holds(local)) continue;

            cold.Aboard = new DeckPlace(v.Id, abed ? local : local with { Y = Floor(deck, local) }, v.Yaw) { Abed = abed };
            // As a seat's rider (VehicleRiders.Hold): the engine no longer finds its water state, and a deck is dry.
            cold.WaterState = 0;
            v.Aboard.Add(table.IdOf(s));
            if (!abed && !AtWork(world, v, cold)) Ai.TaskStart.Stand(table, s);
        }
    }

    /// <summary>
    /// Whether <paramref name="cold"/> is at work on a building <paramref name="v"/> carries (sitting on its seat, manning its turret, or on its
    /// way to it): it keeps that as the deck closes. Stood up, a sitter lost its seat to whoever looked for one in that tick.
    /// </summary>
    static bool AtWork(World world, Vehicle v, CharacterCold cold) =>
        cold.OperateSite is { } site && world.Buildings.Find(site) is { Carried: { } mount } && mount.Carrier == v.Id.Carrier;

    /// <summary>
    /// Whether a character may stand aboard: not seated, carried, held, down or dead.
    /// </summary>
    static bool Free(CharacterCold cold) =>
        cold is { Riding: null, CarriedBy.IsNone: true, InSomething: Locks.HeldState.None } && cold.Medical is not { Incapacitated: true };

    /// <summary>
    /// Each passenger the navmesh holds where it stands (the open deck built into it) walks on its own again.
    /// </summary>
    static void LetGo(World world, Vehicle v)
    {
        var table = world.Characters;
        for (int k = v.Aboard.Count - 1; k >= 0; k--)
        {
            if (!table.TryResolveNext(v.Aboard[k], out int slot)) continue;

            var at = table.Next[slot].Position;
            if (MathF.Abs(world.Walkability.GroundHeight(at.X, at.Z, at.Y) - at.Y) <= NavSlack) Leave(world, v, k);
        }
    }

    /// <summary>
    /// Passenger <paramref name="index"/> of <paramref name="v"/> leaves the deck; its own walk under way there keeps its place on the deck.
    /// </summary>
    static void Leave(World world, Vehicle v, int index)
    {
        if (world.Characters.TryResolveNext(v.Aboard[index], out int slot) && world.Characters.Cold(slot) is { } cold)
        {
            ref var hot = ref world.Characters.Next[slot];
            if (cold.Deck is { PathGoal: not null, Goal: { } goal })
            {
                // Its own walk goes on where it was going on the deck, which has moved since the walk was asked.
                var at = v.Position + Vector3.Transform(goal, v.Rotation);
                hot.Goal = new Vector2(at.X, at.Z);
                hot.Flags = (ushort)((hot.Flags & ~(ushort)MoveFlags.HasPath) | (ushort)MoveFlags.NeedPath);   // a path asked for there
            }

            cold.Aboard = null;
            hot.Velocity = Vector3.Zero;
        }

        v.Aboard.RemoveAt(index);
    }

    /// <summary>
    /// Everyone aboard <paramref name="v"/> leaves the deck where they stand (the vehicle is removed).
    /// </summary>
    public static void LeaveAll(World world, Vehicle v)
    {
        for (int k = v.Aboard.Count - 1; k >= 0; k--) Leave(world, v, k);
    }

    /// <summary>
    /// The passenger <paramref name="id"/> (in <paramref name="slot"/>) of <paramref name="v"/> leaves the deck (it takes a seat).
    /// </summary>
    public static void Leave(World world, Vehicle v, int slot, CharacterId id)
    {
        int index = v.Aboard.IndexOf(id);
        if (index >= 0) Leave(world, v, index);
        else if (world.Characters.Cold(slot) is { } cold) cold.Aboard = null;
    }

    /// <summary>
    /// Whether <paramref name="v"/> carries those on its deck now (<see cref="Gather"/>): it has a deck and a ramp that is not fully down.
    /// </summary>
    public static bool Carries(Vehicle v) => v.Definition is { Deck: not null, Ramp: not null } && !v.DeckOpen && !Awash(v);

    /// <summary>
    /// Whether one may stand on <paramref name="v"/>'s deck under or over the world's point <paramref name="at"/>.
    /// </summary>
    public static bool Stands(World world, Vehicle v, Vector3 at)
    {
        var deck = v.Definition.Deck!;
        var local = Local(v, at);
        return deck.Holds(local with { Y = Floor(deck, local) }) && DeckFloor.Of(world, v, deck).Free(new Vector2(local.X, local.Z));
    }

    /// <summary>
    /// The place on <paramref name="v"/>'s deck nearest the world's point <paramref name="at"/> where one of <paramref name="radius"/> may
    /// stand, in the vehicle's space.
    /// </summary>
    public static Vector3 Spot(World world, Vehicle v, Vector3 at, float radius)
    {
        var deck = v.Definition.Deck!;
        var kept = Kept(v, deck, Local(v, at), radius);
        var free = DeckFloor.Of(world, v, deck).Near(new Vector2(kept.X, kept.Z));
        return new Vector3(free.X, deck.FloorOr(free), free.Y);
    }

    /// <summary>
    /// The passenger in <paramref name="slot"/> of <paramref name="v"/> walks over the deck toward the world's point <paramref name="at"/>
    /// (something standing on the deck: a vehicle parked there).
    /// </summary>
    public static void WalkTo(World world, Vehicle v, int slot, CharacterCold cold, DeckPlace place, Vector3 at)
    {
        Rise(world, slot, cold);
        (place.PathGoal, place.Goal) = (null, Spot(world, v, at, Combat.CombatSteering.Radius(cold)));
    }

    #endregion

    #region Carrying

    /// <summary>
    /// Whether <paramref name="v"/> is a wreck whose deck is under the water: it takes nobody aboard, and
    /// those on it are thrown off as by a tilt, to swim.
    /// </summary>
    internal static bool Awash(Vehicle v) =>
        v.Destroyed && v.Definition.Deck is { } deck && v.Position.Y + deck.Height < Meitou.Data.World.WorldWater.Height;

    /// <summary>
    /// After the step (serial): past the tilt limit everyone aboard is thrown; else each passenger takes its walk's step on the deck and is put
    /// where that is now. <paramref name="motion"/> is the body's motion (its point's speed throws), <paramref name="dt"/> the tick.
    /// </summary>
    public static void Carry(World world, Vehicle v, BepuPhysics.BodyVelocity motion, Vector3 pivot, float dt, HullSea.Water water = default)
    {
        if (v.Aboard.Count == 0 || v.Definition.Deck is not { } deck) return;

        bool tipped = Vector3.Transform(Vector3.UnitY, v.Rotation).Y < MathF.Cos(deck.TiltLimit) || Awash(v);
        var table = world.Characters;
        var floor = DeckFloor.Of(world, v, deck);
        for (int k = v.Aboard.Count - 1; k >= 0; k--)
        {
            if (!table.TryResolveNext(v.Aboard[k], out int slot) || table.Cold(slot) is not { Deck: { } place } cold || !table.Next[slot].Alive)
            {
                v.Aboard.RemoveAt(k);
                continue;
            }

            if (place.Thrown) Falling(world, v, k, slot, cold, place, motion, pivot);
            else if (Abed(world, v, cold))
            {
                if (tipped) Throw(world, v, slot, cold, place, motion, pivot, deck);
                else Lie(world, v, slot, place);
            }
            else if (!Free(cold)) Leave(world, v, k);
            else if (tipped || Swamped(world, v, place, water)) Throw(world, v, slot, cold, place, motion, pivot, deck);
            else Step(world, v, slot, cold, place, deck, floor, dt);
        }

        if (!tipped) Apart(world, v, deck, floor);
    }

    /// <summary>
    /// Whether the water has covered the one standing at <paramref name="place"/> (<see cref="VehicleRiders.Covered"/>): it is thrown as by a
    /// tilt, as a ragdoll moving with the deck there.
    /// </summary>
    static bool Swamped(World world, Vehicle v, DeckPlace place, HullSea.Water water)
    {
        var at = v.Position + Vector3.Transform(place.Local, v.Rotation);
        return VehicleRiders.Covered(world, place.Covered, 0, at, water.At(at.X, at.Z).Height, VehicleRiders.StandingCover);
    }

    /// <summary>
    /// Whether <paramref name="cold"/> lies in a bed built on <paramref name="v"/>'s deck: it stays aboard, carried where the bed has it, and
    /// is thrown by a tilt or a crash as anyone on the deck (a bed holds nobody).
    /// </summary>
    static bool Abed(World world, Vehicle v, CharacterCold cold) =>
        cold is { InSomething: Locks.HeldState.Bed, InWhat: { } id } && world.Fixtures.Find(id) is { } bed && v.Cargo.Contains(bed.Building);

    /// <summary>
    /// One who lies in a bed aboard: kept where the engine laid it in the vehicle's space, moved and turned with the vehicle.
    /// </summary>
    static void Lie(World world, Vehicle v, int slot, DeckPlace place)
    {
        ref var hot = ref world.Characters.Next[slot];
        if (!place.Abed) (place.Abed, place.Local, place.Goal, place.Walk) = (true, Local(v, hot.Position), null, Vector3.Zero);

        hot.Position = v.Position + Vector3.Transform(place.Local, v.Rotation);
        hot.Yaw += MathF.IEEERemainder(v.Yaw - place.Yaw, MathF.Tau);
        place.Yaw = v.Yaw;
    }

    /// <summary>
    /// One passenger's tick aboard: its walk's step toward its goal, kept on the deck, then put there in the world, turned with the vehicle.
    /// </summary>
    static void Step(World world, Vehicle v, int slot, CharacterCold cold, DeckPlace place, DeckDefinition deck, DeckFloor floor, float dt)
    {
        ref var hot = ref world.Characters.Next[slot];
        // Out of a bed aboard: it stands where the engine put it, on the deck.
        if (place.Abed)
        {
            var lay = Local(v, hot.Position);
            (place.Abed, place.Local) = (false, lay with { Y = Floor(deck, lay) });
        }

        // The player's order comes first: a walk of its own waits until the cage is seen to.
        if (place.Cage is null) OwnWalk(world, v, slot, cold, place, deck);
        var walk = Vector3.Zero;
        if (place.Goal is { } goal)
        {
            float speed = MathF.Min(hot.MaxSpeed, SpeedMode.Cap(cold.RunSpeed, hot.WalkSpeed));
            walk = Vector3.Transform(Leg(place, floor, goal, speed, dt), v.Rotation) with { Y = 0 };
        }

        place.Local = Kept(v, deck, place.Local, Combat.CombatSteering.Radius(cold));
        place.Walk = walk;
        hot.Position = v.Position + Vector3.Transform(place.Local, v.Rotation);
        hot.Yaw += MathF.IEEERemainder(v.Yaw - place.Yaw, MathF.Tau);
        place.Yaw = v.Yaw;
        if (place is { Cage: { } locked, LockWork: { } worked }) LockCage(world, v, slot, cold, place, locked, worked);
        else if (place.Cage is { } cage) PutInCage(world, v, slot, cold, place, cage);
    }

    /// <summary>
    /// A tick of a passenger's walk to <paramref name="goal"/>: a step along the floor's way there (<see cref="DeckFloor.Toward"/>), the walk
    /// ended at the goal or where no way leads to it. Returns the speed it walks at in the vehicle's space (none once it stands).
    /// </summary>
    static Vector3 Leg(DeckPlace place, DeckFloor floor, Vector3 goal, float speed, float dt)
    {
        var at = new Vector2(place.Local.X, place.Local.Z);
        var end = new Vector2(goal.X, goal.Z);
        if (floor.Toward(at, end) is not { } toward)
        {
            place.Goal = null;
            return Vector3.Zero;
        }

        var away = toward - at;
        float distance = away.Length();
        float step = MathF.Min(distance, speed * dt);
        if (distance > MinDistance) place.Local += new Vector3(away.X, 0, away.Y) / distance * step;
        if (toward == end && distance - step <= Arrive) place.Goal = null;

        return place.Goal is null || distance <= MinDistance ? Vector3.Zero : new Vector3(away.X, 0, away.Y) / distance * speed;
    }

    /// <summary>
    /// The ways two passengers at one point part (by their places in the list).
    /// </summary>
    static readonly Vector2[] s_ways = [new(1, 0), new(0, 1), new(-1, 0), new(0, -1), new(0.7f, 0.7f), new(-0.7f, 0.7f), new(-0.7f, -0.7f), new(0.7f, -0.7f)];

    /// <summary>
    /// The passengers on their feet kept apart by the engine's rule for bodies on the ground (its movement's body contact, which leaves out one
    /// on a carrier's floor): two standing bodies, each solid over the engine's share of its footprint, take half of their overlap each a tick;
    /// a walker gives way to one standing, which does not; two walkers are not solid to each other, and a sitter is in nobody's way. One at
    /// work (a gunner) stays. Never into what stands on the deck. And a walker near its goal with one standing on it has arrived, as on the
    /// ground.
    /// </summary>
    static void Apart(World world, Vehicle v, DeckDefinition deck, DeckFloor floor)
    {
        var table = world.Characters;
        var all = new List<(int Slot, CharacterCold Cold, DeckPlace Place, float Radius, bool Fixed)>();
        foreach (var id in v.Aboard)
        {
            if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { Deck: { Thrown: false, Abed: false } place } cold) continue;

            byte task = table.Next[slot].Task;
            if (task == (byte)CharacterTask.Rest) continue;

            all.Add((slot, cold, place, Combat.CombatSteering.Radius(cold), task == (byte)CharacterTask.Operate));
        }

        for (int i = 0; i < all.Count; i++)
            for (int j = i + 1; j < all.Count; j++)
                Part(v, deck, floor, all[i], all[j], s_ways[(i + j) % s_ways.Length]);

        foreach (var (slot, _, place, _, _) in all)
            table.Next[slot].Position = v.Position + Vector3.Transform(place.Local, v.Rotation);
    }

    /// <summary>
    /// Two passengers whose bodies overlap give way along the line between them (<paramref name="way"/> when they stand at one point).
    /// </summary>
    static void Part(Vehicle v, DeckDefinition deck, DeckFloor floor, (int Slot, CharacterCold Cold, DeckPlace Place, float Radius, bool Fixed) a,
        (int Slot, CharacterCold Cold, DeckPlace Place, float Radius, bool Fixed) b, Vector2 way)
    {
        Arrived(a.Place, b.Place, b.Radius);
        Arrived(b.Place, a.Place, a.Radius);
        bool aWalks = a.Place.Goal is not null, bWalks = b.Place.Goal is not null;
        if (aWalks && bWalks || a.Fixed && b.Fixed) return;

        var between = new Vector2(b.Place.Local.X - a.Place.Local.X, b.Place.Local.Z - a.Place.Local.Z);
        float reach = (a.Radius + b.Radius) * MovementSystem.BodyShare, distance = between.Length();
        if (distance >= reach) return;

        var push = (distance > MinDistance ? between / distance : way) * (reach - distance) * 0.5f;
        if (!a.Fixed && !(bWalks && !aWalks)) Shift(v, deck, floor, a, -push);
        if (!b.Fixed && !(aWalks && !bWalks)) Shift(v, deck, floor, b, push);
    }

    /// <summary>
    /// A walker within the engine's arrive radius of its goal, where <paramref name="other"/> stands with its footprint
    /// (<paramref name="radius"/>) over the goal, stops short of it: it has arrived.
    /// </summary>
    static void Arrived(DeckPlace walker, DeckPlace other, float radius)
    {
        if (walker.Goal is not { } goal || other.Goal is not null) return;
        if (Vector3.Distance(walker.Local, goal) > MovementSystem.ArriveRadius || Vector3.Distance(other.Local, goal) >= radius) return;

        (walker.Goal, walker.Walk) = (null, Vector3.Zero);
    }

    /// <summary>
    /// One passenger moved by <paramref name="by"/> (x, z) on the deck, unless it stood free and would no longer.
    /// </summary>
    static void Shift(Vehicle v, DeckDefinition deck, DeckFloor floor, (int Slot, CharacterCold Cold, DeckPlace Place, float Radius, bool Fixed) one,
        Vector2 by)
    {
        var at = new Vector2(one.Place.Local.X, one.Place.Local.Z);
        if (floor.Free(at) && !floor.Free(at + by)) return;

        one.Place.Local = Kept(v, deck, one.Place.Local + new Vector3(by.X, 0, by.Y), one.Radius);
    }

    /// <summary>
    /// A passenger's own walk (a job's or a task's path asked for, which it does not follow aboard): a new one whose goal lies on the deck, or
    /// within <see cref="OffDeck"/> of it, is walked over the deck to that place in the vehicle's space where it is now (the world goal stays
    /// where it was asked as the vehicle moves on); once there the walk ends as a path's end does. One off the deck fails at once.
    /// </summary>
    static void OwnWalk(World world, Vehicle v, int slot, CharacterCold cold, DeckPlace place, DeckDefinition deck)
    {
        ref var hot = ref world.Characters.Next[slot];
        if (((MoveFlags)hot.Flags & MoveFlags.AnyPath) == 0)
        {
            place.PathGoal = null;
            return;
        }

        if (place.PathGoal == hot.Goal)
        {
            if (place.Goal is not null) return;

            place.PathGoal = null;
            MovementSystem.FinishWalk(world, slot);
            return;
        }

        var local = Local(v, new Vector3(hot.Goal.X, v.Position.Y + deck.Height, hot.Goal.Y));
        var kept = Kept(v, deck, local, Combat.CombatSteering.Radius(cold));
        if (Vector2.Distance(new(kept.X, kept.Z), new(local.X, local.Z)) > OffDeck)
        {
            MovementSystem.FailWalk(world, slot);   // off the deck: nothing aboard reaches it
            return;
        }

        (place.PathGoal, place.Goal) = (hot.Goal, kept);
    }

    /// <summary>
    /// A point of the deck moved onto it: within its rectangle or a pocket (the nearest, each less <paramref name="radius"/>; a pocket from the
    /// rectangle's side, so one walks into it), out of the vehicle's other body boxes by the nearer side, on the deck's height.
    /// </summary>
    static Vector3 Kept(Vehicle v, DeckDefinition deck, Vector3 local, float radius)
    {
        var (x, z) = Within(new DeckArea(deck.Min, deck.Max), local, radius);
        // With levels the deck is their union: a point whose footprint lies on its floor stays, across the levels' meeting edges.
        if (deck.Levels.Count > 0 && OnFloor(deck, local, radius)) (x, z) = (local.X, local.Z);
        foreach (var level in deck.Levels)
        {
            var (lx, lz) = Within(new DeckArea(level.Min, level.Max), local, radius);
            if (Vector2.DistanceSquared(new(lx, lz), new(local.X, local.Z)) < Vector2.DistanceSquared(new(x, z), new(local.X, local.Z)))
                (x, z) = (lx, lz);
        }

        foreach (var pocket in deck.Pockets)
        {
            int side = deck.SideOf(pocket);
            var open = side < 0 ? pocket with { Max = pocket.Max with { X = pocket.Max.X + 2 * radius } }
                : pocket with { Min = pocket.Min with { X = pocket.Min.X - 2 * radius } };
            var (px, pz) = Within(open, local, radius);
            if (Vector2.DistanceSquared(new(px, pz), new(local.X, local.Z)) < Vector2.DistanceSquared(new(x, z), new(local.X, local.Z)))
                (x, z) = (px, pz);
        }

        foreach (var box in v.Definition.Boxes)
            (x, z) = OutOf(box, deck.FloorOr(new Vector2(x, z)), x, z, radius);

        return new Vector3(x, deck.FloorOr(new Vector2(x, z)), z);
    }

    /// <summary>
    /// Whether the floor reaches <paramref name="radius"/> round the point (x, z) of <paramref name="local"/> every way.
    /// </summary>
    static bool OnFloor(DeckDefinition deck, Vector3 local, float radius)
    {
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (deck.FloorAt(new Vector2(local.X + dx * radius, local.Z + dz * radius)) is null) return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The point (x, z) of <paramref name="local"/> kept within <paramref name="area"/> less <paramref name="radius"/>.
    /// </summary>
    static (float X, float Z) Within(DeckArea area, Vector3 local, float radius) =>
        (Math.Clamp(local.X, area.Min.X + radius, MathF.Max(area.Min.X + radius, area.Max.X - radius)),
            Math.Clamp(local.Z, area.Min.Y + radius, MathF.Max(area.Min.Y + radius, area.Max.Y - radius)));

    /// <summary>
    /// (x, z) out of <paramref name="box"/>'s footprint grown by <paramref name="radius"/> by its nearer side, when the box stands on the deck's
    /// <paramref name="height"/>; unchanged otherwise.
    /// </summary>
    static (float X, float Z) OutOf(BodyBox box, float height, float x, float z, float radius)
    {
        var half = box.Size / 2 + new Vector3(radius);
        if (MathF.Abs(box.Centre.Y - height) > half.Y || MathF.Abs(x - box.Centre.X) >= half.X || MathF.Abs(z - box.Centre.Z) >= half.Z) return (x, z);

        float dx = half.X - MathF.Abs(x - box.Centre.X), dz = half.Z - MathF.Abs(z - box.Centre.Z);
        return dx < dz
            ? (box.Centre.X + MathF.CopySign(half.X, x - box.Centre.X), z)
            : (x, box.Centre.Z + MathF.CopySign(half.Z, z - box.Centre.Z));
    }

    /// <summary>
    /// The tilt throws a passenger: knocked out for the deck's seconds at least and its ragdoll launched at the speed the body moves its point at.
    /// It is held at its place on the deck until the ragdoll starts (<see cref="Falling"/>).
    /// </summary>
    static void Throw(World world, Vehicle v, int slot, CharacterCold cold, DeckPlace place, BepuPhysics.BodyVelocity motion, Vector3 pivot,
        DeckDefinition deck)
    {
        Unbed(world, slot, cold, place);
        if (cold.Medical is not { Incapacitated: true }) world.SystemOf<VehicleSystem>()?.Lost(world, v, slot);
        var events = new List<MedicalEvent>();
        cold.Medical?.KnockOut(deck.KnockOutSeconds, events);
        Ai.TaskStart.Stand(world.Characters, slot);
        place.Thrown = true;
        Hold(world, v, slot, cold, place, motion, pivot);
    }

    /// <summary>
    /// One about to be thrown leaves the bed it lies in, if any: the bed is free again and its place on the deck stays where it lay.
    /// </summary>
    static void Unbed(World world, int slot, CharacterCold cold, DeckPlace place)
    {
        if (cold.InSomething != Locks.HeldState.Bed) return;

        world.Fixtures.LeaveBed(world, world.Characters.IdOf(slot));
        place.Abed = false;
    }

    /// <summary>
    /// A thrown passenger waiting for its ragdoll (the ragdolls start over a few ticks): kept at its place on the deck, its launch the speed the
    /// body moves that point at now, so the ragdoll starts on the deck moving with it, not where the deck was; off the deck once the ragdoll took
    /// the launch, or once it is up again without one.
    /// </summary>
    static void Falling(World world, Vehicle v, int index, int slot, CharacterCold cold, DeckPlace place, BepuPhysics.BodyVelocity motion,
        Vector3 pivot)
    {
        if (cold.Launch is null || cold.Medical is not { Incapacitated: true })
        {
            Leave(world, v, index);
            return;
        }

        Hold(world, v, slot, cold, place, motion, pivot);
    }

    /// <summary>
    /// A thrown passenger put at its place on the deck, its launch the body's speed there.
    /// </summary>
    static void Hold(World world, Vehicle v, int slot, CharacterCold cold, DeckPlace place, BepuPhysics.BodyVelocity motion, Vector3 pivot)
    {
        ref var hot = ref world.Characters.Next[slot];
        hot.Position = v.Position + Vector3.Transform(place.Local, v.Rotation);
        cold.Launch = place.Fling ?? motion.Linear + Vector3.Cross(motion.Angular, hot.Position - pivot);
    }

    /// <summary>
    /// A crash knocks the passenger in <paramref name="slot"/> down: knocked out for the deck's seconds at least,
    /// flung on at <paramref name="fling"/> (the speed it had before the jolt) once its ragdoll starts, held on the deck until then.
    /// </summary>
    public static void Knock(World world, Vehicle v, int slot, CharacterCold cold, Vector3 fling)
    {
        if (cold.Deck is not { } place || v.Definition.Deck is not { } deck || place.Thrown) return;

        Unbed(world, slot, cold, place);
        if (cold.Medical is not { Incapacitated: true }) world.SystemOf<VehicleSystem>()?.Lost(world, v, slot);
        var events = new List<MedicalEvent>();
        cold.Medical?.KnockOut(deck.KnockOutSeconds, events);
        Ai.TaskStart.Stand(world.Characters, slot);
        (place.Thrown, place.Fling) = (true, fling);
        world.Characters.Next[slot].Position = v.Position + Vector3.Transform(place.Local, v.Rotation);
        cold.Launch = fling;
    }

    #endregion

    #region Orders

    /// <summary>
    /// How far behind a carried turret its gunner is walked to (units).
    /// </summary>
    const float GunnerBack = 6;

    /// <summary>
    /// The player's order to a passenger (one of <paramref name="who"/>, all the order names): a move walks it on the deck toward its point's
    /// place in the vehicle's space (kept on the deck; the point as the engine scatters a group's, <see cref="Point"/>), a stop
    /// stands it; an order to man a turret this vehicle carries walks it behind the turret and goes on (the turret takes it on once it is near), and
    /// one to a bed on its deck, or to pick up somebody on it, goes on as it is; one to put the captive it carries in a cage there, or to lock one, is carried
    /// out here (<see cref="PutInCage"/>, <see cref="LockCage"/>; not to unlock one: the engine lets a prisoner out onto the navmesh, which is the
    /// ground under a closed deck); any other is dropped while it is aboard. True when the order is taken here.
    /// </summary>
    public static bool Order(World world, Vehicle v, int slot, CharacterCold cold, DeckPlace place, SimCommand command,
        IReadOnlyList<CharacterId> who)
    {
        var deck = v.Definition.Deck!;
        float radius = Combat.CombatSteering.Radius(cold);
        (place.Cage, place.LockWork) = (null, null);
        switch (command)
        {
            case MoveOrder move:
                // A target off the deck is out of reach aboard: the order is dropped, not walked to the deck's edge.
                if (!deck.Holds(Local(v, move.Target), OverReach)) return true;

                Rise(world, slot, cold);
                var to = Kept(v, deck, Local(v, Point(world, move, world.Characters.IdOf(slot), who)), radius);
                var free = DeckFloor.Of(world, v, deck).Near(new Vector2(to.X, to.Z));
                place.Goal = new Vector3(free.X, deck.FloorOr(free), free.Y);
                return true;
            case StopCommand:
                Rise(world, slot, cold);
                place.Goal = null;
                return true;
            case Production.UseTurretOrder use when world.Buildings.Find(use.Site) is { Carried: { } mount } && mount.Carrier == v.Id.Carrier:
                place.Goal = Kept(v, deck, mount.Local - Vector3.Transform(Vector3.UnitZ, mount.Turn) * GunnerBack, radius);
                return false;
            case Locks.UseBedOrder use when OnDeck(world, v, use.Bed):
            case Locks.PutInBedOrder { Bed: { } named } when OnDeck(world, v, named):
                return false;
            case Meitou.Simulation.Crime.PutInCageOrder { Cage: { } cage } when !cold.Carrying.IsNone && CageOn(world, v, cage) is { } standing:
                GoToCage(world, v, slot, cold, place, standing.Local, cage, null);
                return true;
            // As the engine has it: Lock or Unlock on an empty cage given to a carrier puts the one it carries in.
            case Locks.DoorLockOrder { Door: var door } when !cold.Carrying.IsNone && CageOn(world, v, door) is { } empty
                && Locks.FixtureRegistry.IsFree(world.Characters, empty.Cage):
                GoToCage(world, v, slot, cold, place, empty.Local, door, null);
                return true;
            case Locks.DoorLockOrder { Lock: true, Door: var door } when CageOn(world, v, door) is { } open && open.Cage.Owner == cold.Faction:
                if (!Locking(world, v, door)) GoToCage(world, v, slot, cold, place, open.Local, door, 0);
                return true;
            // One on the deck is picked up by a passenger as anywhere, and put down again.
            case Meitou.Simulation.Carrying.PickUpOrder pick when world.Characters.TryResolveNext(pick.Target, out int body)
                && deck.Holds(Local(v, world.Characters.Next[body].Position), OverReach):
            case Meitou.Simulation.Carrying.PutDownOrder when !cold.Carrying.IsNone:
                return false;
            default:
                return true;
        }
    }

    /// <summary>
    /// Where a move order sends <paramref name="id"/> of those it names (<paramref name="who"/>): its own point when the order gives it one,
    /// else its place in the engine's scatter round the target, as on the ground.
    /// </summary>
    static Vector3 Point(World world, MoveOrder move, CharacterId id, IReadOnlyList<CharacterId> who)
    {
        if (move.Points is { } points && points.TryGetValue(id, out var own)) return own;

        int index = -1;
        for (int k = 0; k < who.Count && index < 0; k++)
            if (who[k] == id) index = k;

        if (index < 0) return move.Target;

        var spot = Formation.Scatter(who.Count, new Vector2(move.Target.X, move.Target.Z))[index];
        return new Vector3(spot.X, move.Target.Y, spot.Y);
    }

    /// <summary>
    /// A passenger given an order of the deck's own gets out of the bed it lies in first (the engine never sees that order, so nothing else
    /// would get it up): it stands where the engine puts it, and its step takes its place on the deck from there.
    /// </summary>
    static void Rise(World world, int slot, CharacterCold cold)
    {
        if (cold.InSomething != Locks.HeldState.Bed || !world.Fixtures.LeaveBed(world, world.Characters.IdOf(slot))) return;

        Ai.TaskStart.Stand(world.Characters, slot);
    }

    /// <summary>
    /// Whether the bed <paramref name="id"/> is built on <paramref name="v"/>'s deck: an order to it goes on to the engine, whose walk to it is
    /// walked over the deck (<see cref="OwnWalk"/>).
    /// </summary>
    static bool OnDeck(World world, Vehicle v, string id) =>
        world.Fixtures.Find(id) is { Kind: Locks.FixtureKind.Bed } bed && v.Cargo.Contains(bed.Building);

    /// <summary>
    /// The cage <paramref name="id"/> with its place in <paramref name="v"/>'s space, or null when it is not one built on its deck.
    /// </summary>
    static (Locks.Fixture Cage, Vector3 Local)? CageOn(World world, Vehicle v, string id) =>
        world.Fixtures.Find(id) is { Kind: Locks.FixtureKind.Cage } cage && v.Cargo.Contains(cage.Building)
            && world.Buildings.Find(cage.Building) is { Carried: { } mount } ? (cage, mount.Local) : null;

    static void GoToCage(World world, Vehicle v, int slot, CharacterCold cold, DeckPlace place, Vector3 at, string id, float? lockWork)
    {
        WalkTo(world, v, slot, cold, place, v.Position + Vector3.Transform(at, v.Rotation));
        (place.Cage, place.LockWork) = (id, lockWork);
    }

    /// <summary>
    /// Whether a passenger of <paramref name="v"/> sees to locking the cage <paramref name="id"/> already (an order to several is one's work).
    /// </summary>
    static bool Locking(World world, Vehicle v, string id) =>
        v.Aboard.Exists(a => world.Characters.TryResolveNext(a, out int s) && world.Characters.Cold(s)?.Deck is { LockWork: not null } at && at.Cage == id);

    /// <summary>
    /// Whether one at <paramref name="place"/> reaches <paramref name="cage"/> standing at <paramref name="at"/>, by the engine's reach (more once it
    /// stands) and level for a cage.
    /// </summary>
    static bool Reaches(DeckPlace place, Locks.Fixture cage, Vector3 at) =>
        Vector2.Distance(new(place.Local.X, place.Local.Z), new(at.X, at.Z)) < cage.UseRange * (place.Goal is null ? Locks.FixtureRegistry.StillReachFactor : 1)
            && MathF.Abs(place.Local.Y - at.Y) < Locks.FixtureRegistry.WorkHeight;

    static void LeaveCage(DeckPlace place) => (place.Cage, place.LockWork, place.Goal, place.Walk) = (null, null, null, Vector3.Zero);

    /// <summary>
    /// A tick of an order to lock the cage <paramref name="id"/>, <paramref name="worked"/> seconds in: in reach it stands and works as long as the
    /// engine has a lock take. Over when the cage is locked or gone, a fight starts or the walk ended short of it.
    /// </summary>
    static void LockCage(World world, Vehicle v, int slot, CharacterCold cold, DeckPlace place, string id, float worked)
    {
        if (CageOn(world, v, id) is not var (cage, at) || cage.Lock is not { EffectivelyLocked: false } || cold.InCombat)
        {
            LeaveCage(place);
            return;
        }

        if (!Reaches(place, cage, at))
        {
            if (place.Goal is null) LeaveCage(place);
            return;
        }

        (place.Goal, place.Walk) = (null, Vector3.Zero);
        if (cold.StaggeredUntil > world.Tick) return;

        place.LockWork = worked += world.TickSeconds;
        cold.LockWork = (world.Tick, MathF.Min(1, worked / Locks.LockSystem.LockWorkSeconds), true);
        if (worked < Locks.LockSystem.LockWorkSeconds) return;

        LeaveCage(place);
        if (cage.Rack) cage.WantsLock = true;
        world.Fixtures.SetLocked(cage, true);
        world.EmitSound(SoundKind.Locked, slot, world.Characters.Next[slot].Position);
    }

    /// <summary>
    /// A tick of an order to put a captive in the cage <paramref name="id"/>, by the engine's reach and level for a cage: in reach, the carrier lets
    /// go of it and it is imprisoned; the order ends too when the cage is taken or gone, or the walk ended short of it. Not left to the engine,
    /// whose own walk to a cage counts as another order once the cage has moved a unit from its goal: any vehicle under way.
    /// </summary>
    static void PutInCage(World world, Vehicle v, int slot, CharacterCold cold, DeckPlace place, string id)
    {
        var table = world.Characters;
        var carrier = table.IdOf(slot);
        if (cold.Carrying.IsNone || CageOn(world, v, id) is not var (cage, at) || !Locks.FixtureRegistry.IsFree(table, cage))
        {
            if (!cold.Carrying.IsNone) world.PostAbout(cold, Loc.Tr("{1}: no free cage nearby", table.NameOf(carrier)));
            LeaveCage(place);
            return;
        }

        bool near = Reaches(place, cage, at);
        if (!near && place.Goal is not null) return;

        var captive = cold.Carrying;
        LeaveCage(place);
        if (!near || world.SystemOf<Meitou.Simulation.Carrying.CarrySystem>()?.LetGo(world, slot) != true || !world.Fixtures.Imprison(world, captive, cage))
        {
            world.PostAbout(cold, Loc.Tr("{1} could not put the captive in the cage", table.NameOf(carrier)));
            return;
        }

        // As the engine's own put-in: the captive's faction and squad remember who caged it.
        if (table.TryResolveNext(captive, out int caged)) world.SystemOf<Meitou.Simulation.Crime.ArrestSystem>()?.Deeds?.Caged(world, slot, caged);
    }

    internal static Vector3 Local(Vehicle v, Vector3 at) => Vector3.Transform(at - v.Position, Quaternion.Conjugate(v.Rotation));

    /// <summary>
    /// The deck's floor under the point <paramref name="local"/> of the vehicle's space (the deck's height off it).
    /// </summary>
    static float Floor(DeckDefinition deck, Vector3 local) => deck.FloorOr(new Vector2(local.X, local.Z));

    /// <summary>
    /// Whether the flat world point <paramref name="goal"/> lies over <paramref name="v"/>'s deck: read at the deck's height, or with levels
    /// wherever its floor is.
    /// </summary>
    static bool Over(Vehicle v, DeckDefinition deck, Vector2 goal)
    {
        var local = Local(v, new Vector3(goal.X, v.Position.Y + deck.Height, goal.Y));
        return deck.Levels.Count == 0 ? deck.Holds(local) : deck.FloorAt(new Vector2(local.X, local.Z)) is not null;
    }

    #endregion
}
