using System.Numerics;
using Meitou.Simulation.Items;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle fitted to its components: whenever what lies in its components inventory is not what its definition was made with
/// (<see cref="Sync"/>, each tick and after every command that moves a component), it takes its bare definition with those
/// (<see cref="VehicleDefinition.WithInstalled"/>), its body the new shape and mass, its wheels and its stance; the riders of seats
/// it no longer has get out and what its storage no longer holds is dropped beside it. What does not belong in a slot is put out
/// beside the vehicle. Serial phases.
/// </summary>
internal static class VehicleFitting
{
    /// <summary>
    /// Why <paramref name="item"/> may not go into <paramref name="slot"/> of <paramref name="v"/> now (in the player's language),
    /// or null when it may: the one rule for every way a component is installed.
    /// </summary>
    public static string? Refusal(VehicleSystem system, Vehicle v, string slot, ItemInstance item)
    {
        if (Locked(v) is { } locked) return locked;
        if (v.Definition.AllSlots.FirstOrDefault(s => s.Id == slot) is not { } place) return Texts.Tr("The vehicle has no such slot.");
        if (!system.Components.TryGetValue(item.Record, out var component)) return Texts.Tr("That is not a vehicle component.");
        if (!place.Fits(component)) return Texts.Tr("That component doesn't fit this slot.");

        return v.Definition.Refusal(slot, component) is { } why ? v.Definition.Text(why) : null;
    }

    /// <summary>
    /// Why nothing of <paramref name="v"/> may be installed or removed now, or null: a wreck's components are gone with it, and
    /// nothing is changed on a vehicle under way.
    /// </summary>
    public static string? Locked(Vehicle v) =>
        v.Destroyed ? Texts.Tr("A wreck's components can't be changed.")
        : VehicleExits.Moving(v) ? Texts.Tr("Components can't be changed while the vehicle is moving.")
        : null;

    /// <summary>
    /// An <see cref="InstallComponent"/>: the item leaves the character's inventory or the ground for the slot, and what was in
    /// the slot goes where a removed one does; the player is told why when it may not.
    /// </summary>
    public static void Install(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, InstallComponent order)
    {
        Inventory? from = null;
        ItemInstance? item;
        if (order.Character.IsNone) item = world.GroundItems.Find(order.GroundItem)?.Item;
        else
        {
            from = world.Characters.TryResolveNext(order.Character, out int slot) ? world.Characters.Cold(slot)?.Inventory : null;
            item = from?.All().FirstOrDefault(i => i.Record == order.Item);
        }

        if (item is null) return;
        if (Refusal(system, v, order.Slot, item) is { } why)
        {
            world.Post(why);
            return;
        }

        if (from is not null) from.Remove(item);
        else world.GroundItems.Take(order.GroundItem);
        if (VehicleComponents.In(v.Components, order.Slot) is { } old) TakeOut(world, v, old, from);
        VehicleComponents.Put(v.Components, order.Slot, item);
        Sync(world, system, physics, v);
    }

    /// <summary>
    /// Takes <paramref name="item"/> out of <paramref name="v"/>'s components: into <paramref name="to"/> when it has room, else
    /// onto the ground beside the vehicle.
    /// </summary>
    static void TakeOut(World world, Vehicle v, ItemInstance item, Inventory? to)
    {
        v.Components.Items.Remove(item);
        item.Section = "main";
        if (to?.Add(item) != true) world.GroundItems.Drop(item, VehicleComponents.Beside(world, v, 0), 0);
    }

    /// <summary>
    /// A <see cref="RemoveComponent"/>: the slot's component goes to the character's inventory when it has room, else onto the
    /// ground beside the vehicle.
    /// </summary>
    public static void Remove(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, RemoveComponent order)
    {
        if (VehicleComponents.In(v.Components, order.Slot) is not { } item) return;
        if (Locked(v) is { } why)
        {
            world.Post(why);
            return;
        }

        TakeOut(world, v, item, world.Characters.TryResolveNext(order.Character, out int slot) ? world.Characters.Cold(slot)?.Inventory : null);
        Sync(world, system, physics, v);
    }

