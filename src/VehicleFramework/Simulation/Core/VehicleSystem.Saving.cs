using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The vehicles in a save (<see cref="VehicleSave"/>): written between ticks, put back before the first one. What is saved is listed in
/// <see cref="Saved"/>, and read back in <see cref="Restore(SavedVehicle)"/> and <see cref="Resume"/>.
/// </summary>
public sealed partial class VehicleSystem
{
    /// <summary>
    /// Writes the vehicles for the save (<see cref="VehicleSave"/>), between ticks.
    /// </summary>
    public void Write(Stream stream)
    {
        var (shells, next) = Shells.Saved();
        VehicleSave.Write(stream, Saved(), NoticeRead, shells, next, CharacterSpeeds, _strays.Ids, _lastId);
    }

    /// <summary>
    /// Puts the saved vehicles back, right after the save is loaded (<see cref="VehicleSave"/>): each with its inventories' items
    /// (<see cref="VehicleInventories.Load"/>) and its ammo store's (<see cref="VehicleAmmo.Load"/>).
    /// </summary>
    public void Read(Stream stream)
    {
        var save = VehicleSave.Read(stream);
        NoticeRead = save.NoticeRead;
        CharacterSpeeds = save.CharacterSpeeds;
        Shells.Restore(save.Shells, save.NextShell);
        _strays.Add(save.Strays);
        // Over every saved id before any vehicle is put back: one without its own gets a new one.
        _lastId = Math.Max(save.LastId, save.Vehicles.Select(s => s.Vehicle.Id).DefaultIfEmpty().Max());
        foreach (var (saved, items) in save.Vehicles)
        {
            if (Restore(saved) is not { } v)
            {
                _strays.Add(saved.Cargo ?? []);
                continue;
            }

            // What a storage smaller than the saved one no longer takes goes on the ground at the vehicle's first step.
            var spilled = new List<Items.ItemInstance>();
            if (_data is not null && v.Inventories.Length > 0 && (items is not null || saved.MoreItems is not null))
                spilled.AddRange(VehicleInventories.Load([items, .. saved.MoreItems ?? []], v.Inventories, _data.Items, v.Definition.Inventory));
            if (Factory is not null && !v.Destroyed) spilled.AddRange(VehicleAmmo.Load(saved.Ammo, v.AmmoStore, Factory, IsAmmo));
            if (spilled.Count > 0) v.Spilled = spilled;
        }

        Couplings.Restore(save.Vehicles.Select(s => (s.Vehicle.Id, s.Vehicle.TowedBy)));
    }

    /// <summary>
    /// The world is the running one; one loaded from a save has its fuel items and tanks put right (<see cref="LoadedFuel"/>), and its vehicles whose
    /// models have changed since (<see cref="VehicleFitting.Lift"/>).
    /// </summary>
    public void Ready(World world, bool fromSave)
    {
        _world = world;
        FoliagePosts.Forget();
        if (fromSave) _loadedFuel.Settle(world);
        VehicleCargo.Settle(world, _vehicles, _strays.Ids);
        if (fromSave && _vehicles.Count > 0) VehicleFitting.Lift(world, _physics!, _vehicles, Paths(world).TerrainAt);
        _strays.Ready(world);
    }

    public void Loaded(World world, in Bodies.CharacterLoaded notice) => _loadedFuel.Came(notice.Character);

    /// <summary>
    /// <see cref="LoadedFuel.Settle(World)"/>, for the tests.
    /// </summary>
    internal void Settle(World world) => _loadedFuel.Settle(world);

