using System.Numerics;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Movement;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where a deck passenger stands on its vehicle's deck (<see cref="CharacterCold.Aboard"/>, <see cref="VehicleDecks"/>).
/// </summary>
public sealed class DeckPlace(VehicleId vehicle, Vector3 local, float yaw) : CarrierPlace(vehicle.Carrier)
{
    /// <summary>
    /// The vehicle whose deck it stands on.
    /// </summary>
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
    /// Whether the tilt threw it and it is held at its place until its ragdoll starts (<see cref="VehicleDecks"/>).
    /// </summary>
    public bool Thrown { get; set; }
    /// <summary>
    /// The speed a crash flung it at (kept while it waits for its ragdoll; null: the deck's own speed there, as the tilt throws).
    /// </summary>
    public Vector3? Fling { get; set; }
}

/// <summary>
/// Where a building carried on a vehicle's deck stands there (<see cref="Construction.BuildSite.Mount"/>; README.md "Deck furniture"): its
/// place and turn in the vehicle's space.
/// </summary>
public sealed record DeckMount(VehicleId Vehicle, Vector3 Local, Quaternion Turn);

/// <summary>
/// The characters on a closed deck (README.md "Deck passengers"). A vehicle with a deck and a ramp that is not open (its ramp not fully down,
/// <see cref="VehicleDeckNav.Open"/>) takes everyone standing on its deck aboard: it carries them in its own space, they walk only on the deck (its
/// rectangle less their footprint, out of its other body boxes) and the player's move orders to them walk them there. Once the deck is open again
/// and the navmesh has it where they stand, they walk on it as anyone does. A tilt past the deck's limit knocks everyone aboard out and throws them
/// at the speed the vehicle moves them; a passenger downed, dead, carried or seated otherwise leaves the deck. Not saved: those standing on a
/// closed deck are taken aboard again.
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

    #region Boarding and leaving

    /// <summary>
    /// Before the step (serial): a closed deck takes those standing on it aboard (and as it closes cuts off the walks to it from outside); an open
    /// one lets go of those the navmesh holds.
    /// </summary>
    public static void Gather(World world, Vehicle v)
    {
        if (v.Definition is not { Deck: { } deck, Ramp: not null } || Awash(v)) return;

        if (v.RampDown && v.RampLowered >= 1) LetGo(world, v);
        else TakeAboard(world, v, deck);
        if (!v.DeckClosed && !(v.RampDown && v.RampLowered >= 1)) CutOff(world, v);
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
            if (!v.Definition.Deck!.Holds(Local(v, new Vector3(hot.Goal.X, v.Position.Y + v.Definition.Deck.Height, hot.Goal.Y)))) continue;

            MovementSystem.FailWalk(world, s);
        }
    }

    /// <summary>
    /// Everyone standing on the deck who is free to walk comes aboard, their walk elsewhere stopped.
    /// </summary>
    static void TakeAboard(World world, Vehicle v, DeckDefinition deck)
    {
        var table = world.Characters;
        float reach = v.Definition.Radius;
        for (int s = 0; s < table.HighWater; s++)
        {
            ref var hot = ref table.Next[s];
            if (!hot.Alive || table.Cold(s) is not { } cold || !Free(cold) || cold.Deck is not null) continue;
            if (Vector2.Distance(new(hot.Position.X, hot.Position.Z), new(v.Position.X, v.Position.Z)) > reach) continue;

            var local = Local(v, hot.Position);
            if (!deck.Holds(local)) continue;

            cold.Aboard = new DeckPlace(v.Id, local with { Y = deck.Height }, v.Yaw);
            // As a seat's rider (VehicleRiders.Hold): the engine no longer finds its water state, and a deck is dry.
            cold.WaterState = 0;
            v.Aboard.Add(table.IdOf(s));
            Ai.TaskStart.Stand(table, s);
        }
    }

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

    #endregion

    #region Carrying

    /// <summary>
    /// Whether <paramref name="v"/> is a wreck whose deck is under the water (README.md "Explosion"): it takes nobody aboard, and
    /// those on it are thrown off as by a tilt, to swim.
    /// </summary>
    internal static bool Awash(Vehicle v) =>
        v.Destroyed && v.Definition.Deck is { } deck && v.Position.Y + deck.Height < Meitou.Data.World.WorldWater.Height;

    /// <summary>
    /// After the step (serial): past the tilt limit everyone aboard is thrown; else each passenger takes its walk's step on the deck and is put
    /// where that is now. <paramref name="motion"/> is the body's motion (its point's speed throws), <paramref name="dt"/> the tick.
    /// </summary>
    public static void Carry(World world, Vehicle v, BepuPhysics.BodyVelocity motion, Vector3 pivot, float dt)
    {
        if (v.Aboard.Count == 0 || v.Definition.Deck is not { } deck) return;

        bool tipped = Vector3.Transform(Vector3.UnitY, v.Rotation).Y < MathF.Cos(deck.TiltLimit) || Awash(v);
        var table = world.Characters;
        for (int k = v.Aboard.Count - 1; k >= 0; k--)
        {
            if (!table.TryResolveNext(v.Aboard[k], out int slot) || table.Cold(slot) is not { Deck: { } place } cold || !table.Next[slot].Alive)
            {
                v.Aboard.RemoveAt(k);
                continue;
            }

            if (place.Thrown) Falling(world, v, k, slot, cold, place, motion, pivot);
            else if (!Free(cold)) Leave(world, v, k);
            else if (tipped) Throw(world, v, slot, cold, place, motion, pivot, deck);
            else Step(world, v, slot, cold, place, deck, dt);
        }
    }

    /// <summary>
    /// One passenger's tick aboard: its walk's step toward its goal, kept on the deck, then put there in the world, turned with the vehicle.
    /// </summary>
    static void Step(World world, Vehicle v, int slot, CharacterCold cold, DeckPlace place, DeckDefinition deck, float dt)
    {
        OwnWalk(world, v, slot, cold, place, deck);
        ref var hot = ref world.Characters.Next[slot];
        var walk = Vector3.Zero;
        if (place.Goal is { } goal)
        {
            var away = (goal - place.Local) with { Y = 0 };
            float distance = away.Length();
            float speed = MathF.Min(hot.MaxSpeed, SpeedMode.Cap(cold.RunSpeed, hot.WalkSpeed));
            float step = MathF.Min(distance, speed * dt);
            if (distance > 1e-4f) place.Local += away / distance * step;
            if (distance - step <= Arrive) place.Goal = null;
            else walk = Vector3.Transform(away / distance * speed, v.Rotation) with { Y = 0 };
        }

        place.Local = Kept(v, deck, place.Local, Combat.CombatSteering.Radius(cold));
        place.Walk = walk;
        hot.Position = v.Position + Vector3.Transform(place.Local, v.Rotation);
        hot.Yaw += MathF.IEEERemainder(v.Yaw - place.Yaw, MathF.Tau);
        place.Yaw = v.Yaw;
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
            (x, z) = OutOf(box, deck.Height, x, z, radius);

        return new Vector3(x, deck.Height, z);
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
        if (cold.Medical is not { Incapacitated: true }) world.SystemOf<VehicleSystem>()?.Lost(world, v, slot);
        var events = new List<MedicalEvent>();
        cold.Medical?.KnockOut(deck.KnockOutSeconds, events);
        Ai.TaskStart.Stand(world.Characters, slot);
        place.Thrown = true;
        Hold(world, v, slot, cold, place, motion, pivot);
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
    /// A crash knocks the passenger in <paramref name="slot"/> down (README.md "Crashes"): knocked out for the deck's seconds at least,
    /// flung on at <paramref name="fling"/> (the speed it had before the jolt) once its ragdoll starts, held on the deck until then.
    /// </summary>
    public static void Knock(World world, Vehicle v, int slot, CharacterCold cold, Vector3 fling)
    {
        if (cold.Deck is not { } place || v.Definition.Deck is not { } deck || place.Thrown) return;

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
    /// The player's order to a passenger: a move walks it on the deck toward the target's place in the vehicle's space (kept on the deck), a stop
    /// stands it; an order to man a turret this vehicle carries walks it behind the turret and goes on (the turret takes it on once it is near,
    /// README.md "Deck furniture"); any other is dropped while it is aboard. True when the order is taken here.
    /// </summary>
    public static bool Order(World world, Vehicle v, CharacterCold cold, DeckPlace place, SimCommand command)
    {
        var deck = v.Definition.Deck!;
        float radius = Combat.CombatSteering.Radius(cold);
        switch (command)
        {
            case MoveOrder move:
                // A target off the deck is out of reach aboard: the order is dropped, not walked to the deck's edge.
                if (deck.Holds(Local(v, move.Target), OverReach)) place.Goal = Kept(v, deck, Local(v, move.Target), radius);
                return true;
            case StopCommand:
                place.Goal = null;
                return true;
            case Production.UseTurretOrder use when world.Buildings.Find(use.Site) is { Carried: { } mount } && mount.Carrier == v.Id.Carrier:
                place.Goal = Kept(v, deck, mount.Local - Vector3.Transform(Vector3.UnitZ, mount.Turn) * GunnerBack, radius);
                return false;
            default:
                return true;
        }
    }

    /// <summary>
    /// The world point <paramref name="at"/> in the vehicle's space.
    /// </summary>
    static Vector3 Local(Vehicle v, Vector3 at) => Vector3.Transform(at - v.Position, Quaternion.Conjugate(v.Rotation));

    #endregion
}
