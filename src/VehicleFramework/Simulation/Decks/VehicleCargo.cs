using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The buildings a vehicle carries on its deck: a vehicle with a deck and a ramp takes the player's buildings
/// standing on its deck as cargo (<see cref="Construction.BuildSite.Carried"/>) whenever its deck is closed, and moves them with it; while the deck
/// is closed they are stowed (<see cref="Construction.BuildSite.Stowed"/>: out of the static world, drawn with the vehicle), and once it opens they
/// stand again where it stopped. A storage's inventory and a turret go with their buildings (their places follow). On a closed deck only
/// what makes sense on the road is used (decided by the user): storage, turrets, seats, beds and cages, not benches. They are in no outpost, and go with their vehicle when it is
/// destroyed, removed or no longer known to any mod. Serial phases.
/// </summary>
internal static class VehicleCargo
{
    /// <summary>
    /// How far above or below the deck a building's origin may stand to be on it (units).
    /// </summary>
    const float DeckReach = 10;
    /// <summary>
    /// The ticks between looks for buildings not yet carried while the deck is closed (one loaded on it).
    /// </summary>
    const int LookTicks = 30;
    /// <summary>
    /// A carried building closer than this (squared units) to its place, and turned less (the rotations' dot closer to 1 than this), is not moved.
    /// </summary>
    const float MovedSquared = 1e-4f, SameTurn = 0.999999f;

    /// <summary>
    /// Before the step: a closing deck (and any deck now and then: what is built on an open one is the vehicle's to power) takes the buildings on
    /// it aboard; its cargo is stowed or stands again as the deck closes or opens.
    /// </summary>
    public static void Gather(World world, Vehicle v)
    {
        if (v.Definition is not { Deck: { } deck, Ramp: not null }) return;

        bool closed = !v.DeckOpen;
        if (closed && !v.DeckClosed || world.Tick % LookTicks == 0) Load(world, v, deck);
        if (closed == v.DeckClosed) return;

        v.DeckClosed = closed;
        Stow(world, v, closed);
    }

    /// <summary>
    /// Every player building standing on the deck that no vehicle carries (not in another building, not destroyed) becomes cargo, at its place in
    /// the vehicle's space. Right after a load (<paramref name="loaded"/>) so does one in the hull, up on the deck (<see cref="VehicleDecks.InHull"/>).
    /// </summary>
    static void Load(World world, Vehicle v, DeckDefinition deck, bool loaded = false)
    {
        var back = Quaternion.Conjugate(v.Rotation);
        List<string>? taken = null;
        foreach (var site in world.Buildings.All)
        {
            if (site.Carried is not null || site.Parent is not null || site.Destroyed) continue;

            var local = Vector3.Transform(site.Position - v.Position, back);
            if (loaded && VehicleDecks.InHull(v.Definition, local)) local.Y = deck.FloorOr(new Vector2(local.X, local.Z));
            else if (!deck.Holds(local, DeckReach)) continue;

            site.Carried = new CarriedSite(v.Id.Carrier, local, Quaternion.Normalize(back * site.Rotation));
            v.Cargo.Add(site.Id);
            (taken ??= []).Add(site.Id);
        }

        if (taken is null) return;

        KeepCages(world, v);
        LeaveTowns(world, taken);
    }

    /// <summary>
    /// Before anybody decides: a cage of the cargo the engine has made anew keeps its lock and its prisoner. It makes a carried building's
    /// fixtures anew whenever any building changes while the deck is open, its opening included, and hands on only what doors had: the cage
    /// came back unlocked and empty, its prisoner free to walk out.
    /// </summary>
    public static void KeepCages(World world, Vehicle v)
    {
        foreach (var id in v.Cargo)
        {
            if (world.Fixtures.Find(id) is not { Kind: Locks.FixtureKind.Cage } cage) continue;

            v.Cages.TryGetValue(id, out var was);
            if (was == cage) continue;

            if (was is not null) HandOn(world, was, cage);
            Bind(world, cage);
            v.Cages[id] = cage;
        }
    }

    /// <summary>
    /// A new cage that knows of nobody in it takes the one held there by its own word (a loaded prisoner that came before its cage): the engine
    /// keeps a prisoner at its cage by the cage's word, and the vehicle would drive off without it.
    /// </summary>
    static void Bind(World world, Locks.Fixture cage)
    {
        var table = world.Characters;
        if (!Locks.FixtureRegistry.IsFree(table, cage)) return;

        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { IsImprisoned: true } cold || cold.InWhat != cage.Id) continue;

