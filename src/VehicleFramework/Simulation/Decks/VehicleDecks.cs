using System.Numerics;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Movement;
using static VehicleFramework.Vehicles.BodySpace;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The characters on a closed deck. A vehicle with a deck and a ramp that is not open (its ramp not fully down,
/// <see cref="VehicleDeckNav.Open"/>) takes everyone standing on its deck aboard: it carries them in its own space, they walk only on the deck (its
/// rectangle less their footprint, out of its other body boxes), round what stands on it and apart from each other (<see cref="DeckWalks"/>), and
/// the player's move orders to them walk them there (<see cref="DeckOrders"/>). Once the deck is open again
/// and the navmesh has it where they stand, they walk on it as anyone does. A tilt past the deck's limit knocks everyone aboard out and throws them
/// at the speed the vehicle moves them; a passenger downed, dead, carried or seated otherwise is no longer carried here: a body lying on the
/// deck rides it as a ragdoll (<see cref="VehicleObstacles"/>), and is taken aboard again once it is up. Not saved: those standing on a closed deck
/// are taken aboard again.
/// </summary>
internal static class VehicleDecks
{
    /// <summary>
    /// How near the navmesh's height under it a passenger on an open deck must be to leave (units).
    /// </summary>
    const float NavSlack = 3;
    /// <summary>
    /// How far above or below a deck's height a point counts as over it (units: a body lying on it).
    /// </summary>
    internal const float OverReach = 20;
    /// <summary>
    /// How deep under a floor, or in the ground, something is more than unevenly put there (units).
    /// </summary>
    internal const float Sunk = 2;

    #region The deck

    /// <summary>
    /// Whether <paramref name="v"/> carries those on its deck now (<see cref="Gather"/>): it has a deck and a ramp that is not fully down.
    /// </summary>
    public static bool Carries(Vehicle v) => v.Definition is { Deck: not null, Ramp: not null } && !v.DeckOpen && !Awash(v);

    /// <summary>
    /// Whether <paramref name="v"/> is a wreck whose deck is under the water: it takes nobody aboard, and
    /// those on it are thrown off as by a tilt, to swim.
    /// </summary>
    internal static bool Awash(Vehicle v) =>
        v.Destroyed && v.Definition.Deck is { } deck && v.Position.Y + deck.Height < Meitou.Data.World.WorldWater.Height;

    /// <summary>
    /// Whether the point <paramref name="local"/> of the space of a vehicle of <paramref name="d"/> is in its hull under the deck. Nothing gets
    /// there but over a load: it stood on the deck the vehicle had when it was saved, and its mod has made that higher since.
    /// </summary>
    internal static bool InHull(VehicleDefinition d, Vector3 local) =>
        d.Deck?.FloorAt(Flat(local)) is { } floor && local.Y < floor - Sunk && local.Y >= -d.Size.Y / 2;

    /// <summary>
    /// Whether the flat world point <paramref name="goal"/> lies over <paramref name="v"/>'s deck: read at the deck's height, or with levels
    /// wherever its floor is.
    /// </summary>
    static bool Over(Vehicle v, DeckDefinition deck, Vector2 goal)
    {
        var local = Local(v, new Vector3(goal.X, v.Position.Y + deck.Height, goal.Y));
        return deck.Levels.Count == 0 ? deck.Holds(local) : deck.FloorAt(Flat(local)) is not null;
    }

    /// <summary>
    /// The deck's floor under the point <paramref name="local"/> of the vehicle's space (the deck's height off it).
    /// </summary>
    internal static float Floor(DeckDefinition deck, Vector3 local) => deck.FloorOr(Flat(local));

    #endregion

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
                var at = InWorld(v, goal);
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

            table.Place(s, InWorld(v, local), hot.Yaw, (CharacterTask)hot.Task);
        }
    }

    #endregion

    #region Carrying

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
            else
            {
                DeckWalks.Step(world, v, slot, cold, place, deck, floor, dt);
                DeckOrders.Work(world, v, slot, cold, place);
            }
        }

        if (!tipped) DeckWalks.Apart(world, v, deck, floor);
    }

    /// <summary>
    /// Whether the water has covered the one standing at <paramref name="place"/> (<see cref="VehicleRiders.Covered"/>): it is thrown as by a
    /// tilt, as a ragdoll moving with the deck there.
    /// </summary>
    static bool Swamped(World world, Vehicle v, DeckPlace place, HullSea.Water water)
    {
        var at = InWorld(v, place.Local);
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

        hot.Position = InWorld(v, place.Local);
        hot.Yaw += MathF.IEEERemainder(v.Yaw - place.Yaw, MathF.Tau);
        place.Yaw = v.Yaw;
    }

    #endregion

    #region Thrown

    /// <summary>
    /// The tilt throws a passenger: knocked out for the deck's seconds at least and its ragdoll launched at the speed the body moves its point at.
    /// It is held at its place on the deck until the ragdoll starts (<see cref="Falling"/>).
    /// </summary>
    static void Throw(World world, Vehicle v, int slot, CharacterCold cold, DeckPlace place, BepuPhysics.BodyVelocity motion, Vector3 pivot,
        DeckDefinition deck)
    {
        KnockOut(world, v, slot, cold, place, deck);
        Hold(world, v, slot, cold, place, motion, pivot);
    }

    /// <summary>
    /// A crash knocks the passenger in <paramref name="slot"/> down: knocked out for the deck's seconds at least,
    /// flung on at <paramref name="fling"/> (the speed it had before the jolt) once its ragdoll starts, held on the deck until then.
    /// </summary>
    public static void Knock(World world, Vehicle v, int slot, CharacterCold cold, Vector3 fling)
    {
        if (cold.Deck is not { } place || v.Definition.Deck is not { } deck || place.Thrown) return;

        KnockOut(world, v, slot, cold, place, deck);
        place.Fling = fling;
        world.Characters.Next[slot].Position = InWorld(v, place.Local);
        cold.Launch = fling;
    }

    /// <summary>
    /// A passenger knocked out for the deck's seconds at least, out of the bed it lies in, and held for its ragdoll (<see cref="Falling"/>).
    /// </summary>
    static void KnockOut(World world, Vehicle v, int slot, CharacterCold cold, DeckPlace place, DeckDefinition deck)
    {
        Unbed(world, slot, cold, place);
        if (cold.Medical is not { Incapacitated: true }) world.SystemOf<VehicleSystem>()?.Lost(world, v, slot);
        var events = new List<MedicalEvent>();
        cold.Medical?.KnockOut(deck.KnockOutSeconds, events);
        Ai.TaskStart.Stand(world.Characters, slot);
        place.Thrown = true;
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
        hot.Position = InWorld(v, place.Local);
        cold.Launch = place.Fling ?? motion.Linear + Vector3.Cross(motion.Angular, hot.Position - pivot);
    }

    #endregion
}