    /// <summary>
    /// The vehicles as a save keeps them: their riders by lasting id (a restored vehicle's not seated yet as they were read).
    /// </summary>
    IEnumerable<SavedVehicle> Saved()
    {
        foreach (var v in _vehicles)
        {
            var riders = v.Waiting ?? new LastingId[v.Riders.Length];
            for (int s = 0; v.Waiting is null && _world is { } world && s < riders.Length; s++)
                riders[s] = world.Characters.TryResolveNext(v.Riders[s], out int slot) ? world.Characters.Cold(slot)?.LastingId ?? default : default;

            yield return new SavedVehicle(v.Definition.Id, v.Position, v.Rotation, riders, v.RampDown, v.Damage)
            {
                Id = v.Id.Value,
                RampsDown = v.Ramps.Length > 1 ? [.. v.Ramps.Select(r => r.Down)] : null,
                Components = v.Components.Items.GroupBy(i => i.Section).ToDictionary(g => g.Key, g => g.First().Record),
                ComponentItems = Locks.ContainerSave.Write(v.Components),
                Inventories = v.Inventories,
                Ammo = v.AmmoStore is { Items.Count: > 0 } store ? Locks.ContainerSave.Write(store) : null,
                LightsOff = v.LightsOff,
                Engine = v.EngineOn || v.EngineIdle > 0
                    ? [v.EngineOn ? 1 : 0, (int)Math.Min(int.MaxValue, (_world?.Tick ?? v.EngineStarted) - v.EngineStarted), v.EngineIdle, v.Driver.IsNone && !v.EngineResumed ? 0 : 1]
                    : null,
                FlightMode = v.Flight?.Mode ?? FlightMode.Land,
                Flying = v.Flight is { Flown: true },
                SpeedLimit = v.SpeedLimit,
                CombatStance = v.CombatStance,
                CruiseHeight = HeightSet(v) ? v.CruiseHeight : null,
                TowedBy = v.Coupling?.Ahead.Id.Value ?? 0,
                DrawbarTurn = v.DrawbarTurn != 0 ? v.DrawbarTurn : null,
                SeatJobs = v.JobsWaiting ?? (_world is { } w ? VehicleSeatJobs.Holders(w, v) : null),
                Cargo = v.Cargo.Count > 0 ? [.. v.Cargo] : null,
                Wheels = [.. v.Wheels.Select(wheel => wheel.Compression)],
                Motion = Motion(v),
                Still = v.StillTicks,
                Held = v.Held,
                Down = v.Down,
                Walk = v.Walk is { } walk ? WalkerSave.Write(walk) : null,
                Tilted = v.TiltedTicks > 0 ? v.TiltedTicks : null,
                Screw = v.ScrewShare != 0 ? v.ScrewShare : null,
                Screws = v.MoreScrewShares.Any(share => share != 0) ? [.. v.MoreScrewShares] : null,
                Anchors = VehicleAnchors.Saved(v),
                Covered = v.Covered.Any(ticks => ticks != 0) ? [.. v.Covered] : null,
                OwnFuel = v.Definition.BuiltInTanks.Count == 0 && v.OwnFuel < FuelTanks.Own(v.Definition, FuelPool.Tanks) ? v.OwnFuel : null,
                BuiltIn = v.BuiltIn.Length > 0 ? [.. v.BuiltIn] : null,
                OwnCargo = v.OwnCargo > 0 ? v.OwnCargo : null,
                FuelOwed = v.FuelOwed != 0 ? v.FuelOwed : null,
                MoreOwed = v.Feeds.Skip(1).Any(f => f.Owed != 0) ? [.. v.Feeds.Skip(1).Select(f => f.Owed)] : null,
                Boiler = v.Boiler is { Temperature: > SteamPlant.Ambient and var hot } ? hot : null,
                KeepSteam = v.Boiler is { Keep: true },
                Plugged = v.Plug is not null,
                Uses = Switched(v, FuelSwitch.Use),
                Gives = Switched(v, FuelSwitch.Gives),
                Takes = Switched(v, FuelSwitch.Takes),
                Weapons = VehicleWeapons.Saved(v),
                WeaponTargets = v.TargetsWaiting ?? VehicleWeapons.Targets(_world, v),
            };
        }
    }

    /// <summary>
    /// Whether <paramref name="v"/>'s height is another than its definition's (<see cref="Vehicle.CruiseHeight"/>).
    /// </summary>
    static bool HeightSet(Vehicle v) => v.Definition.Flight is { } flight && v.CruiseHeight != flight.CruiseHeight;

    /// <summary>
    /// The fuel slots' ids and built-in tanks' keys (<see cref="FuelTanks.BuiltInKey"/>) of <paramref name="v"/>'s tanks with the switch
    /// <paramref name="which"/> on (null: it has neither).
    /// </summary>
    static string[]? Switched(Vehicle v, FuelSwitch which) => v.Definition.FuelSlots.Count + v.BuiltInTaps.Length > 0
        ? [.. v.Definition.FuelSlots.Where((_, i) => v.Taps[i].Is(which)).Select(s => s.Slot),
            .. Enumerable.Range(0, v.BuiltInTaps.Length).Where(i => v.BuiltInTaps[i].Is(which)).Select(FuelTanks.BuiltInKey)]
        : null;

