using System.Numerics;
using Meitou.Simulation.Ragdolls;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The vehicles: Meitou's own, the original has none. A vehicle mod registers a <see cref="VehicleDefinition"/>
/// (<see cref="VehicleFrameworkMod.AddVehicle"/>); a <see cref="SpawnVehicle"/> puts one in the world. Each tick (serial, after the animation) their
/// bodies step in a physics scene of their own on the wheels' forces and their drivers' wishes, and their riders are kept at their seats. Orders to
/// riders are taken before the systems see them (<see cref="Take(World, IReadOnlyList{SimCommand})"/>). The engine's hooks: the vehicles are its carriers (seats, decks, carried
/// buildings and their spaces), its snapshot extra, its order taker, the source of their inventories, and the mod's save data.
/// </summary>
public sealed partial class VehicleSystem : ITickSystem, IStateHashed, IDisposable, ISnapshotSource, Player.IOrderTaker,
    Items.IContainerSource, Meitou.Modding.IModSaveData, IWorldReady, IPausedCommandHandler, Ai.IChooserOwner, Combat.ICombatHitObserver, Combat.ICombatHitFilter, Combat.ICombatEngageFilter, Bodies.ICharacterLoadedObserver
{
    readonly IReadOnlyDictionary<string, VehicleDefinition> _definitions;
    /// <summary>
    /// Every component an item may be, by its record's id: the registered ones and the definitions' stock ones.
    /// </summary>
    readonly Dictionary<string, ComponentDefinition> _components = [with(StringComparer.Ordinal)];
    public IReadOnlyDictionary<string, ComponentDefinition> Components => _components;
    /// <summary>
    /// What the ragdolls fall onto, also the vehicles' ground (null: the world's walkable ground).
    /// </summary>
    IRagdollEnvironment? _environment;
    internal IRagdollEnvironment Environment(World world) => _environment ??= new WalkabilityEnvironment(world.Walkability);
    readonly IGroundTypes _ground;
    readonly List<Vehicle> _vehicles = [];
    VehiclePhysics? _physics;

    /// <summary>
    /// The vehicles' physics scene, for the tests (none before the first vehicle).
    /// </summary>
    internal VehiclePhysics? Scene => _physics;

    VehiclePaths? _paths;
    /// <summary>
    /// The bed's height at a point (<see cref="VehiclePaths.TerrainAt"/>), for the hulls' drivers.
    /// </summary>
    Func<float, float, float>? _bed;
    /// <summary>
    /// Whether the path searches answer at once (the determinism tests).
    /// </summary>
    readonly bool _synchronousPaths;
    int _lastId;
    readonly VehicleCollisions _collisions;
    readonly VehicleCrashes _crashes;
    readonly WalkerLegs _legs;
    readonly VehicleBlasts _blasts;
    readonly VehicleSalvage _salvage;
    /// <summary>
    /// The rolls' purpose (an anchor's wait before it is let go, <see cref="VehicleAnchors"/>).
    /// </summary>
    readonly RngPurpose _rolls;
    readonly VehicleWeapons _weapons;
    readonly VehicleObstacles _obstacles = new();
    readonly VehicleSpots _spots;
    readonly LoadedFuel _loadedFuel;
    readonly StrayCargo _strays = new();
    /// <summary>
    /// The population data (the item factory a saved inventory is filled from; null in a bare test world).
    /// </summary>
    readonly Population.PopulationData? _data;
    internal Population.PopulationData? Data => _data;
    /// <summary>
    /// What makes items of the game's records (null: none, a world without game data).
    /// </summary>
    internal Items.ItemFactory? Factory { get; }
    /// <summary>
    /// The world the system runs in, once ready or ticked (a save names the riders by their lasting ids in it).
    /// </summary>
    World? _world;
    /// <summary>
    /// The cheats switched on (<see cref="SetVehicleCheat"/>; not saved).
    /// </summary>
    readonly HashSet<VehicleCheat> _cheats = [];

    /// <summary>
    /// The number of the last notice the player has read in this game (<see cref="ReadVehicleNotice"/>; 0: none). Saved.
    /// </summary>
    public int NoticeRead { get; private set; }

    /// <summary>
    /// Whether the vehicles go by their drivers' speed modes, not by limits of their own (<see cref="SetSpeedControl"/>). Saved and hashed while it
    /// is so: it decides how every order is driven, and a world loaded where no interface sets it must go on as the one it was saved from.
    /// </summary>
    public bool CharacterSpeeds { get; private set; }

    /// <summary>
    /// How many seconds of game time pass in one of the player's (<see cref="SetClockSpeed"/>): the simulation knows only the game's, and what the
    /// player does with a button takes the player's however fast the game runs. Hashed while it is not 1; not saved (the interface tells it again).
    /// </summary>
    public float ClockSpeed { get; private set; } = 1;

    /// <summary>
    /// The seconds a tick lasts for the player, no more than half of <see cref="PlayerMoves.ClickSeconds"/>: a held button gives one order a tick,
    /// and in deep slow motion a single tick lasted longer than that, so the button counted as let go between any two of them.
    /// </summary>
    internal float PlayerSeconds(World world) => MathF.Min(world.TickSeconds / ClockSpeed, PlayerMoves.ClickSeconds / 2);

    /// <summary>
    /// The system over the registered <paramref name="definitions"/>; <paramref name="environment"/> and <paramref name="ground"/> are the host's
    /// (null: the world's walkable ground, <see cref="PlainGround"/>); it tells <paramref name="listeners"/> (null: none) what happens.
    /// <paramref name="components"/> are the registered components (null: none), besides the definitions' stock ones;
    /// <paramref name="fuels"/> the fuel items, litres by item record (null: the game's own, <see cref="VehicleFrameworkMod.GameFuel"/>), and so
    /// <paramref name="waters"/> (litres) and <paramref name="carbons"/> (kilograms) for the other stores workers fill;
    /// <paramref name="items"/> makes the components' items where there is no game data (null: <paramref name="data"/>'s, else none).
    /// </summary>
    public VehicleSystem(IReadOnlyDictionary<string, VehicleDefinition> definitions, IRagdollEnvironment? environment, IGroundTypes? ground,
        bool synchronousPaths, Population.PopulationData? data, RngPurpose crashRolls, IReadOnlyList<IVehicleListener>? listeners = null,
        IReadOnlyDictionary<string, ComponentDefinition>? components = null, IReadOnlyDictionary<string, float>? fuels = null,
        Items.ItemFactory? items = null, IReadOnlyDictionary<string, float>? waters = null, IReadOnlyDictionary<string, float>? carbons = null)
    {
        Fuels = fuels ?? new Dictionary<string, float>(StringComparer.Ordinal) { [VehicleFrameworkMod.GameFuel] = VehicleFrameworkMod.GameFuelLitres };
        _waters = waters ?? new Dictionary<string, float>(StringComparer.Ordinal) { [VehicleFrameworkMod.GameWater] = VehicleFrameworkMod.GameWaterLitres };
        _carbons = carbons ?? new Dictionary<string, float>(StringComparer.Ordinal) { [VehicleFrameworkMod.GameCarbon] = VehicleFrameworkMod.GameCarbonKilograms };
        foreach (var stock in definitions.Values.SelectMany(d => d.Slots).Select(s => s.Stock).OfType<ComponentDefinition>()) _components.TryAdd(stock.Id, stock);
        foreach (var named in definitions.Values.SelectMany(d => d.Templates).SelectMany(t => t.Components.Values)) _components.TryAdd(named.Id, named);
        foreach (var component in components?.Values ?? []) _components[component.Id] = component;
        _data = data;
        Factory = data?.Items ?? items;
        Listeners = new VehicleListeners(this, listeners ?? []);
        _collisions = new VehicleCollisions(data);
        _crashes = new VehicleCrashes(data, crashRolls);
        _legs = new WalkerLegs(data, crashRolls);
        _blasts = new VehicleBlasts(data, crashRolls);
        _salvage = new VehicleSalvage(crashRolls);
        _rolls = crashRolls;
        Shells = new VehicleShells(KnownShells(definitions.Values, _components.Values));
        _weapons = new VehicleWeapons(crashRolls, Shells);
        _definitions = definitions;
        _environment = environment;
        _ground = ground ?? new PlainGround();
        _synchronousPaths = synchronousPaths;
        Orders = new VehicleOrders(this);
        Sieges = new VehicleSieges(this);
        Repairs = new VehicleRepairs(this);
        Refuels = new VehicleRefuels(this, Refill.Fuel);
        Refills = new VehicleRefuels(this, Refill.Boilers);
        Couplings = new VehicleCouplings(this);
        SeatJobs = new VehicleSeatJobs(this);
        Throws = new VehicleThrows(this, _crashes);
        _spots = new VehicleSpots(this);
        _loadedFuel = new LoadedFuel(this);
        Horns = new VehicleHorns(data);
    }

    public IReadOnlyDictionary<string, VehicleDefinition> Definitions => _definitions;

    public int Count => _vehicles.Count;

    internal IReadOnlyList<Vehicle> All => _vehicles;
    /// <summary>
    /// The ground's costs for the least reach (null before the first step).
    /// </summary>
    internal GroundMap? GroundMap => _paths?.Map;

    internal VehicleOrders Orders { get; }
    /// <summary>
    /// The shells in flight (<see cref="VehicleShells"/>).
    /// </summary>
    internal VehicleShells Shells { get; }

    /// <summary>
    /// The waves the hulls float on (<see cref="IHullWaves"/>: in the game the drawn water's, <see cref="DrawnWaves"/>; null: flat water).
    /// </summary>
    internal IHullWaves? Waves { get; set; }

    /// <summary>
    /// The real seconds the search for a ground vehicle's way may take (<see cref="RoutePlanner.Ask.Limit"/>), asked at each search.
    /// </summary>
    internal Func<float> SearchLimit { get; init; } = () => float.PositiveInfinity;

    /// <summary>
    /// The shells the registered weapons may launch, by id (<see cref="WeaponDefinition.Shells"/>): the first of an id is kept.
    /// </summary>
    static Dictionary<string, ShellDefinition> KnownShells(IEnumerable<VehicleDefinition> definitions, IEnumerable<ComponentDefinition> components)
    {
        var known = new Dictionary<string, ShellDefinition>(StringComparer.Ordinal);
        foreach (var shell in WeaponDefinition.Registered(definitions, components).SelectMany(w => w.Shells)) known.TryAdd(shell.Id, shell);

        return known;
    }

    /// <summary>
    /// A shell's burst at <paramref name="point"/> in the name of the character in slot <paramref name="shooter"/> (-1: nobody), the rolls set
    /// apart by <paramref name="key"/>: the characters it struck, with their shares (<see cref="VehicleBlasts.Burst"/>; a building between
    /// shelters, <see cref="ShellCover"/>). Serial phases.
    /// </summary>
    internal List<(int Slot, float Share)> Burst(World world, BlastDefinition blast, Vector3 point, int shooter, ulong key) =>
        _blasts.Burst(world, this, _physics, blast, point, shooter, key, ShellCover);
    internal VehicleListeners Listeners { get; }
    internal VehicleExits Exits { get; } = new();
    internal VehicleThrows Throws { get; }
    internal VehicleSieges Sieges { get; }
    internal VehicleRepairs Repairs { get; }
    internal VehicleRefuels Refuels { get; }
    internal VehicleRefuels Refills { get; }
    internal VehicleCouplings Couplings { get; }
    internal TownPower Towns { get; } = new();

    /// <summary>
    /// Drops what <paramref name="character"/> does to fill a vehicle's stores, fuel or water and carbon (an order or a repair replaces it).
    /// </summary>
    internal void StopFilling(World world, CharacterId character)
    {
        Refuels.Forget(world, character);
        Refills.Forget(world, character);
    }

    internal VehicleSeatJobs SeatJobs { get; }

    public void Register(Ai.ChooserRegistry chooser)
    {
        ArgumentNullException.ThrowIfNull(chooser);
        chooser.Jobs(VehicleSeatJobs.Type, SeatJobs);
        chooser.Jobs(VehicleRefuels.Type, Refuels);
        chooser.Jobs(Refill.Boilers.Type, Refills);
        chooser.JobWork(Meitou.Data.Gameplay.Ai.TaskType.JobBuilder, Repairs);
    }
    internal VehicleSpaces Spaces { get; } = new();
    internal VehicleHorns Horns { get; }
    internal VehicleColumns Columns { get; } = new();
    internal VehicleCombat Combat => _combat ??= new VehicleCombat(this);
    VehicleCombat? _combat;
    internal FlightWedges Wedges { get; } = new();
    /// <summary>
    /// What stands on the ground far ahead, for the pilot of <paramref name="v"/> (<see cref="FlightSurvey"/>; made once the environment is there).
    /// </summary>
    internal FlightSurvey? SurveyFor(Vehicle v) => _environment is not { } known ? null
        : v.Definition.TreeCollisions ? _survey ??= new FlightSurvey(known, trees: true)
        : _treeless ??= new FlightSurvey(known, trees: false);
    FlightSurvey? _survey, _treeless;
    /// <summary>
    /// The buildings as the shells see them (<see cref="BuildingCover"/>; made once the environment is there, none before).
    /// </summary>
    internal BuildingCover? ShellCover => _cover ??= _environment is { } known ? new BuildingCover(known) : null;
    BuildingCover? _cover;
    internal int LastConvoy;

    internal Vehicle? Find(VehicleId id)
    {
        foreach (var v in _vehicles)
            if (v.Id == id) return v;

        return null;
    }

    /// <summary>
    /// Puts a vehicle of <paramref name="definition"/> in the world facing <paramref name="yaw"/> (serial phases): a ground vehicle on the ground
    /// at <paramref name="at"/> (X, Z), its wheels resting at the middle of their travel; a water vehicle afloat at its draft on the nearest water
    /// deep enough for it within 200 m. <see cref="VehicleId.None"/> for an unknown definition or no water. Asked for while the vehicles are
    /// stepped or a listener is told something, it comes once that is done (<see cref="Changes"/>), under the id given now.
    /// </summary>
    public VehicleId Spawn(World world, string definition, Vector3 at, float yaw, IReadOnlyDictionary<string, string>? components = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!_definitions.TryGetValue(definition, out var registered)) return VehicleId.None;

        // A new vehicle has each slot's stock component (or those asked for), as a new item.
        var d = Fitted(registered, components);
        if (_spots.Origin(world, d, at) is not { } origin) return VehicleId.None;

        var id = new VehicleId(++_lastId);
        if (Busy) _changes.Enqueue(() => Put(world, id, d, origin, yaw));
        else
        {
            Put(world, id, d, origin, yaw);
            Changes();
        }

        return id;
    }

    /// <summary>
    /// The vehicles spawned and removed while the list of them was walked (a listener's doing), carried out in the order asked once it is
    /// not: always within the tick, so nothing of them is ever saved.
    /// </summary>
    readonly Queue<Action> _changes = new();
    bool _stepping;

    bool Busy => _stepping || Listeners.Telling;

    /// <summary>
    /// Carries out the spawns and removals put off, with those their own listeners ask for; nothing while still busy.
    /// </summary>
    void Changes()
    {
        while (!Busy && _changes.TryDequeue(out var change)) change();
    }

    void Put(World world, VehicleId id, VehicleDefinition d, Vector3 at, float yaw)
    {
        var (origin, rotation) = VehicleSpots.Put(world, d, at, yaw);
        _physics ??= new VehiclePhysics();
        var v = new Vehicle(id, d, _physics.AddBody(d, origin, rotation, id.Value)) { Position = origin, Rotation = rotation, Cheats = _cheats };
        VehicleFitting.Stock(this, v, world.Tick);
        _vehicles.Add(v);
        Listeners.Spawned(world, v.Id);
    }

    /// <summary>
    /// <paramref name="registered"/> fitted with <paramref name="components"/> (component id by slot id; null: its stock ones): what its slots
    /// keep of the registered components named.
    /// </summary>
    internal VehicleDefinition Fitted(VehicleDefinition registered, IReadOnlyDictionary<string, string>? components)
    {
        if (components is null) return registered.Stocked;

        var named = new Dictionary<string, ComponentDefinition>();
        foreach (var (slot, component) in components)
            if (_components.TryGetValue(component, out var found)) named[slot] = found;

        return registered.WithInstalled(named);
    }

    /// <summary>
    /// Takes vehicle <paramref name="id"/> out of the world for good, its components and its storage with what they hold (nothing is
    /// dropped) and the buildings on its deck; its riders get out beside it, those on its deck are let go (serial phases). Put off as a
    /// <see cref="Spawn"/> is while the vehicles are stepped or a listener is told something.
    /// </summary>
    public void Remove(World world, VehicleId id)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (Busy)
        {
            _changes.Enqueue(() => TakeOut(world, id));
            return;
        }

        TakeOut(world, id);
        Changes();
    }

    void TakeOut(World world, VehicleId id)
    {
        if (Find(id) is not { } v) return;

        Couplings.Leave(world, v);
        Listeners.Removed(world, id);
        VehicleWeapons.Forget(world, v);
        for (int s = 0; s < v.Riders.Length; s++)
            if (!v.Riders[s].IsNone) VehicleRiders.Leave(world, v, s, world.Characters.TryResolveNext(v.Riders[s], out int slot) ? slot : -1, LeaveReason.Removed);

        VehicleDecks.LeaveAll(world, v);
        VehicleCargo.Clear(world, v);
        Columns.Forget(v);
        Wedges.Forget(v);
        Orders.Forget(id);
        v.Claim?.End(ClaimEnd.Unable);
        Exits.Forget(id);
        Repairs.Forget(id);
        SeatJobs.Forget(id);
        _collisions.Forget(world.Tick, id);
        _legs.Forget(world, id);
        VehicleObstacles.Remove(world, id, v.Ramps.Length);
        v.Limbs?.Remove(_physics!);
        _physics!.RemoveBody(v.Body);
        foreach (var ramp in v.Ramps)
        {
            if (ramp.Plate is { } plate) _physics.RemoveBody(plate.Body);
            if (ramp.Gate is { } gate) _physics.RemoveBody(gate.Body);
        }
        _vehicles.Remove(v);
    }

    /// <summary>
    /// Sends vehicle <paramref name="id"/> to <paramref name="goal"/> (null: stops it there); its driver drives it (serial phases). Whoever has
    /// the vehicle otherwise may send it elsewhere in the next tick; nothing while a mod has it (<see cref="Claim"/>).
    /// </summary>
    public void DriveTo(VehicleId id, Vector3? goal)
    {
        if (Find(id) is not { Claim: null } v) return;

        if (goal is null) v.Route.Halt(v);
        else v.Route.Set(goal);
    }

    /// <summary>
    /// Gives a mod vehicle <paramref name="id"/> to drive (<see cref="VehicleClaim"/>; serial phases), standing until the mod says where; null
    /// when it can't have it: the vehicle is gone or can't go on (<see cref="Vehicle.Able"/>), another mod has it, or it is the player's: an order
    /// of theirs stands or is less than ten seconds old (<see cref="VehicleCombat.Told"/>), they fly it by hand, or one of their riders waits to
    /// get out. With <paramref name="ordered"/> the player told the mod to (by its row in the menu, say): it takes the vehicle from all of
    /// these, and the player is told why when it can't go on.
    /// </summary>
    public VehicleClaim? Claim(World world, VehicleId id, bool ordered = false)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (Find(id) is not { } v) return null;

        if (!v.Able)
        {
            if (ordered && (VehicleOrders.Refusal(v) ?? (v.Tied ? VehicleOrders.TiedText(v) : null)) is { } why) world.Post(why);
            return null;
        }

        if (!ordered && (VehicleCombat.Told(world, v) || v.Flight is { DirectLeft: > 0 } || Exits.Waiting(world, id))) return null;

        v.Claim?.End(ClaimEnd.Ordered);
        Orders.Moves.Withdraw(v);
        if (ordered) Exits.Forget(v.Driver);
        VehicleCombat.Claimed(v);
        // Out of what it was sent with, as by any new order.
        Columns.Forget(v);
        v.Convoy = 0;
        if (v.Flight is { } flight) flight.Together = null;
        v.Route.Halt(v);
        return v.Claim = new VehicleClaim(world, this, v);
    }

    public void Dispose()
    {
        _paths?.Dispose();
        _physics?.Dispose();
    }
}
