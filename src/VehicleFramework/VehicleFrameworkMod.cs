using Meitou.Modding;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework;

/// <summary>
/// Meitou's vehicle framework, a code mod: the vehicles a vehicle mod registers (<see cref="AddVehicle"/>), their simulation
/// (<see cref="VehicleSystem"/>, after the animation), their display and interface (<see cref="VehicleDisplay"/>) and the dev tools for all of
/// them (<see cref="VehicleTools"/>). A vehicle mod declares it as a
/// dependency and gets it with <c>context.Dependency&lt;VehicleFrameworkMod&gt;(VehicleFrameworkMod.Id)</c>.
/// </summary>
public sealed class VehicleFrameworkMod : IMod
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

    /// <summary>
    /// The display and interface (null before <see cref="Initialize"/>).
    /// </summary>
    VehicleDisplay? _display;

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
        context.AddTranslations(Id);
        context.AddJobType(VehicleSeatJobs.Type, VehicleSeatJobs.Name, job => JobLabels.Seat(job, _display?.Shown));
        context.AddJobType(VehicleRepairs.Row, VehicleRepairs.RowName);
        context.AddSystem("vehicles", build => Build(build, context.RngPurpose)!, SystemAnchor.AfterPart(StandardParts.Animation));
        context.AddSystem("vehicle-walkers", build => build.Find<Movement.MovementSystem>() is null ? null! : new VehicleWalkers(),
            SystemAnchor.Before(StandardParts.Animation));
        FoliagePosts.Install(context);
        _display = new VehicleDisplay(context);
        _display.Register();
        new VehicleTools(this, _display).Register(context);
        context.AddUi(new ComponentTexts(this));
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
        return new VehicleSystem(_definitions, o.RagdollEnvironment, AshGround.Over(o.GroundTypes), o.SynchronousPaths, build.Data, crashRolls, _listeners, _components);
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
    /// <paramref name="english"/> in the player's language: the framework's catalog's, else the game's own (a label the game has, as Repair).
    /// </summary>
    internal static string Tr(string english) => Mod?.Tr(english) is { } t && t != english ? t : Loc.Tr(english);

    /// <summary>
    /// <paramref name="english"/> in the player's language with its placeholders filled.
    /// </summary>
    internal static string Tr(string english, params object?[] args) => Mod?.Tr(english, args) ?? Loc.Format(english, args);
}