    /// <summary>
    /// The components <paramref name="v"/>'s definition was made with (each slot's stock one, a template's, a save's) as new items in the slots' order,
    /// where none lies yet: in a new vehicle everywhere. A transport tank is empty, any other store full.
    /// </summary>
    public static void Stock(VehicleSystem system, Vehicle v, long tick)
    {
        var installed = v.Definition.Installed;
        var bare = v.Definition.AllSlots.Where(s => installed.ContainsKey(s.Id) && VehicleComponents.In(v.Components, s.Id) is null).Select(s => s.Id).ToList();
        foreach (string slot in bare) VehicleComponents.Put(v.Components, slot, VehicleComponents.Item(system.Factory, installed[slot]));
        foreach (var tank in FuelTanks.Of(v).Where(t => t.Pool == FuelPool.Cargo && !t.Own && bare.Contains(v.Definition.FuelSlots[t.Slot].Slot))) FuelTanks.Set(v, tank, 0, tick);
    }

    /// <summary>
    /// A <see cref="RefitVehicle"/>: <paramref name="v"/>'s components replaced by new items of <paramref name="components"/> (the old ones
    /// are gone), and the vehicle fitted to them; the player is told why when it may not be.
    /// </summary>
    public static void Replace(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, IReadOnlyDictionary<string, string> components)
    {
        if (Locked(v) is { } why)
        {
            world.Post(why);
            return;
        }

        var next = system.Fitted(v.Definition.Bare, components);
        v.Components.Items.Clear();
        foreach (var slot in next.AllSlots)
            if (next.Installed.TryGetValue(slot.Id, out var component))
                VehicleComponents.Put(v.Components, slot.Id, VehicleComponents.Item(system.Factory, component));
        Sync(world, system, physics, v);
        foreach (var tank in FuelTanks.Of(v).Where(t => t.Pool == FuelPool.Cargo && !t.Own)) FuelTanks.Set(v, tank, 0, world.Tick);
    }

    /// <summary>
    /// Fits <paramref name="v"/> to what lies in its components inventory, when that is not what it is fitted with. An item that
    /// is in no slot's section, is no component, is not kept there (<see cref="VehicleDefinition.Kept"/>: it does not fit its slot, or
    /// its slot is a component's that is gone) or is a slot's second is put out beside the vehicle first, and so is an item in its storage
    /// that the storage does not take (<see cref="InventoryDefinition.Only"/>: a move by hand is refused up front, <see cref="VehicleSystem.Refuses"/>, any other way in is not)
    /// and one in its ammo store that is no ammunition (<see cref="VehicleSystem.IsAmmo"/>). The ammo store is resized with the components
    /// (<see cref="VehicleAmmo.Refit"/>). A wreck stays as it was destroyed.
    /// </summary>
    public static void Sync(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v)
    {
        if (v.Destroyed) return;

        int out_ = 0;
        if (v.Definition.Inventory is { Only.Count: > 0 } storage)
            foreach (var grid in v.Inventories)
                for (int i = grid.Items.Count - 1; i >= 0; i--)
                    if (!storage.Takes(grid.Items[i].Record)) PutOut(world, v, grid, grid.Items[i], out_++);
        if (v.AmmoStore is { } store)
            for (int i = store.Items.Count - 1; i >= 0; i--)
                if (!system.IsAmmo(store.Items[i].Record)) PutOut(world, v, store, store.Items[i], out_++);

        var bare = v.Definition.Bare;
        if (bare.Slots.Count == 0 && v.Components.Items.Count == 0) return;

        var given = new Dictionary<string, ComponentDefinition>();
        foreach (var item in v.Components.Items)
            if (VehicleComponents.In(v.Components, item.Section) == item && system.Components.TryGetValue(item.Record, out var component))
                given[item.Section] = component;

        // What the slots keep (a component's own slots' only while it is there) stays; the rest, and a slot's second, goes out.
        var found = bare.Kept(given).Kept;
        foreach (var item in v.Components.Items.ToArray())
        {
            if (found.TryGetValue(item.Section, out var kept) && kept.Id == item.Record && VehicleComponents.In(v.Components, item.Section) == item)
                continue;

            PutOut(world, v, v.Components, item, out_++);
        }

        var now = v.Definition.Installed;
        if (found.Count == now.Count && found.All(f => now.TryGetValue(f.Key, out var has) && has.Id == f.Value.Id)) return;

        var next = bare.WithInstalled(found);
        if (next.FitProblem() is { } problem)
        {
            // A combination that cannot be built: what is new of it goes out again, and the vehicle stays as it was.
            Console.Error.WriteLine($"vehicles  {bare.Id}#{v.Id.Value} cannot take its components: {problem}");
            foreach (var (slot, component) in found)
                if (!(now.TryGetValue(slot, out var has) && has.Id == component.Id) && VehicleComponents.In(v.Components, slot) is { } item)
                    PutOut(world, v, v.Components, item, out_++);

            return;
        }

        Unseat(world, v, FirstChanged(v.Definition, next));
        bool worked = v.Definition.Operable && !v.Definition.Powerless;
        Refit(physics, v, next);
        system.Couplings.Refitted(world, v);
        VehicleInventories.Refit(world, v);
        VehicleAmmo.Refit(world, v);
        if (worked && (!next.Operable || next.Powerless)) VehicleSystem.Stopped(v);
    }

