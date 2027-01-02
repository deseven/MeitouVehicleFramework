using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What a mod has changed about a saved vehicle since: a part it can't have any more gives way to its slot's stock one and the rest stays; one that is
/// another vehicle by now (slots gone, other built-in tanks, saved before the components) comes back as a stock one in its place. One whose parts are
/// all known comes back as it was, its empty slots too, and a wreck stays one.
/// </summary>
public class UnknownConfigurationTests
{
    const string Line = "test-line", TankSlot = "tank";

    static readonly ComponentDefinition Tank = new("test-line-tank") { Name = "Fuel tank", Kind = "tank", Width = 2, Height = 2, Weight = 10, Fuel = 60 };
    static readonly ComponentDefinition Drum = Tank with { Id = "test-line-drum", Name = "Drum", Fuel = 0, FuelCargo = 200 };
    static readonly ComponentDefinition Engine = TestVehicles.TunedEngine with { Id = "test-line-engine", Burn = 360 };

    static SlotDefinition Of(VehicleDefinition d, string slot) => d.Slots.Single(s => s.Id == slot);

    /// <summary>
    /// The line's first build: an engine burning fuel from a tank in its slot.
    /// </summary>
    static readonly VehicleDefinition First = TestVehicles.CarDefinition with
    {
        Id = Line,
        Slots =
        [
            Of(TestVehicles.CarDefinition, TestVehicles.EngineSlot) with { Stock = Engine }, Of(TestVehicles.CarDefinition, TestVehicles.WheelSlot),
            Of(TestVehicles.CarDefinition, TestVehicles.RackSlot), new SlotDefinition(TankSlot) { Name = "Tank", Kind = "tank", Width = 2, Height = 2, Stock = Tank },
        ],
    };

    /// <summary>
    /// The same by steam: no engine slot, water where the tank was and its carbon in a slot of its own.
    /// </summary>
    static readonly VehicleDefinition Steamed = SteamCar with
    {
        Id = Line, Slots = [Of(First, TestVehicles.WheelSlot), Of(First, TestVehicles.RackSlot), Of(SteamCar, WaterSlot) with { Id = TankSlot }, Of(SteamCar, CarbonSlot)],
    };

    static SimWorld World(VehicleDefinition line, byte[]? save = null, params ComponentDefinition[] gone) => new(
        definitions: TestVehicles.All.Values.Append(line).ToDictionary(d => d.Id), components: [.. ((ComponentDefinition[])[.. Components, Tank, Drum, Engine]).Except(gone)], save: save);

    /// <summary>
    /// A save of the first build (or <paramref name="line"/>) after some use: guns with their seats on its rack, an upgrade in its engine, a part-full tank
    /// not to be used, damage, its driver and a gunner in it.
    /// </summary>
    static byte[] Saved(Action<SimWorld, Vehicle>? change = null, VehicleDefinition? line = null)
    {
        using var sim = World(line ?? First);
        var v = sim.Get(sim.Spawn(Line, 100, 50));
        sim.Fit(v.Id, TestVehicles.RackSlot, TestVehicles.GunRack);
        sim.Fit(v.Id, TestVehicles.GunSlot1, TestVehicles.Rifle);
        sim.Fit(v.Id, TestVehicles.UpgradeSlot1, TestVehicles.Boost);
        sim.Send(tick => new SetVehicleFuel(v.Id, 13) { Slot = TankSlot, Tick = tick });
        sim.Send(tick => new SetFuelTap(v.Id, TankSlot, FuelSwitch.Use, false) { Tick = tick });
        sim.Send(tick => new SetFuelTap(v.Id, TankSlot, FuelSwitch.Takes, false) { Tick = tick });
        Assert.True(sim.Seat(v.Id, sim.AddCharacter(70, 20, player: true)));
        Assert.True(sim.Seat(v.Id, sim.AddCharacter(70, 30, player: true), TestVehicles.Gunner1));
        sim.Hit(v.Id, v.Definition.Health / 4);
        sim.RunSeconds(2);
        Assert.True(v.Damage > 0);
        change?.Invoke(sim, v);
        return sim.Save();
    }