            (cage.Occupant, cold.CageClips) = (table.IdOf(s), cage.Clips);
            return;
        }
    }

    static void HandOn(World world, Locks.Fixture was, Locks.Fixture cage)
    {
        cage.WantsLock = was.WantsLock;
        if (was.Lock is { } old && cage.Lock is { } now)
            (now.Locked, now.Broken, now.PickTime, now.NextRoll, now.Rolls) = (old.Locked, old.Broken, old.PickTime, old.NextRoll, old.Rolls);

        var table = world.Characters;
        if (Locks.FixtureRegistry.IsFree(table, cage) && Locks.FixtureRegistry.Holds(table, was, was.Occupant)) cage.Occupant = was.Occupant;
    }

    /// <summary>
    /// Right after a load, before the first tick: every deck's buildings are its vehicle's again and those of <paramref name="strays"/> nobody's,
    /// all out of the outposts. The engine's repair of a loaded save has just put them in the nearest one (nobody carried them yet), and
    /// refitted with them in it that outpost would move over to the vehicle.
    /// </summary>
    public static void Settle(World world, IEnumerable<Vehicle> vehicles, IReadOnlyCollection<string> strays)
    {
        foreach (var v in vehicles)
            if (v.Definition is { Deck: { } deck, Ramp: not null }) Load(world, v, deck, loaded: true);

        if (strays.Count > 0) LeaveTowns(world, strays);
    }

    /// <summary>
    /// Takes the buildings <paramref name="ids"/>, with what is in or on them, out of the outposts they are in, then has each of those refitted
    /// once: never while some of them still count as its own.
    /// </summary>
    static void LeaveTowns(World world, IReadOnlyCollection<string> ids)
    {
        var reg = world.Buildings;
        var leaving = ids.ToHashSet();
        var towns = new List<int>();
        foreach (var site in reg.All)
        {
            if (site.Town <= 0 || !Among(leaving, site)) continue;

            if (!towns.Contains(site.Town)) towns.Add(site.Town);
            (site.Town, site.ForeignTown, site.InNoTown) = (0, Meitou.Data.Save.Hand.NoTown, true);
        }

        if (towns.Count == 0) return;

        reg.Changed();
        Refit(world, towns);
    }

    /// <summary>
    /// Whether <paramref name="site"/> is one of <paramref name="ids"/>, or in or on one.
    /// </summary>
    static bool Among(HashSet<string> ids, Construction.BuildSite site) =>
        ids.Contains(site.Id) || site.Parent is { } parent && ids.Contains(parent) || site.Container is { } container && ids.Contains(container);

    static void Refit(World world, List<int> towns)
    {
        foreach (int number in towns)
            if (world.Buildings.FindTown(number) is { } town) Construction.ConstructionSystem.ReassessTown(world, town);
    }

    /// <summary>
    /// The cargo stowed (<paramref name="closed"/>) or standing again; the host and the fixtures take it out of the world or put it back there.
    /// </summary>
    static void Stow(World world, Vehicle v, bool closed)
    {
        v.Cargo.RemoveAll(id => world.Buildings.Find(id) is not { Carried: not null });
        foreach (var id in v.Cages.Keys.Except(v.Cargo).ToArray()) v.Cages.Remove(id);
        foreach (var id in v.Cargo)
            world.Buildings.Find(id)!.Stowed = closed;

        if (v.Cargo.Count > 0) world.Buildings.Changed();
    }

    /// <summary>
    /// After the step: each carried building moved to where the vehicle has it, with its machine's place and its turret's.
    /// </summary>
    public static void Carry(World world, Vehicle v)
    {
        if (v.Cargo.Count == 0) return;

        var combat = world.SystemOf<Combat.CombatSystem>();
        foreach (var id in v.Cargo)
        {
            if (world.Buildings.Find(id) is not { Carried: { } mount } site) continue;

            var position = v.Position + Vector3.Transform(mount.Local, v.Rotation);
            var rotation = Quaternion.Normalize(v.Rotation * mount.Turn);
            if (Vector3.DistanceSquared(position, site.Position) < MovedSquared && MathF.Abs(Quaternion.Dot(rotation, site.Rotation)) > SameTurn) continue;

            world.Buildings.Move(site, position, rotation);
            world.Fixtures.RelocateBuilding(site);   // its bed or cage, still used on a closed deck (the engine holds a prisoner at its cage)
            world.Machines.Find(id)?.MoveTo(position);
            var forward = Vector3.Transform(Vector3.UnitZ, rotation);
            combat?.MoveTurret(id, position, MathF.Atan2(forward.X, forward.Z));
        }
    }

    /// <summary>
    /// <paramref name="v"/> is gone (destroyed or removed): so is every building on its deck, its cargo and what stands on an open deck
    /// (<see cref="Clear(World, IReadOnlyCollection{string})"/>).
    /// </summary>
    public static IReadOnlyList<BlownSite> Clear(World world, Vehicle v)
    {
        if (v.Definition is { Deck: { } deck, Ramp: not null }) Load(world, v, deck);
        var cleared = Clear(world, v.Cargo);
        v.Cargo.Clear();
        v.Cages.Clear();
        return cleared;
    }

    /// <summary>
    /// Takes the buildings <paramref name="ids"/>, with what is in or on them, out of the world for good, their contents with them (the engine
    /// would drop a removed storage's items where it stood). Returns them as they stood.
    /// </summary>
    public static IReadOnlyList<BlownSite> Clear(World world, IReadOnlyCollection<string> ids)
    {
        if (ids.Count == 0) return [];

        var reg = world.Buildings;
        var gone = new List<Construction.BuildSite>();
        foreach (var id in ids)
        {
            if (reg.Find(id) is not { } site) continue;

            gone.Add(site);
            gone.AddRange(reg.All.Where(o => o.Container == id || o.Parent == id));
        }

        var cleared = new List<BlownSite>();
        var towns = new List<int>();
        foreach (var site in gone.Distinct())
        {
            if (world.Machines.Find(site.Id) is { } machine)
            {
                if (machine.Storage is { } storage)
                    foreach (var item in storage.Items.ToArray()) storage.Remove(item);
                if (machine.Craft is { } craft) craft.Done.Clear();
            }

            foreach (var fixture in world.Fixtures.OfBuilding(site.Id))
                if (fixture.Contents is { } box)
                    foreach (var item in box.Items.ToArray()) box.Remove(item);

            if (!reg.Remove(site)) continue;

            cleared.Add(new BlownSite(site.Record, site.Position, site.Rotation));
            if (site.Town > 0 && !towns.Contains(site.Town)) towns.Add(site.Town);
        }

        Refit(world, towns);
        return cleared;
    }
}
