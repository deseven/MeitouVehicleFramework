using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Movement;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A world for the simulation tests: flat ground (<see cref="FlatGround"/>), movement for the riders and a <see cref="VehicleSystem"/> over the
/// test definitions (<see cref="TestVehicles"/>), stepped tick by tick as the game does, without game data (no population data: no injuries
/// from the game's races); the components' items are made from records of their own (<see cref="Records"/>), as the framework's data phase
/// makes them, so they go through a save as the game's do.
/// </summary>
sealed class SimWorld : IDisposable
{
    /// <summary>
    /// The terrain's height everywhere but the lake.
    /// </summary>
    public const float Ground = 1000;

    public World World { get; }
    readonly SerialSteps _serial = new();
    public VehicleSystem Vehicles { get; }
    public FlatGround Walk { get; }
    /// <summary>
    /// What the vehicles' scene and the shells' buildings are read from: a test puts its buildings up here.
    /// </summary>
    public TerrainEnvironment Environment { get; }

    /// <summary>
    /// A new world, or one loaded from <paramref name="save"/> (what <see cref="Save"/> wrote). Its water is flat unless a test gives it
    /// <paramref name="waves"/> (<see cref="IHullWaves"/>; the game's come from the drawn water). <paramref name="components"/> are registered
    /// besides <see cref="TestVehicles.Components"/>, <paramref name="fuels"/> are the fuel items (the game's own unless given), <paramref name="tick"/> the seconds of a tick. The characters play no clips unless a test gives their <paramref name="animation"/>.
    /// With <paramref name="workers"/> the vehicles' ways are searched on other threads, as in the game, and not within the tick. <paramref name="before"/>
    /// are systems of the game's that step before the vehicles.
    /// </summary>
    public SimWorld(IReadOnlyList<IVehicleListener>? listeners = null, IReadOnlyDictionary<string, VehicleDefinition>? definitions = null, float? lakeBed = null,
        byte[]? save = null, bool carrying = false, bool combat = false, Func<float, float, float>? shape = null, IHullWaves? waves = null,
        IEnumerable<ComponentDefinition>? components = null, AnimationSystem? animation = null, IReadOnlyDictionary<string, float>? fuels = null, float tick = 1f / 30,
        bool workers = false, IReadOnlyList<Meitou.Simulation.ITickSystem>? before = null)
    {
        var registered = TestVehicles.Components.Values.Concat(components ?? []).ToDictionary(c => c.Id);
        definitions ??= TestVehicles.All;
        foreach (var d in definitions.Values) Assert.Null(d.Problem());

        Walk = new FlatGround(Ground, lakeBed, shape);
        Environment = new TerrainEnvironment(Walk);
        // The crash rolls' purpose is the mod's own in the game: any one does here.
        Vehicles = new VehicleSystem(definitions, Environment, null, synchronousPaths: !workers, data: null, RngPurpose.Spawn, listeners,
            registered, fuels, items: Records(definitions.Values.SelectMany(d => d.Slots).Select(s => s.Stock).OfType<ComponentDefinition>()
                .Concat(registered.Values)))
        {
            Waves = waves,
        };
        var movement = new MovementSystem(new PathService(Walk, synchronous: true));
        // The game's carrying and combat only where a test asks for them (a body put in a seat, a weapon that shoots).
        List<Meitou.Simulation.ITickSystem> systems = [new Meitou.Simulation.Player.PlayerSystem(), _serial, movement];
        if (carrying) systems.Add(new Meitou.Simulation.Carrying.CarrySystem(Meitou.Data.Gameplay.GameConstants.Default, Meitou.Simulation.Bodies.BodyOptions.Default));
        if (combat) systems.Add(Combat());
        if (animation is not null) systems.Add(animation);
        systems.AddRange(before ?? []);
        systems.Add(Vehicles);
        World = new World(new WorldSettings { Threads = 1, PublishSnapshots = false, TickSeconds = tick }, Walk, [.. systems]);
        if (save is not null)
        {
            using var stream = new MemoryStream(save);
            Vehicles.Read(stream);
        }

        World.TellReady(fromSave: save is not null);
    }

