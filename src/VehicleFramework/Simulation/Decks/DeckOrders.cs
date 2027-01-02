using System.Numerics;
using Meitou.Simulation.Movement;
using static VehicleFramework.Vehicles.BodySpace;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The player's orders to the passengers of a closed deck (<see cref="VehicleDecks"/>): which are walked there (<see cref="DeckWalks"/>), which go
/// on to the engine, and the work at a cage of the deck, which is done here. Serial phases.
/// </summary>
internal static class DeckOrders
{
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
                if (!deck.Holds(Local(v, move.Target), VehicleDecks.OverReach)) return true;

                DeckWalks.Rise(world, slot, cold);
                place.Goal = DeckWalks.Spot(world, v, Point(world, move, world.Characters.IdOf(slot), who), radius);
                return true;
            case StopCommand:
                DeckWalks.Rise(world, slot, cold);
                place.Goal = null;
                return true;
            case Production.UseTurretOrder use when world.Buildings.Find(use.Site) is { Carried: { } mount } && mount.Carrier == v.Id.Carrier:
                place.Goal = DeckWalks.Kept(v, deck, mount.Local - Vector3.Transform(Vector3.UnitZ, mount.Turn) * GunnerBack, radius);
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
                && deck.Holds(Local(v, world.Characters.Next[body].Position), VehicleDecks.OverReach):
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
    /// Whether the bed <paramref name="id"/> is built on <paramref name="v"/>'s deck: an order to it goes on to the engine, whose walk to it is
    /// walked over the deck (<see cref="DeckWalks.OwnWalk"/>).
    /// </summary>
    static bool OnDeck(World world, Vehicle v, string id) =>
        world.Fixtures.Find(id) is { Kind: Locks.FixtureKind.Bed } bed && v.Cargo.Contains(bed.Building);

    /// <summary>
    /// The cage <paramref name="id"/> with its place in <paramref name="v"/>'s space, or null when it is not one built on its deck.
    /// </summary>
    static (Locks.Fixture Cage, Vector3 Local)? CageOn(World world, Vehicle v, string id) =>
        world.Fixtures.Find(id) is { Kind: Locks.FixtureKind.Cage } cage && v.Cargo.Contains(cage.Building)
            && world.Buildings.Find(cage.Building) is { Carried: { } mount } ? (cage, mount.Local) : null;

    #region Cages

    /// <summary>
    /// A passenger's tick of what the player has it do at a cage, once it has walked its step.
    /// </summary>
    public static void Work(World world, Vehicle v, int slot, CharacterCold cold, DeckPlace place)
    {
        if (place is { Cage: { } locked, LockWork: { } worked }) LockCage(world, v, slot, cold, place, locked, worked);
        else if (place.Cage is { } cage) PutInCage(world, v, slot, cold, place, cage);
    }

    static void GoToCage(World world, Vehicle v, int slot, CharacterCold cold, DeckPlace place, Vector3 at, string id, float? lockWork)
    {
        DeckWalks.WalkTo(world, v, slot, cold, place, InWorld(v, at));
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

    #endregion
}