    /// <summary>
    /// <paramref name="save"/> with the line's vehicle as <paramref name="change"/> leaves its entry.
    /// </summary>
    static byte[] Written(byte[] save, Action<JsonObject> change)
    {
        var json = JsonNode.Parse(save)!;
        change(json["Vehicles"]!.AsArray().First(v => v!["Definition"]!.GetValue<string>() == Line)!.AsObject());
        return Encoding.UTF8.GetBytes(json.ToJsonString());
    }

    static string[] Parts(Vehicle v) => [.. v.Definition.Installed.Values.Select(c => c.Id).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Asserts that <paramref name="v"/> is as one of <paramref name="line"/> comes: its parts, whole, its tanks full but those of a transport's fuel, and their switches.
    /// </summary>
    static void Stock(VehicleDefinition line, Vehicle v)
    {
        using var sim = World(line);
        var fresh = sim.Get(sim.Spawn(Line));
        Assert.Equal(Parts(fresh), Parts(v));
        Assert.Equal(0, v.Damage);
        Assert.Equal(FuelTanks.Of(fresh).Select(t => (t.Pool, FuelTanks.Litres(fresh, t), t.Tap)), FuelTanks.Of(v).Select(t => (t.Pool, FuelTanks.Litres(v, t), t.Tap)));
        Assert.Equal(fresh.Boiler?.Temperature, v.Boiler?.Temperature);
    }

    [Fact]
    public void WithOtherSlotsItComesBackAsAStockOneInItsPlace()
    {
        (VehicleId, Vector3) was = default;
        var driver = LastingId.None;
        byte[] save = Saved((sim, v) => (was, driver) = ((v.Id, v.Position), sim.World.LastingIds.GetOrGive(v.Driver)));
        using var sim = World(Steamed, save);
        var v = Assert.Single(sim.Vehicles.All);

        Assert.Equal(was, (v.Id, v.Position));
        Stock(Steamed, v);
        // Who sat on the rack has no seat now.
        Assert.Equal([driver, LastingId.None], v.Waiting!);
        sim.RunSeconds(1);

        Stock(Steamed, v);
        Assert.InRange(Vector3.Distance(was.Item2, v.Position), 0, 2);
        Assert.Empty(sim.World.GroundItems.All);
    }

    [Theory]
    [InlineData("other built-in tanks")]
    [InlineData("a save from before the components")]
    public void AnotherVehicleByNowComesBackAsAStockOneAndDrives(string why)
    {
        byte[] save = Saved((sim, v) => sim.Fit(v.Id, TestVehicles.RackSlot, TestVehicles.Rack));
        var line = First;
        if (why == "other built-in tanks") line = First with { FuelCapacity = 50, BuiltInTanks = [new BuiltInTank("Left tank", 25, default), new BuiltInTank("Right tank", 25, default)] };
        else save = Written(save, entry => entry.Remove("Components"));

        using var loaded = World(line, save);
        var v = Assert.Single(loaded.Vehicles.All);
        Stock(line, v);
        Drives(loaded, v);
    }

    /// <summary>
    /// Asserts that <paramref name="v"/> goes where it is sent (the test world saves no characters: a driver sits down as it is loaded).
    /// </summary>
    static void Drives(SimWorld loaded, Vehicle v)
    {
        var driver = loaded.AddCharacter(70, 20, player: true);
        Assert.True(loaded.Seat(v.Id, driver));
        var start = v.Position;
        loaded.Send(tick => new MoveOrder([driver], v.Position + v.Forward * 500) { Tick = tick });
        loaded.RunSeconds(10);
        Assert.True(Vector3.Distance(start, v.Position) > 100, $"moved {Vector3.Distance(start, v.Position)}");
    }

    [Fact]
    public void APartNoModHasAnyMoreGivesWayToItsSlotsStockOneAndTheRestStays()
    {
        float damage = 0;
        LastingId[] riders = [];
        byte[] save = Saved((sim, v) =>
        {
            sim.Fit(v.Id, TankSlot, Drum);
            (damage, riders) = (v.Damage, [.. v.Riders.Select(r => r.IsNone ? LastingId.None : sim.World.LastingIds.GetOrGive(r))]);
        });
        using var loaded = World(First, save, Drum);
        var v = Assert.Single(loaded.Vehicles.All);

        Assert.Equal(((string[])[Engine.Id, Tank.Id, TestVehicles.Boost.Id, TestVehicles.GunRack.Id, TestVehicles.Rifle.Id, TestVehicles.SmallWheels.Id]).Order(StringComparer.Ordinal), Parts(v));
        // The new tank is as it comes: the switches saved were the other's.
        Assert.Equal((60, new FuelTap(Use: true, Gives: false, Takes: true)), (FuelTanks.Total(v, FuelPool.Tanks), Assert.Single(FuelTanks.Of(v)).Tap));
        Assert.Equal(damage, v.Damage);
        Assert.Equal(riders, v.Waiting!);
        Drives(loaded, v);
    }

    [Fact]
    public void APartItsSlotDoesntTakeAnyMoreLeavesItEmptyWithoutAStockOne()
    {
        var line = First with { Slots = [.. First.Slots.Select(s => s.Id == TestVehicles.RackSlot ? s with { Kind = "test-other" } : s)] };
        using var loaded = World(line, Saved());
        var v = Assert.Single(loaded.Vehicles.All);

        Assert.Equal(((string[])[Engine.Id, Tank.Id, TestVehicles.Boost.Id, TestVehicles.SmallWheels.Id]).Order(StringComparer.Ordinal), Parts(v));
        Assert.Equal((13, new FuelTap(Use: false, Gives: false, Takes: false)), (FuelTanks.Total(v, FuelPool.Tanks), Assert.Single(FuelTanks.Of(v)).Tap));
        Assert.True(v.Damage > 0);
        // The gunner sat on the rack.
        Assert.Equal((true, 1), (v.Waiting![0] != LastingId.None, v.Waiting.Count(r => r != LastingId.None)));
        loaded.RunSeconds(1);
        Assert.Empty(loaded.World.GroundItems.All);
    }

    /// <summary>
    /// A transport's tank in the place of another comes empty, as a new vehicle's does.
    /// </summary>
    [Fact]
    public void ATransportTankInAnothersPlaceIsEmpty()
    {
        var large = Drum with { Id = "test-line-drum-large", FuelCargo = 400 };
        var hauler = First with { Slots = [.. First.Slots, new SlotDefinition("drum") { Name = "Drum", Kind = "tank", Width = 2, Height = 2, Stock = Drum }] };
        byte[] save = Written(Saved(line: hauler), entry => entry["Components"]!["drum"] = large.Id);
        using var loaded = World(hauler, save);
        var v = Assert.Single(loaded.Vehicles.All);

        Assert.Equal(Drum.Id, v.Definition.Installed["drum"].Id);
        Assert.Equal((13, 0), (FuelTanks.Total(v, FuelPool.Tanks), FuelTanks.Total(v, FuelPool.Cargo)));
    }

    /// <summary>
    /// What is left beside the stock parts may be a fit that can't be built: then it is a stock one.
    /// </summary>
    [Fact]
    public void WhereTheRestCantBeKeptItIsAStockOne()
    {
        static VehicleDefinition Weakened(VehicleDefinition d) => d with { Health = d.Health - 0.6f * TestVehicles.CarDefinition.Health };
        var rack = TestVehicles.Rack with { Id = "test-line-rack", Apply = Weakened };
        var tank = Tank with { Id = "test-line-tank-new", Apply = Weakened };
        var line = First with { Slots = [.. First.Slots.Select(s => s.Id == TankSlot ? s with { Stock = tank } : s)] };
        byte[] save = Written(Saved(), entry =>
        {
            entry["Components"]![TestVehicles.RackSlot] = rack.Id;
            entry["Components"]![TankSlot] = "test-line-gone";
            entry["Damage"] = 1;
        });
        using var loaded = new SimWorld(definitions: TestVehicles.All.Values.Append(line).ToDictionary(d => d.Id), components: [.. Components, Engine, rack, tank], save: save);
        var v = Assert.Single(loaded.Vehicles.All);

        Assert.Equal(((string[])[Engine.Id, tank.Id, TestVehicles.SmallWheels.Id]).Order(StringComparer.Ordinal), Parts(v));
        Assert.Equal(0, v.Damage);
    }

    [Fact]
    public void WhatItBecameIsKeptByLaterSaves()
    {
        using var sim = World(Steamed, Saved());
        var v = Assert.Single(sim.Vehicles.All);
        sim.RunSeconds(1);
        // Used since: some of the water is gone and the bunker sold.
        Fill(sim, v, FuelPool.Water, 7);
        sim.Fit(v.Id, CarbonSlot, null);
        sim.RunSeconds(2);

        byte[] save = sim.Save();
        using var again = World(Steamed, save);
        using var twin = World(Steamed, save);
        var same = Assert.Single(again.Vehicles.All);

        Assert.Equal(7, FuelTanks.Total(same, FuelPool.Water), 0.01f);
        Assert.False(same.Definition.Installed.ContainsKey(CarbonSlot));
        for (int tick = 0; tick < 60; tick++)
        {
            sim.Run(1);
            again.Run(1);
            twin.Run(1);
            Assert.True(sim.Hash() == again.Hash() && again.Hash() == twin.Hash(), $"the loaded worlds parted at tick {tick}");
        }
    }

    [Fact]
    public void AWreckStaysOne()
    {
        byte[] save = Saved((sim, v) =>
        {
            sim.Hit(v.Id, 10 * v.Definition.Health);
            sim.RunSeconds(1);
            Assert.True(v.Destroyed);
        });
        using var sim = World(Steamed, save);
        var v = Assert.Single(sim.Vehicles.All);
        sim.RunSeconds(1);

        Assert.True(v.Destroyed);
        Assert.False(v.Definition.Installed.ContainsKey(CarbonSlot));
    }

    [Fact]
    public void OneOfKnownPartsComesBackAsItWas()
    {
        // A slot more than it was saved with is only an empty one.
        var roomier = First with { Slots = [.. First.Slots, new SlotDefinition("more") { Name = "More", Kind = "tank", Width = 2, Height = 2, Stock = Tank }] };
        using var sim = World(roomier, Saved((sim, v) => sim.Fit(v.Id, TestVehicles.WheelSlot, null)));
        var v = Assert.Single(sim.Vehicles.All);

        Assert.Equal(((string[])[Engine.Id, Tank.Id, TestVehicles.Boost.Id, TestVehicles.GunRack.Id, TestVehicles.Rifle.Id]).Order(StringComparer.Ordinal), Parts(v));
        Assert.True(v.Damage > 0);
        Assert.Equal(13, FuelTanks.Total(v, FuelPool.Tanks), 0.01f);
        Assert.False(v.Waiting![TestVehicles.Gunner1].IsNone);
    }

    /// <summary>
    /// Saved items of a record the data no longer has, in a vehicle's storage and its ammo store, are left out as the engine leaves out any
    /// unknown record (the game's own containers too), without an error; the rest loads.
    /// </summary>
    [Fact]
    public void ItemsNoLongerRegisteredInAStorageOrAnAmmoStoreAreLeftOut()
    {
        var then = SimWorld.Records([Tank, TestVehicles.Rack, TestVehicles.Ammo]);
        var now = SimWorld.Records([TestVehicles.Rack, TestVehicles.Ammo]);
        var saved = new Inventory(8, 8);
        saved.AddTo("main", then.Create(Tank.Id)!);
        saved.AddTo("main", then.Create(TestVehicles.Rack.Id)!);
        saved.AddTo("main", then.Create(TestVehicles.Ammo.Id)!);
        string text = Meitou.Simulation.Locks.ContainerSave.Write(saved)!;

        var grids = new[] { new Inventory(8, 8) };
        Assert.Empty(VehicleInventories.Load([text], grids, now, null));
        Assert.Equal([TestVehicles.Ammo.Id, TestVehicles.Rack.Id], grids[0].Items.Select(i => i.Record).Order(StringComparer.Ordinal));

        Inventory? store = new(8, 8);
        var left = VehicleAmmo.Load(text, store, now, record => record == TestVehicles.Ammo.Id);
        Assert.Equal(TestVehicles.Ammo.Id, Assert.Single(store.Items).Record);
        Assert.Equal(TestVehicles.Rack.Id, Assert.Single(left).Record);
    }
}
