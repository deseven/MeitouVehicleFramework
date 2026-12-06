using System.Numerics;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Movement;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where a deck passenger stands on its vehicle's deck (<see cref="CharacterCold.Aboard"/>, <see cref="VehicleDecks"/>): on which level, and
/// on which stairs while it goes between two. Its carrier is its level's (<see cref="VehicleState.LevelCarrier"/>), so a passenger stepping
/// onto another level gets a new place.
/// </summary>
public sealed class DeckPlace(VehicleId vehicle, Vector3 local, float yaw, int level) : CarrierPlace(vehicle.LevelCarrier(level))
{
    /// <summary>
    /// A place on the main deck.
    /// </summary>
    public DeckPlace(VehicleId vehicle, Vector3 local, float yaw) : this(vehicle, local, yaw, 0) { }

    public VehicleId Vehicle { get; } = vehicle;
    /// <summary>
    /// The deck level it stands on (<see cref="DeckLevel.Number"/>; 0 the main deck), on stairs the level it stepped onto them from.
    /// </summary>
    public int Level { get; } = level;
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
    /// <summary>
    /// The level its <see cref="Goal"/> lies on.
    /// </summary>
    public int GoalLevel { get; set; }
    /// <summary>
    /// The stairs it is on (their index in <see cref="DeckDefinition.Stairs"/>), or -1, and the share of their way it has gone from the end it
    /// stepped on at.
    /// </summary>
    public int Stairs { get; set; } = -1;
    public float Climbed { get; set; }

    /// <summary>
    /// On a deck of several levels, the way it follows over its level (<see cref="DeckWalkMap.Route"/>): its points (x, z) up to
    /// <see cref="RouteCount"/>, the next at <see cref="RouteNext"/>, toward <see cref="RouteTo"/> (null: none). Not saved: a walk is asked again.
    /// </summary>
    internal Vector2[] Route { get; set; } = [];
    internal int RouteCount { get; set; }
    internal int RouteNext { get; set; }
    internal Vector3? RouteTo { get; set; }

    /// <summary>
    /// The level it shows on (<see cref="VehicleSnapshot.AboardLevels"/>): on stairs, that of the end it is nearer.
    /// </summary>
    internal int Shown(DeckDefinition deck) =>
        Stairs >= 0 && Stairs < deck.Stairs.Count && Climbed >= 0.5f ? Other(deck.Stairs[Stairs]) : Level;

    /// <summary>
    /// The level at the other end of <paramref name="stairs"/> from its own.
    /// </summary>
    internal int Other(DeckStairs stairs) => stairs.Lower == Level ? stairs.Upper : stairs.Lower;

    /// <summary>
    /// The same place on level <paramref name="level"/>, off any stairs, its walk and goal kept.
    /// </summary>
    internal DeckPlace On(int level) => new(Vehicle, Local, Yaw, level)
    {
        Goal = Goal, GoalLevel = GoalLevel, PathGoal = PathGoal, Thrown = Thrown, Fling = Fling, Walk = Walk,
    };
}

/// <summary>
/// Where a building carried on a vehicle's deck stands there (<see cref="Construction.BuildSite.Mount"/>): its
/// place and turn in the vehicle's space.
/// </summary>
public sealed record DeckMount(VehicleId Vehicle, Vector3 Local, Quaternion Turn);

