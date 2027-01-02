namespace VehicleFramework.Vehicles;

/// <summary>
/// The definition with components in its slots: what a slot takes, what stays in, the templates, and the vehicle they make of it
/// (<see cref="WithInstalled"/>).
/// </summary>
public sealed partial record VehicleDefinition
{
    /// <summary>
    /// Why <paramref name="slot"/> does not take <paramref name="component"/> (English), or null when it does: its kind and size,
    /// then the slot's own rule. The whole rule of what fits where, whatever the vehicle's state (<see cref="VehicleSystem.Refusal"/>
    /// adds that).
    /// </summary>
    public static string? Refusal(SlotDefinition slot, ComponentDefinition component) =>
        !slot.Fits(component) ? "That component doesn't fit this slot." : slot.Refuses?.Invoke(component);

    /// <summary>
    /// Why the slot <paramref name="slot"/> of this vehicle as it is fitted now does not take <paramref name="component"/> (English),
    /// or null when it does: <see cref="Refusal(SlotDefinition, ComponentDefinition)"/>, and for a component's slot its rule beside
    /// what else is fitted to it (<see cref="ComponentDefinition.Refuses"/>).
    /// </summary>
    public string? Refusal(string slot, ComponentDefinition component)
    {
        if (AllSlots.FirstOrDefault(s => s.Id == slot) is not { } place) return "The vehicle has no such slot.";
        if (Refusal(place, component) is { } why) return why;
        if (place.Host is not { } host || !Installed.TryGetValue(host, out var hosting)) return null;

        return hosting.Refuses?.Invoke(component, [.. Fittings.Where(s => s.Host == host && s.Id != slot).Select(s => Installed.GetValueOrDefault(s.Id)).OfType<ComponentDefinition>()]);
    }

    /// <summary>
    /// Of <paramref name="installed"/> (by slot id), what the vehicle keeps and the slots it then has of its components: each of its
    /// own slots' that the slot takes, then each kept component's own slots' that they take beside those kept before (in its slots'
    /// order). The one rule of what stays installed: what is not kept goes out.
    /// </summary>
    internal (Dictionary<string, ComponentDefinition> Kept, List<SlotDefinition> Fittings) Kept(IReadOnlyDictionary<string, ComponentDefinition> installed)
    {
        var kept = new Dictionary<string, ComponentDefinition>();
        var fittings = new List<SlotDefinition>();
        foreach (var slot in Bare.Slots)
            if (installed.TryGetValue(slot.Id, out var given) && Refusal(slot, given) is null) kept[slot.Id] = given;

        foreach (var slot in Bare.Slots)
        {
            if (!kept.TryGetValue(slot.Id, out var host)) continue;

            var fitted = new List<ComponentDefinition>();
            foreach (var own in host.Slots)
            {
                var place = slot.Fitted(own);
                fittings.Add(place);
                if (!installed.TryGetValue(place.Id, out var given) || given.Slots.Count > 0 || Refusal(place, given) is not null
                    || host.Refuses?.Invoke(given, fitted) is not null)
                    continue;

                kept[place.Id] = given;
                fitted.Add(given);
            }
        }

        return (kept, fittings);
    }

    /// <summary>
    /// What of <paramref name="kept"/> is fitted to <paramref name="hosting"/>, the component in <paramref name="host"/>: each with its slot's id in the vehicle and
    /// as that slot has it (<see cref="SlotDefinition.Adapt"/>), in the slots' order.
    /// </summary>
    static List<(string Slot, ComponentDefinition Component)> FittedTo(SlotDefinition host, ComponentDefinition hosting, IReadOnlyDictionary<string, ComponentDefinition> kept)
    {
        var fitted = new List<(string, ComponentDefinition)>();
        foreach (var own in hosting.Slots)
            if (kept.TryGetValue(SlotDefinition.FittedId(host.Id, own.Id), out var given)) fitted.Add((SlotDefinition.FittedId(host.Id, own.Id), own.Adapt?.Invoke(given) ?? given));
        return fitted;
    }

