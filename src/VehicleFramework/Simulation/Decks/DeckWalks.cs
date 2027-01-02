using System.Numerics;
using Meitou.Simulation.Movement;
using static VehicleFramework.Vehicles.BodySpace;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How the passengers of a closed deck (<see cref="VehicleDecks"/>) walk on it, in the vehicle's space: to where the player's order or a task of
/// their own sends them, round what stands there (<see cref="DeckFloor"/>), apart from each other and never off it. Serial phases.
/// </summary>
internal static class DeckWalks
{
    /// <summary>
    /// How near its goal a passenger stops (units).
    /// </summary>
    const float Arrive = 0.5f;
    /// <summary>
    /// How far off the deck a passenger's own walk may end and still be walked to (its nearest point on the deck; units).
    /// </summary>
    const float OffDeck = 20;
    /// <summary>
    /// The distance (units) under which a passenger counts as at its goal and has no direction to walk in.
    /// </summary>
    const float MinDistance = 1e-4f;

    #region A walk

    /// <summary>
    /// One passenger's tick aboard: its walk's step toward its goal, kept on the deck, then put there in the world, turned with the vehicle.
    /// </summary>
    public static void Step(World world, Vehicle v, int slot, CharacterCold cold, DeckPlace place, DeckDefinition deck, DeckFloor floor, float dt)
    {
        ref var hot = ref world.Characters.Next[slot];
        // Out of a bed aboard: it stands where the engine put it, on the deck.
        if (place.Abed)
        {
            var lay = Local(v, hot.Position);
            (place.Abed, place.Local) = (false, lay with { Y = VehicleDecks.Floor(deck, lay) });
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
        hot.Position = InWorld(v, place.Local);
        hot.Yaw += MathF.IEEERemainder(v.Yaw - place.Yaw, MathF.Tau);
        place.Yaw = v.Yaw;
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
    /// Whether one may stand on <paramref name="v"/>'s deck under or over the world's point <paramref name="at"/>.
    /// </summary>
    public static bool Stands(World world, Vehicle v, Vector3 at)
    {
        var deck = v.Definition.Deck!;
        var local = Local(v, at);
        return deck.Holds(local with { Y = VehicleDecks.Floor(deck, local) }) && DeckFloor.Of(world, v, deck).Free(Flat(local));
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

    /// <summary>
    /// A passenger given an order of the deck's own gets out of the bed it lies in first (the engine never sees that order, so nothing else
    /// would get it up): it stands where the engine puts it, and its step takes its place on the deck from there.
    /// </summary>
    public static void Rise(World world, int slot, CharacterCold cold)
    {
        if (cold.InSomething != Locks.HeldState.Bed || !world.Fixtures.LeaveBed(world, world.Characters.IdOf(slot))) return;

        Ai.TaskStart.Stand(world.Characters, slot);
    }

    #endregion

    #region Apart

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
    public static void Apart(World world, Vehicle v, DeckDefinition deck, DeckFloor floor)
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
            table.Next[slot].Position = InWorld(v, place.Local);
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

    #endregion

    #region On the deck

    /// <summary>
    /// A point of the deck moved onto it: within its rectangle or a pocket (the nearest, each less <paramref name="radius"/>; a pocket from the
    /// rectangle's side, so one walks into it), out of the vehicle's other body boxes by the nearer side, on the deck's height.
    /// </summary>
    public static Vector3 Kept(Vehicle v, DeckDefinition deck, Vector3 local, float radius)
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

    #endregion
}
