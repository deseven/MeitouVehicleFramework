using System.Collections;
using System.Numerics;
using System.Reflection;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Construction;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Items;
using Meitou.Simulation.Production;
using VehicleFramework.Vehicles;
using TownPower = VehicleFramework.Vehicles.TownPower;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Outposts with generators, lamps and batteries, whose electricity the game's own <see cref="ProductionSystem"/> shares out. The framework's patch
/// isn't there in a test (.NET may compile the patched method again, which loses it), so after each grid's turn this does what it does: runs the
/// prefix and the method it is on.
/// </summary>
sealed class TestTown : ITickSystem
{
    public const float Generates = 100, Lamp = 12, BatteryRate = 20, BatterySeconds = 5;
    public const string Generator = "test-generator", Lamps = "test-lamp", Battery = "test-bank";

    readonly TownPower.Reached _engine = TownPower.Reach();
    int _built;

    public ProductionSystem Production { get; } = new(Buildings(), GameConstants.Default, BodyOptions.Default, new ItemFactory(new GameDatabase(), GameConstants.Default), biomes: null);

    /// <summary>
    /// Whether the patch runs.
    /// </summary>
    public bool Patched { get; set; } = true;

    /// <summary>
    /// A world of the test vehicles, the electric car, a lorry with a generator to carry it and <paramref name="more"/>, with this system in it: the
    /// outposts are yet to be made (<see cref="Found"/>).
    /// </summary>
    public SimWorld World(bool combat = false, params VehicleDefinition[] more)
    {
        var sim = new SimWorld(definitions: TestVehicles.All.Values.Concat([TestDrives.ElectricCar, DeckPowerTests.Lorry, .. more]).ToDictionary(d => d.Id),
            components: TestDrives.Components, combat: combat, before: [Production, this]);
        sim.Vehicles.Towns.Engine = _engine;
        return sim;
    }

    static GameDatabase Buildings()
    {
        FcsRecord Record(string id, FcsRecordType type) => new() { StringId = id, Flags = 0x10, Name = id, RecordType = type };
        FcsRecord Function(string id, int function)
        {
            var record = Record(id, FcsRecordType.BuildingFunctionality);
            record.Ints["function"] = function;
            return record;
        }
        FcsRecord Building(string id, string function, float output, float capacity = 0)
        {
            var record = Record(id, FcsRecordType.Building);
            record.References["functionality"] = [new FcsReference(function, 0, 0, 0)];
            record.Ints["power output"] = (int)output;
            record.Ints["power capacity"] = (int)capacity;
            return record;
        }

        // One that burns nothing would be a wind generator, and there is no wind here.
        var generator = Function("generator", MachineData.GeneratorFunction);
        generator.Floats["production mult"] = 0.01f;
        generator.References["consumes"] = [new FcsReference("fuel", 10, 100, 0)];
        var file = new FcsFile();
        file.Records.AddRange([Record("fuel", FcsRecordType.Item), generator, Function("battery", MachineData.BatteryFunction), Function("lamp", 15),
            Building(Generator, "generator", Generates), Building(Battery, "battery", BatteryRate, BatterySeconds), Building(Lamps, "lamp", -Lamp)]);
        var db = new GameDatabase();
        db.Apply(file, "test.mod");
        return db;
    }

    /// <summary>
    /// A new outpost at <paramref name="at"/> with a <paramref name="radius"/> and its <paramref name="buildings"/>; their machines.
    /// </summary>
    public Machine[] Found(SimWorld sim, string name, Vector3 at, float radius, params string[] buildings)
    {
        Machine[] machines = [];
        sim.InTick(world =>
        {
            var town = world.Buildings.AddTown(at, world.Player.Faction, name);
            town.Override = radius;
            machines = [.. buildings.Select(b =>
            {
                var site = new BuildSite
                {
                    Id = $"{++_built}-zone0.0-INGAME", Record = b, Position = at, Owner = world.Player.Faction, Town = town.Number, Materials = [], Complete = true,
                };
                world.Buildings.Add(site);
                var machine = Production.Ensure(world, site)!;
                foreach (var fuel in machine.Inputs) fuel.Count = 10;
                return machine;
            })];
        });
        return machines;
    }

    public void SlowWorld(World world)
    {
        if (!Patched) return;

        foreach (object grid in (IList)typeof(ProductionSystem).GetField("_dueGrids", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Production)!)
        {
            TownPower.BeforeLoads(world, grid);
            _engine.Loads.Invoke(Production, [world, grid]);
        }
    }
}
