using Meitou.Modding;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework;

/// <summary>
/// Meitou's vehicle framework, a code mod: the vehicles a vehicle mod registers (<see cref="AddVehicle"/>), their simulation
/// (<see cref="VehicleSystem"/>, after the animation), their display and interface (<see cref="VehicleDisplay"/>) and the dev tools for all of
/// them (<see cref="VehicleTools"/>); in its data phase the game's Fuel gets its charges (<see cref="EditData"/>). A vehicle mod declares it as a
/// dependency and gets it with <c>context.Dependency&lt;VehicleFrameworkMod&gt;(VehicleFrameworkMod.Id)</c>.
/// </summary>
public sealed class VehicleFrameworkMod : IMod, IModDataPhase
{
    public const string Id = "VehicleFramework";

    /// <summary>
    /// The registered definitions by id (every world's vehicle system reads them).
    /// </summary>
    readonly Dictionary<string, VehicleDefinition> _definitions = [with(StringComparer.Ordinal)];

    public IReadOnlyDictionary<string, VehicleDefinition> Definitions => _definitions;

    /// <summary>
    /// The registered components by id (their items' records).
    /// </summary>
    readonly Dictionary<string, ComponentDefinition> _components = [with(StringComparer.Ordinal)];

    public IReadOnlyDictionary<string, ComponentDefinition> Components => _components;

    /// <summary>
    /// The game's own fuel item (its ITEM record "Fuel"), the litres it holds and its charges, 4 l each (<see cref="EditData"/>): registered
    /// as fuel from the start. 40 l a unit: the game's fuel generators burn a unit in some 220 game minutes at full load, which makes its small
    /// generator (40 of its power) burn what a real 40 kW generator set does, about 11 l an hour.
    /// </summary>
    public const string GameFuel = "1514-gamedata.base";
    public const float GameFuelLitres = 40, GameFuelCharges = 10;

    /// <summary>
    /// The record field of an item's charges.
    /// </summary>
    const string ChargesField = "charges";

    /// <summary>
    /// The merged game data (null before <see cref="Initialize"/>), which a fuel item's record is checked against.
    /// </summary>
    Meitou.Data.GameDatabase? _data;