    /// <summary>
    /// A body's velocity to save, linear then angular (null: at rest or held).
    /// </summary>
    float[]? Motion(Vehicle v)
    {
        if (v.Held || _physics is null) return null;

        var velocity = _physics.Simulation.Bodies[v.Body].Velocity;
        var (linear, angular) = (velocity.Linear, velocity.Angular);
        return linear == Vector3.Zero && angular == Vector3.Zero ? null : [linear.X, linear.Y, linear.Z, angular.X, angular.Y, angular.Z];
    }

    /// <summary>
    /// A saved vehicle as it comes back, with its definition as it is fitted. What a mod has changed about it since is not converted, there is one rule
    /// for it (user): a component that is gone or that its slot no longer takes (<see cref="VehicleDefinition.Kept"/>) gives way to the slot's stock one,
    /// or to none, and the rest stays. One that is another vehicle by now is a new one with the stock components, whatever it had: it was saved with a
    /// slot it doesn't have any more, with other built-in tanks or before the components. A wreck stays what it is.
    /// </summary>
    (SavedVehicle Saved, VehicleDefinition Fitted) Renewed(SavedVehicle saved, VehicleDefinition bare)
    {
        var named = saved.Components ?? new Dictionary<string, string>();
        var given = named.Where(n => _components.ContainsKey(n.Value)).ToDictionary(n => n.Key, n => _components[n.Value]);
        var kept = bare.Kept(given).Kept;
        var d = bare.WithInstalled(kept);
        // A slot of one of its components goes with that one.
        bool Own(string slot) => !named.Keys.Any(host => slot.StartsWith(SlotDefinition.FittedId(host, ""), StringComparison.Ordinal));
        bool other = saved.Components is null && bare.Slots.Count > 0 || (saved.BuiltIn?.Length ?? 0) != bare.BuiltInTanks.Count
            || named.Keys.Any(slot => Own(slot) && bare.Slots.All(s => s.Id != slot));
        if (!other && kept.Count == named.Count || saved.Damage >= d.Health) return (saved, d);

        // It settles anew on its wheels or feet.
        saved = saved with { Held = false, Still = 0, Wheels = null, Walk = null };
        if (!other)
        {
            foreach (var slot in bare.Slots)
                if (named.ContainsKey(slot.Id) && !kept.ContainsKey(slot.Id) && slot.Stock is { } stock) given[slot.Id] = stock;
            d = bare.WithInstalled(given);
            if (d.FitProblem() is null)
            {
                string gone = string.Join(", ", named.Where(n => !kept.ContainsKey(n.Key)).Select(n => n.Value));
                Console.Error.WriteLine($"vehicles  a saved {bare.Id} had parts it can't have any more ({gone}): it has those slots' stock ones, or none");
                return (saved, d);
            }
        }

        Console.Error.WriteLine($"vehicles  a saved {bare.Id} is another vehicle by now: replaced by a stock one");
        return (saved with
        {
            Damage = 0, ComponentItems = null, OwnFuel = null, OwnCargo = null, BuiltIn = null, FuelOwed = null, MoreOwed = null, Uses = null, Gives = null, Takes = null,
        }, bare.Stocked);
    }

    /// <summary>
    /// A restored vehicle's component items, one per slot of its definition's: the saved item (read as the engine's container
    /// save has it, into its slot's section), else a new one (<see cref="VehicleFitting.Stock"/>). What the save holds beside them is not kept.
    /// </summary>
    void Restock(Vehicle v, SavedVehicle saved)
    {
        var kept = VehicleComponents.Make();
        if (Factory is { } factory && saved.ComponentItems is { } text)
            Locks.ContainerSave.Read(text, kept, factory, null, VehicleComponents.Sections(v.Definition));

        foreach (var (slot, component) in v.Definition.Installed.OrderBy(i => i.Key, StringComparer.Ordinal))
            if (kept.Items.Find(i => i.Section == slot && i.Record == component.Id) is { } item) VehicleComponents.Put(v.Components, slot, item);
        VehicleFitting.Stock(this, v, _world?.Tick ?? 0);
    }

