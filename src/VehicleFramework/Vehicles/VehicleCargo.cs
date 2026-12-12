using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The buildings a vehicle carries on its deck: a vehicle with a deck and a ramp takes the player's buildings
/// standing on its deck as cargo (<see cref="Construction.BuildSite.Mount"/>) whenever its deck is closed, and moves them with it; while the deck
/// is closed they are stowed (<see cref="Construction.BuildSite.Stowed"/>: out of the static world, drawn with the vehicle), and once it opens they
/// stand again where it stopped. A storage's inventory and a turret go with their buildings (their places follow). Serial phases.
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

        bool closed = !(v.RampDown && v.RampLowered >= 1);
        if (closed && !v.DeckClosed || world.Tick % LookTicks == 0) Load(world, v, deck);
        if (closed == v.DeckClosed) return;

        v.DeckClosed = closed;
        Stow(world, v, closed);
    }

    /// <summary>
    /// Every player building standing on the deck that no vehicle carries (not in another building, not destroyed) becomes cargo, at its place in
    /// the vehicle's space.
    /// </summary>
    static void Load(World world, Vehicle v, DeckDefinition deck)
    {
        var back = Quaternion.Conjugate(v.Rotation);
        foreach (var site in world.Buildings.All)
        {
            if (site.Carried is not null || site.Parent is not null || site.Destroyed) continue;

            var local = Vector3.Transform(site.Position - v.Position, back);
            if (!deck.Holds(local, DeckReach)) continue;

            site.Carried = new CarriedSite(v.Id.Carrier, local, Quaternion.Normalize(back * site.Rotation));
            if (site.Town > 0) Meitou.Simulation.Construction.ConstructionSystem.LeaveTown(world, site);   // built there before a deck's buildings were in no town
            v.Cargo.Add(site.Id);
        }
    }

    /// <summary>
    /// The cargo stowed (<paramref name="closed"/>) or standing again; the host and the fixtures take it out of the world or put it back there.
    /// </summary>
    static void Stow(World world, Vehicle v, bool closed)
    {
        v.Cargo.RemoveAll(id => world.Buildings.Find(id) is not { Carried: not null });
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
            world.Fixtures.RelocateBuilding(site);   // its bed, still lain in on a closed deck
            world.Machines.Find(id)?.MoveTo(position);
            var forward = Vector3.Transform(Vector3.UnitZ, rotation);
            combat?.MoveTurret(id, position, MathF.Atan2(forward.X, forward.Z));
        }
    }

    /// <summary>
    /// <paramref name="v"/> is destroyed: every building on its deck (its cargo and what stands on an open deck), with what is
    /// mounted on it, is gone for good, its contents with it (the engine would drop a removed storage's items where it stood).
    /// Returns them as they stood, for the debris.
    /// </summary>
    public static IReadOnlyList<BlownSite> Wreck(World world, Vehicle v)
    {
        if (v.Definition is { Deck: { } deck, Ramp: not null }) Load(world, v, deck);
        if (v.Cargo.Count == 0) return [];

        var reg = world.Buildings;
        var gone = new List<Construction.BuildSite>();
        foreach (var id in v.Cargo)
        {
            if (reg.Find(id) is not { } site) continue;

            gone.Add(site);
            gone.AddRange(reg.All.Where(o => o.Container == id || o.Parent == id));
        }

        var blown = new List<BlownSite>();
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

            blown.Add(new BlownSite(site.Record, site.Position, site.Rotation));
            if (reg.FindTown(site.Town) is { } town) Construction.ConstructionSystem.ReassessTown(world, town);
        }

        v.Cargo.Clear();
        return blown;
    }

    /// <summary>
    /// Lets the cargo go where it stands (the vehicle is removed).
    /// </summary>
    public static void Unload(World world, Vehicle v)
    {
        foreach (var id in v.Cargo)
        {
            if (world.Buildings.Find(id) is not { } site) continue;

            site.Carried = null;
            site.Stowed = false;
        }

        if (v.Cargo.Count > 0) world.Buildings.Changed();
        v.Cargo.Clear();
    }
}