    /// <summary>
    /// The definition with each slot's stock component: a new vehicle's.
    /// </summary>
    public VehicleDefinition Stocked =>
        WithInstalled(Bare.Slots.Where(s => s.Stock is not null).ToDictionary(s => s.Id, s => s.Stock!));

    /// <summary>
    /// The names of the templates it has, in order: <see cref="VehicleTemplate.Bare"/> (with slots only), <see cref="VehicleTemplate.Stock"/>,
    /// then the mod's own (<see cref="Templates"/>).
    /// </summary>
    public IEnumerable<string> TemplateNames =>
        (Bare.Slots.Count > 0 ? [VehicleTemplate.Bare, VehicleTemplate.Stock] : new[] { VehicleTemplate.Stock }).Concat(Bare.Templates.Select(t => t.Name));

    /// <summary>
    /// The components of the template named <paramref name="name"/> (case aside), by slot id, as the vehicle keeps them
    /// (<see cref="Kept"/>); null when it has none of that name.
    /// </summary>
    public IReadOnlyDictionary<string, ComponentDefinition>? Template(string name)
    {
        var bare = Bare;
        if (name.Equals(VehicleTemplate.Stock, StringComparison.OrdinalIgnoreCase)) return bare.Stocked.Installed;
        if (name.Equals(VehicleTemplate.Bare, StringComparison.OrdinalIgnoreCase)) return bare.Slots.Count > 0 ? new Dictionary<string, ComponentDefinition>() : null;

        return bare.Templates.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } template ? bare.Kept(template.Components).Kept : null;
    }

    /// <summary>
    /// What the template <paramref name="name"/> puts into a spawned vehicle's ammo store and storage (<see cref="VehicleTemplate.Cargo"/>);
    /// nothing for a built-in one or no such template.
    /// </summary>
    public IReadOnlyDictionary<string, int> TemplateCargo(string name) =>
        Bare.Templates.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Cargo ?? new Dictionary<string, int>();

    /// <summary>
    /// This definition with <paramref name="component"/> in <paramref name="slot"/> (null: empty), the other slots kept.
    /// </summary>
    public VehicleDefinition With(string slot, ComponentDefinition? component)
    {
        var installed = new Dictionary<string, ComponentDefinition>(Installed);
        if (component is null) installed.Remove(slot);
        else installed[slot] = component;
        return WithInstalled(installed);
    }

    /// <summary>
    /// The definition as a vehicle has it: made from the mod's (<see cref="Bare"/>) with the component of each slot in
    /// <paramref name="installed"/> (by slot id; a slot not named, or named with what it does not take: empty; what is kept is
    /// <see cref="Kept"/>'s). First what the components are (each tuned by its fittings, <see cref="ComponentDefinition.Tune"/>, and
    /// as its slot has it, <see cref="SlotDefinition.Adapt"/> and <see cref="SlotDefinition.AdaptBeside"/>), the slots in their order: their weights
    /// added to the mass, their <see cref="ComponentDefinition.Watts"/> to the power, their <see cref="ComponentDefinition.Burn"/> to the burn, what
    /// they and their fittings hold of fuel, water, carbon and charge to its stores, the most powerful one's engine sound, their seats after the
    /// vehicle's own, their meshes at the mounts, the first inventory instead of the vehicle's and their ammo stores joined to its own. Then what
    /// they do, again in the slots' order: each component's <see cref="ComponentDefinition.Apply"/> and its slot's
    /// <see cref="SlotDefinition.Fit"/> and its fittings' <see cref="ComponentDefinition.Apply"/>, or an empty slot's
    /// <see cref="SlotDefinition.Empty"/>. Last the top speed
    /// (<see cref="TopSpeeds.Of"/>).
    /// </summary>
    public VehicleDefinition WithInstalled(IReadOnlyDictionary<string, ComponentDefinition> installed)
    {
        var bare = Bare;
        var d = bare;
        var (kept, fittings) = bare.Kept(installed);
        var made = new Dictionary<string, ComponentDefinition>();
        var missing = new List<SlotDefinition>();
        var drawn = new List<VehiclePart>();
        var debris = new List<VehiclePart>();
        var stations = bare.Weapons.Select(w => Stationed(w, "", 0, kept)).ToList();
        var ammo = AmmoStoreDefinition.Of(bare.AmmoStore, bare.Weapons);
        bool grid = false;
        float loudest = -1;
        foreach (var slot in bare.Slots)
        {
            if (!kept.TryGetValue(slot.Id, out var given))
            {
                if (slot.Required || slot.OneOf is { } several && !bare.Slots.Any(s => s.OneOf == several && kept.ContainsKey(s.Id))) missing.Add(slot);
                continue;
            }

            var tuned = Tuned(slot, given, kept);
            var adapted = slot.Adapt?.Invoke(tuned) ?? tuned;
            var component = made[slot.Id] = slot.AdaptBeside?.Invoke(adapted, kept) ?? adapted;
            stations.AddRange(component.Weapons.Select(w => Stationed(slot.Place(w), slot.Id, d.Seats.Count, kept)));
            bool heard = component.Sound is not null && component.Watts > loudest;
            if (heard) loudest = component.Watts;
            VehiclePart[] own = component.Mesh is { } mesh ? [slot.Place(new VehiclePart(mesh))] : [];
            VehiclePart[] parts = !slot.Draws ? [] : component.Parts is { } shown ? [.. shown.Select(slot.Place)] : own;
            drawn.AddRange(parts);
            debris.AddRange(slot.Draws ? parts : own);
            d = Added(d, slot, component, parts, heard, grid ? d.Inventory : component.Inventory ?? bare.Inventory);
            d = Holding(d, slot.Id, component);
            foreach (var (place, fitted) in FittedTo(slot, given, kept)) d = Holding(d, place, fitted);
            grid |= component.Inventory is not null;
            ammo = AmmoStoreDefinition.Join(ammo, component.AmmoRoom);
        }

        foreach (var slot in bare.Slots)
        {
            if (!made.TryGetValue(slot.Id, out var component))
            {
                if (slot.Empty is { } empty) d = empty(d);
                continue;
            }

            if (component.Apply is { } apply) d = apply(d);
            if (slot.Fit is { } fit) d = fit(d, component);
            foreach (var (_, fitting) in FittedTo(slot, kept[slot.Id], kept))
                if (fitting.Apply is { } applyFitting) d = applyFitting(d);
        }

        d = TopSpeeds.Resolved(d);
        return d with
        {
            TopSpeed = TopSpeeds.Of(d), Installed = kept, Fittings = fittings, Missing = missing, ComponentParts = drawn, Debris = debris, Plain = bare,
            Stations = stations, FittedAmmo = ammo,
        };
    }

    /// <summary>
    /// <paramref name="d"/> with what <paramref name="component"/> in <paramref name="slot"/> brings by itself: its seats, <paramref name="parts"/> and weight, what it burns
    /// and makes, and its sound when it is the one <paramref name="heard"/>; its storage is <paramref name="inventory"/> then.
    /// </summary>
    static VehicleDefinition Added(VehicleDefinition d, SlotDefinition slot, ComponentDefinition component, VehiclePart[] parts, bool heard, InventoryDefinition? inventory)
    {
        return d with
        {
            Seats = [.. d.Seats, .. component.Seats.Select(slot.Place)],
            Parts = [.. d.Parts, .. parts],
            Inventory = inventory,
            Mass = d.Mass + component.Weight,
            Burn = d.Burn + component.Burn,
            Power = component.Watts > 0 && d.Power.Source == PowerSource.Engine
                ? d.Power with { Watts = d.Power.Watts + component.Watts, Generates = d.Power.Generates + component.Generates }
                : d.Power,
            EngineSound = heard ? component.Sound : d.EngineSound,
            Gearing = component.Gearing ?? d.Gearing,
            Armoured = d.Armoured || component.Armour,
        };
    }

    /// <summary>
    /// <paramref name="d"/> with what <paramref name="store"/> in the slot <paramref name="slot"/> (the vehicle's or a component's own) holds of fuel, water, carbon
    /// or charge.
    /// </summary>
    static VehicleDefinition Holding(VehicleDefinition d, string slot, ComponentDefinition store) => !(store.Holds > 0) ? d : d with
    {
        FuelCapacity = d.FuelCapacity + store.Fuel,
        FuelCargoCapacity = d.FuelCargoCapacity + store.FuelCargo,
        FuelShared = d.FuelShared || store.Fuel > 0 && store.FuelShared,
        FuelCargoShared = d.FuelCargoShared || store.FuelCargo > 0 && store.FuelShared,
        WaterCapacity = d.WaterCapacity + store.Water,
        CarbonCapacity = d.CarbonCapacity + store.Carbon,
        BatteryCapacity = d.BatteryCapacity + store.Battery,
        ChargeRate = d.ChargeRate + store.ChargeRate,
        WaterShared = d.WaterShared || store.Water > 0 && store.FuelShared,
        CarbonShared = d.CarbonShared || store.Carbon > 0 && store.FuelShared,
        FuelSlots =
        [
            .. d.FuelSlots, new FuelSlot(slot, store.Id, store.Fuel, store.FuelCargo, FuelTanks.DefaultOf(store))
            {
                Water = store.Water, Carbon = store.Carbon, Battery = store.Battery, ChargeRate = store.ChargeRate,
            },
        ],
    };

    /// <summary>
    /// <paramref name="station"/> (in the vehicle's space) as the vehicle has it: its id after <paramref name="host"/> (the slot of the
    /// component that brings it; empty: the vehicle's own), its operator's seat counted from <paramref name="firstSeat"/> (that
    /// component's first seat among the vehicle's), and on each place the weapon built in or installed among <paramref name="kept"/> in
    /// the place's slot. One of the game's turrets stands only on a plain mount: on a station's own carriage it is left out.
    /// </summary>
    static WeaponStation Stationed(WeaponStationDefinition station, string host, int firstSeat, IReadOnlyDictionary<string, ComponentDefinition> kept)
    {
        var weapons = new List<MountedWeapon>();
        for (int i = 0; i < station.Places.Count; i++)
        {
            var place = station.Places[i];
            string slot = place.Slot is null ? "" : host.Length > 0 ? SlotDefinition.FittedId(host, place.Slot) : place.Slot;
            var weapon = place.Weapon ?? (slot.Length > 0 ? kept.GetValueOrDefault(slot)?.Weapon : null);
            if (weapon is null || weapon.Building is not null && station.Carriage is not null) continue;

            weapons.Add(new MountedWeapon(weapon, place, i, slot));
        }

        string id = host.Length > 0 ? SlotDefinition.FittedId(host, station.Id) : station.Id;
        return new WeaponStation(id, station, station.Operator.IsDriver ? -1 : firstSeat + station.Operator.SeatIndex, weapons);
    }

    /// <summary>
    /// <paramref name="given"/> in <paramref name="slot"/> as its fittings among <paramref name="kept"/> make it
    /// (<see cref="ComponentDefinition.Tune"/>; without one, their weights added to its own).
    /// </summary>
    static ComponentDefinition Tuned(SlotDefinition slot, ComponentDefinition given, IReadOnlyDictionary<string, ComponentDefinition> kept)
    {
        if (given.Slots.Count == 0) return given;

        var fitted = FittedTo(slot, given, kept).ConvertAll(f => f.Component);
        return given.Tune is { } tune ? tune(given, fitted) : given with { Weight = given.Weight + fitted.Sum(f => f.Weight) };
    }

    /// <summary>
    /// The first seat of the component in <paramref name="slot"/> among this definition's seats (the vehicle's own, then each
    /// slot's in the slots' order), and how many it has.
    /// </summary>
    public (int First, int Count) SeatsOf(string slot)
    {
        var bare = Bare;
        int first = bare.Seats.Count;
        foreach (var s in bare.Slots)
        {
            int count = Installed.TryGetValue(s.Id, out var component) ? component.Seats.Count : 0;
            if (s.Id == slot) return (first, count);

            first += count;
        }

        return (first, 0);
    }
}
