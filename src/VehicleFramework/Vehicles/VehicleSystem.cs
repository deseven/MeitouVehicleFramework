using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation.Ragdolls;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The vehicles: Meitou's own, the original has none. A vehicle mod registers a <see cref="VehicleDefinition"/>
/// (<see cref="VehicleFrameworkMod.AddVehicle"/>); a <see cref="SpawnVehicle"/> puts one in the world. Each tick (serial, after the animation) their
/// bodies step in a physics scene of their own on the wheels' forces and their drivers' wishes, and their riders are kept at their seats. Orders to
/// riders are taken before the systems see them (<see cref="Take"/>). The engine's hooks: the vehicles are its carriers (seats, decks, carried
/// buildings and their spaces), its snapshot extra, its order taker, the source of their inventories, and the mod's save data.
/// </summary>
public sealed class VehicleSystem : ITickSystem, IStateHashed, IDisposable, ISnapshotSource, Player.IOrderTaker,
    Items.IContainerSource, Meitou.Modding.IModSaveData, IWorldReady, IPausedCommandHandler, Ai.IChooserOwner, Combat.ICombatHitObserver, Combat.ICombatHitFilter, Combat.ICombatEngageFilter, Bodies.ICharacterLoadedObserver
{
    #region Vehicles

    /// <summary>
    /// Ticks a vehicle stands still with nobody taking it anywhere before it parks (its body held until it is driven again).
    /// </summary>
    internal const int ParkTicks = 60;
    /// <summary>
    /// Ground tile units the vehicles may build in one tick (as the ragdolls' budget).
    /// </summary>
    const int TileBudget = 8;
    const float TileMargin = 16;
    /// <summary>
    /// How much farther round the footprint tiles are built ahead of need (units, and seconds of the vehicle's speed): a new tile's buildings are
    /// read on a worker, and the body is held while a tile it needs waits for them, so a big body crossing into fresh tiles stopped dead every few
    /// seconds.
    /// </summary>
    const float TileLead = 2 * Physics.StaticTiles.TileSize, TileLeadSeconds = 1.5f;
    /// <summary>
    /// The spots along its way ahead the ground is made ready round, and how long a vehicle held in mid drive keeps its motion (ticks).
    /// </summary>
    const int TileLeadSteps = 3, KeepTicks = 90;
    /// <summary>
    /// Physics steps per tick (each of the solver's two substeps).
    /// </summary>
    const int Steps = 2;
    /// <summary>
    /// How near the terrain a beaching hull's bottom counts as touching it (units).
    /// </summary>
    const float GroundTouch = 1;
    /// <summary>
    /// How fast a broken vehicle's speed dies away (per second; engine choice: to a tenth in about 0.8 s).
    /// </summary>
    const float BrokenStop = 3;
    const int ForgetEveryTicks = 60;
    /// <summary>
    /// The squared speed (units squared per second squared) over which a destroyed hull still counts as moving.
    /// </summary>
    const float SinkingSpeedSquared = 4;
    /// <summary>
    /// The speed (units per second) over which a vehicle is not still, and over which a hold change is traced.
    /// </summary>
    const float MovingSpeed = 1, TraceHoldSpeed = 5;
    /// <summary>
    /// The squared horizontal length under which a direction away from the body is none.
    /// </summary>
    const float NoDirectionSquared = 1e-4f;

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
        SeatJobs = new VehicleSeatJobs(this);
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
    internal VehicleSieges Sieges { get; }
    internal VehicleRepairs Repairs { get; }
    internal VehicleRefuels Refuels { get; }
    internal VehicleRefuels Refills { get; }
    internal TownPower Towns { get; } = new();

    /// <summary>
    /// Drops what <paramref name="character"/> does to fill a vehicle's stores, fuel or water and carbon (an order or a repair replaces it).
    /// </summary>
    internal void StopFilling(World world, CharacterId character)
    {
        Refuels.Forget(world, character);
        Refills.Forget(world, character);
    }

    /// <summary>
    /// The items that are fuel, litres by item record (<see cref="FuelItems"/>).
    /// </summary>
    internal IReadOnlyDictionary<string, float> Fuels { get; }
    readonly IReadOnlyDictionary<string, float> _waters, _carbons;

    /// <summary>
    /// The items a store of <paramref name="supply"/> is filled from: what one holds (litres of fuel or water, kilograms of carbon) by item record.
    /// </summary>
    internal IReadOnlyDictionary<string, float> Supplies(Supply supply) =>
        supply switch { Supply.Water => _waters, Supply.Carbon => _carbons, _ => Fuels };
    /// <summary>
    /// The items that are ammunition (<see cref="VehicleAmmo.Kinds"/>), found once they are first asked for.
    /// </summary>
    HashSet<string>? _ammo;

    /// <summary>
    /// Whether <paramref name="record"/>'s items are ammunition: what a registered weapon uses, or what one of the game's crossbows loads. Only
    /// they go into an ammo store.
    /// </summary>
    public bool IsAmmo(string record) =>
        (_ammo ??= VehicleAmmo.Kinds(_definitions.Values, _components.Values, _data?.Combat.Crossbows ?? [])).Contains(record);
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
    /// What stands on the ground far ahead, for the pilots (<see cref="FlightSurvey"/>; made once the environment is there).
    /// </summary>
    internal FlightSurvey? Survey => _survey ??= _environment is { } known ? new FlightSurvey(known) : null;
    FlightSurvey? _survey;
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
    /// How far round the asked point a water vehicle looks for water deep enough to float in (units).
    /// </summary>
    const float WaterSearch = 2000;

    /// <summary>
    /// Recovers a vehicle that may be (<see cref="Recoverable"/>): set upright, facing its heading, on the nearest level spot round it
    /// (a hull on the nearest water deep enough), still and with its goal dropped; a tilted one's riders stay seated. Nothing happens when
    /// it may not be or no spot is near. With <see cref="RecoverVehicle.At"/> any vehicle is put on the nearest spot round that point
    /// instead, and whoever stands on it is left where they stand.
    /// </summary>
    void Recover(World world, Vehicle v, Vector3? at)
    {
        var d = v.Definition;
        if (at is null && !Recoverable(world, v)) return;
        // A hull that touches the ground or lies capsized goes onto the nearest water deep enough for it, upright.
        if (at is null && d.Medium == VehicleMedium.Water) at = v.Position;

        float yaw = VehicleRecovery.Heading(v.Rotation);
        var round = at ?? v.Position;
        if (VehicleRecovery.Spot(world.Walkability, d, round, yaw) is not { } spot || Placed(world, d, spot) is not { } origin)
        {
            Console.Error.WriteLine($"vehicles  vehicle {v.Id.Value} not recovered near {round}: no level ground or water in reach");
            return;
        }

        if (at is not null) VehicleDecks.LeaveAll(world, v);
        Place(v, new PlaceVehicle(v.Id, origin, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)) { Tick = world.Tick });
        v.Route.Set(null);
    }

    /// <summary>
    /// How long a fallen walker lies still before it gets up (seconds), and before it looks for a way to roll again after it found none, and the speed
    /// under which it lies still (units per second).
    /// </summary>
    const float RiseWait = 1.5f, LainSpeed = 3;
    /// <summary>
    /// The turn under which a fallen walker slides rather than tumbles (radians per second): only then the ground holds it with all its friction
    /// (<see cref="VehicleTag.Tumbles"/>). Held so from the start, it caught on the ground and tumbled on, and a fall broke it sooner.
    /// </summary>
    const float SlideSpin = 0.5f;

    /// <summary>
    /// A fallen walker's getting up: whether it could from where it lies (working, on ground it gets up on, with room to roll onto its belly), and
    /// with its driver aboard and lain still a while, the start of it (<see cref="WalkerDynamics.Rise"/>). One that loses its
    /// driver or breaks while at it gives up and lies.
    /// </summary>
    void GetUp(World world, Vehicle v)
    {
        if (v.Walk is not { Fallen: true } walk || v.Definition.Walker is not { } walker) return;

        bool works = walker.RiseSeconds > 0 && !v.Destroyed && !v.Broken && v.Carrier is null;
        if (walk.Rise > 0)
        {
            walk.Rises = works;
            v.StillTicks = 0;
            if (!works || v.Driver.IsNone) walk.Rise = 0;
            return;
        }

        float yaw = VehicleRecovery.Heading(v.Rotation), before = walk.Lain;
        bool Level(Vector3 at) => VehicleRecovery.Level(world.Walkability, v.Definition, at, yaw, GroundAt(at.X, at.Z, 0));
        walk.Lain = v.Velocity.LengthSquared() < LainSpeed * LainSpeed ? before + world.TickSeconds : 0;
        // Until it has lain still a while it is taken to: its riders stay in as it slides and tumbles. Whether it has room is only looked for now and then.
        bool looks = (int)(walk.Lain / RiseWait) > (int)(before / RiseWait);
        walk.Rises = works && (walk.Lain < RiseWait || Level(v.Position) && (looks || walk.Rises));
        if (!looks || !walk.Rises) return;

        walk.Rises = WalkerDynamics.Rise(v, _physics!, new VehicleDynamics.Surfaces(_ground, world.Walkability), Level, starts: !v.Driver.IsNone);
        if (walk.Rise > 0) Hold(v, false);
    }

    /// <summary>
    /// Stands a balanced vehicle that lies fallen up where it lies, facing its heading, still (taking a seat does it).
    /// </summary>
    internal void Raise(World world, Vehicle v)
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, VehicleRecovery.Heading(v.Rotation));
        Place(v, new PlaceVehicle(v.Id, Placed(world, v.Definition, v.Position) ?? v.Position, turn) { Tick = world.Tick });
    }

    /// <summary>
    /// The turn a tilt test starts from: its heading's (level) when it gives one, else the vehicle's own.
    /// </summary>
    static Quaternion TiltTurn(TiltVehicle tilt, Vehicle v) => tilt.Yaw is { } yaw ? Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw) : v.Rotation;

    /// <summary>
    /// Changes the velocity of <paramref name="v"/>'s body by <paramref name="velocity"/> (a held body let go first; serial phases).
    /// </summary>
    void Shove(Vehicle v, Vector3 velocity, Vector3? at = null)
    {
        if (!float.IsFinite(velocity.LengthSquared()) || at is { } hit && !float.IsFinite(hit.LengthSquared())) return;

        Hold(v, false);
        var body = _physics!.Simulation.Bodies[v.Body];
        if (at is { } point && !body.Kinematic) HullInertia.Strike(v, body, velocity * v.Mass, point - body.Pose.Position);
        else body.Velocity.Linear += velocity;
        body.Awake = true;
        v.StillTicks = 0;
    }

    /// <summary>
    /// Sets vehicle <paramref name="v"/>'s body where <paramref name="place"/> puts it, moving as it says (a held body let go first, so it moves;
    /// its anchors back in their places at once; serial phases).
    /// </summary>
    void Place(Vehicle v, PlaceVehicle place)
    {
        if (!float.IsFinite(place.Position.LengthSquared() + place.Velocity.LengthSquared()) || !(place.Rotation.LengthSquared() is > 0 and < float.PositiveInfinity)) return;

        var rotation = Quaternion.Normalize(place.Rotation);
        VehicleAnchors.Stow(v);
        VehicleLoads.LetGo(_physics!, v);
        Hold(v, false);
        var body = _physics!.Simulation.Bodies[v.Body];
        body.Pose = new BepuPhysics.RigidPose(place.Position + Vector3.Transform(v.Definition.CentreOfMass, rotation), rotation);
        body.Velocity = new BepuPhysics.BodyVelocity(place.Velocity, Vector3.Zero);
        body.Awake = true;
        var flat = new Vector2(place.Velocity.X, place.Velocity.Z);
        (v.Position, v.Rotation, v.Speed, v.GroundSpeed, v.StillTicks, v.Velocity) = (place.Position, rotation, 0, flat.Length(), 0, place.Velocity);
        // Put upright, a balanced one that lay fallen stands again (one put down on its side falls as any, with its riders).
        if (!VehicleBalance.Fallen(v.Definition, rotation)) v.Down = false;
        // A walker stands on its feet where it is put (one put down past its fall tilt lies).
        if (v.Definition.Walker is not null) v.Walk = WalkerDynamics.Standing(v.Definition, place.Position, rotation);
        v.Crash.Clear();   // put there: no jolt
        v.RoomChecked = null;
    }

    /// <summary>
    /// Puts a vehicle that turns out to stand inside a rock or a tree (<see cref="VehicleRoom"/>) on the nearest free spot, upright, with whoever
    /// and whatever is on it: once the scene round it is there after it was loaded or put there, and again when the collision changed round one
    /// that stands. One that carries other vehicles stays.
    /// </summary>
    void Unstick(World world, Vehicle v)
    {
        var environment = _environment!;
        if (v.RoomChecked == environment.Generation || v.RoomChecked is not null && v.GroundSpeed > MovingSpeed) return;
        if (v.Destroyed || v.Airborne || v.Carrier is not null || v.Tilt is not null || v.Under != 0) return;
        if (!_physics!.Tiles.Covered(v.Position, v.Definition.Radius + TileMargin)) return;

        v.RoomChecked = environment.Generation;
        if (!VehicleRoom.Stuck(environment, v.Definition, v.Position, v.Rotation) || _vehicles.Any(o => o.Under == v.Id.Value || o.Carrier?.Vehicle == v.Id)) return;

        float yaw = VehicleRecovery.Heading(v.Rotation);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        Vector3 from = v.Position;
        if (FreeSpot(world, v, yaw, turn) is not { } origin)
        {
            Console.Error.WriteLine($"vehicles  vehicle {v.Id.Value} is stuck in a rock or a tree at {from}, with no free spot near");
            return;
        }

        Place(v, new PlaceVehicle(v.Id, origin, turn) { Tick = world.Tick });
        v.RoomChecked = environment.Generation;
        Console.Error.WriteLine($"vehicles  vehicle {v.Id.Value} was stuck in a rock or a tree at {from}: put at {origin}");
    }

    /// <summary>
    /// Where <paramref name="v"/>'s origin goes on the nearest spot round it that it can stand or float on, clear of every collision and of the
    /// other vehicles; null for none near.
    /// </summary>
    Vector3? FreeSpot(World world, Vehicle v, float yaw, Quaternion turn)
    {
        var d = v.Definition;
        foreach (var p in VehicleRecovery.Round(v.Position))
        {
            bool water = d.Medium == VehicleMedium.Water;
            if (!water && !VehicleRecovery.Level(world.Walkability, d, p, yaw) || !Apart(d, p, v) || Placed(world, d, p) is not { } origin) continue;

            float ground = water ? origin.Y - d.Size.Y / 2 : world.Walkability.GroundHeight(p.X, p.Z, p.Y);
            if (VehicleRoom.Free(_environment!, d, origin, turn, ground)) return origin;
        }

        return null;
    }

    /// <summary>
    /// Whether a vehicle of <paramref name="d"/> at <paramref name="p"/> is clear of every other but <paramref name="self"/>, by both bodies' radii.
    /// </summary>
    bool Apart(VehicleDefinition d, Vector3 p, Vehicle? self = null)
    {
        foreach (var other in _vehicles)
        {
            float apart = d.Radius + other.Definition.Radius;
            if (other != self && Vector2.DistanceSquared(new(p.X, p.Z), new(other.Position.X, other.Position.Z)) < apart * apart) return false;
        }

        return true;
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
        if (Placed(world, d, at) is not { } origin) return VehicleId.None;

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

    void Put(World world, VehicleId id, VehicleDefinition d, Vector3 origin, float yaw)
    {
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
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
    /// The deepest water a ground vehicle is put in (units).
    /// </summary>
    const float SpawnDepth = 10;
    /// <summary>
    /// How far over the water level the walkable height still counts as the water's surface (units).
    /// </summary>
    const float WaterSurfaceSlack = 1;

    /// <summary>
    /// Where a new vehicle's origin goes for <paramref name="at"/>, or null when a water vehicle finds no water (none deep enough for its hull
    /// with its footprint's radius of open water round it and no building over it) or a ground vehicle's ground is the terrain more than
    /// <see cref="SpawnDepth"/> under the water.
    /// </summary>
    Vector3? Placed(World world, VehicleDefinition d, Vector3 at)
    {
        if (d.Medium == VehicleMedium.Water)
        {
            float below = d.Size.Y / 2 - (d.Hull ?? new WaterHull()).Draft;
            _environment ??= new WalkabilityEnvironment(world.Walkability);
            var water = WaterPaths.NearestWater(world.Walkability, _environment, at, VehiclePaths.HoldOf(d, d.Radius), WaterSearch);
            return water is { } w ? w + new Vector3(0, below, 0) : null;
        }

        float ground = world.Walkability.GroundHeight(at.X, at.Z, at.Y);
        // The navmesh's swimmers stand on the water's surface: the vehicle goes on the bed under it, unless something stands over the water.
        float terrain = world.Walkability.TerrainHeight(at.X, at.Z);
        if (ground <= WorldWater.Height + WaterSurfaceSlack && terrain < ground)
        {
            if (WorldWater.Height - terrain > SpawnDepth) return null;

            ground = terrain;
        }

        // One without wheels (a required component missing) lies on its body; a walker stands on its feet.
        return at with { Y = ground + (d.Walker is not null || d.Wheels.Count == 0 ? VehicleFitting.Stance(d) : d.Wheels[0].Radius + d.Wheels[0].Travel * 0.5f - d.Wheels[0].Mount.Y) };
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
            _changes.Enqueue(() => Take(world, id));
            return;
        }

        Take(world, id);
        Changes();
    }

    void Take(World world, VehicleId id)
    {
        if (Find(id) is not { } v) return;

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
    /// Seats <paramref name="character"/> in seat <paramref name="seat"/> of vehicle <paramref name="id"/> at once (-1: the first free one in the
    /// seats' order); false when the vehicle or seat is gone or taken, or the character cannot sit (serial phases).
    /// </summary>
    public bool Seat(World world, VehicleId id, CharacterId character, int seat = -1)
    {
        bool seated = Seat(world, id, character, seat, tell: true);
        Changes();
        return seated;
    }

    /// <summary>
    /// <see cref="Seat(World, VehicleId, CharacterId, int)"/>, the listeners told only when <paramref name="tell"/> (not for a save's riders,
    /// who are put back as they sat: one who is down too).
    /// </summary>
    bool Seat(World world, VehicleId id, CharacterId character, int seat, bool tell)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (Find(id) is not { } v || !VehicleRiders.Usable(v)) return false;
        if (!world.Characters.TryResolveNext(character, out int slot)) return false;
        if (!(tell ? VehicleRiders.CanSit(world, slot) : VehicleRiders.CanBePut(world, slot) && world.Characters.Cold(slot)!.CarriedBy.IsNone)) return false;

        var cold = world.Characters.Cold(slot)!;
        if (seat < 0) seat = Enumerable.Range(0, v.Riders.Length).FirstOrDefault(s => v.Riders[s].IsNone && VehicleRiders.Takes(v, s, cold), -1);
        if (seat < 0 || seat >= v.Riders.Length || !v.Riders[seat].IsNone || !VehicleRiders.Takes(v, seat, cold)) return false;

        VehicleRiders.Seat(world, v, seat, slot, tell);
        return true;
    }

    /// <summary>
    /// Puts <paramref name="character"/> out of its seat, beside its vehicle (serial phases); false when it sits in none.
    /// </summary>
    public bool Unseat(World world, CharacterId character)
    {
        bool unseated = Unseat(world, character, LeaveReason.Other);
        Changes();
        return unseated;
    }

    /// <summary>
    /// <see cref="Unseat(World, CharacterId)"/> for <paramref name="why"/>.
    /// </summary>
    internal bool Unseat(World world, CharacterId character, LeaveReason why)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!world.Characters.TryResolveNext(character, out int slot) || world.Characters.Cold(slot)?.Riding is not { } riding) return false;
        if (Find(riding.Vehicle) is not { } v) return false;

        VehicleRiders.Leave(world, v, riding.Seat, slot, why);
        return true;
    }

    /// <summary>
    /// The tilt of vehicle <paramref name="id"/> without its yaw (its turn = this after the yaw about up its riders face), what its riders lean by; null when it is gone.
    /// </summary>
    public Quaternion? LeanOf(VehicleId id) =>
        Find(id) is { } v ? v.Rotation * Quaternion.Conjugate(Quaternion.CreateFromAxisAngle(Vector3.UnitY, v.Yaw)) : null;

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

    /// <summary>
    /// The first thing a ray from <paramref name="from"/> along <paramref name="way"/> meets within <paramref name="length"/> (units) in the scene the
    /// vehicles collide with: the ground (from above), buildings with all that stands on them (a wall's battlements), rocks, trunks and other
    /// vehicles' bodies, but not <paramref name="except"/>'s, nor characters. Null for nothing, also where the scene isn't built
    /// (<see cref="SceneReady"/>). Serial phases.
    /// </summary>
    public SceneHit? Raycast(Vector3 from, Vector3 way, float length, VehicleId except = default)
    {
        float unit = way.Length();
        return _physics is not null && float.IsFinite(from.LengthSquared()) && float.IsFinite(unit) && unit > 0 && length > 0 && float.IsFinite(length)
            ? _physics.Raycast(from, way / unit, length, except.Value)
            : null;
    }

    /// <summary>
    /// The farthest round a point <see cref="SceneReady"/> builds the scene (units: 50 m).
    /// </summary>
    public const float SceneReach = 500;

    /// <summary>
    /// Whether the scene (<see cref="Raycast"/>) is built round <paramref name="at"/> within <paramref name="reach"/> (units, at most
    /// <see cref="SceneReach"/>). It stands only round the vehicles and, for a minute, where this asked for it; it is built as it is asked for, a
    /// little a tick for all mods together (10 m round a point: at once on open ground, about a second among buildings). So ask before each look,
    /// and look once it says yes. Never where the world has no vehicle. Serial phases.
    /// </summary>
    public bool SceneReady(World world, Vector3 at, float reach)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentOutOfRangeException.ThrowIfNegative(reach);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(reach, SceneReach);
        if (_physics is null || _vehicles.Count == 0 || !float.IsFinite(at.LengthSquared())) return false;

        _environment ??= new WalkabilityEnvironment(world.Walkability);
        if (_lookTick != world.Tick) (_lookTick, _lookBudget) = (world.Tick, LookBudget);
        _physics.Tiles.Cover(at, reach, _environment, world.Tick, ref _lookBudget);
        return _physics.Tiles.Covered(at, reach);
    }

    /// <summary>
    /// Ground tile units all mods' looks together may build in one tick, besides the vehicles' own (<see cref="TileBudget"/>), and what is left of
    /// it in the tick of the last look.
    /// </summary>
    const int LookBudget = 8;
    int _lookBudget;
    long _lookTick = -1;

    #endregion

    #region Ticking

    /// <summary>
    /// A test tool's items put into <paramref name="v"/>'s storage one by one, as <see cref="Stow(Vehicle, string, int)"/>.
    /// </summary>
    void Stow(Vehicle v, StowVehicleItems stow) => Stow(v, stow.Record, stow.Count);

    /// <summary>
    /// <paramref name="count"/> items of <paramref name="record"/> put into <paramref name="v"/> one by one: ammunition into its ammo store
    /// where it has one, anything else into the first grid of its storage with room; what finds none is not made.
    /// </summary>
    void Stow(Vehicle v, string record, int count)
    {
        var into = IsAmmo(record) && v.AmmoStore is { } store ? [store] : v.Inventories;
        for (int n = 0; n < count; n++)
            if (Factory?.Create(record) is not { } item || !into.Any(grid => grid.Add(item))) return;
    }

    /// <summary>
    /// This tick's spawn and removal commands, then the path answers. While paused (<see cref="IPausedCommandHandler"/>) only the commands
    /// marked <see cref="IPausedCommand"/> come, the components and the lights, beside the game's own interface commands: after any of
    /// them the vehicles are fitted to their components, so one moved by hand in the paused game is followed at once.
    /// </summary>
    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        _world = world;
        foreach (var v in _vehicles) VehicleCargo.KeepCages(world, v);
        foreach (var command in commands)
        {
            if (command is SpawnVehicle spawn) Spawned(world, spawn);
            else if (command is RemoveVehicle remove) Remove(world, remove.Vehicle);
            else if (command is RampOrder ramp && Find(ramp.Vehicle) is { } rampVehicle) VehicleRamps.Order(world, rampVehicle, ramp.Lower, ramp.Ramp);
            else if (command is AnchorOrder anchor && Find(anchor.Vehicle) is { } anchoring) VehicleAnchors.Order(world, anchoring, anchor.Drop, _rolls);
            else if (command is VehicleLightsOrder lights && Find(lights.Vehicle) is { } lit) lit.LightsOff = lights.Off;
            else if (command is KeepSteam keep && Find(keep.Vehicle) is { Destroyed: false, Boiler: { } kept }) kept.Keep = keep.On;
            else if (command is PlugVehicle plug && Find(plug.Vehicle) is { } plugged) VehicleCharging.Order(world, this, plugged, plug.On);
            else if (command is DrawWater draw && Find(draw.Vehicle) is { } drawn) VehicleWater.Order(world, drawn, draw.On);
            else if (command is FlightModeOrder mode && Find(mode.Vehicle) is { Flight: { } flight } flown)
            {
                // Taken from a mod it lands where it is, as from the combat AI.
                bool claimed = flown.Claim is not null;
                flown.Claim?.End(ClaimEnd.Ordered);
                Combat.Ordered(world, flown, mode.Mode);
                SetMode(flight, mode.Mode);
                if (claimed && mode.Mode == FlightMode.Land) flight.LandAsked = true;
            }
            else if (command is SetSpeedLimit limit && Find(limit.Vehicle) is { Destroyed: false } limited && Enum.IsDefined(limit.Limit))
                limited.SpeedLimit = limit.Limit;
            else if (command is SetFlightHeight height && Find(height.Vehicle) is { Flight: not null, Destroyed: false } raised)
                FlightHeights.Set(raised, height.Metres, Wedges.Of(raised)?.Wedge);
            else if (command is SetCombatStance stance && Find(stance.Vehicle) is { Destroyed: false } told && Enum.IsDefined(stance.Stance))
                Combat.Set(world, told, stance.Stance);
            else if (command is SetSpeedControl control) CharacterSpeeds = control.Characters;
            else if (command is SetClockSpeed { Speed: > 0 } clock && float.IsFinite(clock.Speed)) ClockSpeed = clock.Speed;
            else if (command is FlightSteerOrder steer && Find(steer.Vehicle) is { Flight: { } steerFlight, Destroyed: false } steered)
                SteerFlight(world, steered, steerFlight, steer);
            else if (command is DamageVehicle hit && Find(hit.Vehicle) is { } hurt && hit.Damage > 0) Hurt(world, hurt, hit.Damage, DamageCause.Command);
            else if (command is SetVehicleFuel fill && Find(fill.Vehicle) is { Destroyed: false } filled && float.IsFinite(fill.Litres))
                FuelTanks.Fill(filled, fill.Litres, fill.Slot, world.Tick, fill.Pool);
            else if (command is FillVehicle full && Find(full.Vehicle) is { Destroyed: false } brimmed)
            {
                foreach (var pool in FuelTanks.Pools.Where(p => p != FuelPool.Cargo)) FuelTanks.Fill(brimmed, FuelTanks.Capacity(brimmed.Definition, pool), null, world.Tick, pool);
            }
            else if (command is SetBoiler heat && Find(heat.Vehicle) is { Destroyed: false, Boiler: { } heated } && float.IsFinite(heat.Temperature))
                heated.Temperature = Math.Clamp(heat.Temperature, SteamPlant.Ambient, SteamPlant.Working);
            else if (command is SetWeaponSwitch weapon && Find(weapon.Vehicle) is { Destroyed: false } switched) VehicleWeapons.Set(switched, weapon);
            else if (command is SetFuelTap tap && Find(tap.Vehicle) is { Destroyed: false } tapped
                && tapped.Definition.FuelSlots.ToList().FindIndex(s => s.Slot == tap.Slot) is >= 0 and var at
                && FuelTanks.Settable(tapped.Definition.FuelSlots[at], tap.Switch))
                tapped.Taps[at] = tapped.Taps[at].With(tap.Switch, tap.On);
            else if (command is SetFuelTap builtInTap && Find(builtInTap.Vehicle) is { Destroyed: false } builtInTapped
                && FuelTanks.BuiltInOf(builtInTapped.Definition, builtInTap.Slot) is >= 0 and var tank && tank < builtInTapped.BuiltInTaps.Length)
                builtInTapped.BuiltInTaps[tank] = builtInTapped.BuiltInTaps[tank].With(builtInTap.Switch, builtInTap.On);
            else if (command is StowVehicleItems stow && Find(stow.Vehicle) is { Destroyed: false } stowed) Stow(stowed, stow);
            else if (command is RecoverVehicle recover && Find(recover.Vehicle) is { } flipped) Recover(world, flipped, recover.At);
            else if (command is PlaceVehicle place && Find(place.Vehicle) is { } placed) Place(placed, place);
            else if (command is ShoveVehicle shove && Find(shove.Vehicle) is { } shoved) Shove(shoved, shove.Velocity, shove.At);
            else if (command is SetVehicleCombat combat && Find(combat.Vehicle) is { } fought && CombatSetting.Parse(combat.Setting) is { } setting)
                Combat.Set(world, fought, setting);
            else if (command is InstallComponent install && Find(install.Vehicle) is { } fitted) VehicleFitting.Install(world, this, _physics!, fitted, install);
            else if (command is RemoveComponent strip && Find(strip.Vehicle) is { } stripped) VehicleFitting.Remove(world, this, _physics!, stripped, strip);
            else if (command is RefitVehicle refit && Find(refit.Vehicle) is { } refitted) VehicleFitting.Replace(world, this, _physics!, refitted, refit.Components);
            else if (command is TiltVehicle tilt && Find(tilt.Vehicle) is { } tilted) tilted.Tilt = new VehicleTilt(tilt, tilted.Position, TiltTurn(tilt, tilted));
            else if (command is ReadVehicleNotice read) NoticeRead = Math.Max(NoticeRead, read.Number);
            else if (command is SetVehicleCheat cheat && cheat.On) _cheats.Add(cheat.Cheat);
            else if (command is SetVehicleCheat off) _cheats.Remove(off.Cheat);
        }

        // The game's own commands move items too (a component dragged in or out of a slot), also while paused, when no tick follows.
        if (commands.Count > 0 && _physics is { } physics)
        {
            _stepping = true;
            try
            {
                foreach (var v in _vehicles) VehicleFitting.Sync(world, this, physics, v);
            }
            finally
            {
                _stepping = false;
            }
        }

        Changes();
        _paths?.Answer(_vehicles);
    }

    /// <summary>
    /// An air vehicle's mode set: to land, one hovering with nowhere to go lands where it is; to hover, one
    /// looking for its spot or coming down stays in the air.
    /// </summary>
    static void SetMode(FlightState flight, FlightMode mode)
    {
        flight.Mode = mode;
        if (flight.Target is not null) return;

        if (mode == FlightMode.Land && flight is { Phase: FlightPhase.Hover, Landing: false }) flight.LandAsked = true;
        else if (mode == FlightMode.Hover && flight.Phase is FlightPhase.Hover or FlightPhase.Descend)
            (flight.Phase, flight.Landing, flight.Spot, flight.LandAsked) = (FlightPhase.Hover, false, null, false);
    }

    /// <summary>
    /// Direct 3D steering (<see cref="FlightSteerOrder"/>): ignored unless crewed, operable, fuelled and not in emergency, falling or adrift;
    /// clamps the vector, clears any route or landing, notifies combat AI, and refreshes <see cref="VehicleRoute.SteerGap"/> (a zero vector
    /// without a heading hands back to the stock pilot at once).
    /// </summary>
    void SteerFlight(World world, Vehicle v, FlightState flight, FlightSteerOrder order)
    {
        if (v.Driver.IsNone || !v.Definition.Operable || v.Broken || v.Dry) return;
        if (flight.Phase is FlightPhase.Emergency or FlightPhase.Falling or FlightPhase.Adrift) return;
        if (!float.IsFinite(order.Steer.X) || !float.IsFinite(order.Steer.Y) || !float.IsFinite(order.Steer.Z)) return;
        if (order.Yaw is { } y && !float.IsFinite(y)) return;

        var flat = new Vector2(order.Steer.X, order.Steer.Z);
        if (flat.LengthSquared() > 1) flat = Vector2.Normalize(flat);
        var clamped = new Vector3(flat.X, Math.Clamp(order.Steer.Y, -1, 1), flat.Y);

        if (clamped == Vector3.Zero && order.Yaw is null)
        {
            if (flight.DirectLeft > 0) FlightPilot.ReleaseDirect(v, flight);
            return;
        }

        if (v.Tied)
        {
            VehicleOrders.Refuse(world, v, VehicleOrders.TiedText(v));
            return;
        }

        Orders.Moves.Withdraw(v);
        v.Claim?.End(ClaimEnd.Ordered);
        Combat.Ordered(world, v);
        if (v.Route.Goal is not null) v.Route.Set(null);
        // Flown by hand it is out of its wedge: let go, it looks for a spot round where it is, not round the wedge's old point.
        (flight.Target, flight.Landing, flight.LandAsked, flight.Spot, flight.Together) = (null, false, false, null, null);
        (flight.DirectSteer, flight.DirectYaw, flight.DirectLeft) = (clamped, order.Yaw, VehicleRoute.SteerGap);
    }

    /// <summary>
    /// Ground tile units a tick an air vehicle's look for a landing spot may build.
    /// </summary>
    const int SpotBudget = 16;

    /// <summary>
    /// Makes the physics ground round <paramref name="at"/> ready within <paramref name="reach"/>, a few tiles a call (an air vehicle's
    /// look for a landing spot).
    /// </summary>
    internal void Cover(World world, Vector3 at, float reach)
    {
        int budget = SpotBudget;
        _physics!.Tiles.Cover(at, reach, _environment!, world.Tick, ref budget);
    }

    /// <summary>
    /// Where a <see cref="SpawnVehicle"/>'s vehicle goes: the nearest spot round the asked one where it stands level, on dry walkable ground
    /// and clear of every other vehicle by both bodies' radii (<see cref="VehicleRecovery.Spot"/>); the asked one when none is in reach, or
    /// for a water vehicle, which finds its own water. It looks <see cref="SpawnRings"/> rings out (120 m: past the longest vehicles).
    /// </summary>
    const int SpawnRings = 60;

    Vector3 Clear(World world, SpawnVehicle spawn)
    {
        if (!_definitions.TryGetValue(spawn.Definition, out var registered)) return spawn.Position;

        var d = Fitted(registered, spawn.Components);
        return VehicleRecovery.Spot(world.Walkability, d, spawn.Position, spawn.Yaw, p => Apart(d, p), SpawnRings) ?? spawn.Position;
    }

    /// <summary>
    /// A <see cref="SpawnVehicle"/>: the vehicle, its driver seated, then its passengers in the free seats; its ramp starts down.
    /// </summary>
    void Spawned(World world, SpawnVehicle spawn)
    {
        var id = Spawn(world, spawn.Definition, Clear(world, spawn), spawn.Yaw, spawn.Components);
        if (id.IsNone)
        {
            Console.Error.WriteLine($"vehicles  no vehicle '{spawn.Definition}' put at {spawn.Position}: no such definition, no water near or too deep");
            if (_definitions.TryGetValue(spawn.Definition, out var d))
            {
                world.Post(d.Medium == VehicleMedium.Water
                    ? Texts.Tr("{1} needs water to be put on.", d.Text(d.Name))
                    : Texts.Tr("{1} can't be put in deep water.", d.Text(d.Name)));
            }

            return;
        }

        if (!spawn.Driver.IsNone) Seat(world, id, spawn.Driver);
        foreach (var passenger in spawn.Passengers) Seat(world, id, passenger);

        if (Find(id) is not { } v) return;

        // In the record ids' order: the commands' dictionaries have none of their own.
        foreach (var (record, count) in (spawn.Cargo ?? new Dictionary<string, int>()).OrderBy(c => c.Key, StringComparer.Ordinal)) Stow(v, record, count);

        // One with a ramp starts lowering it at once: with its deck closed nobody could get to it. One with anchors lets them go first, where
        // they reach the bed, and lowers it only then (VehicleAnchors.RampFalls).
        if (v.Ramps.Length > 0 && VehicleAnchors.Gear(v.Definition) is not null && VehicleAnchors.DropRefusal(world, v) is null) VehicleAnchors.LetGo(world, v, _rolls);
        VehicleRamps.Fall(world, v);
    }

    /// <summary>
    /// The serial step: the riders checked, the walks to seats, the bodies stepped on their wheels and drivers, their hits on characters, the riders
    /// kept at their seats and unused tiles dropped.
    /// </summary>
    public void SlowWorld(World world)
    {
        _stepping = true;
        try
        {
            Step(world);
        }
        finally
        {
            _stepping = false;
        }

        Changes();
    }

    void Step(World world)
    {
        ClearStrays(world);
        SettleCame(world);
        Orders.Step(world);
        SeatJobs.Step(world);
        Exits.Step(world, this);
        Spaces.Publish(world, _vehicles, Horns);   // where the bodies ended last tick, for this tick's movement
        VehicleCharging.Step(world, this, _vehicles);
        if (_vehicles.Count == 0)
        {
            StepShells(world);
            return;
        }

        long started = CombatTrace.On ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        Sieges.Step(world);
        if (CombatTrace.On) CombatTrace.SiegeTime += System.Diagnostics.Stopwatch.GetTimestamp() - started;
        Repairs.Step(world);
        Refuels.Step(world);
        Refills.Step(world);

        _paths = Paths(world);
        int budget = TileBudget;
        // An order given up when a search answered: its column stops with it, before the column would take the vehicle out.
        foreach (var v in _vehicles)
            if (v.Route.Failure != RouteFailure.None) GiveUp(world, v);

        // One whose claim ends here is the combat AI's in the same tick.
        foreach (var v in _vehicles) v.Claim?.Step();

        // The combat AI reads the tip too: last tick's, or none after a load, made a loaded world's first plans differ.
        foreach (var v in _vehicles) v.Tip = Columns.Tip(v) ?? Stability.Tip(v.Definition);
        started = CombatTrace.On ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        Combat.Step(world, _vehicles, v => v.Definition.Medium == VehicleMedium.Ground ? _paths.MapFor(v, _vehicles) : null);
        if (CombatTrace.On) CombatTrace.AiTime += System.Diagnostics.Stopwatch.GetTimestamp() - started;

        foreach (var lost in VehicleConvoys.Check(_vehicles, Wedges))
            if (Halt(world, lost, "can't go on")) world.Post(HaltText(world, lost));
        VehicleBoiler.Await(_vehicles);
        SpeedLimits.Step(_vehicles, CharacterSpeeds);
        Columns.Step(world, _vehicles, _paths.Map, _paths.TerrainAt, world.TickSeconds, CharacterSpeeds);
        VehicleConvoys.Step(world, _vehicles, Columns, Wedges, CharacterSpeeds);
        foreach (var (lost, text) in Wedges.Step(_vehicles, world.TickSeconds, v => Who(world, v)))
        {
            world.Post(text);
            Halt(world, lost, "its flight stopped");
        }

        HullEvasion.Run(_vehicles, Columns, world.TickSeconds);
        GroundAvoidance.Run(_vehicles, v => v.Definition.Medium == VehicleMedium.Ground ? _paths.MapFor(v, _vehicles) : null, Columns, world.TickSeconds);
        foreach (var v in _vehicles) Prepare(world, v, ref budget);
        foreach (var v in _vehicles)
            if (!v.Held) Ram(world, v, _physics!.Simulation.Bodies[v.Body].Velocity);

        foreach (var v in _vehicles)
            if (v.Definition.Medium == VehicleMedium.Water) Calm(world, v);

        foreach (var v in _vehicles)
        {
            // A wreck has lost its wheels.
            if (v.Definition.Balance is not null) _physics!.Lay(v, v.Down && !v.Destroyed);
            if (v.Walk is { } walk)
                _physics!.SetTumbles(v.Body, walk.Toppling || walk.Fallen && _physics.Simulation.Bodies[v.Body].Velocity.Angular.LengthSquared() >= SlideSpin * SlideSpin);
        }

        float dt = world.TickSeconds / Steps;
        var surfaces = new VehicleDynamics.Surfaces(_ground, world.Walkability);
        foreach (var v in _vehicles) Mend(v);
        for (int step = 0; step < Steps; step++)
        {
            foreach (var v in _vehicles)
                if (!v.Held) StepOne(v, surfaces, v.Watts, dt, (world.Tick + step / (float)Steps) * world.TickSeconds, world.Tick + step / (double)Steps);

            foreach (var v in _vehicles) Mend(v);
            _physics!.Step(dt);
            foreach (var v in _vehicles) Mend(v);
            foreach (var v in _vehicles)
                if (v.Limbs is { } limbs && v.Walk is { } walk) limbs.Follow(v, _physics, walk);
        }

        foreach (var v in _vehicles)
        {
            VehicleFuel.Step(world, v);
            VehicleCharging.Charge(world, v);
        }

        foreach (var v in _vehicles) VehicleWater.Step(world, v);
        foreach (var v in _vehicles) _collisions.Step(world, v, _physics!);
        foreach (var v in _vehicles) _legs.Step(world, this, v, _vehicles, _physics!);
        foreach (var v in _vehicles) Settle(world, v);
        if (RouteTrace.On && Waves is not null)
            foreach (var v in _vehicles)
                if (v.Definition.Medium == VehicleMedium.Water && !v.Destroyed) TraceSea(world, v);
        foreach (var v in _vehicles) _weapons.Step(world, v);
        StepShells(world);
        foreach (var v in _vehicles) Flood(world, v);
        foreach (var v in _vehicles) Burn(world, v);
        foreach (var v in _vehicles) _blasts.Step(world, this, _physics!, v);
        Falls.Step(world, _data);
        _obstacles.Step(world, _vehicles, _physics!);
        _physics!.Tiles.Sweep(world.Tick);
        if (world.Tick % ForgetEveryTicks == 0)
        {
            _collisions.Forget(world.Tick);
            _legs.Forget(world.Tick);
        }
    }

    VehiclePaths Paths(World world)
    {
        _environment ??= new WalkabilityEnvironment(world.Walkability);
        // Without the game's data the world is not the game's (the tests' flat one): its searches read no heightmap of the install.
        return _paths ??= new VehiclePaths(world.Walkability, _environment, _ground, _data?.Roads, _synchronousPaths, heightmap: _data is not null) { SearchLimit = SearchLimit };
    }

    void StepShells(World world)
    {
        VehicleId[] hulls = Waves is null || Shells.Count == 0 ? [] : [.. _vehicles.Where(v => v.Definition.Medium == VehicleMedium.Water && !v.Destroyed).Select(v => v.Id)];
        var water = new ShellWater(world.Walkability, Waves, hulls, world.Tick);
        Shells.Step(world, ShellCover, water, (shell, point, shooter) => Burst(world, shell.Definition.Blast, point, shooter, VehicleShells.Key(shell.Id)));
    }

    /// <summary>
    /// One physics step of <paramref name="v"/> at the world's <paramref name="ticks"/>; a hull floats on the waves as they are then.
    /// </summary>
    void StepOne(Vehicle v, VehicleDynamics.Surfaces surfaces, float watts, float dt, float time, double ticks)
    {
        // Broken: it stops hard, whatever its wheels or hull do; one in the air falls.
        if (v.Broken && !v.Airborne && _world!.Tick >= v.ThrownUntil) _physics!.Simulation.Bodies[v.Body].Velocity.Linear *= MathF.Exp(-BrokenStop * dt);

        if (v.Definition.Medium == VehicleMedium.Air) FlightDynamics.Step(v, _physics!, surfaces, dt, time);
        else if (v.Definition.Medium == VehicleMedium.Water) HullDynamics.Step(v, _physics!, v.Input, watts, dt, Afloat(v), HullSea.For(v, Waves, ticks, _world!.TickSeconds));
        else if (v.Definition.Walker is not null) WalkerDynamics.Step(v, _physics!, surfaces, v.Input, watts, dt);
        else VehicleDynamics.Step(v, _physics!, surfaces, v.Input, watts, dt, _cheats.Contains(VehicleCheat.MaxGrip));
    }

    /// <summary>
    /// How long a destroyed hull takes to fill (seconds).
    /// </summary>
    const float SinkSeconds = 12;

    /// <summary>
    /// The share of its buoyancy <paramref name="v"/>'s hull has: all of it until it is destroyed, then less
    /// evenly over <see cref="SinkSeconds"/> from its blast to none (a loaded wreck: none), so it sinks.
    /// </summary>
    float Afloat(Vehicle v) =>
        !v.Destroyed ? 1 : v.WreckedTick < 0 ? 0 : Math.Clamp(1 - (_world!.Tick - v.WreckedTick) * _world.TickSeconds / SinkSeconds, 0, 1);

    /// <summary>
    /// Whether <paramref name="v"/> is a destroyed hull still going down: not on the bed yet, or still moving there.
    /// </summary>
    static bool Sinking(World world, Vehicle v) =>
        v.Destroyed && v.Definition.Medium == VehicleMedium.Water && (!Grounded(world, v) || v.Velocity.LengthSquared() > SinkingSpeedSquared);

    /// <summary>
    /// Before the step: its riders checked, its ground tiles covered, what its driver wants, a path asked for, and whether its body is held.
    /// </summary>
    void Prepare(World world, Vehicle v, ref int budget)
    {
        SeatWaiting(world, v);
        VehicleFitting.Sync(world, this, _physics!, v);
        Tip(world, v);
        GetUp(world, v);
        VehicleExits.Stamp(world, v);
        CheckRiders(world, v);
        v.Watts = Watts(world, v);
        VehicleDecks.Gather(world, v);
        VehicleWeights.Update(world, _physics!, v, _vehicles, Fuels, _components);
        bool closed = v.DeckClosed;
        VehicleCargo.Gather(world, v);
        if (v.DeckClosed && !closed && v.Cargo.Count > 0) (v.StowedAt, v.StowedGeneration) = (world.Tick, _environment!.Generation);
        VehicleLoads.Check(this, _physics!, v);
        // The ground round it first, then along where it heads: a disc wide enough for its speed all round took more tiles a tick than
        // the budget gives where every tile has trees, the ground under a fast car was not ready, and it was stopped dead for it.
        float reach = v.Definition.Radius + TileMargin;
        _physics!.Tiles.Cover(v.Position, reach + TileLead, _environment!, world.Tick, ref budget);
        Unstick(world, v);
        if (v.GroundSpeed > VehicleExits.ExitSpeed && !v.Paused)
        {
            // An air vehicle goes any way, and needs the scene as far ahead as it takes to stop: its pilot flies no faster than it
            // sees (FlightPilot.Sight), and what stands tall there (a wall, a tower) is only in the scene once its tile is built.
            bool flying = v.Flight is not null;
            var heading = flying ? v.Velocity with { Y = 0 } : v.Forward * v.Speed;
            for (int step = 1; step <= TileLeadSteps; step++)
                _physics.Tiles.Cover(v.Position + heading * (step * TileLeadSeconds / TileLeadSteps), reach + TileLead / 2, _environment!, world.Tick, ref budget);

            // Not for a wedge's follower: its leader has the scene built for them all, and three long leads shared the tick's
            // budget so that none was built far enough.
            if (flying && v.Definition.Flight is { } rotor && v.Flight!.Slot is null)
            {
                var way = Vector3.Normalize(heading);
                float far = FlightPilot.SightFor(v, v.Definition.TopSpeed);
                for (float ahead = heading.Length() * TileLeadSeconds + TileLead; ahead <= far; ahead += TileLead)
                    _physics.Tiles.Cover(v.Position + way * ahead, rotor.Sweep + v.Flight!.FlockHalf + TileLead / 2, _environment!, world.Tick, ref budget);
            }
        }
        VehicleRamps.Move(world, v, world.TickSeconds);

        bool aground = Aground(world, v);
        if (aground && !v.Aground && v.Route.Goal is not null && !v.Route.Steering)
        {
            // Ran aground: the move ends there (not one steered by hand); on a convoy's way, the convoy stops for it.
            if (Columns.Sailing(v))
            {
                v.Route.Set(null);
                v.Route.Failure = RouteFailure.Aground;
            }
            else v.Route.Arrive(v);
        }

        v.Aground = aground;
        var map = v.Definition.Medium == VehicleMedium.Ground ? _paths!.MapFor(v, _vehicles) : null;
        bool sent = v.Route.Goal is not null || v.Route.Final is not null;
        if (v.Definition.Powerless && sent) Refuse(world, v, PowerlessText(v.Definition));
        else if (sent && DryText(v) is { } dry) Refuse(world, v, dry);
        else if (sent && v.Plug is not null) Refuse(world, v, VehicleOrders.TiedText(v));
        bool night = Night(world), runs = VehicleEngines.Step(world, v, night);
        VehicleElectrics.Step(world, v, runs, night);
        v.Attainable = v.Definition.Medium == VehicleMedium.Water ? HullDynamics.Attainable(v.Definition, v.Watts, v.Mass) : TopSpeeds.Attainable(v.Definition, v.Mass, v.Watts);
        if (v.Boiler is { Ready: false })
        {
            // What it makes is counted with its steam up; until then its engine gives nothing. Let go under direct control meanwhile it is done with
            // that point, as its driver would be, who isn't asked yet.
            v.Watts = 0;
            if (v.Route.Steering && v.Route.SinceOrder > PlayerMoves.ClickSeconds) v.Route.Arrive(v);
        }
        VehicleDeckRoutes.Follow(world, this, v);
        v.Route.SinceOrder += PlayerSeconds(world);
        v.Input = v.Flight is not null ? FlightPilot.Fly(world, this, _physics, v, world.TickSeconds)
            : v.Driver.IsNone || v.Broken || !v.Definition.Operable || !runs || v.Awaits || !VehicleRamps.Up(v) || v.Tied ? DriveInput.Hold
            : HullAground.Refloat(world, v, Grounded) ?? v.Manual ?? VehicleDriver.Drive(v, world.TickSeconds, map, v.Definition.Medium == VehicleMedium.Water ? _bed ??= _paths!.TerrainAt : null);
        VehicleExits.Stamp(world, v);
        if (v.Route.Goal is null && v.Route.Final is not null) VehicleDeckRoutes.Plan(world, this, v);   // a stage ended (or waits for its turn): the next one
        _paths!.Ask(v, _vehicles, world.Tick);
        if (v.Route.Failure != RouteFailure.None) GiveUp(world, v);

        // A walker that has not set its feet down yet, or is asked to kick, is not parked. One that waits for steam is: its brakes alone would let it creep downhill.
        bool going = v.Route.Goal is not null && !v.Driver.IsNone && !v.Awaits || v.Airborne || v.Walk is { Settled: false } or { StrikeAsk: not null };
        // A kneeling ramp on the move keeps the body free: held, it would not sink or rise on its springs.
        bool kneeling = false;
        for (int i = 0; i < v.Ramps.Length && i < v.Definition.Ramps.Count; i++)
            kneeling |= v.Definition.Ramps[i] is { Kneel: > 0 } && v.Ramps[i].Lowered is > 0 and < 1;
        // A hull riding waves is never held (they move it standing), and one afloat only lying still on the still water, settled to its draft
        // and level (HullDynamics.Settle): held as soon as it stood still, one in a trough stayed there and one shoved across froze sliding.
        bool bobbing = v.Definition.Medium == VehicleMedium.Water && !v.Destroyed && !v.Held
            && (v.GroundSpeed > MovingSpeed || !HullDynamics.Still(v, _physics!.Simulation.Bodies[v.Body].Velocity) || HullDynamics.Turning(v));
        v.StillTicks = going || kneeling || Riding(v) || bobbing || MathF.Abs(v.Speed) > MovingSpeed ? 0 : v.StillTicks + 1;
        bool open = v.DeckOpen;   // a building while its ramp is down: it does not drift off its navmesh
        bool parked = v.StillTicks > ParkTicks && UnderParked(v);
        if (v.Tilt is { Done: true }) v.Tilt = null;
        bool moved = v.Tilt is not null || v.Carrier is not null;   // put where a test or a carrier has it
        // One flying well over the bare ground is not stopped for a scene not built yet: frozen in the air it was run into by the
        // ones behind it and let go without its speed (its pilot slows for ground not ready instead, FlightPilot).
        float over = v.Position.Y - v.Definition.Size.Y / 2 - MathF.Max(world.Walkability.TerrainHeight(v.Position.X, v.Position.Z), WorldWater.Height);
        bool high = v.Flight is { Flown: true } && v.Definition.Flight is { } wings && over + v.Definition.Size.Y / 2 + FlightSpots.Bottom(v.Definition) > wings.Clearance
            // Nor one that falls (shot down, blown up, thrown by a blast) while it is clear of the bare ground: with no character
            // near, the scene under it is not built, and it hung in the air until somebody came.
            || over > FallClear && (v.Flight is { Phase: FlightPhase.Falling or FlightPhase.Emergency } || world.Tick < v.ThrownUntil);
        bool uncovered = !high && !_physics.Tiles.Covered(v.Position, reach), away = DriverAway(world, v);
        // A blast's push is the body's own for a while: a parked one, a deck open as a building.
        // So is a wreck's hull until it lies on the bed: afloat with its ramp down it would hang there as a building.
        bool hold = moved || uncovered || Stowing(world, v) || world.Tick >= v.ThrownUntil && !Sinking(world, v) && (parked || (open || away) && !bobbing && !Riding(v));
        if (RouteTrace.On && hold != v.Held && (v.Route.Goal is not null || v.GroundSpeed > TraceHoldSpeed || v.Destroyed))
        {
            RouteTrace.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"hold {v.Definition.Id}#{v.Id.Value} {(hold ? "held" : "let go")} at tick {world.Tick} at=({v.Position.X:0},{v.Position.Z:0}) speed={v.Speed:0} why: moved={moved} tiles-not-ready={uncovered} parked={parked} ramp-open={open} driver-asleep={away} collision-generation={_environment!.Generation}"));
        }

        // Held only for ground not ready while it drives: a pause, its motion kept for when the ground is there.
        bool pause = hold && !v.Held && uncovered && !moved && !parked && !open && !away && v.GroundSpeed > VehicleExits.ExitSpeed;
        if (v.Paused && world.Tick - v.KeptAt > KeepTicks) v.Kept = null;

        Hold(v, hold, pause, world.Tick);
        if (RouteTrace.On) RouteTrace.Shuffle(v, world.Tick);
    }

    /// <summary>
    /// The ticks a vehicle whose cargo was just stowed waits at most for the host's collision without it.
    /// </summary>
    const int StowTicks = 120;

    /// <summary>
    /// Whether <paramref name="v"/> still waits for the static scene to lose the buildings it just stowed: they stood in the world on its deck,
    /// inside its body's box, and the scene has them until the host's collision is made again (then the tiles are not covered, and that holds
    /// it). Let go before, its body was pushed out of them at the solver's full speed, and kept that push through the wait for the tiles.
    /// </summary>
    bool Stowing(World world, Vehicle v)
    {
        if (v.StowedAt < 0) return false;
        if (_environment!.Generation == v.StowedGeneration && world.Tick - v.StowedAt < StowTicks) return true;

        v.StowedAt = -1;
        return false;
    }

    /// <summary>
    /// What a player is told of a vehicle that does not move as fitted (<see cref="VehicleDefinition.Powerless"/>).
    /// </summary>
    internal static string PowerlessText(VehicleDefinition d) => Texts.Tr("{1} can't move: not enough power for what is fitted.", d.Text(d.Name));

    /// <summary>
    /// What a player is told of a vehicle that lacks components it needs (<see cref="VehicleDefinition.Operable"/>).
    /// </summary>
    internal static string LacksText(VehicleDefinition d) => Texts.Tr("{1} can't move without: {2}.", d.Text(d.Name), string.Join(", ", Lacks(d)));

    /// <summary>
    /// The names of the slots <paramref name="d"/> can't do without and that are empty (<see cref="VehicleDefinition.Missing"/>), those of which one
    /// is enough in one name ("front motor or rear motor").
    /// </summary>
    internal static IEnumerable<string> Lacks(VehicleDefinition d) => d.Missing
        .GroupBy(s => (s.OneOf, s.OneOf is null ? s.Id : ""))
        .Select(several => several.Select(s => s.Name.Length > 0 ? d.Text(s.Name) : s.Id).Aggregate((one, other) => Texts.Tr("{1} or {2}", one, other)));

    /// <summary>
    /// What a player is told of a vehicle with nothing left of what its engine works on (<paramref name="lacking"/>, <see cref="Vehicle.Lacking"/>):
    /// with <paramref name="elsewhere"/>, that it has some only in stores its engine does not use.
    /// </summary>
    internal static string DryText(VehicleDefinition d, bool elsewhere, FuelPool lacking = FuelPool.Tanks)
    {
        string name = d.Text(d.Name);
        return (lacking, elsewhere) switch
        {
            (FuelPool.Water, false) => Texts.Tr("{1} can't move: it is out of water.", name),
            (FuelPool.Water, true) => Texts.Tr("{1} can't move: it is out of water in the tanks its engine uses.", name),
            (FuelPool.Carbon, false) => Texts.Tr("{1} can't move: it is out of carbon.", name),
            (FuelPool.Carbon, true) => Texts.Tr("{1} can't move: it is out of carbon in the stores its engine uses.", name),
            (FuelPool.Battery, _) when !(d.BatteryCapacity > 0) => Texts.Tr("{1} can't move: it has no battery.", name),
            (FuelPool.Battery, _) => Texts.Tr("{1} can't move: its battery is empty.", name),
            (_, true) => Texts.Tr("{1} can't move: it is out of fuel in the tanks its engine uses.", name),
            _ => Texts.Tr("{1} can't move: it is out of fuel.", name),
        };
    }

    /// <summary>
    /// The same of <paramref name="v"/> as it is now (null: it isn't dry).
    /// </summary>
    internal static string? DryText(Vehicle v) => v.Lacking is { } lacking
        ? DryText(v.Definition, FuelTanks.Of(v).Any(t => Serves(t.Pool, lacking) && FuelTanks.Litres(v, t) > 0), lacking)
        : null;

    /// <summary>
    /// Whether what a store of <paramref name="pool"/> holds is what an engine out of <paramref name="lacking"/> needs: a transport tank's fuel is,
    /// though the engine can't get at it.
    /// </summary>
    internal static bool Serves(FuelPool pool, FuelPool lacking) => pool == lacking || lacking == FuelPool.Tanks && pool == FuelPool.Cargo;

    /// <summary>
    /// The terrain's ground type a wheel finds at (x, z) where it is <paramref name="steepness"/> steep (dirt while its maps load).
    /// </summary>
    internal GroundType GroundAt(float x, float z, float steepness) => _ground.Terrain(x, z, steepness) ?? GroundType.Dirt;

    /// <summary>
    /// <paramref name="v"/> was sent somewhere and does not move (as fitted, or out of fuel), however the goal came: it is dropped,
    /// and a player's driver is told <paramref name="why"/>. A grounded vehicle only: one in the air keeps flying on what it has, or
    /// comes down as its pilot has it (<see cref="FlightPilot"/>).
    /// </summary>
    internal void Refuse(World world, Vehicle v, string why)
    {
        if (v.Airborne) return;

        RouteTrace.Refused(v, why);
        Stopped(v);
        if (world.Characters.TryResolveNext(v.Driver, out int slot) && world.Characters.Cold(slot) is { IsPlayer: true }) world.Post(why);
    }

    /// <summary>
    /// The driver of <paramref name="v"/> gave its order up (<see cref="VehicleRoute.Failure"/>): a player's is told why.
    /// </summary>
    void GiveUp(World world, Vehicle v)
    {
        var why = v.Route.Failure;
        if (CombatTrace.On) CombatTrace.State(world, v, "give-up", why.ToString());
        v.Route.Failure = RouteFailure.None;
        if (v.Route is { Goal: null, Final: null }) v.Route.Halt(v);
        bool convoy = Halt(world, v, why.ToString());
        // The combat AI's own near search (a walker's way to open ground) ends unheard: the AI asks again.
        if (why == RouteFailure.Cancelled || v.Combat is { Engaged: true, Seeking: true }) return;
        if (!world.Characters.TryResolveNext(v.Driver, out int slot) || world.Characters.Cold(slot) is not { IsPlayer: true }) return;

        string who = Who(world, v);
        world.Post((why, convoy) switch
        {
            (RouteFailure.Stuck, false) => Texts.Tr("{1} got stuck and stopped.", who),
            (RouteFailure.Stuck, true) => Texts.Tr("The convoy stopped: {1} got stuck.", who),
            (RouteFailure.Aground, false) => Texts.Tr("{1} ran aground and stopped.", who),
            (RouteFailure.Aground, true) => Texts.Tr("The convoy stopped: {1} ran aground.", who),
            (RouteFailure.NoTime, false) => Texts.Tr("{1} found no way in time and stopped.", who),
            (RouteFailure.NoTime, true) => Texts.Tr("The convoy stopped: {1} found no way in time.", who),
            (_, false) => Texts.Tr("{1} found no way on and stopped.", who),
            (_, true) => Texts.Tr("The convoy stopped: {1} found no way on.", who),
        });
    }

    /// <summary>
    /// <paramref name="v"/>, on its way by an order, does not go on for <paramref name="why"/> (its own order is the caller's): everyone sent
    /// with it stops. Whether it stopped any.
    /// </summary>
    internal bool Halt(World world, Vehicle v, string why) => Columns.Cancel(world, v, why) | VehicleConvoys.Halt(v, _vehicles);

    /// <summary>
    /// What the player is told of a convoy that stopped because <paramref name="v"/> can't go on (<see cref="Vehicle.Able"/>).
    /// </summary>
    internal static string HaltText(World world, Vehicle v)
    {
        string name = v.Definition.Text(v.Definition.Name);
        return v.Broken ? Texts.Tr("The convoy stopped: {1} is broken.", name)
            : v.Driver.IsNone ? Texts.Tr("The convoy stopped: {1} lost its driver.", name)
            : v.Lacking is { } lacking ? StoppedText(v, lacking, flight: false)
            : VehicleAnchors.Holding(v) ? Texts.Tr("The convoy stopped: {1} lies at anchor.", name)
            : v.Plug is not null ? Texts.Tr("The convoy stopped: {1} is plugged in.", name)
            : Texts.Tr("The convoy stopped: {1} can't go on.", Who(world, v));
    }

    /// <summary>
    /// What the player is told of a convoy, or of a <paramref name="flight"/>, that stopped because <paramref name="v"/> has nothing left of what its
    /// engine works on (<paramref name="lacking"/>, <see cref="Vehicle.Lacking"/>).
    /// </summary>
    internal static string StoppedText(Vehicle v, FuelPool lacking, bool flight)
    {
        string name = v.Definition.Text(v.Definition.Name);
        return (lacking, flight) switch
        {
            (FuelPool.Water, false) => Texts.Tr("The convoy stopped: {1} is out of water.", name),
            (FuelPool.Water, true) => Texts.Tr("The flight stopped: {1} is out of water.", name),
            (FuelPool.Carbon, false) => Texts.Tr("The convoy stopped: {1} is out of carbon.", name),
            (FuelPool.Carbon, true) => Texts.Tr("The flight stopped: {1} is out of carbon.", name),
            (FuelPool.Battery, false) => Texts.Tr("The convoy stopped: the battery of {1} is empty.", name),
            (FuelPool.Battery, true) => Texts.Tr("The flight stopped: the battery of {1} is empty.", name),
            (_, false) => Texts.Tr("The convoy stopped: {1} is out of fuel.", name),
            (_, true) => Texts.Tr("The flight stopped: {1} is out of fuel.", name),
        };
    }

    /// <summary>
    /// Who a message about <paramref name="v"/>'s driving names: its driver, with the vehicle ("Beep (on Mule)"); the
    /// vehicle alone without one.
    /// </summary>
    internal static string Who(World world, Vehicle v) =>
        world.Characters.NameOf(v.Driver) is { Length: > 0 } driver ? Texts.Tr("{1} (on {2})", driver, v.Definition.Text(v.Definition.Name)) : v.Definition.Text(v.Definition.Name);

    /// <summary>
    /// Whether hull <paramref name="v"/> takes any of the waves now (<see cref="HullSea"/>).
    /// </summary>
    static bool Riding(Vehicle v) => v.Definition.Medium == VehicleMedium.Water && !v.Destroyed && v.SeaShare > 0;

    /// <summary>
    /// Whether what <paramref name="v"/> stands on stays put: the ground, or another vehicle that is parked (one standing on a vehicle that
    /// drives off is let go).
    /// </summary>
    bool UnderParked(Vehicle v) => v.Under == 0 || Find(new VehicleId(v.Under)) is not { } under || under.Held;

    /// <summary>
    /// <paramref name="damage"/> taken by <paramref name="v"/>, or what the listeners leave of it (<see cref="IVehicleListener.Damaging"/>): from
    /// <see cref="VehicleDefinition.BrokenAt"/> of its health it is broken (<see cref="Break"/>), at all of it destroyed (<see cref="Destroy"/>), at
    /// once when one hit takes it there; from <paramref name="cause"/>, by <paramref name="by"/> when somebody did it, with vehicle
    /// <paramref name="other"/> (its id's value; 0: none), at <paramref name="at"/> of its own space (null: nowhere in particular). Everything that
    /// damages a vehicle goes through here. Serial phases.
    /// </summary>
    internal void Hurt(World world, Vehicle v, float damage, DamageCause cause = DamageCause.Other, CharacterId? by = null, int other = 0, Vector3? at = null)
    {
        if (_cheats.Contains(VehicleCheat.NoDamage) || v.Destroyed) return;

        float health = v.Definition.Health, before = v.Damage;
        float taken = Listeners.Damaging(world, v.Id,
            new PendingDamage { Cause = cause, By = by ?? CharacterId.None, Other = new VehicleId(other), At = at, Amount = damage });
        v.Damage = MathF.Min(v.Damage + taken, health);
        if (CombatTrace.On) CombatTrace.Damage(world, v, v.Damage - before, cause, by, other);
        if (v.Damage > before) Listeners.Damaged(world, v.Id, v.Damage - before);
        // An attack that a listener took all of is one still.
        if ((v.Damage > before || taken < damage) && by is { IsNone: false } attacker && cause is DamageCause.Bash or DamageCause.Strike or DamageCause.Collateral
            && Array.IndexOf(v.Riders, attacker) < 0) VehicleCombat.Hurt(world, v);
        if (v.Destroyed) return;   // by a listener's own blow

        bool destroyed = v.Damage >= health;
        if (!v.Broken && v.Damage >= v.Definition.BrokenAt * health) Break(world, v, tell: !destroyed);
        if (destroyed && !v.Destroyed) Destroy(world, v);
    }

    /// <summary>
    /// <paramref name="v"/> breaks: its goal dropped (its convoy stops by <see cref="VehicleConvoys.Check"/>), it stops hard
    /// (<see cref="BrokenStop"/>), its ramp falls and the player is told (not of one destroyed with it).
    /// </summary>
    void Break(World world, Vehicle v, bool tell)
    {
        v.Broken = true;
        v.Route.Set(null);
        VehicleRamps.Fall(world, v);
        if (tell)
        {
            v.BrokeTick = world.Tick;
            world.Post(Texts.Tr("{1} is broken and needs repair.", v.Definition.Text(v.Definition.Name)));
        }

        Listeners.Broke(world, v.Id);
    }

    /// <summary>
    /// A broken <paramref name="v"/> works again (repaired past <see cref="VehicleDefinition.BrokenAt"/>).
    /// </summary>
    internal static void Mend(World world, Vehicle v)
    {
        v.Broken = false;
        world.SystemOf<VehicleSystem>()?.Listeners.Repaired(world, v.Id);
    }

    /// <summary>
    /// A broken vehicle that burns loses <see cref="Vehicle.BurnShare"/> of its health a second, until it is repaired or destroyed.
    /// </summary>
    void Burn(World world, Vehicle v)
    {
        if (v.Broken && !v.Destroyed && v.Definition.Explosion is not null)
            Hurt(world, v, Vehicle.BurnShare * v.Definition.Health * world.TickSeconds, DamageCause.Burn);
    }

    /// <summary>
    /// How long a destroyed vehicle burns (seconds of game time; engine choice).
    /// </summary>
    const float BurnSeconds = 180;

    /// <summary>
    /// <paramref name="v"/> is destroyed: it blows up (<see cref="VehicleBlasts"/>), a wreck for good that burns for
    /// <see cref="BurnSeconds"/>, the buildings on its deck lost with it and of its storage only what survives the blast thrown out round it
    /// (<see cref="VehicleSalvage"/>), the fuel in its tanks burnt (its tanks' items stay with the wreck, empty); nobody repairs it, and the
    /// player is told.
    /// </summary>
    void Destroy(World world, Vehicle v)
    {
        v.Destroyed = true;
        v.BurnUntil = world.Tick + (long)(BurnSeconds / world.TickSeconds);
        _salvage.Scatter(world, v);
        (v.Inventories, v.AmmoStore) = ([], null);
        FuelTanks.Spill(v, world.Tick);
        v.Blown = VehicleCargo.Clear(world, v);
        Repairs.Forget(v.Id);
        world.Post(Texts.Tr("{1} is destroyed and can't be repaired.", v.Definition.Text(v.Definition.Name)));
        Listeners.Destroyed(world, v.Id);
        _blasts.Blast(world, this, _physics!, v);
    }

    /// <summary>
    /// Frees <paramref name="v"/>'s body for a push (a blast's, a leg's, a crash's): off its carrier's deck, no longer held, and not held again as parked or
    /// as a building, nor stopped as a broken one, for <see cref="ThrownSeconds"/>.
    /// </summary>
    internal void Loose(World world, Vehicle v)
    {
        VehicleLoads.LetGo(_physics!, v);
        Hold(v, false);
        v.StillTicks = 0;
        v.ThrownUntil = world.Tick + (long)(ThrownSeconds / world.TickSeconds);
    }

    /// <summary>
    /// Lets go the held vehicles <paramref name="v"/> is about to crash into, going as <paramref name="motion"/> has it, and those these are pushed
    /// into at once, so that they give way and take their share: a held body is a wall to the physics, and once a contact shows, the other has
    /// stopped dead at it. A touch too soft for a crash leaves them held, so that a parked one stays put in a jostling convoy. Cargo on a
    /// closed deck stays with its carrier.
    /// </summary>
    void Ram(World world, Vehicle v, in BepuPhysics.BodyVelocity motion)
    {
        float ahead = RamTicks * world.TickSeconds, reach = Extent(v), speed = motion.Linear.Length() + reach * motion.Angular.Length();
        float mine = VehicleCrashes.LeastSpeed(v.Definition, world.TickSeconds);
        foreach (var other in _vehicles)
        {
            if (!other.Held || other.Paused || other.Carrier is not null || other.Tilt is not null || other.Under == v.Id.Value) continue;

            float least = MathF.Min(mine, VehicleCrashes.LeastSpeed(other.Definition, world.TickSeconds)), near = reach + Extent(other) + speed * ahead;
            if (speed < least || Vector3.DistanceSquared(v.Position, other.Position) > near * near) continue;
            if (MathF.Max(_physics!.Closing(v, motion, other, ahead), WalkerLegs.Closing(other, v, motion, ahead, _physics)) < least) continue;
            if (!_physics.Tiles.Covered(other.Position, other.Definition.Radius + TileMargin)) continue;

            Loose(world, other);
            other.Crash.Stood(other.Rotation);
            Ram(world, other, new BepuPhysics.BodyVelocity(motion.Linear));
        }

        static float Extent(Vehicle v)
        {
            float most = v.Definition.Size.Length() / 2;
            foreach (var box in v.Definition.Boxes) most = MathF.Max(most, box.Centre.Length() + box.Size.Length() / 2);
            return v.Definition.Walker is { } walker ? MathF.Max(most, WalkerLegs.Reach(v, walker)) : most;
        }
    }

    /// <summary>
    /// How many ticks before it is run into a held vehicle is let go: the one under way, and one for a contact made ahead of the touch.
    /// </summary>
    const int RamTicks = 2;

    /// <summary>
    /// How far over the bare ground a falling body's underside must be for it to fall on without its scene (units): there it stops, on the terrain as near as the eye tells.
    /// </summary>
    const float FallClear = 10;

    /// <summary>
    /// How long a push's motion is a body's own (seconds).
    /// </summary>
    const float ThrownSeconds = 10;

    /// <summary>
    /// The water's damage to a ground vehicle, per second: none while its wheels' bottoms are less than their diameter under
    /// the water, from <see cref="FloodLeast"/> there rising evenly to <see cref="FloodMost"/> at <see cref="FloodDeepest"/> diameters and on.
    /// </summary>
    const float FloodLeast = 1, FloodMost = 1000, FloodDeepest = 10;

    /// <summary>
    /// The water's damage a second to a walker (or a body without wheels) whose whole body is just under it; deeper, it rises to
    /// <see cref="FloodMost"/> at <see cref="FloodDeepest"/> of its body's heights over its top.
    /// </summary>
    const float CabinFlood = 30;

    /// <summary>
    /// A ground vehicle in water deeper than its wheels are high takes the water's damage for the tick: the depth over its wheels' bottoms on
    /// average, in their average diameters. A walker's legs stand in the water unharmed: it is hurt only with its body under.
    /// </summary>
    void Flood(World world, Vehicle v)
    {
        var d = v.Definition;
        if (d.Medium != VehicleMedium.Ground || v.Destroyed) return;

        // One on legs, or lying on its body: only with its whole body under the water, by how far over its top the water stands.
        if (d.Walker is not null || d.Wheels.Count == 0)
        {
            float over = WorldWater.Height - (v.Position.Y + MathF.Abs(Vector3.Transform(Vector3.UnitY, v.Rotation).Y) * d.Size.Y / 2);
            if (over > 0) Hurt(world, v, (CabinFlood + (FloodMost - CabinFlood) * MathF.Min(1, over / (FloodDeepest * d.Size.Y))) * world.TickSeconds, DamageCause.Flood);
            return;
        }

        float depth = 0, diameter = 0;
        for (int w = 0; w < d.Wheels.Count; w++)
        {
            var wheel = d.Wheels[w];
            var bottom = wheel.Mount - Vector3.UnitY * (wheel.Travel - v.Wheels[w].Compression + wheel.Radius);
            depth += WorldWater.Height - (v.Position + Vector3.Transform(bottom, v.Rotation)).Y;
            diameter += 2 * wheel.Radius;
        }

        float share = depth / diameter;
        if (share < 1) return;

        float rate = FloodLeast + (FloodMost - FloodLeast) * (MathF.Min(share, FloodDeepest) - 1) / (FloodDeepest - 1);
        Hurt(world, v, rate * world.TickSeconds, DamageCause.Flood);
    }

    /// <summary>
    /// Whether a hull that beaches (<see cref="WaterHull.Beaches"/>) touches the ground: the terrain within <see cref="GroundTouch"/> of a point of
    /// its body box's bottom (its corners, edge middles and middle). Its move ends when it comes to touch it, not while it leaves the shore it
    /// touched.
    /// </summary>
    static bool Aground(World world, Vehicle v) => v.Definition is { Medium: VehicleMedium.Water, Hull.Beaches: true } && Grounded(world, v);

    /// <summary>
    /// Whether the vehicle may be recovered (its menu's Recover): a ground vehicle tilted past <see cref="VehicleRecovery.GroundTilt"/>
    /// (one with a deck never: what stands on it would be left in the air; a walker only once it is down: on its feet it leans with the
    /// hillside), a water vehicle that touches the ground or is tilted as
    /// far (capsized), an air vehicle
    /// on the ground tilted past <see cref="VehicleRecovery.AirTilt"/>. A wreck never. A hull counts as tilted once it has lain so for
    /// <see cref="HullSea.CapsizeSeconds"/>: rolling on the waves it passes through that tilt.
    /// </summary>
    internal static bool Recoverable(World world, Vehicle v) => !v.Destroyed && v.Definition.Medium switch
    {
        VehicleMedium.Water => Grounded(world, v) || HullSea.Capsized(v, world.TickSeconds),
        VehicleMedium.Air => !v.Airborne && VehicleRecovery.Tilted(v.Rotation, VehicleRecovery.AirTilt),
        _ => v.Definition.Deck is null && (v.Walk is { } walk ? walk.Fallen : VehicleRecovery.Tilted(v.Rotation, VehicleRecovery.GroundTilt)),
    };

    /// <summary>
    /// Whether a water vehicle lies on the ground, standing: any hull's, one that beaches on purpose too. Its menu
    /// then offers Recover.
    /// </summary>
    static bool Stranded(World world, Vehicle v) =>
        v.Definition.Medium == VehicleMedium.Water && v.GroundSpeed <= VehicleExits.ExitSpeed && v.Route.Goal is null && Grounded(world, v);

    /// <summary>
    /// Whether the terrain is within <see cref="GroundTouch"/> of a point of the body box's bottom (its corners, edge middles and middle).
    /// </summary>
    internal static bool Grounded(World world, Vehicle v)
    {
        var d = v.Definition;
        var half = d.Size / 2;
        for (int i = -1; i <= 1; i++)
        {
            for (int k = -1; k <= 1; k++)
            {
                var at = v.Position + Vector3.Transform(new Vector3(i * half.X, -half.Y, k * half.Z), v.Rotation);
                if (world.Walkability.TerrainHeight(at.X, at.Z) >= at.Y - GroundTouch) return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the driver is out of the world's step (its zone asleep): the vehicle waits for it.
    /// </summary>
    static bool DriverAway(World world, Vehicle v) =>
        !v.Driver.IsNone && world.Characters.TryResolveNext(v.Driver, out int slot) && world.Characters.Next[slot].Dormant;

    void Hold(Vehicle v, bool held, bool pause = false, long tick = 0)
    {
        if (held == v.Held) return;

        var body = _physics!.Simulation.Bodies[v.Body];
        if (held)
        {
            (v.Kept, v.KeptAt) = (pause ? body.Velocity : null, tick);
            body.Velocity = default;
            body.BecomeKinematic();
            // A fallen walker's legs wait as their state, without bodies; its step makes them again.
            if (v.Limbs is { } limbs)
            {
                limbs.Remove(_physics);
                v.Limbs = null;
                if (!pause && v.Walk is { } walk)
                    for (int i = 0; i < walk.Legs.Length; i++) (walk.Legs[i].UpperMotion, walk.Legs[i].LowerMotion) = (default, default);
            }
        }
        else
        {
            body.SetLocalInertia(VehiclePhysics.InertiaOf(v.Definition, v.Mass));
            v.BodyMass = v.Mass;
            if (v.Kept is { } kept) body.Velocity = kept;
            else if (v.Walk is { Fallen: false, Toppling: false } walk) WalkerDynamics.Rest(walk);

            v.Kept = null;
        }

        v.Held = held;
    }

    /// <summary>
    /// The drive's power now, in watts: an engine's own; a manual one's the work of its driver and of every other
    /// rider of a walking seat, each by its own strength (0 with nobody at it).
    /// </summary>
    static float Watts(World world, Vehicle v)
    {
        var d = v.Definition;
        if (d.Power.Source == PowerSource.Engine) return d.Power.Watts;

        float watts = 0;
        for (int s = 0; s < v.Riders.Length; s++)
        {
            if (s != d.DriverSeat && !d.Seats[s].Walks || v.Passive[s]) continue;
            if (world.Characters.TryResolveNext(v.Riders[s], out int slot)) watts += d.Power.WattsFor(world.Characters.Cold(slot)?.Stats?.Strength ?? 0);
        }

        return watts;
    }

    /// <summary>
    /// How far beside the body a rider thrown from an open seat in a rollover starts (units), and how fast it is pushed out from the body and up
    /// (units per second) on the motion the body has there.
    /// </summary>
    const float RollGap = 3, RollPush = 15, RollLift = 10;

    /// <summary>
    /// A rider that is gone, dead or carried off leaves its seat at once (a gone one's seat is freed); one who is down stays where it sits
    /// (<see cref="VehicleRiders.KeepsDown"/>; out of a walking seat it leaves too) and does
    /// nothing there, as an animal (<see cref="Vehicle.Passive"/>). One in an open seat
    /// (<see cref="SeatDefinition.Secured"/>) is thrown out once the vehicle rolls past its side, one who is down there already past
    /// <see cref="VehicleRiders.LimpTilt"/> (<see cref="Roll"/>); every other rider of a vehicle
    /// that broke or lies overturned (<see cref="VehicleRiders.Usable"/>) stays seated while it still slides or tumbles and gets out once it is
    /// slower than <see cref="VehicleExits.ExitSpeed"/>. One in a fight gets out once it may (<see cref="VehicleExits.MayLeave"/>: the vehicle slow
    /// and the rider past its boarding grace), but one who works a weapon station (<see cref="Vehicle.Mans"/>) fights from it, and one whose
    /// vehicle is told to keep out of fights (<see cref="VehicleCombat.Kept"/>) stays. One the chooser started on another job
    /// of its list gets out so too. One who may not fight where it sits (<see cref="VehicleRiders.MayFight"/>: a busy driver, one shut in without a crossbow
    /// while the vehicle is under way) stops fighting. One not the player's who comes to in its seat gets out once it may.
    /// </summary>
    void CheckRiders(World world, Vehicle v)
    {
        var table = world.Characters;
        bool wrecked = !VehicleRiders.Usable(v) && v.GroundSpeed <= VehicleExits.ExitSpeed && !v.Airborne;
        bool upturned = VehicleRiders.Upturned(v), tilted = VehicleRiders.Tilted(v);
        for (int s = 0; s < v.Riders.Length; s++)
        {
            if (v.Riders[s].IsNone) continue;

            bool found = table.TryResolveNext(v.Riders[s], out int slot);
            var cold = found ? table.Cold(slot) : null;
            bool mine = cold is { Riding: { } r, CarriedBy.IsNone: true } && r.Vehicle == v.Id && r.Seat == s && table.Next[slot].Alive;
            bool down = mine && cold!.Medical is { Incapacitated: true };
            bool seated = mine && (!down || cold!.Medical is { Dead: false } && VehicleRiders.KeepsDown(v, s));
            var place = v.Definition.Seats[s];
            if (seated) Settle(world, v, s, cold!);
            if (seated && !place.Secured && Swamped(world, v, s, slot, cold!)) continue;
            if (seated && !place.Secured && (upturned || down && tilted))
            {
                Roll(world, v, s, slot, cold!);
                continue;
            }

            // A fight it may no longer go on with from its seat (its vehicle set off) ends: it starts none there either.
            if (seated && !down && cold!.InCombat && table.Next[slot].Task == (byte)Movement.CharacterTask.Attack && !VehicleRiders.MayFight(world, cold))
                Ai.TaskStart.Stand(table, slot);

            bool gunner = v.Mans(s);
            // One whose list has a job to do elsewhere (not its seat's) gets out for it as for a fight, once it may.
            bool called = seated && !down && cold!.Running is { Source: Ai.TaskSource.Job, Implicit: false } job && job.Row != VehicleSeatJobs.Type;
            bool fights = seated && !down && cold!.InCombat && !gunner && !VehicleCombat.Kept(v);
            if (fights && v.Steers(s)) VehicleWater.Stop(v);
            // Nobody gets out to fight or for a job while the driver is after an order, the combat AI's included (MayLeave).
            bool leaves = (called || fights) && VehicleExits.MayLeave(world, v, s, ordered: false);
            bool stays = !wrecked && seated && !leaves;
            if (stays) continue;

            // Out of one in the air (dead): it falls from its seat.
            int own = found && cold?.Riding?.Vehicle == v.Id ? slot : -1;
            var why = !mine ? LeaveReason.Gone : !seated ? LeaveReason.Down : !leaves ? LeaveReason.Wrecked : called ? LeaveReason.Job : LeaveReason.Fight;
            if (own >= 0 && v.Aloft) Drop(world, v, s, own, cold!, why);
            else VehicleRiders.Leave(world, v, s, own, why);
        }
    }

    /// <summary>
    /// What the rider of <paramref name="seat"/> is there now: whether it does anything from it (<see cref="Vehicle.Passive"/>; the last who
    /// drove going down drops the goal, and one not the player's who comes to gets out once it may) and whether the seat keeps the weather off
    /// it (<see cref="VehicleShelter"/>; a component may have closed or opened it).
    /// </summary>
    void Settle(World world, Vehicle v, int seat, CharacterCold cold)
    {
        var place = v.Definition.Seats[seat];
        VehicleShelter.Set(world, v, seat, v.Riders[seat], place is { Sheltered: true, Walks: false });
        bool passive = !VehicleRiders.Acts(cold);
        VehicleRiders.Rest(cold, cold.Medical is { Incapacitated: true } && VehicleRiders.KeepsDown(v, seat));
        if (passive == v.Passive[seat]) return;

        v.Passive[seat] = passive;
        if (passive && v.Definition.Drives(seat) && v.Driver.IsNone) v.Route.Set(null);
        if (!passive && !cold.IsPlayer) Exits.Hold(world, v.Riders[seat], v, null);
    }

    public void HitResolved(World world, in Combat.CombatHit hit) => Sieges.Collateral(world, hit);

    public void HitLanding(World world, ref Combat.PendingHit hit)
    {
        VehicleSieges.Shut(world, ref hit);
        if (!hit.Cancelled) VehicleRiders.Crossfire(world, ref hit);
    }

    /// <summary>
    /// Whether a fighter may take on a target (the engine's ask, on any thread): while a station's operator chooses its target, only one of
    /// its stations can bear on (<see cref="VehicleWeapons.Bearable"/>); else not a rider who may not fight where it sits
    /// (<see cref="VehicleRiders.MayFight"/>).
    /// </summary>
    public bool Allows(World world, in Combat.EngageAsk ask)
    {
        if (_weapons.Bearable(world, ask) is { } bearable) return bearable;
        if (!world.Characters.TryResolveNext(ask.Attacker, out int slot) || world.Characters.Cold(slot) is not { } cold) return true;

        // A target choice of one at a weapon station is the station's (the game's turret choice asks in the operator's name): a driver
        // starts no fight of its own, so no other choice of its comes here while it drives.
        return ask.Kind == Meitou.Simulation.Combat.EngageKind.Choice && cold.Riding is { } seat && Find(seat.Vehicle) is { } v && v.Mans(seat.Seat)
            || VehicleRiders.MayFight(world, cold);
    }

    internal FlightFalls Falls { get; } = new();

    /// <summary>
    /// The rider of <paramref name="seat"/> leaves an air vehicle in the air: out of its seat and
    /// clear of the frame, beside the body on its seat's side at the seat's height, down for the crashes'
    /// <see cref="CrashDefinition.ThrownSeconds"/>, its ragdoll moving on as the vehicle moved, pushed out from it and up a little (as one
    /// thrown in a rollover), and hurt by the fall when it lands (<see cref="FlightFalls"/>); <paramref name="why"/> it left.
    /// </summary>
    internal void Drop(World world, Vehicle v, int seat, int slot, CharacterCold cold, LeaveReason why)
    {
        var place = v.Definition.Seats[seat];
        float side = place.Side == 0 ? -1 : place.Side;
        var at = v.Position + Vector3.Transform(place.Position with { X = side * (v.Definition.Size.X / 2 + RollGap) }, v.Rotation);
        var away = Vector3.Transform(new Vector3(side, 0, 0), v.Rotation) with { Y = 0 };
        var fling = v.Velocity + (away.LengthSquared() > NoDirectionSquared ? Vector3.Normalize(away) : Vector3.UnitX) * RollPush + new Vector3(0, RollLift, 0);
        var id = world.Characters.IdOf(slot);
        VehicleRiders.Throw(world, v, seat, slot, cold, at, fling, FlightFalls.Down(world, at, fling.Y, v.Definition.Crashes.ThrownSeconds), why);
        Falls.Add(world, id, at, fling.Y);
    }

    /// <summary>
    /// The water as <paramref name="v"/>'s riders meet it: a hull's with its share of the waves (as its own forces read it), flat at the world's
    /// level for anything else.
    /// </summary>
    HullSea.Water WaterOf(World world, Vehicle v) =>
        v.Definition.Medium == VehicleMedium.Water ? HullSea.For(v, Waves, world.Tick, world.TickSeconds) : HullSea.Water.Flat;

    /// <summary>
    /// Whether the rider of open seat <paramref name="seat"/> was taken out by the water (<see cref="VehicleRiders.Covered"/>): under it long
    /// enough, it is released beside the body at its seat as a ragdoll moving as the body moved it there (no push), down for the crashes'
    /// <see cref="CrashDefinition.ThrownSeconds"/>; the water does the rest.
    /// </summary>
    bool Swamped(World world, Vehicle v, int seat, int slot, CharacterCold cold)
    {
        var place = v.Definition.Seats[seat];
        var at = v.Position + Vector3.Transform(place.Position, v.Rotation);
        if (!VehicleRiders.Covered(world, v.Covered, seat, at, WaterOf(world, v).At(at.X, at.Z).Height, VehicleRiders.SeatedCover)) return false;

        float side = place.Side == 0 ? -1 : place.Side;
        var start = v.Position + Vector3.Transform(place.Position with { X = side * (v.Definition.Size.X / 2 + RollGap) }, v.Rotation);
        start.Y = MathF.Max(start.Y, world.Walkability.TerrainHeight(start.X, start.Z));
        var body = _physics!.Simulation.Bodies[v.Body];
        var motion = v.Held ? Vector3.Zero : body.Velocity.Linear + Vector3.Cross(body.Velocity.Angular, at - body.Pose.Position);
        Lost(world, v, slot);
        VehicleRiders.Release(world, v, seat, slot, cold, start, motion, v.Definition.Crashes.ThrownSeconds);
        return true;
    }

    /// <summary>
    /// Throws the rider of open seat <paramref name="seat"/> out of a vehicle rolling over: from <see cref="RollStart"/>,
    /// down for the crashes' <see cref="CrashDefinition.ThrownSeconds"/>, its ragdoll flung on at the body's motion there pushed out from the
    /// body and up.
    /// </summary>
    void Roll(World world, Vehicle v, int seat, int slot, CharacterCold cold)
    {
        var at = RollStart(world, v, seat);
        var away = at - v.Position;
        away.Y = 0;
        var outward = away.LengthSquared() > NoDirectionSquared ? Vector3.Normalize(away) : Vector3.UnitX;

        var body = _physics!.Simulation.Bodies[v.Body];
        var motion = body.Velocity.Linear + Vector3.Cross(body.Velocity.Angular, at - body.Pose.Position);
        var fling = motion + outward * RollPush + new Vector3(0, RollLift, 0);
        Lost(world, v, slot);
        VehicleRiders.Throw(world, v, seat, slot, cold, at, fling, FlightFalls.Down(world, at, fling.Y, v.Definition.Crashes.ThrownSeconds), LeaveReason.Thrown);
    }

    /// <summary>
    /// A balanced vehicle tilted past its fall tilt is down (<see cref="Vehicle.Down"/>): its riders are thrown to its low side, their
    /// ragdolls moving on as it moved at their seats, down for the crashes' <see cref="CrashDefinition.ThrownSeconds"/> and hurt by its speed
    /// (<see cref="VehicleCrashes.Fall"/>).
    /// </summary>
    void Tip(World world, Vehicle v)
    {
        if (v.Definition.Balance is not { } balance || v.Down || !VehicleBalance.Fallen(v.Definition, v.Rotation)) return;

        v.Down = true;
        var body = _physics!.Simulation.Bodies[v.Body];
        var low = Vector3.Transform(Vector3.UnitY, v.Rotation) with { Y = 0 };
        low = low.LengthSquared() > NoDirectionSquared ? Vector3.Normalize(low) : Vector3.UnitX;
        for (int s = 0; s < v.Riders.Length; s++)
        {
            if (!world.Characters.TryResolveNext(v.Riders[s], out int slot) || world.Characters.Cold(slot) is not { Riding: { } riding } cold
                || riding.Vehicle != v.Id) continue;

            var at = v.Position + Vector3.Transform(v.Definition.Seats[s].Position, v.Rotation) + low * (v.Definition.Size.X / 2 + RollGap);
            at.Y = MathF.Max(at.Y, world.Walkability.GroundHeight(at.X, at.Z, at.Y));
            var fling = v.Held ? Vector3.Zero : body.Velocity.Linear + Vector3.Cross(body.Velocity.Angular, at - body.Pose.Position);
            Lost(world, v, slot);
            _crashes.Fall(world, v, balance, slot, cold, v.GroundSpeed);
            VehicleRiders.Throw(world, v, s, slot, cold, at, fling, FlightFalls.Down(world, at, fling.Y, v.Definition.Crashes.ThrownSeconds), LeaveReason.Tip);
        }
    }

    /// <summary>
    /// The character in <paramref name="slot"/> is thrown from <paramref name="v"/> (out of its seat or off its feet on its deck) while it
    /// is on its way: the order ends, its column's too, an air vehicle hovers where it is, and the player is
    /// told when the character or the driver is theirs. Nothing for a vehicle going nowhere or driven by the combat AI. Called before the character leaves.
    /// </summary>
    internal void Lost(World world, Vehicle v, int slot)
    {
        // Under the combat AI the vehicle fights on: stopping there for a rider would give the vehicle up to the enemies. A player's order
        // stops for it, attacked or not.
        if (v.Route.Goal is null && v.Route.Final is null || v.Route.Tactic is not null || v.Combat is { Engaged: true } or { Homing: true }) return;

        var table = world.Characters;
        bool players = table.Cold(slot) is { IsPlayer: true }
            || table.TryResolveNext(v.Driver, out int driver) && table.Cold(driver) is { IsPlayer: true };
        string name = table.Cold(slot)?.Name ?? "";
        bool convoy = Halt(world, v, "rider thrown");
        v.Route.Halt(v);
        if (v.Flight is { Airborne: true, Phase: not FlightPhase.Falling } f)
            (f.Target, f.Landing, f.Spot, f.Phase, f.Station, f.Yaw) = (null, false, null, FlightPhase.Hover, v.Position, v.Yaw);
        if (!players) return;

        world.Post(convoy
            ? Texts.Tr("The convoy stopped: {1} was thrown from {2}.", name, v.Definition.Text(v.Definition.Name))
            : Texts.Tr("{1} was thrown from {2}: it stopped.", name, v.Definition.Text(v.Definition.Name)));
    }

    /// <summary>
    /// Where a rider thrown in a rollover starts: beside the body at its seat's height, on the seat's side, else the other side, the front or the
    /// back, the first over ground it could stand on (not in a rock or a tree's hole: ragdolls meet no foliage, as the original's), never under
    /// the ground; the seat's side when none is.
    /// </summary>
    static Vector3 RollStart(World world, Vehicle v, int seat)
    {
        var d = v.Definition;
        var place = d.Seats[seat];
        float side = d.Size.X / 2 + RollGap, end = d.Size.Z / 2 + RollGap, y = place.Position.Y;
        Span<Vector3> tries =
        [
            new(place.Side * side, y, place.Position.Z), new(-place.Side * side, y, place.Position.Z), new(0, y, end), new(0, y, -end),
        ];

        var walk = world.Walkability;
        foreach (var local in tries)
        {
            var at = v.Position + Vector3.Transform(local, v.Rotation);
            if (walk.TryStand(at.X, at.Z, v.Position.Y, out float ground)) return at with { Y = MathF.Max(at.Y, ground) };
        }

        var first = v.Position + Vector3.Transform(tries[0], v.Rotation);
        return first with { Y = MathF.Max(first.Y, walk.GroundHeight(first.X, first.Z, first.Y)) };
    }

    /// <summary>
    /// After the step: a vehicle on a closed deck put where its carrier has it, the body's pose and speed taken back, the riders put at their seats,
    /// those on its deck and its cargo carried and its ramp's plate placed.
    /// </summary>
    void Settle(World world, Vehicle v)
    {
        VehicleLoads.Carry(this, _physics!, v);
        v.Tilt?.Step(_physics!, v, world.TickSeconds);
        var body = _physics!.Simulation.Bodies[v.Body];
        if (Blown(body)) Restore(v, body);

        v.Rotation = body.Pose.Orientation;
        v.Position = body.Pose.Position - Vector3.Transform(v.Definition.CentreOfMass, v.Rotation);
        if (!v.Paused)
        {
            v.Speed = Vector3.Dot(body.Velocity.Linear, v.Forward);
            v.GroundSpeed = new Vector2(body.Velocity.Linear.X, body.Velocity.Linear.Z).Length();
            v.Velocity = body.Velocity.Linear;
        }

        var touch = _physics.TakeTouch(v.Body);
        v.Touching = touch.Touched;
        v.TouchingVehicle = touch.Vehicle;
        // A standing walker's bounce and sway are its gait's, not crashes: only what was done to it counts.
        bool walking = v.Walk is { Toppling: false, Fallen: false };
        // A standing walker's turn is set on rails as its gait is: its seats are read with the body's motion alone.
        if (walking) _crashes.Step(world, this, v, body.Velocity.Linear - v.Walk!.Own, touch, walking);
        else _crashes.Step(world, this, v, body.Velocity.Linear, body.Velocity.Angular, body.Pose.Orientation, touch);
        if (RouteTrace.On && (v.Definition.Balance is not null || Stability.Across(v.Tip) is not null) && !v.Held) RouteTrace.Balance(v, world.Tick);
        if (RouteTrace.On && v.Walk is { } gait && !v.Held) RouteTrace.Walk(v, gait, world.Tick);
        VehicleRiders.Track(world, v);

        // Not the walkers: they are put at their places before the tick's animation (VehicleWalkers), so that it sees them move.
        for (int s = 0; s < v.Riders.Length; s++)
            if (!v.Definition.Seats[s].Walks && world.Characters.TryResolveNext(v.Riders[s], out int slot)) VehicleRiders.Keep(world, v, s, slot);

        VehicleDecks.Carry(world, v, body.Velocity, body.Pose.Position, world.TickSeconds, WaterOf(world, v));
        VehicleCargo.Carry(world, v);
        Plate(v, body);
    }

    /// <summary>
    /// Whether the solver left a body with a pose or a velocity that is no number, or a speed or spin no vehicle comes near (three vehicles
    /// squeezed together flew off at millions of units a second): its speed then reached for every ground tile of the world and the tick
    /// never ended (a car crawling over rocks hung the game).
    /// </summary>
    static bool Blown(BepuPhysics.BodyReference body) =>
        !float.IsFinite(body.Pose.Position.LengthSquared()) || !float.IsFinite(body.Pose.Orientation.LengthSquared())
        || !(body.Velocity.Linear.LengthSquared() < BlownSpeed * BlownSpeed) || !(body.Velocity.Angular.LengthSquared() < BlownSpin * BlownSpin);

    /// <summary>
    /// The speed (units a second, 1 km/s) and spin (radians a second) past which a body counts as broken by the solver (<see cref="Blown"/>).
    /// </summary>
    const float BlownSpeed = 10000, BlownSpin = 200;

    /// <summary>
    /// Puts <paramref name="v"/> back if its body or a fallen walker's leg broke (<see cref="Blown"/>), the legs to be locked anew as they last lay.
    /// Round every physics step and not once a tick: Bepu's tree overflows the stack on a body that is no number, which ends the game without a word
    /// in its log.
    /// </summary>
    void Mend(Vehicle v)
    {
        var body = _physics!.Simulation.Bodies[v.Body];
        bool blown = Blown(body);
        if (v.Limbs is { } limbs && v.Walk is { } walk && (blown || limbs.Any(_physics, Blown)))
        {
            if (!blown) Console.Error.WriteLine($"vehicles  {v.Definition.Id} {v.Id.Value}: a leg's body broke; made again at {v.Position}");
            limbs.Remove(_physics);
            v.Limbs = null;
            for (int i = 0; i < walk.Legs.Length; i++) walk.Legs[i].Jointed = false;
        }

        if (blown) Restore(v, body);
    }

    /// <summary>
    /// Puts a body the solver broke (<see cref="Blown"/>) back where the vehicle was a tick ago, standing still, and logs what it had.
    /// </summary>
    static void Restore(Vehicle v, BepuPhysics.BodyReference body)
    {
        Console.Error.WriteLine($"vehicles  {v.Definition.Id} {v.Id.Value}: its body broke (position {body.Pose.Position}, velocity {body.Velocity.Linear}, "
            + $"spin {body.Velocity.Angular}); put back at {v.Position}, speed {v.Speed:0.0}, touching {v.Touching}, input {v.Input}");
        body.Pose = new BepuPhysics.RigidPose(v.Position + Vector3.Transform(v.Definition.CentreOfMass, v.Rotation), v.Rotation);
        body.Velocity = default;
    }

    /// <summary>
    /// The ramps' plates in the physics scene where they are drawn now, moving with the body: the other vehicles drive up them and are swept by
    /// them.
    /// </summary>
    void Plate(Vehicle v, BepuPhysics.BodyReference body)
    {
        var motion = body.Velocity;
        for (int i = 0; i < v.Ramps.Length; i++)
        {
            var state = v.Ramps[i];
            if (VehicleRamps.PlateBox(v, i) is { } plate)
            {
                var moving = new BepuPhysics.BodyVelocity(motion.Linear + Vector3.Cross(motion.Angular, plate.Centre - body.Pose.Position), motion.Angular);
                _physics!.SetPlate(ref state.Plate, v.Id.Value, plate.Size, new BepuPhysics.RigidPose(plate.Centre, plate.Rotation), moving);
            }

            // The ramp's gate, a box of the same kind: it closes the deck's gap to the other vehicles while it stands.
            if (VehicleRamps.GateBox(v, i) is { } gate)
            {
                var moving = new BepuPhysics.BodyVelocity(motion.Linear + Vector3.Cross(motion.Angular, gate.Centre - body.Pose.Position), motion.Angular);
                _physics!.SetPlate(ref state.Gate, v.Id.Value, gate.Size, new BepuPhysics.RigidPose(gate.Centre, gate.Rotation), moving);
            }
        }
    }

    /// <summary>
    /// The tick's commands with the riders' orders taken out (see <see cref="VehicleOrders.Take"/>); serial, the table in its inputs phase.
    /// </summary>
    public IReadOnlyList<SimCommand> Take(World world, IReadOnlyList<SimCommand> commands) => Orders.Take(world, commands);

    /// <summary>
    /// The world is the running one; one loaded from a save has its fuel items and tanks put right (<see cref="Settle"/>), and its vehicles whose
    /// models have changed since (<see cref="VehicleFitting.Lift"/>).
    /// </summary>
    public void Ready(World world, bool fromSave)
    {
        _world = world;
        FoliagePosts.Forget();
        if (fromSave) Settle(world);
        VehicleCargo.Settle(world, _vehicles, _strays);
        if (fromSave && _vehicles.Count > 0) VehicleFitting.Lift(world, _physics!, _vehicles, Paths(world).TerrainAt);
        _straysDue = world.Tick + StrayTicks;
    }

    /// <summary>
    /// The deck buildings of the saved vehicles that were dropped (<see cref="Restore"/>), and the tick they are cleared at. Not at once: the game
    /// has put the save's buildings into the navmesh before the first tick, and takes one out only when a snapshot had it.
    /// </summary>
    readonly List<string> _strays = [];
    long _straysDue;
    const int StrayTicks = 30;

    void ClearStrays(World world)
    {
        if (_strays.Count == 0 || world.Tick < _straysDue) return;

        // One another vehicle's deck has taken meanwhile stays that one's.
        int cleared = VehicleCargo.Clear(world, [.. _strays.Where(id => world.Buildings.Find(id) is { Carried: null })]).Count;
        _strays.Clear();
        if (cleared > 0) Console.WriteLine($"vehicles  {cleared} buildings cleared that stood on the decks of vehicles no mod has any more");
    }

    /// <summary>
    /// The fuel items (<see cref="FuelItems.Settle"/>) and tanks (<see cref="FuelTanks.Settle"/>) of a loaded world put right where a mod reaches
    /// them: in the characters' inventories and bags, the vehicles' storages and components, the machines' storages and on the ground (a changed
    /// item no longer counts as read from its zone's list, so its zone is written again with it). Not reached: a town's containers, which come
    /// with the town (its shops sell full units whatever lies in them), what another mod keeps in containers of its own, and a machine's inputs,
    /// which hold a count of units, not items.
    /// </summary>
    internal void Settle(World world)
    {
        var table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
            if (table.Cold(slot)?.Inventory is { } carried) Settle(world, carried);
        foreach (var v in _vehicles)
        {
            foreach (var storage in v.Inventories) Settle(world, storage);
            Settle(world, v.Components);
        }
        foreach (var machine in world.Machines.All)
            if (machine.Storage is { } storage) Settle(world, storage);
        foreach (var lying in world.GroundItems.All)
            if (Settle(world, lying.Item)) lying.Item.Saved = null;
    }

    void Settle(World world, Items.Inventory inventory)
    {
        foreach (var item in inventory.All()) Settle(world, item);
    }

    bool Settle(World world, Items.ItemInstance item) => Fuels.ContainsKey(item.Record) ? FuelItems.Settle(item)
        : _components.TryGetValue(item.Record, out var c) && c.Holds > 0
            && FuelTanks.Settle(item, FormattableString.Invariant($"tank {world.Tick}.load.{_settled++}"));

    /// <summary>
    /// The tanks <see cref="Settle(World)"/> has looked at, which keeps their marks apart.
    /// </summary>
    int _settled;

    /// <summary>
    /// Who came into the world since the last tick (a squad of the save the game kept stored till now): their items are put right at the next.
    /// </summary>
    readonly List<CharacterId> _came = [];

    public void Loaded(World world, in Bodies.CharacterLoaded notice) => _came.Add(notice.Character);

    void SettleCame(World world)
    {
        foreach (var id in _came)
            if (world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot)?.Inventory is { } carried) Settle(world, carried);
        _came.Clear();
    }

    public Locks.Fixture? Container(World world, string site) =>
        VehicleInventories.Find(world, site) ?? VehicleAmmo.Find(world, site) ?? VehicleComponents.Find(world, site);

    /// <summary>
    /// Why <paramref name="item"/> may not be installed into <paramref name="slot"/> of vehicle <paramref name="vehicle"/> now, in
    /// the player's language, or null when it may: the vehicle there and neither a wreck nor under way, the slot its own, the
    /// item a component of the slot's kind and size that the slot's own rule lets in. A taken slot is no reason: what is in
    /// it comes out for the new one. Every way a component is installed asks this (<see cref="InstallComponent"/>; a drop on
    /// the vehicle window's slot, <see cref="Refuses"/>). Only reads.
    /// </summary>
    public string? Refusal(VehicleId vehicle, string slot, Items.ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(item);
        return Find(vehicle) is { } v ? VehicleFitting.Refusal(this, v, slot, item) : Texts.Tr("The vehicle is gone.");
    }

    /// <summary>
    /// <paramref name="v"/> no longer works or moves (a required component gone, no power, no fuel): its goal is dropped, and its convoy stops by
    /// <see cref="VehicleConvoys.Check"/>.
    /// </summary>
    internal static void Stopped(Vehicle v) => v.Route.Set(null);

    public bool Reaches(World world, int slot, string site) => VehicleReach.Reaches(world, this, slot, site);

    public IReadOnlyList<Items.ContainerSection> Sections(World world, string site) =>
        VehicleComponents.Of(this, site) is { } v ? VehicleComponents.Sections(v.Definition) : [];

    /// <summary>
    /// The engine's name of a container's main grid in an ask.
    /// </summary>
    const string MainGrid = "main";

    /// <summary>
    /// The rule of a vehicle's containers for a move by hand, by one who reaches them (<see cref="VehicleReach"/>). A components inventory's
    /// slots: what goes in is what <see cref="Refusal"/> lets in, and nothing comes out of a vehicle under way. A main grid: the ammo store
    /// takes only ammunition, a storage only what it is for (<see cref="InventoryDefinition.Only"/>). Another mod's container, and a move
    /// already refused, are left as they are.
    /// </summary>
    public string? Refuses(World world, in Items.ContainerSectionAsk ask)
    {
        if (ask.Refusal is not null) return ask.Refusal;
        if (VehicleReach.TooFar(world, this, ask) is { } far) return far;
        if (ask.Section.Name == MainGrid) return ask.Use == Items.StorageUse.Put ? Unsuited(ask.Site, ask.Item.Record) : null;
        if (VehicleComponents.Of(this, ask.Site) is not { } v) return null;

        return ask.Use == Items.StorageUse.Take ? VehicleFitting.Locked(v) : VehicleFitting.Refusal(this, v, ask.Section.Name, ask.Item);
    }

    /// <summary>
    /// Why <paramref name="record"/>'s items don't go into the main grid of the container <paramref name="site"/> names (null: they
    /// do, or it is no ammo store and no storage of a vehicle's).
    /// </summary>
    string? Unsuited(string site, string record)
    {
        if (Find(VehicleAmmo.Owner(site)) is { AmmoStore: not null })
            return IsAmmo(record) ? null : Texts.Tr("The ammo store takes only ammunition.");

        return Find(VehicleInventories.Owner(site)) is { Definition.Inventory: { } storage } && !storage.Takes(record)
            ? Texts.Tr("This storage doesn't take that.")
            : null;
    }

    #endregion

    #region Publishing

    /// <summary>
    /// The vehicles as drawn now, the snapshot's extra (<see cref="VehicleViews"/>): always there once the world has published a tick, so
    /// a snapshot without it is a world just made or loaded that tells nothing yet (the notice read in its save, for one).
    /// </summary>
    public object? Publish(World world) =>
        _vehicles.Count == 0 && _cheats.Count == 0 && NoticeRead == 0 && !CharacterSpeeds && ClockSpeed == 1 && Shells.Count == 0 && Shells.Bursts().Length == 0
            ? VehicleViews.None
            : new VehicleViews(Views())
            {
                Cheats = new HashSet<VehicleCheat>(_cheats), NoticeRead = NoticeRead, CharacterSpeeds = CharacterSpeeds, ClockSpeed = ClockSpeed,
                Shells = Shells.Views(), Bursts = Shells.Bursts(),
            };

    VehicleSnapshot[] Views()
    {
        var list = new VehicleSnapshot[_vehicles.Count];
        bool night = Night(_world);
        float daylight = _world is { } w ? SkyLight((float)(w.GameHours % 24), w.Settings.Sunrise, w.Settings.Sunset) : 1;
        for (int i = 0; i < list.Length; i++)
        {
            list[i] = SnapshotOf(_world, _vehicles[i]) with { Night = night, Daylight = daylight };
        }

        return list;
    }

    /// <summary>
    /// A hull's ride on the waves for <c>tools/hullplot.py --sea</c>: its bottom's height and the waves' under its middle over the water's level
    /// (as it reads them, its share in), its pitch and roll (degrees), its screw's immersion, its share of the waves, its speed, its jolt (g),
    /// whether it has waves to read, the sea's roughness (units) and the speed its driver takes it at in that sea (<see cref="SeaFeel.Safe"/>,
    /// what it makes when that does not hold it).
    /// </summary>
    void TraceSea(World world, Vehicle v)
    {
        var forward = v.Forward;
        var right = Vector3.Transform(Vector3.UnitX, v.Rotation);
        float bottom = v.Position.Y - v.Definition.Size.Y / 2 - WorldWater.Height;
        float surface = HullSea.For(v, Waves, world.Tick, world.TickSeconds).At(v.Position.X, v.Position.Z).Height - WorldWater.Height;
        RouteTrace.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"hull-sea {v.Definition.Id}#{v.Id.Value} {world.Tick} {bottom:0.00} {surface:0.00} {MathF.Asin(Math.Clamp(forward.Y, -1, 1)) * 180 / MathF.PI:0.0} {MathF.Asin(Math.Clamp(right.Y, -1, 1)) * 180 / MathF.PI:0.0} {v.Immersion:0.00} {v.SeaShare:0.00} {v.Speed:0.0} {v.Crash.Last:0.00} {(v.WavesCovered ? 1 : 0)} {HullSea.Roughness(v):0.00} {MathF.Min(SeaFeel.Safe(v), v.Makes):0.0}"));
    }

    /// <summary>
    /// Hull <paramref name="v"/>'s room round it, looked at again every <see cref="HullRoom.Every"/> ticks (staggered by its id), and its share
    /// of the sea's waves by it (<see cref="HullSea"/>).
    /// </summary>
    void Calm(World world, Vehicle v)
    {
        VehicleAnchors.Step(world, v, world.TickSeconds);
        if (v.Destroyed) v.Room = float.PositiveInfinity;
        else if ((world.Tick + v.Id.Value) % HullRoom.Every == 0) v.Room = HullRoom.Of(_physics!, v);
        HullSea.Step(v, _vehicles, Orders.Boards(v.Id), world.TickSeconds, Waves, world.Tick);
    }

    /// <summary>
    /// Vehicle <paramref name="id"/> as <see cref="Publish"/> would show it now, or null when there is no such vehicle (for the listeners and
    /// other mods' systems; serial phases).
    /// </summary>
    public VehicleSnapshot? View(World world, VehicleId id)
    {
        ArgumentNullException.ThrowIfNull(world);
        return Find(id) is { } v ? SnapshotOf(world, v) with { Night = Night(world), Daylight = world is null ? 1 : SkyLight((float)(world.GameHours % 24), world.Settings.Sunrise, world.Settings.Sunset) } : null;
    }

    /// <summary>
    /// The lamps' night: the game's daylight factor at its night lamps' limit, as the renderer lights them (and the sight map measures it).
    /// </summary>
    static bool Night(World? world) =>
        world is { } w && WorldLights.DaylightFactor((float)(w.GameHours % 24), w.Settings.Sunrise, w.Settings.Sunset) <= WorldLights.NightDaylightLimit;

    /// <summary>
    /// How light the sky is at <paramref name="hour"/>, 0 to 1: full through the day and a quarter of an hour either side of it, none from an
    /// hour and a half after sunset to as long before sunrise. Not the game's daylight factor, which is none from sunset on with the sky
    /// still light.
    /// </summary>
    internal static float SkyLight(float hour, float sunrise, float sunset)
    {
        if (hour >= sunrise && hour <= sunset) return 1;

        float dark = MathF.Min((hour - sunset + 24) % 24, (sunrise - hour + 24) % 24);
        return Math.Clamp(1 - (dark - 0.25f) / 1.25f, 0, 1);
    }

    VehicleSnapshot SnapshotOf(World? world, Vehicle v)
    {
        var wheels = new WheelView[v.Wheels.Length];
        for (int w = 0; w < wheels.Length; w++)
        {
            var state = v.Wheels[w];
            wheels[w] = new WheelView(state.Steer, state.Spin, v.Definition.Wheels[w].Travel - state.Compression)
            {
                Grounded = state.Grounded,
                Spinning = state.Spinning,
                Ground = state.Ground,
                Forces = state.Forces,
            };
        }

        return new VehicleSnapshot(v.Id, v.Definition, v.Position, v.Rotation, wheels, [.. v.Riders])
        {
            Passive = [.. v.Passive],
            Speed = v.Speed,
            Goal = v.Route.Goal,
            PathLeft = Math.Max(0, v.Route.Path.Count - v.Route.Next),
            Column = Columns.Describe(v),
            SpeedCap = v.SpeedCap,
            SpeedLimit = v.SpeedLimit,
            CombatStance = v.CombatStance,
            Ordered = VehicleOrders.Ordered(v),
            Claimed = v.Claim is not null,
            Steered = v.Route.Steering || v.Flight is { DirectLeft: > 0 },
            Course = VehicleDriver.Course(v),
            Watts = v.Watts,
            FarAhead = v.Route.PlanFor is not null && v.Route.Path.Count > v.Route.Next ? [.. v.Route.Path.Skip(v.Route.Next)] : [],
            PathAhead = v.Route.Path.Count > v.Route.Next ? [.. v.Route.Path.Skip(v.Route.Next)] : [],
            PathStale = v.Route.Stale,
            RouteAhead = v.Route.Goal is null ? [] : Columns.RouteAhead(v),
            Held = v.Held,
            RampLowered = v.RampLowered,
            RampDown = v.RampDown,
            RampFit = v.RampFit,
            Ramps = [.. v.Ramps.Select(r => new RampView(r.Lowered, r.Down, r.Fit))],
            Anchors = [.. Enumerable.Range(0, v.Anchors.Length).Select(i => VehicleAnchors.View(v, i))],
            Anchored = VehicleAnchors.Anchored(v),
            AnchorRefusal = world is { } moored ? VehicleAnchors.NextRefusal(moored, v) : null,
            RampRefusal = world is { } shore && v.Ramps.Any(r => !r.Down) ? VehicleRamps.LowerRefusal(shore, v) : null,
            LightsOff = v.LightsOff,
            Aboard = [.. v.Aboard],
            Health = Math.Clamp(1 - v.Damage / v.Definition.Health, 0, 1),
            Broken = v.Broken,
            Destroyed = v.Destroyed,
            Stranded = world is { } sea && Stranded(sea, v),
            SeaShare = v.SeaShare,
            Roughness = HullSea.Roughness(v),
            TooRough = HullSea.TooRough(v),
            Immersion = v.Immersion,
            Recoverable = world is { } here && Recoverable(here, v),
            Rises = v.Walk is { Fallen: true, Rises: true },
            Afoot = v.Walk is { Fallen: false },
            Down = v.Down,
            Legs = v.Walk is { } walk && v.Definition.Walker is { } walker ? [.. walk.Legs.Select((l, i) => i < walker.Legs.Count ? WalkerDynamics.View(walker.Legs[i], l, WalkerDynamics.Sunk(v.Definition, walker.Legs[i], l)) : new LegView(l.Foot, l.Yaw, l.Normal, l.Planted))] : [],
            EngineOn = v.EngineOn,
            EngineAge = v.EngineOn && world is { } now ? (now.Tick - v.EngineStarted) * now.TickSeconds : 0,
            ElectricAsked = v.ElectricAsked,
            ElectricLoad = v.ElectricLoad,
            EngineLoad = v.EngineLoad,
            DeckMakes = v.DeckMakes,
            DeckFlow = v.DeckFlow,
            LampsDead = v.LampsDead,
            DeckDead = v.DeckDead,
            Stations = StationView.Of(world, v, Night(world)),
            Burning = v.Destroyed ? (world?.Tick ?? 0) < v.BurnUntil : v.Broken,
            Items = v.Inventories.Sum(i => i.Items.Count),
            AmmoItems = v.AmmoStore?.Items.Count ?? 0,
            AmmoRounds = VehicleAmmo.Rounds(v.AmmoStore),
            AmmoFill = VehicleAmmo.Fill(v),
            Stores = VehicleStores.Of(v, Fuels, _components),
            Load = v.Load,
            Fuel = v.Fuel,
            FuelCargo = v.FuelCargo,
            FuelUnused = FuelTanks.Of(v).Where(t => t.Pool == FuelPool.Tanks && !t.Tap.Use).Sum(t => FuelTanks.Litres(v, t)),
            Taps = [.. v.Taps],
            Tanks = [.. FuelTanks.Of(v).Select(t => new TankView(t.Slot, t.Pool, t.Capacity, FuelTanks.Litres(v, t), t.Tap))],
            FuelBurn = v.FuelBurn,
            FuelRate = v.FuelRate,
            FuelPer100Km = v.FuelPer100Km,
            Dry = v.Dry,
            Lacking = v.Lacking,
            Feeds = [.. Enumerable.Range(0, v.Definition.Feeds).Select(i => FeedOf(v, i))],
            Boiler = VehicleBoiler.View(v),
            Awaits = v.Awaits,
            BatteryFlow = v.BatteryFlow,
            Charging = world is { } grid ? VehicleCharging.View(grid, this, v) : null,
            FedLoad = v.FedLoad,
            Refuelable = VehicleRefuels.Refuelable(v),
            Refillable = VehicleRefuels.Refillable(v),
            DrawsWater = v.DrawsWater,
            DrawRefusal = world is { } lake ? VehicleWater.Refusal(lake, v) : null,
            // A hull's brake is its screw turned against its way: heard and drawn as its throttle.
            Throttle = v.Definition.Medium == VehicleMedium.Water ? HullDynamics.Screw(v) : v.Input.Throttle,
            Brake = v.Input.Brake,
            Steer = Steered(v),
            Screws = v.Definition.Medium == VehicleMedium.Water ? [v.ScrewShare, .. v.MoreScrewShares] : [],
            Rudder = v.Definition.Medium == VehicleMedium.Water ? Ruddered(v) : 0,
            // A held hull is not stepped: what its thrusters last did is not what they do now.
            BowThruster = v.Definition.Medium == VehicleMedium.Water && !v.Held ? v.BowThrust : 0,
            SternThruster = v.Definition.Medium == VehicleMedium.Water && !v.Held ? v.SternThrust : 0,
            HornTick = v.HornTick,
            BrokeTick = v.BrokeTick,
            BlastTick = v.BlastTick,
            WreckedTick = v.WreckedTick,
            BlastPoint = v.BlastPoint,
            BlastFloor = v.BlastFloor,
            Blown = v.Blown,
            Flight = v.Flight is { } f ? new FlightView(f.Mode, f.Phase, f.Rotor, f.Lift, f.Above) { CruiseHeight = v.CruiseHeight, Thrust = f.Thrust, Turn = f.Turn } : null,
        };
    }

    /// <summary>
    /// Feed <paramref name="index"/> of <paramref name="v"/>'s engine as it is shown.
    /// </summary>
    static FeedView FeedOf(Vehicle v, int index)
    {
        var feed = v.Feeds[index];
        List<FuelTank> used = [.. FuelTanks.Burnt(v, feed.Pool)];
        return new FeedView(feed.Pool, used.Sum(t => FuelTanks.Litres(v, t)), used.Sum(t => t.Capacity))
        {
            Burn = feed.Burn,
            Rate = feed.Rate,
            Per100Km = v.Per100Km(index),
        };
    }

    /// <summary>
    /// The steering as it is drawn (-1 .. 1): what the driver asks; a balanced vehicle's, what its steering wheels have turned to,
    /// which its lean keeps short of that (<see cref="VehicleBalance.Lock"/>), so its fork turns with its wheel.
    /// </summary>
    static float Steered(Vehicle v)
    {
        var d = v.Definition;
        if (d.Balance is null || !(d.MaxSteer > 0)) return v.Input.Steer;

        for (int w = 0; w < v.Wheels.Length; w++)
            if (d.Wheels[w].Steers) return v.Wheels[w].Steer / d.MaxSteer;

        return v.Input.Steer;
    }

    /// <summary>
    /// A hull's rudder as it is drawn (radians, <see cref="VehicleSnapshot.Rudder"/>): the angle its helmsman puts it at (<see cref="Vehicle.Rudder"/>, <see cref="HullPlane"/>), its
    /// trailing edge toward the side a positive helm swings the nose to going ahead (the same blade turns it the other way going astern).
    /// </summary>
    internal static float Ruddered(Vehicle v) => -v.Rudder;

    /// <summary>
    /// A rudder hard over (radians): a ship's 35 degrees.
    /// </summary>
    internal const float HardOver = 35 * MathF.PI / 180;

    #endregion

    #region Saving and the hash

    /// <summary>
    /// Writes the vehicles for the save (<see cref="VehicleSave"/>), between ticks.
    /// </summary>
    public void Write(Stream stream)
    {
        var (shells, next) = Shells.Saved();
        VehicleSave.Write(stream, Saved(), NoticeRead, shells, next, CharacterSpeeds, _strays, _lastId);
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
        _strays.AddRange(save.Strays);
        // Over every saved id before any vehicle is put back: one without its own gets a new one.
        _lastId = Math.Max(save.LastId, save.Vehicles.Select(s => s.Vehicle.Id).DefaultIfEmpty().Max());
        foreach (var (saved, items) in save.Vehicles)
        {
            if (Restore(saved) is not { } v)
            {
                _strays.AddRange(saved.Cargo ?? []);
                continue;
            }

            // What a storage smaller than the saved one no longer takes goes on the ground at the vehicle's first step.
            var spilled = new List<Items.ItemInstance>();
            if (_data is not null && v.Inventories.Length > 0 && (items is not null || saved.MoreItems is not null))
                spilled.AddRange(VehicleInventories.Load([items, .. saved.MoreItems ?? []], v.Inventories, _data.Items, v.Definition.Inventory));
            if (Factory is not null && !v.Destroyed) spilled.AddRange(VehicleAmmo.Load(saved.Ammo, v.AmmoStore, Factory, IsAmmo));
            if (spilled.Count > 0) v.Spilled = spilled;
        }
    }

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
                    ? [v.EngineOn ? 1 : 0, (int)Math.Min(int.MaxValue, (_world?.Tick ?? v.EngineStarted) - v.EngineStarted), v.EngineIdle, v.Driver.IsNone ? 0 : 1]
                    : null,
                FlightMode = v.Flight?.Mode ?? FlightMode.Land,
                Flying = v.Flight is { Flown: true },
                SpeedLimit = v.SpeedLimit,
                CombatStance = v.CombatStance,
                CruiseHeight = HeightSet(v) ? v.CruiseHeight : null,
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

            if (saved.Uses is { } uses) v.Taps[i] = v.Taps[i] with { Use = FuelTanks.Settable(d.FuelSlots[i], FuelSwitch.Use) && uses.Contains(slot) };
            if (saved.Gives is { } gives) v.Taps[i] = v.Taps[i] with { Gives = gives.Contains(slot) };
            if (saved.Takes is { } takes) v.Taps[i] = v.Taps[i] with { Takes = takes.Contains(slot) };
        }
        for (int i = 0; i < v.BuiltInTaps.Length; i++)
        {
            string key = FuelTanks.BuiltInKey(i);
            if (saved.Uses is { } uses) v.BuiltInTaps[i] = v.BuiltInTaps[i] with { Use = uses.Contains(key) };
            if (saved.Gives is { } gives) v.BuiltInTaps[i] = v.BuiltInTaps[i] with { Gives = gives.Contains(key) };
            if (saved.Takes is { } takes) v.BuiltInTaps[i] = v.BuiltInTaps[i] with { Takes = takes.Contains(key) };
        }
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
    /// A loaded vehicle goes on as it was saved: its springs as compressed, its body as fast, and a held one held from the start, so
    /// a parked vehicle stays exactly where it stood. A save without these lets it settle anew.
    /// </summary>
    void Resume(Vehicle v, in SavedVehicle saved)
    {
        if (saved.Wheels is { } wheels && wheels.Length == v.Wheels.Length)
            for (int w = 0; w < wheels.Length; w++)
                if (float.IsFinite(wheels[w])) v.Wheels[w].Compression = wheels[w];

        v.StillTicks = Math.Max(0, saved.Still);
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

    /// <summary>
    /// Adds every vehicle's pose, motion, wheels, riders, those on its deck, route, storage (each grid's items and their counts) and ammo store (its size, its items, their counts and charges), and the walks to seats.
    /// </summary>
    public void Hash(ref StateHasher hasher)
    {
        hasher.Add(_vehicles.Count);
        foreach (var v in _vehicles)
        {
            hasher.Add(v.Id.Value);
            hasher.Add(v.Position);
            hasher.Add(v.Rotation.X);
            hasher.Add(v.Rotation.Y);
            hasher.Add(v.Rotation.Z);
            hasher.Add(v.Rotation.W);
            hasher.Add(v.Speed);
            hasher.Add(v.Held);
            hasher.Add(v.RampLowered);
            hasher.Add(v.RampDown);
            for (int i = 1; i < v.Ramps.Length; i++)
            {
                hasher.Add(v.Ramps[i].Lowered);
                hasher.Add(v.Ramps[i].Down);
            }
            hasher.Add(v.LightsOff);
            foreach (var w in v.Wheels) hasher.Add(w.Compression);
            foreach (var r in v.Riders) hasher.Add(r);
            foreach (var a in v.Aboard) hasher.Add(a);
            hasher.Add(v.Damage);
            hasher.Add(v.Load);
            hasher.Add(v.Cargo.Count);
            hasher.Add(v.Inventories.Length);
            foreach (var inventory in v.Inventories)
            {
                hasher.Add(inventory.Items.Count);
                foreach (var item in inventory.Items) hasher.Add(item.Quantity);
            }
            VehicleAmmo.Hash(ref hasher, v.AmmoStore);
            foreach (var slot in v.Definition.AllSlots)
                hasher.Add(v.Definition.Installed.TryGetValue(slot.Id, out var component) ? Rng.StableHash(component.Id) : 0);
            hasher.Add(v.Broken);
            hasher.Add(v.Destroyed);
            // Only once the player set one: the hash of a vehicle left as it came stays as it was.
            if (v.SpeedLimit != SpeedLimit.Max || v.CombatStance != CombatStance.Auto || HeightSet(v))
            {
                hasher.Add((int)v.SpeedLimit);
                hasher.Add((int)v.CombatStance);
                hasher.Add(v.CruiseHeight);
            }
            // Only while somebody is under the water: a world without it keeps its hash.
            if (v.Covered.Any(ticks => ticks != 0))
                foreach (int ticks in v.Covered) hasher.Add(ticks);
            hasher.Add(v.EngineOn);
            hasher.Add(v.EngineIdle);
            foreach (var tank in FuelTanks.Of(v)) hasher.Add(FuelTanks.Litres(v, tank));
            // Only while some is owed: a vehicle that never burnt any keeps its hash.
            if (v.FuelOwed != 0) hasher.Add(v.FuelOwed);
            for (int i = 1; i < v.Feeds.Length; i++)
                if (v.Feeds[i].Owed != 0) hasher.Add(v.Feeds[i].Owed);
            if (v.Boiler is { } boiler)
            {
                hasher.Add(boiler.Temperature);
                if (boiler.Keep) hasher.Add(true);
                if (boiler.Draws) hasher.Add(-1);   // told apart from the switch
            }
            if (v.Plug is not null) hasher.Add(true);
            foreach (var tap in v.Taps.Concat(v.BuiltInTaps))
            {
                hasher.Add(tap.Use);
                hasher.Add(tap.Gives);
                hasher.Add(tap.Takes);
            }
            hasher.Add(v.Route.Goal ?? Vector3.Zero);
            hasher.Add(v.Route.Next);
            // Only while one stops: a world without one keeps its hash.
            if (v.Route.Stopping) hasher.Add(true);
            if (v.Route.StoppingFor > 0) hasher.Add(v.Route.StoppingFor);
            // The grace after a task only while it lasts: a world without one keeps its hash.
            if (_world is { } now && VehicleExits.Lingers(now, v)) hasher.Add(v.CommittedTick);
            v.Claim?.Hash(ref hasher);
            VehicleCombat.Hash(ref hasher, v);
            VehicleWeapons.Hash(ref hasher, v);
            if (v.Definition.Balance is not null) hasher.Add(v.Down);
            if (v.Definition.Medium == VehicleMedium.Water)
            {
                hasher.Add(v.TiltedTicks);
                hasher.Add(v.ScrewShare);
                foreach (float share in v.MoreScrewShares) hasher.Add(share);
                // Only a hull with anchors: the hash of one without stays as it was.
                VehicleAnchors.Hash(ref hasher, v);
            }
            if (v.Walk is { } walk)
            {
                hasher.Add(walk.Fallen);
                hasher.Add(walk.Swinging);
                hasher.Add(walk.Phase);
                hasher.Add(walk.Speed);
                hasher.Add(walk.Turn);
                hasher.Add(walk.Surge);
                hasher.Add(walk.Lift);
                hasher.Add(walk.Rocking);
                hasher.Add(walk.Stagger);
                hasher.Add(walk.Balance);
                hasher.Add(walk.Toppling);
                hasher.Add(walk.Rise);
                hasher.Add(walk.Lain);
                hasher.Add(walk.Rises);
                hasher.Add(walk.Lies);
                hasher.Add(walk.Slide);
                hasher.Add(walk.Aloft);
                hasher.Add(walk.Pull);
                // Only while it gets up: a world without one keeps its hash.
                if (walk.Rise > 0)
                {
                    hasher.Add((int)walk.Stage);
                    hasher.Add(walk.RollWay);
                    hasher.Add(walk.RollSpin);
                    hasher.Add(walk.RollStill);
                }
                // A kick only while it lasts: a world without one keeps its hash.
                if (walk.Striking >= 0)
                {
                    hasher.Add(walk.Striking);
                    hasher.Add(walk.StrikeAt);
                }
                foreach (var leg in walk.Legs)
                {
                    hasher.Add(leg.Foot);
                    hasher.Add(leg.Planted);
                    hasher.Add(leg.Swung);
                    hasher.Add(leg.Lasts);
                    hasher.Add(leg.Push);
                    hasher.Add(leg.Rest);
                    hasher.Add(leg.Jointed);
                    hasher.Add(leg.Blocked);
                    hasher.Add(leg.Upper.Position);
                    hasher.Add(leg.Lower.Position);
                    hasher.Add(leg.Mark);
                    hasher.Add(leg.Marked);
                    hasher.Add(leg.Slope);
                    if (walk.Fallen) hasher.Add(leg.Toes);
                }
                // Only while one runs or is about to: a world without one keeps its hash.
                if (walk.Run is { } run)
                    foreach (float number in run.Write()) hasher.Add(number);
            }
            // Only where it shows: the hash of a vehicle without moving clips stays as it was.
            if (v.Definition.Seats.Any(s => s.MovingClip is not null))
            {
                hasher.Add(v.Moving);
                hasher.Add(v.MovingAgainst);
            }

            if (v.Flight is not { } flight) continue;

            hasher.Add((int)flight.Mode);
            hasher.Add((int)flight.Phase);
            hasher.Add(flight.Power);
            hasher.Add(flight.Rotor);
            // Direct flight steer only while it lasts: a world without one keeps its hash.
            if (flight.DirectLeft > 0)
            {
                hasher.Add(flight.DirectSteer);
                hasher.Add(flight.DirectYaw ?? float.NaN);
                hasher.Add(flight.DirectLeft);
            }
        }

        Orders.Hash(ref hasher);
        hasher.Add(Exits.Count);
        hasher.Add(Repairs.Count);
        // Only where it shows: a world nobody refuels in hashes as it did.
        if (Refuels.Count > 0) hasher.Add(Refuels.Count);
        if (Refills.Count > 0) hasher.Add(-Refills.Count);   // told apart from those who refuel
        hasher.Add(SeatJobs.Count);
        hasher.Add(_collisions.Count);
        hasher.Add(_legs.Count);
        hasher.Add(Horns.Count);
        hasher.Add(Falls.Count);
        hasher.Add(Wedges.Count);
        Shells.Hash(ref hasher);
        foreach (var cheat in _cheats.Order()) hasher.Add((int)cheat);
        hasher.Add(NoticeRead);
        foreach (string stray in _strays) hasher.Add(Rng.StableHash(stray));
        if (CharacterSpeeds) hasher.Add(true);
        if (ClockSpeed != 1) hasher.Add(ClockSpeed);
    }

    public void Dispose()
    {
        _paths?.Dispose();
        _physics?.Dispose();
    }

    #endregion
}
