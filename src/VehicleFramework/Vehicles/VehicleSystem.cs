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
    Items.IContainerSource, Meitou.Modding.IModSaveData, IWorldReady, IPausedCommandHandler, Ai.IChooserOwner, Combat.ICombatHitObserver, Combat.ICombatHitFilter, Combat.ICombatEngageFilter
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
    /// Whether the path searches answer at once (the determinism tests).
    /// </summary>
    readonly bool _synchronousPaths;
    int _lastId;
    readonly VehicleCollisions _collisions;
    readonly VehicleCrashes _crashes;
    readonly WalkerLegs _legs;
    readonly VehicleBlasts _blasts;
    readonly VehicleSalvage _salvage;
    readonly VehicleObstacles _obstacles = new();
    /// <summary>
    /// The population data (the item factory a saved inventory is filled from; null in a bare test world).
    /// </summary>
    readonly Population.PopulationData? _data;
    internal Population.PopulationData? Data => _data;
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
    /// The system over the registered <paramref name="definitions"/>; <paramref name="environment"/> and <paramref name="ground"/> are the host's
    /// (null: the world's walkable ground, <see cref="PlainGround"/>); it tells <paramref name="listeners"/> (null: none) what happens.
    /// <paramref name="components"/> are the registered components (null: none), besides the definitions' stock ones.
    /// </summary>
    public VehicleSystem(IReadOnlyDictionary<string, VehicleDefinition> definitions, IRagdollEnvironment? environment, IGroundTypes? ground,
        bool synchronousPaths, Population.PopulationData? data, RngPurpose crashRolls, IReadOnlyList<IVehicleListener>? listeners = null,
        IReadOnlyDictionary<string, ComponentDefinition>? components = null)
    {
        foreach (var stock in definitions.Values.SelectMany(d => d.Slots).Select(s => s.Stock).OfType<ComponentDefinition>()) _components.TryAdd(stock.Id, stock);
        foreach (var component in components?.Values ?? []) _components[component.Id] = component;
        _data = data;
        Listeners = new VehicleListeners(this, listeners ?? []);
        _collisions = new VehicleCollisions(data);
        _crashes = new VehicleCrashes(data, crashRolls);
        _legs = new WalkerLegs(data, crashRolls);
        _blasts = new VehicleBlasts(data, crashRolls);
        _salvage = new VehicleSalvage(crashRolls);
        _definitions = definitions;
        _environment = environment;
        _ground = ground ?? new PlainGround();
        _synchronousPaths = synchronousPaths;
        Orders = new VehicleOrders(this);
        Sieges = new VehicleSieges(this);
        Repairs = new VehicleRepairs(this);
        SeatJobs = new VehicleSeatJobs(this);
        Horns = new VehicleHorns(data);
    }

    public IReadOnlyDictionary<string, VehicleDefinition> Definitions => _definitions;

    public int Count => _vehicles.Count;

    internal IReadOnlyList<Vehicle> All => _vehicles;

    internal VehicleOrders Orders { get; }
    internal VehicleListeners Listeners { get; }
    internal VehicleExits Exits { get; } = new();
    internal VehicleSieges Sieges { get; }
    internal VehicleRepairs Repairs { get; }
    internal VehicleSeatJobs SeatJobs { get; }

    public void Register(Ai.ChooserRegistry chooser)
    {
        ArgumentNullException.ThrowIfNull(chooser);
        chooser.Jobs(VehicleSeatJobs.Type, SeatJobs);
        chooser.JobWork(Meitou.Data.Gameplay.Ai.TaskType.JobBuilder, Repairs);
    }
    internal VehicleSpaces Spaces { get; } = new();
    internal VehicleHorns Horns { get; }
    internal VehicleColumns Columns { get; } = new();
    internal FlightWedges Wedges { get; } = new();
    /// <summary>
    /// What stands on the ground far ahead, for the pilots (<see cref="FlightSurvey"/>; made once the environment is there).
    /// </summary>
    internal FlightSurvey? Survey => _survey ??= _environment is { } known ? new FlightSurvey(known) : null;
    FlightSurvey? _survey;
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
    /// How long a fallen walker lies still before it gets up (seconds), the speed under which it lies still (units per second), and
    /// how far over it may lie to get up at all (its up direction's height: past its side, on its back, it does not).
    /// </summary>
    const float RiseWait = 1.5f, LainSpeed = 3, RiseUpLeast = -0.3f;

    /// <summary>
    /// A fallen walker's getting up: whether it could from how it lies (not on its back, on ground level enough, working), and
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

        float yaw = VehicleRecovery.Heading(v.Rotation);
        walk.Rises = works && Vector3.Transform(Vector3.UnitY, v.Rotation).Y > RiseUpLeast && VehicleRecovery.Level(world.Walkability, v.Definition, v.Position, yaw);
        walk.Lain = v.Velocity.LengthSquared() < LainSpeed * LainSpeed ? walk.Lain + world.TickSeconds : 0;
        if (!walk.Rises || v.Driver.IsNone || walk.Lain < RiseWait || Placed(world, v.Definition, v.Position) is not { } origin) return;

        Hold(v, false);
        WalkerDynamics.Rise(v, _physics!, origin, yaw);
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
    void Shove(Vehicle v, Vector3 velocity)
    {
        Hold(v, false);
        var body = _physics!.Simulation.Bodies[v.Body];
        body.Velocity.Linear += velocity;
        body.Awake = true;
        v.StillTicks = 0;
    }

    /// <summary>
    /// Sets vehicle <paramref name="v"/>'s body where <paramref name="place"/> puts it, moving as it says (a held body let go first, so it moves;
    /// serial phases).
    /// </summary>
    void Place(Vehicle v, PlaceVehicle place)
    {
        var rotation = Quaternion.Normalize(place.Rotation);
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
    }

    /// <summary>
    /// Puts a vehicle of <paramref name="definition"/> in the world facing <paramref name="yaw"/> (serial phases): a ground vehicle on the ground
    /// at <paramref name="at"/> (X, Z), its wheels resting at the middle of their travel; a water vehicle afloat at its draft on the nearest water
    /// deep enough for it within 200 m. <see cref="VehicleId.None"/> for an unknown definition or no water.
    /// </summary>
    public VehicleId Spawn(World world, string definition, Vector3 at, float yaw)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!_definitions.TryGetValue(definition, out var registered)) return VehicleId.None;

        // A new vehicle has each slot's stock component, as a new item.
        var d = registered.Stocked;
        if (Placed(world, d, at) is not { } origin) return VehicleId.None;

        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        _physics ??= new VehiclePhysics();
        var id = new VehicleId(++_lastId);
        var v = new Vehicle(id, d, _physics.AddBody(d, origin, rotation, id.Value)) { Position = origin, Rotation = rotation };
        VehicleFitting.Stock(this, v);
        _vehicles.Add(v);
        Listeners.Spawned(world, v.Id);
        return v.Id;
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
    /// dropped); its riders get out beside it, those on its deck and its cargo are let go (serial phases).
    /// </summary>
    public void Remove(World world, VehicleId id)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (Find(id) is not { } v) return;

        Listeners.Removed(world, id);
        for (int s = 0; s < v.Riders.Length; s++)
            if (!v.Riders[s].IsNone) VehicleRiders.Leave(world, v, s, world.Characters.TryResolveNext(v.Riders[s], out int slot) ? slot : -1);

        VehicleDecks.LeaveAll(world, v);
        VehicleCargo.Unload(world, v);
        Columns.Forget(v);
        Wedges.Forget(v);
        Orders.Forget(id);
        Exits.Forget(id);
        Repairs.Forget(id);
        SeatJobs.Forget(id);
        _collisions.Forget(world.Tick, id);
        _legs.Forget(world, id);
        VehicleObstacles.Remove(world, id);
        v.Limbs?.Remove(_physics!);
        _physics!.RemoveBody(v.Body);
        if (v.Plate is { } plate) _physics.RemoveBody(plate.Body);
        if (v.Gate is { } gate) _physics.RemoveBody(gate.Body);
        _vehicles.Remove(v);
    }

    /// <summary>
    /// Seats <paramref name="character"/> in seat <paramref name="seat"/> of vehicle <paramref name="id"/> at once (-1: the first free one in the
    /// seats' order); false when the vehicle or seat is gone or taken, or the character cannot sit (serial phases).
    /// </summary>
    public bool Seat(World world, VehicleId id, CharacterId character, int seat = -1) => Seat(world, id, character, seat, tell: true);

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
        ArgumentNullException.ThrowIfNull(world);
        if (!world.Characters.TryResolveNext(character, out int slot) || world.Characters.Cold(slot)?.Riding is not { } riding) return false;
        if (Find(riding.Vehicle) is not { } v) return false;

        VehicleRiders.Leave(world, v, riding.Seat, slot);
        return true;
    }

    /// <summary>
    /// The tilt of vehicle <paramref name="id"/> without its yaw (its turn = this after the yaw about up its riders face), what its riders lean by; null when it is gone.
    /// </summary>
    public Quaternion? LeanOf(VehicleId id) =>
        Find(id) is { } v ? v.Rotation * Quaternion.Conjugate(Quaternion.CreateFromAxisAngle(Vector3.UnitY, v.Yaw)) : null;

    /// <summary>
    /// Sends vehicle <paramref name="id"/> to <paramref name="goal"/> (null: stops it there); its driver drives it (serial phases).
    /// </summary>
    public void DriveTo(VehicleId id, Vector3? goal) => Find(id)?.Route.Set(goal);

    #endregion

    #region Ticking

    /// <summary>
    /// This tick's spawn and removal commands, then the path answers. While paused (<see cref="IPausedCommandHandler"/>) only the commands
    /// marked <see cref="IPausedCommand"/> come, the components and the lights, beside the game's own interface commands: after any of
    /// them the vehicles are fitted to their components, so one moved by hand in the paused game is followed at once.
    /// </summary>
    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        _world = world;
        foreach (var command in commands)
        {
            if (command is SpawnVehicle spawn) Spawned(world, spawn);
            else if (command is RemoveVehicle remove) Remove(world, remove.Vehicle);
            else if (command is RampOrder ramp && Find(ramp.Vehicle) is { } rampVehicle) VehicleRamps.Order(world, rampVehicle, ramp.Lower);
            else if (command is VehicleLightsOrder lights && Find(lights.Vehicle) is { } lit) lit.LightsOff = lights.Off;
            else if (command is FlightModeOrder mode && Find(mode.Vehicle) is { Flight: { } flight }) SetMode(flight, mode.Mode);
            else if (command is DamageVehicle hit && Find(hit.Vehicle) is { } hurt && hit.Damage > 0) Hurt(world, hurt, hit.Damage);
            else if (command is RecoverVehicle recover && Find(recover.Vehicle) is { } flipped) Recover(world, flipped, recover.At);
            else if (command is PlaceVehicle place && Find(place.Vehicle) is { } placed) Place(placed, place);
            else if (command is ShoveVehicle shove && Find(shove.Vehicle) is { } shoved) Shove(shoved, shove.Velocity);
            else if (command is InstallComponent install && Find(install.Vehicle) is { } fitted) VehicleFitting.Install(world, this, _physics!, fitted, install);
            else if (command is RemoveComponent strip && Find(strip.Vehicle) is { } stripped) VehicleFitting.Remove(world, this, _physics!, stripped, strip);
            else if (command is TiltVehicle tilt && Find(tilt.Vehicle) is { } tilted) tilted.Tilt = new VehicleTilt(tilt, tilted.Position, TiltTurn(tilt, tilted));
            else if (command is ReadVehicleNotice read) NoticeRead = Math.Max(NoticeRead, read.Number);
            else if (command is SetVehicleCheat cheat && cheat.On) _cheats.Add(cheat.Cheat);
            else if (command is SetVehicleCheat off) _cheats.Remove(off.Cheat);
        }

        // The game's own commands move items too (a component dragged in or out of a slot), also while paused, when no tick follows.
        if (commands.Count > 0 && _physics is { } physics)
            foreach (var v in _vehicles) VehicleFitting.Sync(world, this, physics, v);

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

        var d = registered.Stocked;
        bool Free(Vector3 p)
        {
            foreach (var other in _vehicles)
            {
                float apart = d.Radius + other.Definition.Radius;
                if (Vector2.DistanceSquared(new(p.X, p.Z), new(other.Position.X, other.Position.Z)) < apart * apart) return false;
            }

            return true;
        }

        return VehicleRecovery.Spot(world.Walkability, d, spawn.Position, spawn.Yaw, Free, SpawnRings) ?? spawn.Position;
    }

    /// <summary>
    /// A <see cref="SpawnVehicle"/>: the vehicle, its driver seated, then its passengers in the free seats; its ramp starts down.
    /// </summary>
    void Spawned(World world, SpawnVehicle spawn)
    {
        var id = Spawn(world, spawn.Definition, Clear(world, spawn), spawn.Yaw);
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

        // One with a ramp starts lowering it at once: with its deck closed nobody could get to it.
        if (Find(id) is { } v) VehicleRamps.Fall(v);
    }

    /// <summary>
    /// The serial step: the riders checked, the walks to seats, the bodies stepped on their wheels and drivers, their hits on characters, the riders
    /// kept at their seats and unused tiles dropped.
    /// </summary>
    public void SlowWorld(World world)
    {
        Orders.Step(world);
        SeatJobs.Step(world);
        Exits.Step(world, this);
        Spaces.Publish(world, _vehicles, Horns);   // where the bodies ended last tick, for this tick's movement
        if (_vehicles.Count == 0) return;

        Sieges.Step(world);
        Repairs.Step(world);

        _environment ??= new WalkabilityEnvironment(world.Walkability);
        // Without the game's data the world is not the game's (the tests' flat one): its searches read no heightmap of the install.
        _paths ??= new VehiclePaths(world.Walkability, _environment, _ground, _data?.Roads, _synchronousPaths, heightmap: _data is not null);
        int budget = TileBudget;
        // An order given up when a search answered: its column stops with it, before the column would take the vehicle out.
        foreach (var v in _vehicles)
            if (v.Route.Failure != RouteFailure.None) GiveUp(world, v);

        foreach (var lost in Columns.Step(world, _paths.Map, _paths.TerrainAt, world.TickSeconds))
            world.Post(Texts.Tr("The convoy stopped: {1} lost its driver.", lost.Definition.Text(lost.Definition.Name)));
        VehicleConvoys.Step(world, _vehicles, Columns, Wedges);
        foreach (string text in Wedges.Step(_vehicles, world.TickSeconds, v => Who(world, v))) world.Post(text);
        HullEvasion.Run(_vehicles, Columns, world.TickSeconds);
        foreach (var v in _vehicles) Prepare(world, v, ref budget);

        float dt = world.TickSeconds / Steps;
        var surfaces = new VehicleDynamics.Surfaces(_ground, world.Walkability);
        for (int step = 0; step < Steps; step++)
        {
            foreach (var v in _vehicles)
                if (!v.Held) StepOne(v, surfaces, v.Watts, dt, (world.Tick + step / (float)Steps) * world.TickSeconds);

            _physics!.Step(dt);
            foreach (var v in _vehicles)
                if (v.Limbs is { } limbs && v.Walk is { } walk) limbs.Follow(v, _physics, walk);
        }

        foreach (var v in _vehicles) _collisions.Step(world, v, _physics!);
        foreach (var v in _vehicles) _legs.Step(world, this, v, _vehicles, _physics!);
        foreach (var v in _vehicles) Settle(world, v);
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

    void StepOne(Vehicle v, VehicleDynamics.Surfaces surfaces, float watts, float dt, float time)
    {
        // Broken: it stops hard, whatever its wheels or hull do; one in the air falls.
        if (v.Broken && !v.Airborne && _world!.Tick >= v.ThrownUntil) _physics!.Simulation.Bodies[v.Body].Velocity.Linear *= MathF.Exp(-BrokenStop * dt);

        if (v.Definition.Medium == VehicleMedium.Air) FlightDynamics.Step(v, _physics!, surfaces, dt, time);
        else if (v.Definition.Medium == VehicleMedium.Water) HullDynamics.Step(v, _physics!, v.Input, watts, dt, Afloat(v));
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
        CheckRiders(world, v);
        v.Watts = Watts(world, v);
        VehicleDecks.Gather(world, v);
        VehicleWeights.Update(world, _physics!, v, _vehicles);
        bool closed = v.DeckClosed;
        VehicleCargo.Gather(world, v);
        if (v.DeckClosed && !closed && v.Cargo.Count > 0) (v.StowedAt, v.StowedGeneration) = (world.Tick, _environment!.Generation);
        VehicleLoads.Check(this, _physics!, v);
        // The ground round it first, then along where it heads: a disc wide enough for its speed all round took more tiles a tick than
        // the budget gives where every tile has trees, the ground under a fast car was not ready, and it was stopped dead for it.
        float reach = v.Definition.Radius + TileMargin;
        _physics!.Tiles.Cover(v.Position, reach + TileLead, _environment!, world.Tick, ref budget);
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
            else v.Route.Arrive();
        }

        v.Aground = aground;
        var map = v.Definition.Medium == VehicleMedium.Ground ? _paths!.MapFor(v, _vehicles) : null;
        if (v.Definition.Powerless && (v.Route.Goal is not null || v.Route.Final is not null)) Refuse(world, v);
        bool runs = VehicleEngines.Step(world, v);
        VehicleElectrics.Step(world, v, runs, Night(world));
        if (v.Definition.Medium == VehicleMedium.Water) v.Attainable = HullDynamics.Attainable(v.Definition, v.Watts);
        v.Input = v.Flight is not null ? FlightPilot.Fly(world, this, _physics, v, world.TickSeconds)
            : v.Driver.IsNone || v.Broken || !v.Definition.Operable || !runs || !VehicleRamps.Up(v) ? DriveInput.Hold : VehicleDriver.Drive(v, world.TickSeconds, map);
        if (v.Route.Goal is null && v.Route.Final is not null) VehicleDeckRoutes.Plan(this, v);   // a stage ended: the next one
        _paths!.Ask(v, _vehicles, world.Tick);
        if (v.Route.Failure != RouteFailure.None) GiveUp(world, v);

        // A walker that has not set its feet down yet is not parked.
        bool going = v.Route.Goal is not null && !v.Driver.IsNone || v.Airborne || v.Walk is { Settled: false };
        // A kneeling ramp on the move keeps the body free: held, it would not sink or rise on its springs.
        bool kneeling = v.Definition.Ramp is { Kneel: > 0 } && v.RampLowered is > 0 and < 1;
        v.StillTicks = going || kneeling || MathF.Abs(v.Speed) > MovingSpeed ? 0 : v.StillTicks + 1;
        bool open = v.RampDown && v.RampLowered >= 1;   // a building while its ramp is down: it does not drift off its navmesh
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
        bool hold = moved || uncovered || Stowing(world, v) || world.Tick >= v.ThrownUntil && !Sinking(world, v) && (parked || open || away);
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
    /// <paramref name="v"/> was sent somewhere and does not move as fitted, however the goal came: it is dropped, and a
    /// player's driver is told. A grounded vehicle only: one in the air keeps flying on what it has.
    /// </summary>
    void Refuse(World world, Vehicle v)
    {
        if (v.Airborne) return;

        Stopped(v);
        if (world.Characters.TryResolveNext(v.Driver, out int slot) && world.Characters.Cold(slot) is { IsPlayer: true }) world.Post(PowerlessText(v.Definition));
    }

    /// <summary>
    /// The driver of <paramref name="v"/> gave its order up (<see cref="VehicleRoute.Failure"/>): a player's is told why.
    /// </summary>
    void GiveUp(World world, Vehicle v)
    {
        var why = v.Route.Failure;
        v.Route.Failure = RouteFailure.None;
        bool convoy = Columns.Cancel(v).Count > 0;
        if (why == RouteFailure.Cancelled) return;
        if (!world.Characters.TryResolveNext(v.Driver, out int slot) || world.Characters.Cold(slot) is not { IsPlayer: true }) return;

        string who = Who(world, v);
        world.Post((why, convoy) switch
        {
            (RouteFailure.Stuck, false) => Texts.Tr("{1} got stuck and stopped.", who),
            (RouteFailure.Stuck, true) => Texts.Tr("The convoy stopped: {1} got stuck.", who),
            (RouteFailure.Aground, false) => Texts.Tr("{1} ran aground and stopped.", who),
            (RouteFailure.Aground, true) => Texts.Tr("The convoy stopped: {1} ran aground.", who),
            (_, false) => Texts.Tr("{1} found no way on and stopped.", who),
            (_, true) => Texts.Tr("The convoy stopped: {1} found no way on.", who),
        });
    }

    /// <summary>
    /// Who a message about <paramref name="v"/>'s driving names: its driver, with the vehicle ("Beep (on Mule)"); the
    /// vehicle alone without one.
    /// </summary>
    internal static string Who(World world, Vehicle v) =>
        world.Characters.NameOf(v.Driver) is { Length: > 0 } driver ? Texts.Tr("{1} (on {2})", driver, v.Definition.Text(v.Definition.Name)) : v.Definition.Text(v.Definition.Name);

    /// <summary>
    /// Whether what <paramref name="v"/> stands on stays put: the ground, or another vehicle that is parked (one standing on a vehicle that
    /// drives off is let go).
    /// </summary>
    bool UnderParked(Vehicle v) => v.Under == 0 || Find(new VehicleId(v.Under)) is not { } under || under.Held;

    /// <summary>
    /// <paramref name="damage"/> taken by <paramref name="v"/>: from <see cref="VehicleDefinition.BrokenAt"/> of its health
    /// it is broken (<see cref="Break"/>), at all of it destroyed (<see cref="Destroy"/>), at once when one hit takes it there. Serial phases.
    /// </summary>
    internal void Hurt(World world, Vehicle v, float damage)
    {
        if (_cheats.Contains(VehicleCheat.NoDamage) || v.Destroyed) return;

        float health = v.Definition.Health, before = v.Damage;
        v.Damage = MathF.Min(v.Damage + damage, health);
        if (v.Damage > before) Listeners.Damaged(world, v.Id, v.Damage - before);
        if (v.Destroyed) return;   // by a listener's own blow

        bool destroyed = v.Damage >= health;
        if (!v.Broken && v.Damage >= v.Definition.BrokenAt * health) Break(world, v, tell: !destroyed);
        if (destroyed && !v.Destroyed) Destroy(world, v);
    }

    /// <summary>
    /// <paramref name="v"/> breaks: its goal dropped, it stops hard (<see cref="BrokenStop"/>), its ramp falls and the player is told
    /// (not of one destroyed with it).
    /// </summary>
    void Break(World world, Vehicle v, bool tell)
    {
        v.Broken = true;
        bool convoy = Columns.Cancel(v).Count > 0;
        v.Route.Set(null);
        VehicleRamps.Fall(v);
        if (tell)
        {
            v.BrokeTick = world.Tick;
            world.Post(Texts.Tr("{1} is broken and needs repair.", v.Definition.Text(v.Definition.Name)));
        }

        if (convoy) world.Post(Texts.Tr("The convoy stopped: {1} is broken.", v.Definition.Text(v.Definition.Name)));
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
            Hurt(world, v, Vehicle.BurnShare * v.Definition.Health * world.TickSeconds);
    }

    /// <summary>
    /// How long a destroyed vehicle burns (seconds of game time; engine choice).
    /// </summary>
    const float BurnSeconds = 180;

    /// <summary>
    /// <paramref name="v"/> is destroyed: it blows up (<see cref="VehicleBlasts"/>), a wreck for good that burns for
    /// <see cref="BurnSeconds"/>, the buildings on its deck lost with it and of its storage only what survives the blast thrown out round it
    /// (<see cref="VehicleSalvage"/>); nobody repairs it, and the player is told.
    /// </summary>
    void Destroy(World world, Vehicle v)
    {
        v.Destroyed = true;
        v.BurnUntil = world.Tick + (long)(BurnSeconds / world.TickSeconds);
        _salvage.Scatter(world, v);
        v.Inventories = [];
        v.Blown = VehicleCargo.Wreck(world, v);
        Repairs.Forget(v.Id);
        world.Post(Texts.Tr("{1} is destroyed and can't be repaired.", v.Definition.Text(v.Definition.Name)));
        Listeners.Destroyed(world, v.Id);
        _blasts.Blast(world, this, _physics!, v);
    }

    /// <summary>
    /// Frees <paramref name="v"/>'s body for a blast's push: off its carrier's deck, no longer held, and not held again as parked or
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
    /// How far over the bare ground a falling body's underside must be for it to fall on without its scene (units): there it stops, on the terrain as near as the eye tells.
    /// </summary>
    const float FallClear = 10;

    /// <summary>
    /// How long a blast's motion is a body's own (seconds).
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
            if (over > 0) Hurt(world, v, (CabinFlood + (FloodMost - CabinFlood) * MathF.Min(1, over / (FloodDeepest * d.Size.Y))) * world.TickSeconds);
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
        Hurt(world, v, rate * world.TickSeconds);
    }

    /// <summary>
    /// Whether a hull that beaches (<see cref="WaterHull.Beaches"/>) touches the ground: the terrain within <see cref="GroundTouch"/> of a point of
    /// its body box's bottom (its corners, edge middles and middle). Its move ends when it comes to touch it, not while it leaves the shore it
    /// touched.
    /// </summary>
    static bool Aground(World world, Vehicle v) => v.Definition is { Medium: VehicleMedium.Water, Hull.Beaches: true } && Grounded(world, v);

    /// <summary>
    /// Whether the vehicle may be recovered (its menu's Recover): a ground vehicle tilted past <see cref="VehicleRecovery.GroundTilt"/>
    /// (one with a deck never: what stands on it would be left in the air), a water vehicle that touches the ground or is tilted as
    /// far (capsized), an air vehicle
    /// on the ground tilted past <see cref="VehicleRecovery.AirTilt"/>. A wreck never.
    /// </summary>
    internal static bool Recoverable(World world, Vehicle v) => !v.Destroyed && v.Definition.Medium switch
    {
        VehicleMedium.Water => Grounded(world, v) || VehicleRecovery.Tilted(v.Rotation, VehicleRecovery.GroundTilt),
        VehicleMedium.Air => !v.Airborne && VehicleRecovery.Tilted(v.Rotation, VehicleRecovery.AirTilt),
        _ => v.Definition.Deck is null && (VehicleRecovery.Tilted(v.Rotation, VehicleRecovery.GroundTilt) || v.Walk is { Fallen: true }),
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
    static bool Grounded(World world, Vehicle v)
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
    /// and the rider past its boarding grace), but a turret seat's gunner fights from it; so does one the chooser started on another job
    /// of its list. One who may not fight where it sits (<see cref="VehicleRiders.MayFight"/>: a busy driver, one shut in without a crossbow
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
            bool leaves = seated && !down && (called || cold!.InCombat && !gunner) && VehicleExits.MayLeave(world, v, s, ordered: false);
            bool stays = !wrecked && seated && !leaves;
            if (stays) continue;

            // Out of one in the air (dead): it falls from its seat.
            int own = found && cold?.Riding?.Vehicle == v.Id ? slot : -1;
            if (own >= 0 && v.Aloft) Drop(world, v, s, own, cold!);
            else VehicleRiders.Leave(world, v, s, own);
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

    public void HitLanding(World world, ref Combat.PendingHit hit) => VehicleSieges.Shut(world, ref hit);

    /// <summary>
    /// Whether a fighter may take on a target (the engine's ask, on any thread): not a rider who may not fight where it sits
    /// (<see cref="VehicleRiders.MayFight"/>).
    /// </summary>
    public bool Allows(World world, in Combat.EngageAsk ask) =>
        !world.Characters.TryResolveNext(ask.Attacker, out int slot) || world.Characters.Cold(slot) is not { } cold || VehicleRiders.MayFight(world, cold);

    internal FlightFalls Falls { get; } = new();

    /// <summary>
    /// The rider of <paramref name="seat"/> leaves an air vehicle in the air: out of its seat and
    /// clear of the frame, beside the body on its seat's side at the seat's height, down for the crashes'
    /// <see cref="CrashDefinition.ThrownSeconds"/>, its ragdoll moving on as the vehicle moved, pushed out from it and up a little (as one
    /// thrown in a rollover), and hurt by the fall when it lands (<see cref="FlightFalls"/>).
    /// </summary>
    internal void Drop(World world, Vehicle v, int seat, int slot, CharacterCold cold)
    {
        var place = v.Definition.Seats[seat];
        float side = place.Side == 0 ? -1 : place.Side;
        var at = v.Position + Vector3.Transform(place.Position with { X = side * (v.Definition.Size.X / 2 + RollGap) }, v.Rotation);
        var away = Vector3.Transform(new Vector3(side, 0, 0), v.Rotation) with { Y = 0 };
        var fling = v.Velocity + (away.LengthSquared() > NoDirectionSquared ? Vector3.Normalize(away) : Vector3.UnitX) * RollPush + new Vector3(0, RollLift, 0);
        var id = world.Characters.IdOf(slot);
        VehicleRiders.Throw(world, v, seat, slot, cold, at, fling, FlightFalls.Down(world, at, fling.Y, v.Definition.Crashes.ThrownSeconds));
        Falls.Add(world, id, at, fling.Y);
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
        VehicleRiders.Throw(world, v, seat, slot, cold, at, fling, FlightFalls.Down(world, at, fling.Y, v.Definition.Crashes.ThrownSeconds));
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
            VehicleRiders.Throw(world, v, s, slot, cold, at, fling, FlightFalls.Down(world, at, fling.Y, v.Definition.Crashes.ThrownSeconds));
        }
    }

    /// <summary>
    /// The character in <paramref name="slot"/> is thrown from <paramref name="v"/> (out of its seat or off its feet on its deck) while it
    /// is on its way: the order ends, its column's too, an air vehicle hovers where it is, and the player is
    /// told when the character or the driver is theirs. Nothing for a vehicle going nowhere. Called before the character leaves.
    /// </summary>
    internal void Lost(World world, Vehicle v, int slot)
    {
        if (v.Route.Goal is null && v.Route.Final is null) return;

        var table = world.Characters;
        bool players = table.Cold(slot) is { IsPlayer: true }
            || table.TryResolveNext(v.Driver, out int driver) && table.Cold(driver) is { IsPlayer: true };
        string name = table.Cold(slot)?.Name ?? "";
        bool convoy = Columns.Cancel(v).Count > 0;
        v.Route.Set(null);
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
        // A standing walker's bounce and sway are its gait's, not crashes: only what was done to it counts.
        bool walking = v.Walk is { Toppling: false, Fallen: false };
        _crashes.Step(world, this, v, walking ? body.Velocity.Linear - v.Walk!.Own : body.Velocity.Linear, touch, walking);
        if (RouteTrace.On && v.Definition.Balance is not null && !v.Held) RouteTrace.Balance(v, world.Tick);
        if (RouteTrace.On && v.Walk is { } gait && !v.Held) RouteTrace.Walk(v, gait, world.Tick);
        VehicleRiders.Track(world, v);

        // Not the walkers: they are put at their places before the tick's animation (VehicleWalkers), so that it sees them move.
        for (int s = 0; s < v.Riders.Length; s++)
            if (!v.Definition.Seats[s].Walks && world.Characters.TryResolveNext(v.Riders[s], out int slot)) VehicleRiders.Keep(world, v, s, slot);

        VehicleDecks.Carry(world, v, body.Velocity, body.Pose.Position, world.TickSeconds);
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
    /// The ramp's plate in the physics scene where it is drawn now, moving with the body: the other vehicles drive up it and are swept by it.
    /// </summary>
    void Plate(Vehicle v, BepuPhysics.BodyReference body)
    {
        var motion = body.Velocity;
        if (VehicleRamps.PlateBox(v) is { } plate)
        {
            var moving = new BepuPhysics.BodyVelocity(motion.Linear + Vector3.Cross(motion.Angular, plate.Centre - body.Pose.Position), motion.Angular);
            _physics!.SetPlate(ref v.Plate, v.Id.Value, plate.Size, new BepuPhysics.RigidPose(plate.Centre, plate.Rotation), moving);
        }

        // The ramp's gate, a box of the same kind: it closes the deck's gap to the other vehicles while it stands.
        if (VehicleRamps.GateBox(v) is { } gate)
        {
            var moving = new BepuPhysics.BodyVelocity(motion.Linear + Vector3.Cross(motion.Angular, gate.Centre - body.Pose.Position), motion.Angular);
            _physics!.SetPlate(ref v.Gate, v.Id.Value, gate.Size, new BepuPhysics.RigidPose(gate.Centre, gate.Rotation), moving);
        }
    }

    /// <summary>
    /// The tick's commands with the riders' orders taken out (see <see cref="VehicleOrders.Take"/>); serial, the table in its inputs phase.
    /// </summary>
    public IReadOnlyList<SimCommand> Take(World world, IReadOnlyList<SimCommand> commands) => Orders.Take(world, commands);

    public void Ready(World world, bool fromSave) => _world = world;

    public Locks.Fixture? Container(World world, string site) => VehicleInventories.Find(world, site) ?? VehicleComponents.Find(world, site);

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
    /// <paramref name="v"/> no longer works (a required component gone): its goal is dropped and its convoy stops.
    /// </summary>
    internal void Stopped(Vehicle v)
    {
        Columns.Cancel(v);
        v.Route.Set(null);
    }

    public bool Reaches(World world, int slot, string site) =>
        VehicleInventories.Inside(world, slot, site) || VehicleComponents.Reaches(world, this, slot, site);

    public IReadOnlyList<Items.ContainerSection> Sections(World world, string site) =>
        VehicleComponents.Of(this, site) is { } v ? VehicleComponents.Sections(v.Definition) : [];

    /// <summary>
    /// The rule of a components inventory's slots for a move by hand: what goes in is what <see cref="Refusal"/> lets in, and
    /// nothing comes out of a vehicle under way. Another mod's container, and a move already refused, are left as they are.
    /// </summary>
    public string? Refuses(World world, in Items.ContainerSectionAsk ask)
    {
        if (ask.Refusal is not null || VehicleComponents.Of(this, ask.Site) is not { } v) return ask.Refusal;

        return ask.Use == Items.StorageUse.Take ? VehicleFitting.Locked(v) : VehicleFitting.Refusal(this, v, ask.Section.Name, ask.Item);
    }

    #endregion

    #region Publishing

    /// <summary>
    /// The vehicles as drawn now, the snapshot's extra (<see cref="VehicleViews"/>): always there once the world has published a tick, so
    /// a snapshot without it is a world just made or loaded that tells nothing yet (the notice read in its save, for one).
    /// </summary>
    public object? Publish(World world) =>
        _vehicles.Count == 0 && _cheats.Count == 0 && NoticeRead == 0
            ? VehicleViews.None
            : new VehicleViews(Views()) { Cheats = new HashSet<VehicleCheat>(_cheats), NoticeRead = NoticeRead };

    VehicleSnapshot[] Views()
    {
        var list = new VehicleSnapshot[_vehicles.Count];
        bool night = Night(_world);
        for (int i = 0; i < list.Length; i++) list[i] = SnapshotOf(_world, _vehicles[i]) with { Night = night };

        return list;
    }

    /// <summary>
    /// Vehicle <paramref name="id"/> as <see cref="Publish"/> would show it now, or null when there is no such vehicle (for the listeners and
    /// other mods' systems; serial phases).
    /// </summary>
    public VehicleSnapshot? View(World world, VehicleId id)
    {
        ArgumentNullException.ThrowIfNull(world);
        return Find(id) is { } v ? SnapshotOf(world, v) with { Night = Night(world) } : null;
    }

    /// <summary>
    /// The lamps' night: the game's daylight factor at its night lamps' limit, as the renderer lights them (and the sight map measures it).
    /// </summary>
    static bool Night(World? world) =>
        world is { } w && WorldLights.DaylightFactor((float)(w.GameHours % 24), w.Settings.Sunrise, w.Settings.Sunset) <= WorldLights.NightDaylightLimit;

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
            Column = Columns.Of(v) is not { } column ? null
                : v.Route.Reached ? "done"
                : column.Members[0] == v ? $"lead {column.Stretch:0}{(column.Waiting ? " waiting" : "")}{(column.Finishing ? " finishing" : "")} c{column.LeaderCap:0}"
                : !column.Followers[v].Started ? $"waiting #{column.Members.IndexOf(v)}"
                : $"{(v.Route.Trailing ? "trail" : "rejoin")} {column.Followers[v].Behind:0} #{column.Members.IndexOf(v)} c{column.Followers[v].Cap:0}{(column.Water ? $" {(column.Followers[v].Own ? "own" : "line")} wide {column.Followers[v].Wide:0.00}" : "")}",
            SpeedCap = v.SpeedCap,
            Watts = v.Watts,
            FarAhead = v.Route.PlanFor is not null && v.Route.Path.Count > v.Route.Next ? [.. v.Route.Path.Skip(v.Route.Next)] : [],
            PathAhead = v.Route.Path.Count > v.Route.Next ? [.. v.Route.Path.Skip(v.Route.Next)] : [],
            RouteAhead = v.Route.Goal is null ? [] : Columns.RouteAhead(v),
            Held = v.Held,
            RampLowered = v.RampLowered,
            RampDown = v.RampDown,
            RampFit = v.RampFit,
            LightsOff = v.LightsOff,
            Aboard = [.. v.Aboard],
            Health = Math.Clamp(1 - v.Damage / v.Definition.Health, 0, 1),
            Broken = v.Broken,
            Destroyed = v.Destroyed,
            Stranded = world is { } sea && Stranded(sea, v),
            Recoverable = world is { } here && Recoverable(here, v),
            Rises = v.Walk is { Fallen: true, Rises: true },
            Down = v.Down,
            Legs = v.Walk is { } walk && v.Definition.Walker is { } walker ? [.. walk.Legs.Select((l, i) => i < walker.Legs.Count ? WalkerDynamics.View(walker.Legs[i], l) : new LegView(l.Foot, l.Yaw, l.Normal, l.Planted))] : [],
            EngineOn = v.EngineOn,
            EngineAge = v.EngineOn && world is { } now ? (now.Tick - v.EngineStarted) * now.TickSeconds : 0,
            ElectricAsked = v.ElectricAsked,
            ElectricLoad = v.ElectricLoad,
            EngineLoad = v.EngineLoad,
            DeckMakes = v.DeckMakes,
            DeckFlow = v.DeckFlow,
            LampsDead = v.LampsDead,
            DeckDead = v.DeckDead,
            Dead = [.. v.Dead],
            Burning = v.Destroyed ? (world?.Tick ?? 0) < v.BurnUntil : v.Broken,
            Items = v.Inventories.Sum(i => i.Items.Count),
            Load = v.Load,
            Throttle = v.Input.Throttle,
            Brake = v.Input.Brake,
            Steer = Steered(v),
            HornTick = v.HornTick,
            BrokeTick = v.BrokeTick,
            BlastTick = v.BlastTick,
            WreckedTick = v.WreckedTick,
            BlastPoint = v.BlastPoint,
            BlastFloor = v.BlastFloor,
            Blown = v.Blown,
            Flight = v.Flight is { } f ? new FlightView(f.Mode, f.Phase, f.Rotor, f.Lift, f.Above) { Thrust = f.Thrust, Turn = f.Turn } : null,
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

    #endregion

    #region Saving and the hash

    /// <summary>
    /// Writes the vehicles for the save (<see cref="VehicleSave"/>), between ticks.
    /// </summary>
    public void Write(Stream stream) => VehicleSave.Write(stream, Saved(), NoticeRead);

    /// <summary>
    /// Puts the saved vehicles back, right after the save is loaded (<see cref="VehicleSave"/>): each with its inventories' items
    /// (<see cref="VehicleInventories.Load"/>).
    /// </summary>
    public void Read(Stream stream)
    {
        var save = VehicleSave.Read(stream);
        NoticeRead = save.NoticeRead;
        foreach (var (saved, items) in save.Vehicles)
        {
            var inventories = Restore(saved);
            if (_data is null || inventories.Length == 0 || items is null && saved.MoreItems is null) continue;

            // What a storage smaller than the saved one no longer takes goes on the ground at the vehicle's first step.
            var spilled = VehicleInventories.Load([items, .. saved.MoreItems ?? []], inventories, _data.Items);
            if (spilled.Count > 0) _vehicles[^1].Spilled = spilled;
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
                Components = v.Components.Items.GroupBy(i => i.Section).ToDictionary(g => g.Key, g => g.First().Record),
                ComponentItems = Locks.ContainerSave.Write(v.Components),
                Inventories = v.Inventories,
                LightsOff = v.LightsOff,
                Engine = v.EngineOn || v.EngineIdle > 0
                    ? [v.EngineOn ? 1 : 0, (int)Math.Min(int.MaxValue, (_world?.Tick ?? v.EngineStarted) - v.EngineStarted), v.EngineIdle, v.Driver.IsNone ? 0 : 1]
                    : null,
                FlightMode = v.Flight?.Mode ?? FlightMode.Land,
                Flying = v.Flight is { Flown: true },
                SeatJobs = v.JobsWaiting ?? (_world is { } w ? SeatJobs.Holders(w, v) : null),
                Wheels = [.. v.Wheels.Select(wheel => wheel.Compression)],
                Motion = Motion(v),
                Still = v.StillTicks,
                Held = v.Held,
                Down = v.Down,
                Walk = v.Walk is { } walk ? WalkerSave.Write(walk) : null,
            };
        }
    }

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
    /// A saved vehicle's components by slot: each slot's saved one that is still registered and is still kept there
    /// (<see cref="VehicleDefinition.Kept"/>); a save from before the components names none, and the vehicle gets its stock ones.
    /// </summary>
    Dictionary<string, ComponentDefinition> Installed(VehicleDefinition bare, SavedVehicle saved)
    {
        if (saved.Components is not { } named) return bare.Kept(bare.Slots.Where(s => s.Stock is not null).ToDictionary(s => s.Id, s => s.Stock!)).Kept;

        var given = new Dictionary<string, ComponentDefinition>();
        foreach (var (slot, id) in named)
            if (_components.GetValueOrDefault(id) is { } component) given[slot] = component;

        return bare.Kept(given).Kept;
    }

    /// <summary>
    /// A restored vehicle's component items, one per slot of its definition's: the saved item (read as the engine's container
    /// save has it, into its slot's section), else a new one of the component. What the save holds beside them is not kept.
    /// </summary>
    void Restock(Vehicle v, SavedVehicle saved)
    {
        var kept = VehicleComponents.Make();
        if (_data is not null && saved.ComponentItems is { } text)
            Locks.ContainerSave.Read(text, kept, _data.Items, null, VehicleComponents.Sections(v.Definition));

        foreach (var (slot, component) in v.Definition.Installed.OrderBy(i => i.Key, StringComparer.Ordinal))
        {
            var item = kept.Items.Find(i => i.Section == slot && i.Record == component.Id);
            VehicleComponents.Put(v.Components, slot, item ?? VehicleComponents.Item(_data?.Items, component));
        }
    }

    /// <summary>
    /// Puts a saved vehicle back: its body at the pose with its components (one that is no longer registered or no longer fits: none), its riders seated at its first
    /// step once they are in the world (a definition no mod registers now is dropped with a log line); the caller fills its inventories, returned.
    /// </summary>
    Items.Inventory[] Restore(SavedVehicle saved)
    {
        if (!_definitions.TryGetValue(saved.Definition, out var bare))
        {
            Console.Error.WriteLine($"vehicles  a saved vehicle's definition '{saved.Definition}' is not registered: dropped");
            return [];
        }

        var d = bare.WithInstalled(Installed(bare, saved));
        _physics ??= new VehiclePhysics();
        var id = new VehicleId(++_lastId);
        var v = new Vehicle(id, d, _physics.AddBody(d, saved.Position, saved.Rotation, id.Value)) { Position = saved.Position, Rotation = saved.Rotation };
        Restock(v, saved);
        v.Waiting = saved.Riders.Length == v.Riders.Length ? saved.Riders : null;
        (v.RampDown, v.RampLowered) = d.Ramp is null ? (false, 0) : (saved.RampDown, saved.RampDown ? 1 : 0);
        (v.Damage, v.Broken) = (Math.Clamp(saved.Damage, 0, d.Health), saved.Damage >= d.BrokenAt * d.Health);
        v.Destroyed = saved.Damage >= d.Health;
        if (v.Destroyed) v.Inventories = [];
        v.LightsOff = saved.LightsOff;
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
        return v.Inventories;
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
        if (v.Definition.Walker is { } walker && saved.Walk is { } walk) v.Walk = WalkerSave.Read(walk, walker.Legs.Count);
        if (saved.Held) Hold(v, true);
        else if (saved.Motion is { Length: 6 } m && m.All(float.IsFinite) && !v.Destroyed)
            _physics!.Simulation.Bodies[v.Body].Velocity = new BepuPhysics.BodyVelocity(new Vector3(m[0], m[1], m[2]), new Vector3(m[3], m[4], m[5]));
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

        if (v.Waiting is not { } waiting) return;

        v.Waiting = null;
        for (int s = 0; s < waiting.Length; s++)
        {
            var id = world.LastingIds.Find(waiting[s]);
            if (!id.IsNone) Seat(world, v.Id, id, s, tell: false);
        }
    }

    /// <summary>
    /// Adds every vehicle's pose, motion, wheels, riders, those on its deck, route and storage (each grid's items and their counts), and the walks to seats.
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
            foreach (var slot in v.Definition.AllSlots)
                hasher.Add(v.Definition.Installed.TryGetValue(slot.Id, out var component) ? Rng.StableHash(component.Id) : 0);
            hasher.Add(v.Broken);
            hasher.Add(v.Destroyed);
            hasher.Add(v.EngineOn);
            hasher.Add(v.EngineIdle);
            hasher.Add(v.Route.Goal ?? Vector3.Zero);
            hasher.Add(v.Route.Next);
            if (v.Definition.Balance is not null) hasher.Add(v.Down);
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
                }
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
        }

        Orders.Hash(ref hasher);
        hasher.Add(Exits.Count);
        hasher.Add(Repairs.Count);
        hasher.Add(SeatJobs.Count);
        hasher.Add(_collisions.Count);
        hasher.Add(_legs.Count);
        hasher.Add(Horns.Count);
        hasher.Add(Falls.Count);
        hasher.Add(Wedges.Count);
        foreach (var cheat in _cheats.Order()) hasher.Add((int)cheat);
        hasher.Add(NoticeRead);
    }

    public void Dispose()
    {
        _paths?.Dispose();
        _physics?.Dispose();
    }

    #endregion
}