    /// <summary>
    /// Puts a saved vehicle back: its body at the pose with its components (<see cref="Renewed"/>), its riders seated at its first step once they are in
    /// the world (a definition no mod registers now is dropped with a log line: null); the caller fills its inventories and its ammo store.
    /// It keeps its id; a save from before they were kept numbers its vehicles in their order.
    /// </summary>
    Vehicle? Restore(SavedVehicle saved)
    {
        if (!_definitions.TryGetValue(saved.Definition, out var bare))
        {
            Console.Error.WriteLine($"vehicles  a saved vehicle's definition '{saved.Definition}' is not registered: dropped");
            return null;
        }

        (saved, var d) = Renewed(saved, bare);
        _physics ??= new VehiclePhysics();
        var kept = new VehicleId(saved.Id);
        var id = saved.Id > 0 && Find(kept) is null ? kept : new VehicleId(++_lastId);
        var v = new Vehicle(id, d, _physics.AddBody(d, saved.Position, saved.Rotation, id.Value)) { Position = saved.Position, Rotation = saved.Rotation, Cheats = _cheats };
        Restock(v, saved);
        // Those whose seats it has.
        v.Waiting = [.. v.Riders.Select((_, seat) => saved.Riders.ElementAtOrDefault(seat))];
        // Several ramps' states when written, else the first's alone; one missing stays up, one more than the vehicle has is dropped.
        for (int i = 0; i < v.Ramps.Length; i++)
        {
            bool down = saved.RampsDown is { } all ? i < all.Length && all[i] : i == 0 && saved.RampDown;
            (v.Ramps[i].Down, v.Ramps[i].Lowered) = (down, down ? 1 : 0);
        }
        (v.Damage, v.Broken) = (Math.Clamp(saved.Damage, 0, d.Health), saved.Damage >= d.BrokenAt * d.Health);
        v.Destroyed = saved.Damage >= d.Health;
        if (v.Destroyed) (v.Inventories, v.AmmoStore) = ([], null);
        v.LightsOff = saved.LightsOff;
        (v.SpeedLimit, v.CombatStance) = (saved.SpeedLimit, saved.CombatStance);
        if (d.Flight is not null && saved.CruiseHeight is { } height && float.IsFinite(height) && height > 0) v.CruiseHeight = height;
        RestoreTanks(v, saved);
        VehicleWeapons.Restore(v, saved.Weapons);
        v.TargetsWaiting = saved.WeaponTargets;
        if (saved.Engine is { Length: 4 } engine && !v.Broken)
            (v.EngineOn, v.EngineStarted, v.EngineIdle, v.EngineResumed) = (engine[0] != 0, (_world?.Tick ?? 0) - Math.Max(0, engine[1]), Math.Max(0, engine[2]), engine[3] != 0);
        v.Down = saved.Down && d.Balance is not null;
        v.JobsWaiting = saved.SeatJobs;
        if (v.Flight is { } flight)
        {
            // Saved in the air: it hovers where it was (its pilot is seated at its first step).
            flight.Mode = saved.FlightMode;
            if (saved.Flying) (flight.Phase, flight.Rotor, flight.Station, flight.Yaw) = (FlightPhase.Hover, 1, saved.Position, v.Yaw);
        }

        Resume(v, saved);
        _vehicles.Add(v);
        return v;
    }

    /// <summary>
    /// What a restored vehicle runs on: its own tanks, what is owed of every kind, its boiler, whether it is plugged in, and the switches of its tanks.
    /// </summary>
    static void RestoreTanks(Vehicle v, SavedVehicle saved)
    {
        var d = v.Definition;
        // Absent: the chassis' own regular and built-in tanks full, its transport tank empty.
        if (saved.OwnFuel is { } ownFuel && float.IsFinite(ownFuel)) v.OwnFuel = Math.Clamp(ownFuel, 0, FuelTanks.Own(d, FuelPool.Tanks));
        if (saved.OwnCargo is { } ownCargo && float.IsFinite(ownCargo)) v.OwnCargo = Math.Clamp(ownCargo, 0, FuelTanks.Own(d, FuelPool.Cargo));
        foreach (var (i, litres) in (saved.BuiltIn ?? []).Take(v.BuiltIn.Length).Index())
            if (float.IsFinite(litres)) v.BuiltIn[i] = Math.Clamp(litres, 0, d.BuiltInTanks[i].Capacity);
        float[] owing = [saved.FuelOwed ?? 0, .. saved.MoreOwed ?? []];
        for (int i = 0; i < v.Feeds.Length && i < owing.Length; i++)
            if (float.IsFinite(owing[i])) v.Feeds[i].Owed = Math.Clamp(owing[i], -VehicleFuel.Portion, VehicleFuel.Portion);
        if (v.Boiler is { } boiler)
        {
            if (saved.Boiler is { } hot && float.IsFinite(hot)) boiler.Temperature = Math.Clamp(hot, SteamPlant.Ambient, SteamPlant.Working);
            boiler.Keep = saved.KeepSteam;
        }
        if (saved.Plugged) v.Plug = new PlugState();
        // Absent, a battery's, and another component's than the one saved there: as the components say.
        for (int i = 0; i < d.FuelSlots.Count; i++)
        {
            string slot = d.FuelSlots[i].Slot;
            if (d.FuelSlots[i].Battery > 0 || saved.Components?.GetValueOrDefault(slot) != d.FuelSlots[i].Component) continue;

            v.Taps[i] = Restored(v.Taps[i], slot, FuelTanks.Settable(d.FuelSlots[i], FuelSwitch.Use));
        }
        for (int i = 0; i < v.BuiltInTaps.Length; i++) v.BuiltInTaps[i] = Restored(v.BuiltInTaps[i], FuelTanks.BuiltInKey(i), true);

        FuelTap Restored(FuelTap tap, string key, bool usable) => new(saved.Uses is { } uses ? usable && uses.Contains(key) : tap.Use,
            saved.Gives is { } gives ? gives.Contains(key) : tap.Gives, saved.Takes is { } takes ? takes.Contains(key) : tap.Takes);
    }