    /// <summary>
    /// The game's combat with the base game's constants and no techniques: shots and their flight, no melee.
    /// </summary>
    static Meitou.Simulation.Combat.CombatSystem Combat() =>
        new([], Meitou.Data.Gameplay.Combat.CombatConstants.BaseGame, Meitou.Data.Gameplay.GameConstants.Default,
            Meitou.Simulation.Bodies.BodyOptions.Default, new Meitou.Data.Gameplay.AnimationLengths());

    /// <summary>
    /// An item factory over an ITEM record for each of <paramref name="components"/>, with the fields the framework's data phase gives it
    /// (<see cref="VehicleComponents.Describe"/>).
    /// </summary>
    internal static Meitou.Simulation.Items.ItemFactory Records(IEnumerable<ComponentDefinition> components)
    {
        const uint NewRecord = 0x10;
        var file = new Meitou.Data.Fcs.FcsFile();
        foreach (var c in components.DistinctBy(c => c.Id))
        {
            var record = new Meitou.Data.Fcs.FcsRecord { StringId = c.Id, Name = c.Name, RecordType = Meitou.Data.Fcs.FcsRecordType.Item, Flags = NewRecord };
            VehicleComponents.Describe(record, c, shipped: false);
            file.Records.Add(record);
        }

        var db = new Meitou.Data.GameDatabase();
        db.Apply(file, "test.mod");
        return new Meitou.Simulation.Items.ItemFactory(db, Meitou.Data.Gameplay.GameConstants.Default);
    }

    /// <summary>
    /// The vehicles as the game's save writes them.
    /// </summary>
    public byte[] Save()
    {
        using var stream = new MemoryStream();
        Vehicles.Write(stream);
        return stream.ToArray();
    }

    public long Tick => World.Tick;

    /// <summary>
    /// Runs <paramref name="ticks"/> ticks.
    /// </summary>
    public void Run(int ticks)
    {
        for (int i = 0; i < ticks; i++) World.RunTick(publish: false);
    }

    /// <summary>
    /// Runs ticks for <paramref name="seconds"/> of game time.
    /// </summary>
    public void RunSeconds(float seconds) => Run((int)MathF.Ceiling(seconds / World.TickSeconds));

    /// <summary>
    /// Runs the ticks a move order just queued waits as a click (<see cref="PlayerMoves"/>), to the one it is carried out in.
    /// </summary>
    public void RunClick() => RunSeconds(PlayerMoves.ClickSeconds);

    /// <summary>
    /// Queues <paramref name="make"/>'s command for the next tick.
    /// </summary>
    public void Send(Func<long, SimCommand> make) => World.Commands.Enqueue(make(World.Tick));

    /// <summary>
    /// Switches <paramref name="cheat"/> at the next tick, run here.
    /// </summary>
    public void Cheat(VehicleCheat cheat, bool on)
    {
        Send(tick => new SetVehicleCheat(cheat, on) { Tick = tick });
        Run(1);
    }

    /// <summary>
    /// <paramref name="damage"/> done to vehicle <paramref name="id"/> as a <see cref="DamageVehicle"/> command, over one tick.
    /// </summary>
    public void Hit(VehicleId id, float damage)
    {
        Send(tick => new DamageVehicle(id, damage) { Tick = tick });
        Run(1);
    }

    /// <summary>
    /// A vehicle of <paramref name="definition"/> put on the ground at (<paramref name="x"/>, <paramref name="z"/>) facing <paramref name="yaw"/>.
    /// </summary>
    public VehicleId Spawn(string definition, float x = 0, float z = 0, float yaw = 0)
    {
        var id = Vehicles.Spawn(World, definition, new Vector3(x, Ground, z), yaw);
        Assert.False(id.IsNone, $"no {definition} spawned");
        return id;
    }

