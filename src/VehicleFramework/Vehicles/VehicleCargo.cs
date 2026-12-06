using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The buildings a vehicle carries on its deck: a vehicle with a deck and a ramp takes the player's buildings
/// standing on its deck as cargo (<see cref="Construction.BuildSite.Mount"/>) whenever its deck is closed, and moves them with it; while the deck
/// is closed they are stowed (<see cref="Construction.BuildSite.Stowed"/>: out of the static world, drawn with the vehicle), and once it opens they
/// stand again where it stopped. A storage's inventory and a turret go with their buildings (their places follow). The items lying on a closed
/// deck's levels move with it each tick (<see cref="Meitou.Simulation.Items.GroundItems.Move"/>). Serial phases.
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
    /// How far below a level's floor (a little, for its slope and float error) and how far above it (on a table or a bed standing there) an item may
    /// lie to be on it (units). Only a little below, so the ground under a low hold is never taken for its floor.
    /// </summary>
    const float ItemBelow = 2, ItemAbove = 10;

    /// <summary>
    /// Before the step: a closing deck (and a closed one now and then) takes the buildings on it aboard; its cargo is stowed or stands again as the
    /// deck closes or opens.
    /// </summary>
    public static void Gather(World world, Vehicle v)
    {
        v.LyingItems.Clear();
        if (v.Definition is not { Deck: { } deck, Ramp: not null }) return;

        bool closed = !VehicleRamps.DeckOpen(v);
        if (closed) GatherItems(world, v, deck);
        if (closed && (!v.DeckClosed || world.Tick % LookTicks == 0)) Load(world, v, deck);
        if (closed == v.DeckClosed) return;

        v.DeckClosed = closed;
        Stow(world, v, closed);
    }

    /// <summary>
    /// Every player building standing on one of the deck's levels that no vehicle carries (not in another building, not destroyed) becomes cargo,
    /// at its place in the vehicle's space, carried by its level (<see cref="VehicleState.LevelCarrier"/>).
    /// </summary>
    static void Load(World world, Vehicle v, DeckDefinition deck)
    {
        var back = Quaternion.Conjugate(v.Rotation);
        foreach (var site in world.Buildings.All)
        {
            if (site.Carried is not null || site.Parent is not null || site.Destroyed) continue;

            var local = Vector3.Transform(site.Position - v.Position, back);
            if (deck.LevelAt(local, DeckReach) is not { } level) continue;

            site.Carried = new CarriedSite(v.Id.LevelCarrier(level), local, Quaternion.Normalize(back * site.Rotation));
            v.Cargo.Add(site.Id);
        }
    }

    /// <summary>
    /// The items lying on one of the closed deck's levels now (<see cref="ItemBelow"/>, <see cref="ItemAbove"/>), noted where they lie in the
    /// vehicle's space with its pose, for <see cref="Carry"/> after the step. An open deck holds the vehicle still. Per vehicle with a closed deck,
    /// per tick: a distance test per lying item, a level test for those within the body's reach; no allocation once the list has grown.
    /// </summary>
    static void GatherItems(World world, Vehicle v, DeckDefinition deck)
    {
        var items = world.GroundItems.All;
        if (items.Count == 0) return;

        float reach = v.Definition.Size.Length() / 2 + ItemAbove;
        var back = Quaternion.Conjugate(v.Rotation);
        const float middle = (ItemAbove - ItemBelow) / 2, band = (ItemAbove + ItemBelow) / 2;
        for (int i = 0; i < items.Count; i++)
        {
            var g = items[i];
            var offset = g.Position - v.Position;
            if (offset.LengthSquared() > reach * reach) continue;

            // The band from ItemBelow under a level to ItemAbove over it, as one reach round its middle.
            var local = Vector3.Transform(offset, back);
            if (deck.LevelAt(local with { Y = local.Y - middle }, band) is null) continue;

            v.LyingItems.Add((g.Id, local, Quaternion.Normalize(back * g.Rotation)));
        }

        v.LyingFrom = (v.Position, v.Rotation);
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
        CarryItems(world, v);
        if (v.Cargo.Count == 0) return;

        var combat = world.SystemOf<Combat.CombatSystem>();
        foreach (var id in v.Cargo)
        {
            if (world.Buildings.Find(id) is not { Carried: { } mount } site) continue;

            var position = v.Position + Vector3.Transform(mount.Local, v.Rotation);
            var rotation = Quaternion.Normalize(v.Rotation * mount.Turn);
            if (Vector3.DistanceSquared(position, site.Position) < MovedSquared && MathF.Abs(Quaternion.Dot(rotation, site.Rotation)) > SameTurn) continue;

            world.Buildings.Move(site, position, rotation);
            world.Machines.Find(id)?.MoveTo(position);
            var forward = Vector3.Transform(Vector3.UnitZ, rotation);
            combat?.MoveTurret(id, position, MathF.Atan2(forward.X, forward.Z));
        }
    }

    /// <summary>
    /// The items lying on the closed deck before the step (<see cref="GatherItems"/>) moved to where the vehicle has them now, whenever it moved at
    /// all: their places are measured again each tick, so a move skipped as too small would be lost for good (a slow turn would leave them behind).
    /// </summary>
    static void CarryItems(World world, Vehicle v)
    {
        if (v.LyingItems.Count == 0) return;

        var (from, turned) = v.LyingFrom;
        if (from == v.Position && turned == v.Rotation) return;

        foreach (var (id, local, turn) in v.LyingItems)
            world.GroundItems.Move(id, v.Position + Vector3.Transform(local, v.Rotation), Quaternion.Normalize(v.Rotation * turn));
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
