using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Movement;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A world for the simulation tests: flat ground (<see cref="FlatGround"/>), movement for the riders and a <see cref="VehicleSystem"/> over the
/// test definitions (<see cref="TestVehicles"/>), stepped tick by tick as the game does, without game data (no population data: no items,
/// no injuries from the game's races).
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
    /// A new world, or one loaded from <paramref name="save"/> (what <see cref="Save"/> wrote).
    /// </summary>
    public SimWorld(IReadOnlyList<IVehicleListener>? listeners = null, IReadOnlyDictionary<string, VehicleDefinition>? definitions = null, float? lakeBed = null,
        byte[]? save = null, bool carrying = false)
    {
        definitions ??= TestVehicles.All;
        foreach (var d in definitions.Values) Assert.Null(d.Problem());

        Walk = new FlatGround(Ground, lakeBed);
        // The crash rolls' purpose is the mod's own in the game: any one does here.
        Vehicles = new VehicleSystem(definitions, new TerrainEnvironment(Walk), null, synchronousPaths: true, data: null, RngPurpose.Spawn, listeners,
            TestVehicles.Components);
        var movement = new MovementSystem(new PathService(Walk, synchronous: true));
        // The game's carrying only where a test asks for it (a body put in a seat).
        Meitou.Simulation.ITickSystem[] systems = carrying
            ? [new Meitou.Simulation.Player.PlayerSystem(), _serial, movement, new Meitou.Simulation.Carrying.CarrySystem(Meitou.Data.Gameplay.GameConstants.Default, Meitou.Simulation.Bodies.BodyOptions.Default), Vehicles]
            : [new Meitou.Simulation.Player.PlayerSystem(), _serial, movement, Vehicles];
        World = new World(new WorldSettings { Threads = 1, PublishSnapshots = false }, Walk, systems);
        if (save is not null)
        {
            using var stream = new MemoryStream(save);
            Vehicles.Read(stream);
        }

        World.TellReady(fromSave: save is not null);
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
    /// Queues <paramref name="make"/>'s command for the next tick.
    /// </summary>
    public void Send(Func<long, SimCommand> make) => World.Commands.Enqueue(make(World.Tick));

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
    public void Fit(VehicleId id, string slot, ComponentDefinition? component)
    {
        InTick(_ =>
        {
            var components = Get(id).Components;
            components.Items.RemoveAll(i => i.Section == slot);
            if (component is not null) VehicleComponents.Put(components, slot, VehicleComponents.Item(null, component));
        });
    }

    /// <summary>
    /// A new item of <paramref name="component"/> in <paramref name="character"/>'s inventory, as the game's own item spawns give one.
    /// </summary>
    public Meitou.Simulation.Items.ItemInstance Give(CharacterId character, ComponentDefinition component)
    {
        var item = VehicleComponents.Item(null, component);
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
    /// A character standing at (<paramref name="x"/>, <paramref name="z"/>), in a squad of its own.
    /// </summary>
    public CharacterId AddCharacter(float x, float z, bool player = false)
    {
        var hot = new CharacterHot
        {
            Position = new Vector3(x, Walk.GroundHeight(x, z), z), Health = 100, Task = (byte)CharacterTask.Idle, MaxSpeed = 80, WalkSpeed = 15,
            Mode = SpeedMode.Free,
        };
        var squad = new Squad { Id = World.Squads.NextId(), TemplateId = "test" };
        World.Squads.Add(squad);
        var id = World.Characters.Spawn(hot, new CharacterCold { SquadId = squad.Id, Inventory = new Meitou.Simulation.Items.Inventory(), IsPlayer = player, Faction = player ? World.Player.Faction : 0 }, World.Tick);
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