    /// <summary>
    /// Puts a new item of <paramref name="component"/> (null: nothing) into <paramref name="slot"/> of vehicle <paramref name="id"/>'s
    /// components inventory in place of what is there, as anything that moves items would, and runs the tick that fits the vehicle to it.
    /// </summary>
    public void Fit(VehicleId id, string slot, ComponentDefinition? component) =>
        Swap(id, slot, component is null ? null : VehicleComponents.Item(Vehicles.Factory, component));

    /// <summary>
    /// Puts <paramref name="item"/> (null: nothing) into <paramref name="slot"/> of vehicle <paramref name="id"/>'s components inventory in place
    /// of what is there, and runs the tick that fits the vehicle to it; the item that was there (null: none).
    /// </summary>
    public Meitou.Simulation.Items.ItemInstance? Swap(VehicleId id, string slot, Meitou.Simulation.Items.ItemInstance? item)
    {
        Meitou.Simulation.Items.ItemInstance? was = null;
        InTick(_ =>
        {
            var components = Get(id).Components;
            was = VehicleComponents.In(components, slot);
            components.Items.RemoveAll(i => i.Section == slot);
            if (item is not null) VehicleComponents.Put(components, slot, item);
        });
        return was;
    }

    /// <summary>
    /// A new item of <paramref name="component"/> in <paramref name="character"/>'s inventory, as the game's own item spawns give one.
    /// </summary>
    public Meitou.Simulation.Items.ItemInstance Give(CharacterId character, ComponentDefinition component)
    {
        var item = VehicleComponents.Item(Vehicles.Factory, component);
        InTick(world => Assert.True(world.Characters.TryResolveNext(character, out int slot) && world.Characters.Cold(slot)!.Inventory!.Add(item)));
        return item;
    }

    public Vehicle Get(VehicleId id) => Vehicles.Find(id) ?? throw new InvalidOperationException($"no vehicle {id.Value}");

    /// <summary>
    /// Runs <paramref name="step"/> in the next tick's serial phase, and that tick.
    /// </summary>
    public void InTick(Action<World> step)
    {
        _serial.Enqueue(step);
        Run(1);
    }

    /// <summary>
    /// Seats <paramref name="character"/> in vehicle <paramref name="id"/> (<see cref="VehicleSystem.Seat"/>) over one tick.
    /// </summary>
    public bool Seat(VehicleId id, CharacterId character, int seat = -1)
    {
        bool seated = false;
        InTick(world => seated = Vehicles.Seat(world, id, character, seat));
        return seated;
    }

    /// <summary>
    /// The vehicle system's state hash.
    /// </summary>
    public ulong Hash()
    {
        var hasher = new StateHasher();
        Vehicles.Hash(ref hasher);
        return hasher.Value;
    }

    /// <summary>
    /// A character standing at (<paramref name="x"/>, <paramref name="z"/>), in a squad of its own, <paramref name="carrying"/> what it has (nothing unless given).
    /// </summary>
    public CharacterId AddCharacter(float x, float z, bool player = false, Meitou.Simulation.Items.Inventory? carrying = null)
    {
        var hot = new CharacterHot
        {
            Position = new Vector3(x, Walk.GroundHeight(x, z), z), Health = 100, Task = (byte)CharacterTask.Idle, MaxSpeed = 80, WalkSpeed = 15,
            Mode = SpeedMode.Free,
        };
        var squad = new Squad { Id = World.Squads.NextId(), TemplateId = "test" };
        World.Squads.Add(squad);
        var id = World.Characters.Spawn(hot, new CharacterCold { SquadId = squad.Id, Inventory = carrying ?? new Meitou.Simulation.Items.Inventory(), IsPlayer = player, Faction = player ? World.Player.Faction : 0 }, World.Tick);
        squad.Members.Add(id);
        squad.Leader = id;
        return id;
    }

    public void Dispose()
    {
        Vehicles.Dispose();
        World.Dispose();
    }
}
