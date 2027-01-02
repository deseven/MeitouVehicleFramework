namespace VehicleFramework.Vehicles;

/// <summary>
/// A component: a real item of the game (an ITEM record of the id <paramref name="Id"/>, made from this definition by
/// <see cref="VehicleComponents.AddRecords"/> in its mod's data phase) that is installed into a vehicle's <see cref="SlotDefinition"/>
/// of its <see cref="Kind"/> and footprint: an engine, a set of tyres, a body for a bay. It fits every vehicle that has
/// such a slot. What it does to the vehicle is data where that is common (its weight is added to the mass, an engine's
/// <see cref="Watts"/> to the power, its seats after the vehicle's own) and <see cref="Apply"/> where it is not; what only one
/// chassis knows of it (which wheel meshes these tyres give it) is its slot's (<see cref="SlotDefinition.Fit"/>).
/// </summary>
/// <param name="Id">The item record's string id, with the mod's own prefix: the component is known by it everywhere (a save, a slot's
/// contents).</param>
public sealed record ComponentDefinition(string Id)
{
    /// <summary>
    /// The largest footprint (cells): the game's biggest backpack.
    /// </summary>
    public const int MaxWidth = 12, MaxHeight = 20;

    /// <summary>
    /// The item's name (English, translated through <see cref="Translate"/>), and its description.
    /// </summary>
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    /// <summary>
    /// What it is: a word of the mod's (<c>engine</c>, <c>tyres</c>). A slot takes the components of its own kind.
    /// </summary>
    public string Kind { get; init; } = "";
    /// <summary>
    /// Its footprint in inventory cells, which is also the size of the slot it fits (exactly).
    /// </summary>
    public int Width { get; init; } = 1;
    public int Height { get; init; } = 1;
    /// <summary>
    /// Its weight in kilograms: the item's, and what it adds to the vehicle's mass while it is installed.
    /// </summary>
    public float Weight { get; init; }
    /// <summary>
    /// The item's value (the game's money).
    /// </summary>
    public int Value { get; init; }
    /// <summary>
    /// Its own mesh: the item's on the ground and in its icon, what a blast throws, and what is drawn at its slot's mount (its origin
    /// there) unless <see cref="Parts"/> or the slot say otherwise. Null: nothing shows.
    /// </summary>
    public string? Mesh { get; init; }
    /// <summary>
    /// What is drawn on the vehicle in place of <see cref="Mesh"/> (null: that mesh at the mount), in the mount's space.
    /// </summary>
    public IReadOnlyList<VehiclePart>? Parts { get; init; }
    /// <summary>
    /// How the icon's camera looks at the mesh when the game draws the icon (null: <see cref="ComponentIcon"/>'s defaults, the
    /// mesh's origin in the middle of the picture). A component whose mod ships a picture of it
    /// (<see cref="VehicleComponents.AddRecords"/>) shows that instead.
    /// </summary>
    public ComponentIcon? Icon { get; init; }
    /// <summary>
    /// Where the debug menu's item picker lists the item: a category and a sub-category of the mod's own naming, shown as
    /// given (the mod translates them; no category: where the game puts such an item), handed to the game by
    /// <see cref="VehicleComponents.AddPickerCategories"/>.
    /// </summary>
    public string PickerCategory { get; init; } = "";
    public string PickerSubCategory { get; init; } = "";
    /// <summary>
    /// An engine's power at the wheels, in watts (0: no engine). The engines of a vehicle add up.
    /// </summary>
    public float Watts { get; init; }
    /// <summary>
    /// How the vehicle's engine sounds with it (null: as the vehicle's own). Of several components with a sound, the one with the
    /// most <see cref="Watts"/> is heard (the first of equals).
    /// </summary>
    public EngineSoundDefinition? Sound { get; init; }
    /// <summary>
    /// The gearing it gives a ground vehicle (a gearbox's; null: none). Of several, the last slot's.
    /// </summary>
    public Gearing? Gearing { get; init; }
    /// <summary>
    /// The most electricity an engine's generator makes (<see cref="VehiclePower.Generates"/>; 0: none). The engines of a vehicle add up.
    /// </summary>
    public float Generates { get; init; }
    /// <summary>
    /// The litres of regular fuel it holds (a tank's; 0: none): added to the vehicle's <see cref="VehicleDefinition.FuelCapacity"/>. The fuel
    /// lies in its item, as a kit's charges (<see cref="FuelTanks"/>): a tank keeps it out of the vehicle and in another one.
    /// </summary>
    public float Fuel { get; init; }
    /// <summary>
    /// The litres of fuel it carries as cargo (a transport tank's; 0: none; not with <see cref="Fuel"/>): added to the vehicle's
    /// <see cref="VehicleDefinition.FuelCargoCapacity"/>, which its engine never burns. Kept in its item as <see cref="Fuel"/> is.
    /// </summary>
    public float FuelCargo { get; init; }
    /// <summary>
    /// The litres of water it holds, and the kilograms of carbon: a steam engine's stores (<see cref="SteamPlant"/>), added to the vehicle's
    /// <see cref="VehicleDefinition.WaterCapacity"/> and <see cref="VehicleDefinition.CarbonCapacity"/>. Kept in its item as <see cref="Fuel"/>
    /// is. A component is a store of one kind only, of these, fuel, fuel cargo and a <see cref="Battery"/>; a vehicle whose engine doesn't use
    /// that kind carries it for others.
    /// </summary>
    public float Water { get; init; }
    public float Carbon { get; init; }
    /// <summary>
    /// The kilowatt hours a battery holds: an electric drive's store (<see cref="ElectricDrive"/>), added to the vehicle's
    /// <see cref="VehicleDefinition.BatteryCapacity"/>. Its charge is its item's, as a tank's fuel is, and weighs nothing. It has no switches.
    /// </summary>
    public float Battery { get; init; }
    /// <summary>
    /// The most electricity a battery charges with (units: 1 for an hour of 3600 s is 1 kWh; 0: it can't be charged on the vehicle). Only with
    /// <see cref="Battery"/>.
    /// </summary>
    public float ChargeRate { get; init; }
    /// <summary>
    /// What it holds when full, of whichever kind: its item's charges (0: it is no store).
    /// </summary>
    internal float Holds => Fuel + FuelCargo + Water + Carbon + Battery;
    /// <summary>
    /// Whether any number of workers may pour into and take from the fuel it adds (its <see cref="Fuel"/> or its <see cref="FuelCargo"/>)
    /// at once, and each twice as fast, else one at a time: makes that pool of the vehicle shared (<see cref="VehicleDefinition.FuelShared"/>,
    /// <see cref="VehicleDefinition.FuelCargoShared"/>). The same for its <see cref="Water"/> and its <see cref="Carbon"/>
    /// (<see cref="VehicleDefinition.WaterShared"/>, <see cref="VehicleDefinition.CarbonShared"/>).
    /// </summary>
    public bool FuelShared { get; init; }
    /// <summary>
    /// The switches its tank starts with where it is installed (<see cref="FuelTap"/>, <see cref="Vehicle.Taps"/>; the player switches them):
    /// whether the engine burns its fuel (on by default; not a transport tank's, off makes it a store that workers move fuel out of), whether
    /// workers may take its fuel for other tanks (off by default; on for a tank meant to be drawn from, such as a transport tank), and whether
    /// they refuel it (on by default). Only for a tank, or a store of water or carbon.
    /// </summary>
    public bool FuelUsed { get; init; } = true;
    public bool FuelGives { get; init; }
    public bool FuelTakes { get; init; } = true;
    /// <summary>
    /// The litres of fuel an engine burns an hour at its full rated power (0: it needs none): added to the vehicle's
    /// <see cref="VehicleDefinition.Burn"/>, in its hours. An engine's upgrades change it through its <see cref="Tune"/>.
    /// </summary>
    public float Burn { get; init; }
    /// <summary>
    /// The weapon it is (null: none): installed in a slot a station's place names (<see cref="WeaponPlace.Slot"/>), it stands there.
    /// </summary>
    public WeaponDefinition? Weapon { get; init; }
    /// <summary>
    /// The weapon stations it adds, in the mount's space: a mount for a weapon and who works it (one of its own <see cref="Seats"/>, or the
    /// driver), an arm that carries weapons.
    /// </summary>
    public IReadOnlyList<WeaponStationDefinition> Weapons { get; init; } = [];
    /// <summary>
    /// The room for ammunition it adds to the vehicle's ammo store (<see cref="VehicleDefinition.AmmoGrid"/>). Null: <see cref="AmmoStoreDefinition.Default"/>
    /// when it has <see cref="Weapons"/>, none without; given to one without stations, it is a rack for ammunition.
    /// </summary>
    public AmmoStoreDefinition? AmmoStore { get; init; }
    /// <summary>
    /// The room it adds to the ammo store as installed (<see cref="AmmoStore"/> with its default; null: none).
    /// </summary>
    public AmmoStoreDefinition? AmmoRoom => AmmoStoreDefinition.Of(AmmoStore, Weapons);
    /// <summary>
    /// Whether it is armour: a vehicle with it installed is <see cref="VehicleDefinition.Armoured"/>. What it adds to the health is its
    /// <see cref="Apply"/>'s.
    /// </summary>
    public bool Armour { get; init; }
    /// <summary>
    /// The seats it adds after the vehicle's own, in the mount's space; none is a driver's.
    /// </summary>
    public IReadOnlyList<SeatDefinition> Seats { get; init; } = [];
    /// <summary>
    /// The inventory it gives the vehicle instead of the vehicle's own (null: the vehicle's); of several, the first slot's.
    /// </summary>
    public InventoryDefinition? Inventory { get; init; }
    /// <summary>
    /// What else it changes of any vehicle it is installed in (null: nothing): given the definition with every component's data
    /// applied, the slots in their order. It keeps the medium and the seats' count. The top speed is set last
    /// (<see cref="TopSpeeds"/>): where it is worked out of the power, a component changes it through what it is worked out of
    /// (the mass, the power, the <see cref="VehicleDefinition.Resistance"/>, a hull's drag).
    /// </summary>
    public Func<VehicleDefinition, VehicleDefinition>? Apply { get; init; }
    /// <summary>
    /// Its own slots (none: it takes nothing): what is fitted to it (an engine's upgrades). Installed in a vehicle's slot, each is
    /// a slot of the vehicle too (<see cref="SlotDefinition.Fitted"/>), shown beside its own and kept in the vehicle's components
    /// inventory; what lies there goes out beside the vehicle when this component is taken out, and stays when another that takes
    /// it replaces this one. Such a slot is never required and has no stock component; what is fitted there has no slots of its
    /// own. A fitting gives the vehicle only what <see cref="Tune"/> makes of this component with it, its own
    /// <see cref="Apply"/> (after this one's) and what it holds (<see cref="Holds"/>), a store of the vehicle's as any other.
    /// </summary>
    public IReadOnlyList<SlotDefinition> Slots { get; init; } = [];
    /// <summary>
    /// What its fittings make of it (null: their weights are added to its own): given itself and the components in its
    /// <see cref="Slots"/>, in their order, the component as the vehicle has it (its weight, power, sound).
    /// </summary>
    public Func<ComponentDefinition, IReadOnlyList<ComponentDefinition>, ComponentDefinition>? Tune { get; init; }
    /// <summary>
    /// The mod's rule for its <see cref="Slots"/> on top of each slot's own (null: none): why it does not take the first component
    /// beside the others fitted to it (English, translated through <see cref="Translate"/>), or null when it does. Only one of a
    /// kind, for one.
    /// </summary>
    public Func<ComponentDefinition, IReadOnlyList<ComponentDefinition>, string?>? Refuses { get; init; }
    /// <summary>
    /// What the item's tooltip tells of it beyond what the framework knows (its power, seats, turrets and storage are shown
    /// anyway): rows of a label (English, translated through <see cref="Translate"/>) and a value shown as given ("+20%", "4.2 m").
    /// </summary>
    public IReadOnlyList<ComponentDetail> Details { get; init; } = [];
    /// <summary>
    /// The mod's translations of its texts (null: shown as written), as <see cref="VehicleDefinition.Translate"/>.
    /// </summary>
    public Func<string, string>? Translate { get; init; }
    /// <summary>
    /// <paramref name="english"/> in the player's language (<see cref="Translate"/>), else as written.
    /// </summary>
    public string Text(string english) => english.Length > 0 && Translate?.Invoke(english) is { Length: > 0 } text ? text : english;

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    public string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Kind)) return "A component needs an id and a kind.";
        if (Width is < 1 or > MaxWidth || Height is < 1 or > MaxHeight) return $"A component's footprint is 1 to {MaxWidth} wide and 1 to {MaxHeight} high.";
        if (!(Weight >= 0) || !float.IsFinite(Weight) || Value < 0 || !(Watts >= 0) || !(Generates >= 0))
            return "A component's weight, value, power and electricity cannot be negative.";
        if (!(Fuel >= 0) || !float.IsFinite(Fuel) || !(FuelCargo >= 0) || !float.IsFinite(FuelCargo) || !(Burn >= 0) || !float.IsFinite(Burn))
            return "A component's fuel, fuel cargo and burn cannot be negative.";
        if (Fuel > 0 && FuelCargo > 0) return "A tank holds regular fuel or transport fuel, not both.";
        if (new[] { Water, Carbon, Battery, ChargeRate }.Any(f => !(f >= 0) || !float.IsFinite(f)))
            return "A component's water, carbon, battery and charge rate cannot be negative.";
        if (new[] { Fuel + FuelCargo, Water, Carbon, Battery }.Count(f => f > 0) > 1) return "A component holds one kind of store: fuel, water, carbon or charge.";
        if (ChargeRate > 0 && !(Battery > 0)) return "Only a battery has a charge rate.";
        if (Seats.Any(s => s.Driver)) return "A component's seat cannot be the driver's.";
        if (Weapon?.Problem() is { } weaponProblem) return weaponProblem;
        if (WeaponStationDefinition.Problem(Weapons, Seats, Slots) is { } stationProblem) return stationProblem;
        if (Inventory?.Problem() is { } inventoryProblem) return inventoryProblem;
        if (AmmoStore?.Problem() is { } ammoProblem) return ammoProblem;
        if (Sound is { } sound && sound.Problem() is { } soundProblem) return soundProblem;

        return SlotsProblem();
    }

    /// <summary>
    /// What is wrong with its own slots, or null.
    /// </summary>
    string? SlotsProblem()
    {
        if (Slots.Any(s => string.IsNullOrWhiteSpace(s.Id) || s.Id.Contains('/')) || Slots.DistinctBy(s => s.Id).Count() != Slots.Count)
            return "Every slot of a component needs an id of its own, without a '/'.";
        if (Slots.Any(s => s.Required || s.OneOf is not null || s.Stock is not null))
            return "A component's slot is never required, nor one of several that are, and has no stock component.";

        return Slots.Select(s => s.Problem()).FirstOrDefault(p => p is not null);
    }
}

/// <summary>
/// A row of a component's tooltip (<see cref="ComponentDefinition.Details"/>): <paramref name="Label"/> in English, translated through the
/// component's own translations; <paramref name="Value"/> shown as given (empty: none), or <paramref name="Watts"/> when given: a power,
/// shown in kW and hp like an engine's.
/// </summary>
public sealed record ComponentDetail(string Label, string Value = "", float Watts = 0);

/// <summary>
/// How a component's icon is rendered from its mesh, as the game's item records say it (<c>icon zoom</c>, <c>icon offset H</c> and so on):
/// the camera stands 5 units off for each unit of <see cref="Zoom"/> and sees about 4 units of height for each, and the mesh's
/// origin is moved <see cref="OffsetH"/> across and <see cref="OffsetV"/> up from the picture's middle.
/// </summary>
public sealed record ComponentIcon
{
    public float Zoom { get; init; } = 2.7f;
    public float OffsetH { get; init; }
    public float OffsetV { get; init; }
    public float Pitch { get; init; }
    public float Yaw { get; init; } = 90;
    public float Roll { get; init; }
}