    /// <summary>
    /// A loaded vehicle goes on as it was saved: its springs as compressed, its body as fast, and a held one held from the start, so
    /// a parked vehicle stays exactly where it stood. A save without these lets it settle anew.
    /// </summary>
    void Resume(Vehicle v, in SavedVehicle saved)
    {
        if (saved.Wheels is { } wheels && wheels.Length == v.Wheels.Length)
            for (int w = 0; w < wheels.Length; w++)
                if (float.IsFinite(wheels[w])) v.Wheels[w].Compression = wheels[w];

        v.StillTicks = Math.Max(0, saved.Still);
        if (saved.DrawbarTurn is { } turn && float.IsFinite(turn)) VehicleCouplings.Point(v, turn, 0);
        if (v.Definition.Walker is { } walker && saved.Walk is { } walk) v.Walk = WalkerSave.Read(walk, walker);
        if (v.Definition.Medium == VehicleMedium.Water)
        {
            v.TiltedTicks = Math.Max(0, saved.Tilted ?? 0);
            v.ScrewShare = saved.Screw is { } screw && float.IsFinite(screw) ? Math.Clamp(screw, -1, 1) : 0;
            var more = saved.Screws ?? [];
            v.MoreScrewShares = [.. Enumerable.Range(0, HullScrew.Count(v.Definition) - 1).Select(i => i < more.Length && float.IsFinite(more[i]) ? Math.Clamp(more[i], -1, 1) : 0)];
            // A save from before the anchors has them stowed (decided by the user), a ramp down or not.
            if (saved.Anchors is { } anchors) VehicleAnchors.Restore(v, anchors);
        }
        if (saved.Covered is { } covered)
            for (int s = 0; s < v.Covered.Length && s < covered.Length; s++) v.Covered[s] = Math.Max(0, covered[s]);
        if (saved.Held) Hold(v, true);
        else if (saved.Motion is { Length: 6 } m && m.All(float.IsFinite) && !v.Destroyed)
        {
            _physics!.Simulation.Bodies[v.Body].Velocity = new BepuPhysics.BodyVelocity(new Vector3(m[0], m[1], m[2]), new Vector3(m[3], m[4], m[5]));
            // Its ground is built only now: under way, it keeps its motion until then (Step's pause). Let go without it, a walker took that for a blow and fell.
            v.GroundSpeed = new Vector2(m[0], m[2]).Length();
        }
    }

    void SeatWaiting(World world, Vehicle v)
    {
        if (v.Spilled is { } spilled)
        {
            v.Spilled = null;
            var beside = VehicleInventories.Beside(world, v);
            foreach (var item in spilled) world.GroundItems.Drop(item, beside, 0);
        }

        if (v.JobsWaiting is { } holders)
        {
            v.JobsWaiting = null;
            VehicleSeatJobs.Restore(world, v, holders);
        }

        if (v.TargetsWaiting is { } targets)
        {
            v.TargetsWaiting = null;
            VehicleWeapons.Retarget(world, v, targets);
        }

        if (v.Waiting is not { } waiting) return;

        v.Waiting = null;
        for (int s = 0; s < waiting.Length; s++)
        {
            var id = world.LastingIds.Find(waiting[s]);
            if (!id.IsNone) Seat(world, v.Id, id, s, tell: false);
        }
    }
}