/// <summary>
/// The characters on a closed deck. A vehicle with a deck and a ramp that is not open (its ramp not fully down,
/// <see cref="VehicleDeckNav.Open"/>) takes everyone standing on its deck aboard: it carries them in its own space, they walk only on the deck (its
/// rectangle less their footprint, out of its other body boxes) and the player's move orders to them walk them there. Once the deck is open again
/// and the navmesh has it where they stand, they walk on it as anyone does. A tilt past the deck's limit knocks everyone aboard out and throws them
/// at the speed the vehicle moves them; a passenger downed, dead, carried or seated otherwise leaves the deck. Not saved: those standing on a
/// closed deck are taken aboard again. A deck of several levels (<see cref="DeckDefinition.Levels"/>) carries each the same way; its passengers
/// walk over their level by a way round its stairwells and body boxes (<see cref="DeckWalkMap"/>), and one sent to another level walks to the
/// stairs on its way, up or down them at its own speed (<see cref="DeckDefinition.Stairs"/>) and on. Every level is in the navmesh while the deck
/// is open (<see cref="VehicleDeckNav"/>), so every passenger is let go then.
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
    /// How near the way of stairs a character must stand to be taken aboard on them (units), and the least length a way counts as.
    /// </summary>
    const float StairsReach = 6, MinStairs = 1;

    #region Boarding and leaving

    /// <summary>
    /// Before the step (serial): a closed deck takes those standing on it aboard (and as it closes cuts off the walks to it from outside); an open
    /// one lets go of those the navmesh holds.
    /// </summary>
    public static void Gather(World world, Vehicle v)
    {
        if (v.Definition is not { Deck: { } deck, Ramp: not null } || Awash(v)) return;

        bool open = VehicleRamps.DeckOpen(v);
        if (open) LetGo(world, v);
        else TakeAboard(world, v, deck);
        if (!v.DeckClosed && !open) CutOff(world, v);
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
            var deck = v.Definition.Deck!;
            var local = Local(v, new Vector3(hot.Goal.X, v.Position.Y + deck.Height, hot.Goal.Y));
            if (!deck.Holds(local) && !deck.Levels.Any(l => l.Holds(new Vector2(local.X, local.Z)))) continue;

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
            if (Found(v, deck, local) is not { } place) continue;

            cold.Aboard = place;
            // As a seat's rider (VehicleRiders.Hold): the engine no longer finds its water state, and a deck is dry.
            cold.WaterState = 0;
            v.Aboard.Add(table.IdOf(s));
            Ai.TaskStart.Stand(table, s);
        }
    }

    /// <summary>
    /// The place aboard of one standing at <paramref name="local"/>: on the stairs it stands on (going on to the end it is nearer, as after a load;
    /// put on their middle line), else on the level it stands on; null when it stands on neither.
    /// </summary>
    static DeckPlace? Found(Vehicle v, DeckDefinition deck, Vector3 local)
    {
        if (deck.StairsAt(local, StairsReach) is not { } on)
            return deck.LevelAt(local) is { } level ? new DeckPlace(v.Id, local with { Y = deck.HeightOf(level)!.Value }, v.Yaw, level) : null;

        var stairs = deck.Stairs[on.Stairs];
        var (bottom, top) = deck.Ends(stairs);
        bool up = on.Along >= 0.5f;
        return new DeckPlace(v.Id, Vector3.Lerp(bottom, top, on.Along), v.Yaw, up ? stairs.Lower : stairs.Upper)
        {
            Stairs = on.Stairs, Climbed = up ? on.Along : 1 - on.Along,
        };
    }

    /// <summary>
    /// Whether a character may stand aboard: not seated, carried, held, down or dead.
    /// </summary>
    static bool Free(CharacterCold cold) =>
        cold is { Riding: null, CarriedBy.IsNone: true, InSomething: Locks.HeldState.None } && cold.Medical is not { Incapacitated: true };

    /// <summary>
    /// Each passenger the navmesh holds where it stands (the open deck built into it, every level and the stairs) walks on its own again.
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
                // On a deck of several levels its goal keeps its level's floor (else the path ends on the walker's own level under it).
                if (v.Definition.Deck is { Levels.Count: > 0 }) (cold.GoalHeight, cold.GoalHeightAt) = (at.Y, hot.Goal);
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
    /// Whether <paramref name="v"/> is a wreck whose deck is under the water: it takes nobody aboard, and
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
            else Step(world, v, slot, cold, Valid(cold, place, deck), deck, dt);
        }
    }

    /// <summary>
    /// <paramref name="place"/>, or the same place on the main deck when the vehicle's deck (changed by an option) no longer has its level or its
    /// stairs.
    /// </summary>
    static DeckPlace Valid(CharacterCold cold, DeckPlace place, DeckDefinition deck)
    {
        bool stairs = place.Stairs < 0 || place.Stairs < deck.Stairs.Count && deck.Stairs[place.Stairs] is var s && (s.Lower == place.Level || s.Upper == place.Level);
        if (stairs && deck.HeightOf(place.Level) is not null && deck.HeightOf(place.GoalLevel) is not null) return place;

        var main = place.On(0);
        (main.Goal, main.Local) = (null, place.Local with { Y = deck.Height });
        cold.Aboard = main;
        return main;
    }

    /// <summary>
    /// One passenger's tick aboard: its walk's step toward its goal, then put there in the world, turned with the vehicle. On the main deck alone
    /// it walks straight at the goal kept on the deck; on a deck of several levels it follows its way over its level (on another level, to the
    /// stairs on the way there and along them).
    /// </summary>
    static void Step(World world, Vehicle v, int slot, CharacterCold cold, DeckPlace place, DeckDefinition deck, float dt)
    {
        OwnWalk(world, v, slot, cold, place, deck);
        ref var hot = ref world.Characters.Next[slot];
        var walk = Vector3.Zero;
        float speed = MathF.Min(hot.MaxSpeed, SpeedMode.Cap(cold.RunSpeed, hot.WalkSpeed));
        float radius = Combat.CombatSteering.Radius(cold);
        if (place.Stairs >= 0) (place, walk) = Climb(v, cold, place, deck, speed, dt);
        else if (deck.Levels.Count > 0) walk = Walk(v, place, deck, speed, radius, dt);
        else if (place.Goal is { } goal)
        {
            var away = (goal - place.Local) with { Y = 0 };
            float distance = away.Length();
            float step = MathF.Min(distance, speed * dt);
            if (distance > MinDistance) place.Local += away / distance * step;
            if (distance - step <= Arrive) place.Goal = null;
            else walk = Vector3.Transform(away / distance * speed, v.Rotation) with { Y = 0 };
        }

        if (deck.Levels.Count == 0) place.Local = Kept(v, deck, place.Local, radius);
        place.Walk = walk;
        hot.Position = v.Position + Vector3.Transform(place.Local, v.Rotation);
        hot.Yaw += MathF.IEEERemainder(v.Yaw - place.Yaw, MathF.Tau);
        place.Yaw = v.Yaw;
    }

    /// <summary>
    /// A passenger's tick of walking over its level of a deck of several levels: along its way to its goal, or to the stairs on the way to its
    /// goal's level and onto them. A goal no way reaches is given up. Its walk (none once it stands or steps onto stairs).
    /// </summary>
    static Vector3 Walk(Vehicle v, DeckPlace place, DeckDefinition deck, float speed, float radius, float dt)
    {
        if (place.Goal is not { } goal)
        {
            place.RouteTo = null;
            return Vector3.Zero;
        }

        int? stairs = deck.NextStairs(place.Level, place.GoalLevel);
        if (place.GoalLevel != place.Level && stairs is null || !Routed(v, deck, place, stairs is { } way ? StepOn(deck, deck.Stairs[way], place.Level) : goal, radius))
        {
            (place.Goal, place.RouteTo) = (null, null);   // no way there
            return Vector3.Zero;
        }

        float left = Follow(place, speed * dt);
        if (left > Arrive && place.RouteNext < place.RouteCount)
        {
            var next = place.Route[place.RouteNext];
            var away = new Vector3(next.X - place.Local.X, 0, next.Y - place.Local.Z);
            float distance = away.Length();
            return distance > MinDistance ? Vector3.Transform(away / distance * speed, v.Rotation) with { Y = 0 } : Vector3.Zero;
        }

        var end = place.RouteTo!.Value;
        place.RouteTo = null;
        if (stairs is { } onto) (place.Local, place.Stairs, place.Climbed) = (end, onto, 0);
        else place.Goal = null;
        return Vector3.Zero;
    }

    /// <summary>
    /// Whether <paramref name="place"/> has a way over its level to <paramref name="target"/> (one asked now when its way led elsewhere).
    /// </summary>
    static bool Routed(Vehicle v, DeckDefinition deck, DeckPlace place, Vector3 target, float radius)
    {
        if (place.RouteTo == target) return true;

        var map = DeckWalkMap.Of(deck, place.Level, v.Definition.Boxes, radius);
        var at = new Vector2(place.Local.X, place.Local.Z);
        var from = map.Nearest(at);
        var way = new List<Vector2>();
        if (from != at) way.Add(from);   // one standing where it may not (in a stairwell's railing after a load) steps out first
        if (!map.Route(from, map.Nearest(new Vector2(target.X, target.Z)), way)) return false;

        if (place.Route.Length < way.Count) place.Route = new Vector2[way.Count];
        way.CopyTo(place.Route);
        (place.RouteCount, place.RouteNext, place.RouteTo) = (way.Count, 0, target);
        return true;
    }

    /// <summary>
    /// Moves <paramref name="place"/> <paramref name="step"/> along its way (past each of its points reached); how far it still has to go. Allocates
    /// nothing.
    /// </summary>
    internal static float Follow(DeckPlace place, float step)
    {
        var at = new Vector2(place.Local.X, place.Local.Z);
        while (place.RouteNext < place.RouteCount)
        {
            var next = place.Route[place.RouteNext];
            float distance = Vector2.Distance(at, next);
            if (distance > step)
            {
                at += (next - at) / distance * step;
                break;
            }

            (at, step) = (next, step - distance);
            place.RouteNext++;
        }

        place.Local = new Vector3(at.X, place.Local.Y, at.Y);
        float left = 0;
        var from = at;
        for (int k = place.RouteNext; k < place.RouteCount; k++) (left, from) = (left + Vector2.Distance(from, place.Route[k]), place.Route[k]);
        return left;
    }

    /// <summary>
    /// Where stairs start on <paramref name="level"/>, one of their two levels.
    /// </summary>
    static Vector3 StepOn(DeckDefinition deck, DeckStairs stairs, int level)
    {
        var (bottom, top) = deck.Ends(stairs);
        return level == stairs.Lower ? bottom : top;
    }

    /// <summary>
    /// A passenger's tick on stairs: on along their way at its own speed over their run, the height following their slope, as the engine walks
    /// characters up building stairs (no slower on a slope; whatever its goal: nobody stops on stairs), and off onto the other level at their end,
    /// as a new place there (its level's carrier). Its place now and its walk.
    /// </summary>
    static (DeckPlace Place, Vector3 Walk) Climb(Vehicle v, CharacterCold cold, DeckPlace place, DeckDefinition deck, float speed, float dt)
    {
        var stairs = deck.Stairs[place.Stairs];
        var (bottom, top) = deck.Ends(stairs);
        var (from, to) = place.Level == stairs.Lower ? (bottom, top) : (top, bottom);
        var flat = (to - from) with { Y = 0 };
        float run = flat.Length();
        place.Climbed = MathF.Min(1, place.Climbed + speed * dt / MathF.Max(MinStairs, run));
        place.Local = Vector3.Lerp(from, to, place.Climbed);
        if (place.Climbed < 1)
            return (place, run > MinDistance ? Vector3.Transform(flat / run * speed, v.Rotation) with { Y = 0 } : Vector3.Zero);

        var off = place.On(place.Other(stairs));
        off.Local = to;
        cold.Aboard = off;
        return (off, Vector3.Zero);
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

        int level = GoalLevel(v, cold, hot.Goal, place, deck);
        var local = Local(v, new Vector3(hot.Goal.X, v.Position.Y + deck.HeightOf(level)!.Value, hot.Goal.Y));
        var kept = Kept(v, deck, level, local, Combat.CombatSteering.Radius(cold));
        if (Vector2.Distance(new(kept.X, kept.Z), new(local.X, local.Z)) > OffDeck)
        {
            MovementSystem.FailWalk(world, slot);   // off the deck: nothing aboard reaches it
            return;
        }

        (place.PathGoal, place.Goal, place.GoalLevel) = (hot.Goal, kept, level);
    }

    /// <summary>
    /// The level a passenger's own walk to <paramref name="goal"/> ends on: the one nearest the height its job asked for there
    /// (<see cref="CharacterCold.GoalHeight"/>: a bed or a bench on another level), else its own level when that lies under the goal, else the
    /// main deck.
    /// </summary>
    static int GoalLevel(Vehicle v, CharacterCold cold, Vector2 goal, DeckPlace place, DeckDefinition deck)
    {
        if (cold.GoalHeightAt == goal && !float.IsNaN(cold.GoalHeight)
            && deck.NearestLevel(Local(v, new Vector3(goal.X, cold.GoalHeight, goal.Y)), OverReach) is { } asked)
            return asked;

        var flat = Local(v, new Vector3(goal.X, v.Position.Y + deck.Height, goal.Y));
        return place.Level != 0 && deck.HoldsFlat(place.Level, new Vector2(flat.X, flat.Z)) ? place.Level : 0;
    }

    /// <summary>
    /// A point moved onto level <paramref name="level"/>: on a deck of one level as <see cref="Kept(Vehicle, DeckDefinition, Vector3, float)"/>;
    /// on a deck of several, to the nearest place of the level a walker of <paramref name="radius"/> may stand (<see cref="DeckWalkMap"/>: in its
    /// areas, out of its stairwells, from under its stairs and out of the body boxes standing on it), on its height.
    /// </summary>
    static Vector3 Kept(Vehicle v, DeckDefinition deck, int level, Vector3 local, float radius)
    {
        if (deck.Levels.Count == 0 || deck.HeightOf(level) is not { } height) return Kept(v, deck, local, radius);

        var kept = DeckWalkMap.Of(deck, level, v.Definition.Boxes, radius).Nearest(new Vector2(local.X, local.Z));
        return new Vector3(kept.X, height, kept.Y);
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
    /// A crash knocks the passenger in <paramref name="slot"/> down: knocked out for the deck's seconds at least,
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
    /// The player's order to a passenger: a move walks it on the deck toward the target's place in the vehicle's space (kept on the level nearest
    /// the target's height that lies under it, by the stairs when that is another level), a stop stands it (one on stairs goes on to their end);
    /// an order to man a turret this vehicle carries walks it behind the turret and goes on (the turret takes it on once it is near); any other is
    /// dropped while it is aboard. True when the order is taken here.
    /// </summary>
    public static bool Order(World world, Vehicle v, CharacterCold cold, DeckPlace place, SimCommand command)
    {
        var deck = v.Definition.Deck!;
        float radius = Combat.CombatSteering.Radius(cold);
        switch (command)
        {
            case MoveOrder move:
                // A target off the deck is out of reach aboard: the order is dropped, not walked to the deck's edge.
                var target = Local(v, move.Target);
                if (deck.NearestLevel(target, OverReach) is { } level) (place.Goal, place.GoalLevel) = (Kept(v, deck, level, target, radius), level);
                return true;
            case StopCommand:
                place.Goal = null;
                return true;
            case Production.UseTurretOrder use when world.Buildings.Find(use.Site) is { Carried: { } mount } && VehicleState.Vehicle(mount.Carrier) == v.Id:
                int on = VehicleState.Level(mount.Carrier);
                (place.Goal, place.GoalLevel) = (Kept(v, deck, on, mount.Local - Vector3.Transform(Vector3.UnitZ, mount.Turn) * GunnerBack, radius), on);
                return false;
            default:
                return true;
        }
    }

    static Vector3 Local(Vehicle v, Vector3 at) => Vector3.Transform(at - v.Position, Quaternion.Conjugate(v.Rotation));

    #endregion

    #region Levels for the snapshot and the hash

    /// <summary>
    /// The level each of <paramref name="v"/>'s passengers shows on, in <see cref="Vehicle.Aboard"/>'s order (<see cref="DeckPlace.Shown"/>; 0 for
    /// one not found); empty for a deck of one level.
    /// </summary>
    internal static int[] Levels(World world, Vehicle v)
    {
        if (v.Definition.Deck is not { Levels.Count: > 0 } deck) return [];

        var levels = new int[v.Aboard.Count];
        for (int k = 0; k < levels.Length; k++)
            if (world.Characters.TryResolveNext(v.Aboard[k], out int slot) && world.Characters.Cold(slot)?.Deck is { } place)
                levels[k] = place.Shown(deck);

        return levels;
    }

    /// <summary>
    /// Adds where each of <paramref name="v"/>'s passengers stands on a deck of several levels: its level, its stairs and how far along them, and
    /// its goal's level while it has one (nothing for a deck of one level, whose hash stays as it was; where it stands is its position's, the
    /// engine's to hash).
    /// </summary>
    internal static void Hash(World world, Vehicle v, ref StateHasher hasher)
    {
        if (v.Definition.Deck is not { Levels.Count: > 0 }) return;

        foreach (var id in v.Aboard)
        {
            if (!world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot)?.Deck is not { } place) continue;

            hasher.Add(place.Level);
            hasher.Add(place.Stairs);
            hasher.Add(place.Stairs >= 0 ? place.Climbed : 0);
            hasher.Add(place.Goal is null ? int.MinValue : place.GoalLevel);
        }
    }

    #endregion
}