    static void PutOut(World world, Vehicle v, Inventory from, ItemInstance item, int k)
    {
        from.Items.Remove(item);
        item.Section = "main";
        world.GroundItems.Drop(item, VehicleComponents.Beside(world, v, k), 0);
    }

    /// <summary>
    /// The first seat that is not the same in <paramref name="next"/> as in <paramref name="was"/>: the riders from there on have
    /// lost their seats or had them moved.
    /// </summary>
    static int FirstChanged(VehicleDefinition was, VehicleDefinition next)
    {
        int same = 0;
        while (same < was.Seats.Count && same < next.Seats.Count && was.Seats[same] == next.Seats[same]) same++;

        return same;
    }

    /// <summary>
    /// The riders of <paramref name="v"/>'s seats from <paramref name="kept"/> on get out.
    /// </summary>
    static void Unseat(World world, Vehicle v, int kept)
    {
        for (int seat = kept; seat < v.Riders.Length; seat++)
        {
            if (!world.Characters.TryResolveNext(v.Riders[seat], out int slot)) continue;

            VehicleRiders.Leave(world, v, seat, slot, LeaveReason.Refit);
        }
    }

    /// <summary>
    /// Gives <paramref name="v"/> the definition <paramref name="next"/> (other components): its body's shape, mass and centre of
    /// mass, its wheels, and its stance. One that no longer balances is no longer down as a balanced one is: it lies overturned as
    /// any other.
    /// </summary>
    internal static void Refit(VehiclePhysics physics, Vehicle v, VehicleDefinition next)
    {
        float stood = Stance(v.Definition);
        // It may stand in a tree that stops it from now on.
        if (next.TreeCollisions && !v.Definition.TreeCollisions) v.RoomChecked = null;
        bool grounded = v.Definition.Medium != VehicleMedium.Water && (v.Wheels.Length == 0 || v.Wheels.Any(w => w.Grounded));
        // Legs put on or taken off: its gait starts anew, or ends, and one that stood on them comes down onto its body where it
        // stood (left to drop from its legs' height, it crashed onto the ground).
        bool walked = v.Definition.Walker is not null, walks = next.Walker is not null, stands = v.Walk is { Fallen: false, Toppling: false };
        v.Redefine(next);
        CouplingJoints.Drop(physics, v);
        physics.Reshape(v.Body, next, v.Position);
        if (next.Balance is null) v.Down = false;
        if (walked != walks)
        {
            v.Limbs?.Remove(physics);
            (v.Limbs, v.Walk) = (null, null);
        }

        float rise = Stance(next) - stood;
        if (grounded && v.Carrier is null && (rise > 0 || walked && !walks && stands)) Raise(physics, v, rise);
        Settle(physics, v);
    }

    /// <summary>
    /// How high a definition's origin stands over level ground at rest (units): its wheels' radius and rest drop under their mounts, the
    /// lowest wheel's; without wheels, on the underside of its lowest box.
    /// </summary>
    internal static float Stance(VehicleDefinition d) =>
        d.Walker is { } walker ? walker.Legs.Max(l => walker.HipHeight(l) - l.Hip.Y)
        : d.Wheels.Count == 0 ? d.Boxes.Select(b => b.Size.Y / 2 - b.Centre.Y).Append(d.Size.Y / 2).Max()
        : d.Wheels.Max(w => w.Radius + w.Travel * (1 - w.Rest) - w.Mount.Y);