    /// <summary>
    /// The game's Fuel given <see cref="GameFuelCharges"/> charges, so that a unit keeps its litres left as a first aid kit keeps its charges
    /// (<see cref="FuelItems"/>): stacking pools them, the item's bar and tooltip show them. Nothing else of the record changes, and the
    /// game's own systems take it by the unit as before. Setting the same value again (another mod doing the same) changes nothing.
    /// </summary>
    public void EditData(ModDataContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Data.Find(GameFuel) is not { } fuel) return;
        if (fuel.GetFloat(ChargesField, 1) != GameFuelCharges) context.Edit(GameFuel).Floats[ChargesField] = GameFuelCharges;
    }

    /// <summary>
    /// The items that are fuel, litres by item record id: what refuelling pours into a vehicle's tanks.
    /// </summary>
    readonly Dictionary<string, float> _fuels = new(StringComparer.Ordinal) { [GameFuel] = GameFuelLitres };

    public IReadOnlyDictionary<string, float> Fuels => _fuels;

    /// <summary>
    /// An item that is fuel: one of the ITEM record <paramref name="record"/> holds <paramref name="litres"/>, poured into a vehicle's
    /// tanks by refuelling (the game's own, <see cref="GameFuel"/>, is one already); its litres left are <paramref name="litres"/> times its
    /// charges over its record's (<see cref="FuelItems"/>). Called from a mod's <see cref="IMod.Initialize"/>. A blank record, litres that
    /// are not positive, a record the game's data lacks or that has no more than one charge (the engine pools no charges of such an item:
    /// its stacks would lose fuel), or a record registered already throws (refusing that mod).
    /// </summary>
    public void AddFuel(string record, float litres)
    {
        if (string.IsNullOrWhiteSpace(record)) throw new ArgumentException("A fuel item needs its record's id.", nameof(record));
        if (!(litres > 0) || !float.IsFinite(litres)) throw new ArgumentException($"Fuel item '{record}': its litres must be positive.", nameof(litres));
        if (_data is not null && (_data.Find(record) is not { } found || Meitou.Simulation.Items.ItemInfo.FunctionOf(found).Charges <= 1))
            throw new ArgumentException($"Fuel item '{record}': its record must be in the game's data and have more than one charge.", nameof(record));
        if (!_fuels.TryAdd(record, litres)) throw new InvalidOperationException($"The fuel item '{record}' is registered already.");
    }

    /// <summary>
    /// The charges of a full unit of the item record <paramref name="record"/> (1 where the data lacks it).
    /// </summary>
    internal float ChargesOf(string record) =>
        _data?.Find(record) is { } found ? Meitou.Simulation.Items.ItemInfo.FunctionOf(found).Charges : 1;

    /// <summary>
    /// The name of the item record <paramref name="record"/> as the game shows it (the id where the data lacks it). Display only.
    /// </summary>
    internal string ItemName(string record) => _data?.Find(record) is { } found ? found.ShownName() : record;

    readonly List<IVehicleListener> _listeners = [];

    /// <summary>
    /// The mods' listeners in the order they were added (every world's vehicle system tells them).
    /// </summary>
    internal IReadOnlyList<IVehicleListener> Listeners => _listeners;

    /// <summary>
    /// Has <paramref name="listener"/> told what happens to the vehicles, in every world. Called from a mod's <see cref="IMod.Initialize"/>.
    /// </summary>
    public void AddListener(IVehicleListener listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _listeners.Add(listener);
    }

    readonly List<Func<BlastEffect, bool>> _blastEffects = [];

    /// <summary>
    /// The mods' blast effect hooks in the order they were added (host thread, display only).
    /// </summary>
    internal IReadOnlyList<Func<BlastEffect, bool>> BlastEffects => _blastEffects;

    /// <summary>
    /// Registers a display-only hook called for each vehicle blast (primary and secondary) and shell burst. Return <c>true</c> to replace
    /// the framework's built-in fire, smoke and spark particles for that blast, or <c>false</c> to layer alongside them; sound and debris
    /// still play either way. A hook that throws is logged and called no more. Called from a mod's <see cref="IMod.Initialize"/>.
    /// </summary>
    public void AddBlastEffect(Func<BlastEffect, bool> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _blastEffects.Add(handler);
    }

    /// <summary>
    /// The display and interface (null before <see cref="Initialize"/>).
    /// </summary>
    VehicleDisplay? _display;
    /// <summary>
    /// The shown world's vehicle system: the last one built.
    /// </summary>
    volatile VehicleSystem? _system;

    /// <summary>
    /// The drawn water under the hulls, sampled by the display and read by the simulation (<see cref="DrawnWaves"/>).
    /// </summary>
    readonly DrawnWaves _waves = new();

    /// <summary>
    /// What the player chose on the settings' Mods page.
    /// </summary>
    readonly PlayerSettings _settings = new();

    /// <summary>
    /// The vehicle the player selected with a left click (its panel shown), null for none (host thread: a console command, a frame).
    /// </summary>
    public VehicleId? SelectedVehicle => _display?.Selected;

    /// <summary>
    /// The vehicle system, its display and its interface, and the framework's translations.
    /// </summary>
    public void Initialize(ModContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Texts.Mod = context;
        _data = context.Data;
        context.AddTranslations(Id);
        // First of all: it gives the object what the player chose.
        var settings = context.AddSettings(_settings);
        context.AddJobType(VehicleSeatJobs.Type, VehicleSeatJobs.Name, job => JobLabels.Seat(job, _display?.Shown));
        context.AddJobType(VehicleRepairs.Row, VehicleRepairs.RowName);
        context.AddJobType(VehicleRefuels.Type, VehicleRefuels.Name);
        context.AddSystem("vehicles", build => Build(build, context.RngPurpose)!, SystemAnchor.AfterPart(StandardParts.Animation));
        context.AddSystem("vehicle-walkers", build => build.Find<Movement.MovementSystem>() is null ? null! : new VehicleWalkers(),
            SystemAnchor.Before(StandardParts.Animation));
        if (CombatTrace.On) context.AddSystem("vehicle-combat-trace", _ => new CombatTrace(), SystemAnchor.End);
        FoliageCollision.Install(context, _settings.TreeCollisions);
        FoliagePosts.Install(context);
        StoreReachPatch.Install(context);
        _display = new VehicleDisplay(context, _settings, _blastEffects, _waves, () => _system?.Walls);
        _display.Register(settings);
        var tools = new VehicleTools(this, _display);
        tools.Register(context, settings);
        VehicleIntro.Register(context, () => tools.Window.Keys);
        context.AddUi(new ComponentTexts(this));
        if (CasualtyWatch.On)
        {
            context.AddSystem("vehicle-casualties", _ => new CasualtyWatch(), SystemAnchor.End);
            context.AddUi(new CasualtyCounter());
        }
    }

    /// <summary>
    /// A kind of vehicle: a <see cref="SpawnVehicle"/> naming its id puts one in the world. Called from a vehicle mod's
    /// <see cref="IMod.Initialize"/>. A definition that cannot be built, or whose id is registered already, throws (refusing that mod).
    /// </summary>
    public void AddVehicle(VehicleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Problem() is { } problem) throw new ArgumentException($"Vehicle '{definition.Id}': {problem}", nameof(definition));
        if (!_definitions.TryAdd(definition.Id, definition))
            throw new InvalidOperationException($"The vehicle '{definition.Id}' is registered already.");
    }

    /// <summary>
    /// A component vehicles' slots take: an item of its record's id installed in a slot of its kind and size is this component,
    /// in any mod's vehicle. Called from a mod's <see cref="IMod.Initialize"/>; the mod makes the item's record in its data phase
    /// (<see cref="VehicleComponents.AddRecords"/>). A slot's stock component need not be added. One that cannot be built, or whose
    /// id is registered already, throws (refusing that mod).
    /// </summary>
    public void AddComponent(ComponentDefinition component)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (component.Problem() is { } problem) throw new ArgumentException($"Component '{component.Id}': {problem}", nameof(component));
        if (!_components.TryAdd(component.Id, component))
            throw new InvalidOperationException($"The component '{component.Id}' is registered already.");
    }

    /// <summary>
    /// A world's vehicle system, over the definitions registered by then; none in a world without movement (its riders' seats need it).
    /// </summary>
    VehicleSystem? Build(SystemBuildContext build, RngPurpose crashRolls)
    {
        if (build.Find<Movement.MovementSystem>() is null) return null;

        var o = build.Options;
        var system = new VehicleSystem(_definitions, o.RagdollEnvironment, AshGround.Over(o.GroundTypes), o.SynchronousPaths, build.Data, crashRolls, _listeners, _components, _fuels)
        {
            Waves = _waves,
            SearchLimit = () => _settings.SearchLimit,
        };
        _system = system;
        return system;
    }
}

/// <summary>
/// The framework's texts: through its own catalogs (locale/, <see cref="ModContext.AddTranslations(string, string?)"/>), placeholders <c>{1}</c>.
/// </summary>
static class Texts
{
    /// <summary>
    /// The framework's context (null before it initialises: the English text).
    /// </summary>
    internal static ModContext? Mod { get; set; }

    /// <summary>
    /// A speed (units per second) as the game's interface shows it, in the player's unit (<see cref="ModFrame.SpeedText"/> of the last frame;
    /// before the first, km/h).
    /// </summary>
    internal static Func<float, string> Speed { get; set; } = speed => (int)(speed * 0.36f) + " km/h";

    /// <summary>
    /// <paramref name="english"/> in the player's language: the framework's catalog's, else the game's own (a label the game has, as Repair).
    /// </summary>
    internal static string Tr(string english) => Mod?.Tr(english) is { } t && t != english ? t : Loc.Tr(english);

    /// <summary>
    /// <paramref name="english"/> in the player's language with its placeholders filled.
    /// </summary>
    internal static string Tr(string english, params object?[] args) => Mod?.Tr(english, args) ?? Loc.Format(english, args);
}