    /// <summary>
    /// Moves the body by <paramref name="rise"/> along its own up: lifted when its new wheels reach further down (bigger ones, a lift, wheels
    /// where it had none): left where it stood, they started inside the ground and their bump stops threw the vehicle. One that now
    /// stands lower drops by itself.
    /// </summary>
    static void Raise(VehiclePhysics physics, Vehicle v, float rise)
    {
        var up = Vector3.Transform(Vector3.UnitY, v.Rotation) * rise;
        v.Position += up;
        physics.Simulation.Bodies[v.Body].Pose.Position += up;
    }

    /// <summary>
    /// After a new definition: the body's mass and inertia its (a held body, kinematic, takes them when it is let go), each wheel's compression
    /// within its travel, and its still count restarted, so a parked vehicle is let go for <see cref="VehicleSystem.ParkTicks"/> and settles
    /// on its new suspension and mass before it parks again.
    /// </summary>
    static void Settle(VehiclePhysics physics, Vehicle v)
    {
        if (!v.Held)
        {
            physics.Simulation.Bodies[v.Body].SetLocalInertia(VehiclePhysics.InertiaOf(v.Definition, v.Mass));
            v.BodyMass = v.Mass;
        }
        for (int w = 0; w < v.Wheels.Length; w++)
            v.Wheels[w].Compression = MathF.Min(v.Wheels[w].Compression, v.Definition.Wheels[w].Travel);
        v.StillTicks = 0;
    }

    /// <summary>
    /// Right after a load: a vehicle whose mod has given it taller wheels since it was saved is lifted out of the ground (<paramref name="terrain"/>),
    /// with whoever and whatever is on its deck; what is parked on a deck stands on that. Left there, its bump stops threw it as it was let go, and
    /// a building left in its hull threw a 140 t barge 10 m up. One that has not changed stays exactly as it was saved.
    /// </summary>
    internal static void Lift(World world, VehiclePhysics physics, IReadOnlyList<Vehicle> vehicles, Func<float, float, float> terrain)
    {
        // Before anything is moved: which deck each is parked on.
        var under = vehicles.Where(v => v.Definition.Deck is null)
            .ToDictionary(v => v, v => vehicles.FirstOrDefault(c => VehicleLoads.OnDeck(v, c)));
        foreach (var v in vehicles)
        {
            if (under.GetValueOrDefault(v) is not null) continue;

            var was = v.Position;
            LiftOut(physics, v, at => terrain(at.X, at.Z) - at.Y);
            VehicleDecks.Lift(world, v, was);
            foreach (var (parked, deck) in under)
            {
                if (deck != v) continue;

                LiftOut(physics, parked, at =>
                {
                    var local = BodySpace.Local(v, at);
                    return v.Definition.Deck!.FloorOr(new Vector2(local.X, local.Z)) - local.Y;
                });
            }
        }
    }

    /// <summary>
    /// Lifts <paramref name="v"/> by how deep its wheels are in what they stand on (<paramref name="deep"/>, of a point), all taken together and as far
    /// pressed as they were saved (or at rest), and has it settle anew; not for less than <see cref="VehicleDecks.Sunk"/>, nor one that lies on its
    /// body (a wreck, a fallen balanced one).
    /// </summary>
    static void LiftOut(VehiclePhysics physics, Vehicle v, Func<Vector3, float> deep)
    {
        if (v.Wheels.Length == 0 || v.Destroyed || v.Down) return;

        // Not by one that folds up: a trailer's jack may be folded, or its nose lie on the ground.
        float depth = Enumerable.Range(0, v.Wheels.Length).Where(i => v.Definition.Wheels[i].Folds == 0).Select(i =>
        {
            var wheel = v.Definition.Wheels[i];
            float pressed = v.Wheels[i].Compression > 0 ? v.Wheels[i].Compression : wheel.Rest * wheel.Travel;
            return deep(v.Position + Vector3.Transform(wheel.Mount - Vector3.UnitY * (wheel.Travel - pressed + wheel.Radius), v.Rotation));
        }).DefaultIfEmpty().Average();
        if (depth <= VehicleDecks.Sunk) return;

        Raise(physics, v, depth);
        v.StillTicks = 0;
    }
}
