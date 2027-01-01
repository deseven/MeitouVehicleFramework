using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A steam engine (<see cref="VehicleBoiler"/>): heated up from cold in its time before the vehicle goes, cooling once its fire is out; whose the
/// fire is (the driver's, the switch's, the dynamo's); water and carbon used by the work done, each from its own stores, and the vehicle out of
/// either refused with the reason; orders given to a cold one kept and told of once; a boiler through a save.
/// </summary>
public class SteamTests
{
    static void Keep(SimWorld sim, Vehicle v, bool on)
    {
        sim.Send(tick => new KeepSteam(v.Id, on) { Tick = tick });
        sim.Run(1);
    }

    static VehicleSnapshot View(SimWorld sim, Vehicle v) => sim.Vehicles.View(sim.World, v.Id)!;

    [Fact]
    public void AColdOneStandsUntilItsSteamIsUpThenGoesAndIsKeptHot()
    {
        using var sim = World();
        var (v, driver) = Manned(sim, Steam);
        Assert.Equal(SteamPlant.Ambient, v.Boiler!.Temperature, 1f);
        var from = v.Position;
        Order(sim, Ahead(v, 400), driver);

        float took = 0;
        for (; !v.EngineRuns && took < 2 * Plant.HeatSeconds; took += sim.World.TickSeconds)
        {
            Assert.True(v.EngineOn);
            Assert.Equal(0, v.Watts);
            sim.Run(1);
        }

        Assert.Equal(Plant.HeatSeconds, took, 0.3f);
        Assert.True(Vector3.Distance(from, v.Position) < 1, $"moved {Vector3.Distance(from, v.Position)} without steam");
        Assert.NotNull(v.Route.Goal);
        sim.RunSeconds(20);
        Assert.Null(v.Route.Goal);
        Assert.True(v.Position.Z - from.Z > 350, $"went {v.Position.Z - from.Z}");
        Assert.Equal(SteamPlant.Working, v.Boiler.Temperature);
    }

    [Fact]
    public void WithItsFireOutItCoolsByItsTimeConstantStaysReadyForAWhileAndEndsCold()
    {
        using var sim = World();
        var v = sim.Get(sim.Spawn(Steam));
        sim.Run(1);
        Heat(sim, v);
        Assert.True(v.Boiler!.Ready);

        sim.RunSeconds(1);
        Assert.True(v.Boiler.Ready, $"cold after a second: {v.Boiler.Temperature}");
        sim.RunSeconds(Plant.CoolSeconds - 1);
        Assert.False(v.Boiler.Ready);
        Assert.Equal((SteamPlant.Working - SteamPlant.Ambient) * MathF.Exp(-1), v.Boiler.Temperature - SteamPlant.Ambient, 1f);

        sim.RunSeconds(10 * Plant.CoolSeconds);
        Assert.Equal(SteamPlant.Ambient, v.Boiler.Temperature);
        Assert.Equal(0, v.Boiler.Fire);
    }

    /// <summary>
    /// A warm boiler is ready sooner: what is left of the heating is told, and true.
    /// </summary>
    [Theory]
    [InlineData(SteamPlant.Ambient)]
    [InlineData(100)]
    public void TheTimeLeftIsWhatItTakes(float from)
    {
        using var sim = World();
        var (v, _) = Manned(sim, Steam);
        Heat(sim, v, from);
        float told = View(sim, v).Boiler!.Value.SecondsLeft;

        int ticks = 0;
        for (; !v.Boiler!.Ready && ticks < 1000; ticks++) sim.Run(1);

        Assert.Equal(told, ticks * sim.World.TickSeconds, 0.1f);
        Assert.Equal((true, 0f), (View(sim, v).Boiler!.Value.Ready, View(sim, v).Boiler!.Value.SecondsLeft));
    }

    [Fact]
    public void TheFireBurnsForAsLongAsADriverIsAboardAndGoesOutWithThem()
    {
        using var sim = World();
        var (v, driver) = Manned(sim, Steam);
        sim.RunSeconds(VehicleEngines.IdleMost + 5);
        Assert.True(v.EngineOn);
        Assert.True(v.Boiler!.Fire > 0);

        Leave(sim, driver);

        Assert.False(v.EngineOn);
        Assert.Equal((0f, 0f), (v.Boiler.Fire, v.Feeds[1].Burn));
    }

    [Fact]
    public void KeepSteamUpKeepsAFireWithoutADriverAndLightsNone()
    {
        using var sim = World();
        var v = sim.Get(sim.Spawn(Steam));
        Keep(sim, v, true);
        sim.RunSeconds(1);
        Assert.False(v.EngineOn);

        var driver = sim.AddCharacter(-30, -30);
        Assert.True(sim.Seat(v.Id, driver, 0));
        sim.RunSeconds(1);
        Leave(sim, driver);
        sim.RunSeconds(2 * Plant.HeatSeconds);
        Assert.True(v.EngineOn);
        Assert.Equal(SteamPlant.Working, v.Boiler!.Temperature);
        Assert.True(View(sim, v).Boiler!.Value.Keep);

        Keep(sim, v, false);
        Assert.False(v.EngineOn);
    }

    /// <summary>
    /// The player decides by the price the window names, so it is told before the switch is on, and it is what the fire then burns.
    /// </summary>
    [Fact]
    public void WhatKeepingSteamUpCostsIsToldAndTrue()
    {
        using var sim = World();
        var (v, driver) = Manned(sim, Steam);
        Heat(sim, v);
        float told = View(sim, v).Boiler!.Value.Keeping;
        Assert.True(told > 0);

        Keep(sim, v, true);
        Leave(sim, driver);
        sim.RunSeconds(1);
        double before = Left(v, FuelPool.Carbon);
        sim.RunSeconds(60);
        Assert.Equal(told * 60 / 3600, before - Left(v, FuelPool.Carbon), 1e-3);
    }

    /// <summary>
    /// However its driver was lost, nobody tends the fire.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADriverWhoGoesDownLeavesAFireOnlyWhereItIsKept(bool kept)
    {
        using var sim = World();
        var (v, driver) = Manned(sim, Steam);
        Keep(sim, v, kept);
        sim.InTick(world =>
        {
            if (world.Characters.TryResolveNext(driver, out int slot)) (world.Characters.Cold(slot)!.Medical = new MedicalState([])).KnockOut(600);
        });
        sim.RunSeconds(1);

        Assert.True(v.Driver.IsNone);
        Assert.Equal(kept, v.EngineOn);
    }

    static (SimWorld Sim, Vehicle V, CharacterId Driver, CharacterId Gunner) Armed()
    {
        var sim = World();
        var (v, driver) = Manned(sim, Steam);
        sim.Fit(v.Id, TestVehicles.RackSlot, TestVehicles.GunRack);
        sim.Fit(v.Id, TestVehicles.GunSlot1, TestVehicles.Harpoon);
        var gunner = sim.AddCharacter(-60, 0, player: true);
        Assert.True(sim.Seat(v.Id, gunner, TestVehicles.Gunner1));
        return (sim, v, driver, gunner);
    }

    [Fact]
    public void ItsDynamoWorksOnlyWithSteamUpAndKeepsTheFireForWhatNeedsIt()
    {
        var (sim, v, driver, gunner) = Armed();
        using var _ = sim;
        sim.RunSeconds(1);
        Assert.False(v.Boiler!.Ready);
        Assert.True(v.Stations[TestVehicles.Mount1].Unpowered);
        Assert.Equal(0, v.EngineLoad);

        Heat(sim, v);
        sim.Run(1);
        Assert.False(v.Stations[TestVehicles.Mount1].Unpowered);
        Assert.Equal(Watts - TestVehicles.HarpoonDraw * v.Definition.Power.UnitWatts, v.Watts);

        // The gunner has it kept, then nobody does.
        Leave(sim, driver);
        sim.RunSeconds(5);
        Assert.True(v.EngineOn);
        Assert.False(v.Stations[TestVehicles.Mount1].Unpowered);
        Leave(sim, gunner);
        sim.Run(1);
        Assert.False(v.EngineOn);
    }

    [Fact]
    public void AGunnerAloneLightsNoFire()
    {
        using var sim = World();
        var v = sim.Get(sim.Spawn(Steam));
        sim.Fit(v.Id, TestVehicles.RackSlot, TestVehicles.GunRack);
        sim.Fit(v.Id, TestVehicles.GunSlot1, TestVehicles.Harpoon);
        Assert.True(sim.Seat(v.Id, sim.AddCharacter(-60, 0), TestVehicles.Gunner1));
        sim.RunSeconds(2);

        Assert.False(v.EngineOn);
        Assert.True(v.Stations[TestVehicles.Mount1].Unpowered);
    }

    /// <summary>
    /// Heating up it burns all the carbon its fire takes and no water, and under its working temperature still all the carbon; at rest under steam
    /// the idle shares; what it uses is what its stores lose.
    /// </summary>
    [Fact]
    public void ItUsesCarbonToHeatUpAndBothToStandUnderSteam()
    {
        using var sim = World();
        var (v, _) = Manned(sim, Steam);
        float kilowatts = Watts / 1000, water = Plant.Water * kilowatts, carbon = Plant.Carbon * kilowatts;
        sim.RunSeconds(1);
        Assert.Equal((0f, carbon, 1f), (v.Feeds[0].Burn, v.Feeds[1].Burn, v.Boiler!.Fire));
        double coal = Left(v, FuelPool.Carbon);
        sim.RunSeconds(5);
        Assert.Equal(carbon * 5 / 3600, coal - Left(v, FuelPool.Carbon), 1e-3);
        Assert.Equal(Water, Left(v, FuelPool.Water));

        Heat(sim, v, (SteamPlant.Ready + SteamPlant.Working) / 2);
        sim.Run(2);
        Assert.True(v.EngineRuns);
        Assert.Equal(carbon, v.Feeds[1].Burn);
        Assert.Equal(water * Plant.WaterIdle, v.Feeds[0].Burn, 1e-3f * water);

        Heat(sim, v);
        sim.Run(1);
        Assert.Equal(water * Plant.WaterIdle, v.Feeds[0].Burn, 1e-3f * water);
        Assert.Equal(carbon * Plant.CarbonIdle, v.Feeds[1].Burn, 1e-3f * carbon);
        Assert.Equal(Plant.CarbonIdle, v.Boiler.Fire, 1e-3f);
        var before = (Water: Left(v, FuelPool.Water), Carbon: Left(v, FuelPool.Carbon));
        sim.RunSeconds(30);
        Assert.Equal(water * Plant.WaterIdle * 30 / 3600, before.Water - Left(v, FuelPool.Water), 1e-3);
        Assert.Equal(carbon * Plant.CarbonIdle * 30 / 3600, before.Carbon - Left(v, FuelPool.Carbon), 1e-3);
    }

    [Fact]
    public void AtWorkItUsesBothByTheSameLoadAndTellsWhatEachWillDo()
    {
        using var sim = World();
        var (v, driver) = Manned(sim, Steam);
        Heat(sim, v);
        Order(sim, Ahead(v, 100000), driver);
        sim.RunSeconds(30);

        float Load(int feed) => (v.Feeds[feed].Burn / v.Definition.Feed(feed).Full - v.Definition.Feed(feed).Idle) / (1 - v.Definition.Feed(feed).Idle);
        Assert.InRange(Load(0), 0.3f, 1);
        Assert.Equal(Load(0), Load(1), 1e-3f);

        sim.RunSeconds(60);
        var shown = View(sim, v);
        Assert.Equal([FuelPool.Water, FuelPool.Carbon], shown.Feeds.Select(f => f.Pool));
        Assert.Equal([Water, Carbon], shown.Feeds.Select(f => f.Capacity));
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(FuelTanks.Total(v, shown.Feeds[i].Pool), shown.Feeds[i].Amount, 1e-3f);
            // Litres and kilograms on 100 km are what it uses an hour over how far it goes in one.
            float kmh = v.GroundSpeed * 0.36f;
            Assert.Equal(v.Feeds[i].Burn / kmh * 100, shown.Feeds[i].Per100Km, 0.1f * shown.Feeds[i].Per100Km);
        }
    }

    public static TheoryData<FuelPool, string, string> Stores => new()
    {
        { FuelPool.Water, WaterSlot, "{1} can't move: it is out of water." }, { FuelPool.Carbon, CarbonSlot, "{1} can't move: it is out of carbon." },
    };

    [Theory]
    [MemberData(nameof(Stores))]
    public void OutOfEitherItStopsIsRefusedOrdersAndSaysWhich(FuelPool pool, string slot, string text)
    {
        using var sim = World();
        var (v, driver) = Manned(sim, Steam);
        Heat(sim, v);
        Order(sim, Ahead(v, 100000), driver);
        sim.RunSeconds(5);
        Assert.NotNull(v.Route.Goal);
        sim.World.TakeMessages();

        Fill(sim, v, pool, 0);
        sim.Run(1);

        Assert.Equal((true, pool, false), (v.Dry, v.Lacking, v.EngineOn));
        Assert.Null(v.Route.Goal);
        Assert.Contains(Text(text, v), sim.World.TakeMessages());
        Assert.Equal(pool, View(sim, v).Lacking);
        sim.RunSeconds(5);
        Order(sim, Ahead(v, 1000), driver);
        sim.RunSeconds(1);
        Assert.Null(v.Route.Goal);
        Assert.Contains(Text(text, v), sim.World.TakeMessages());

        // Full again, but not to be used: it says where what there is lies.
        Fill(sim, v, pool, FuelTanks.Capacity(v.Definition, pool));
        Assert.False(v.Dry);
        sim.Send(tick => new SetFuelTap(v.Id, slot, FuelSwitch.Use, false) { Tick = tick });
        sim.Run(1);
        Assert.Equal(pool, v.Lacking);
        Assert.Contains(pool == FuelPool.Water ? "in the tanks its engine uses" : "in the stores its engine uses", VehicleSystem.DryText(v)!);
    }

    /// <summary>
    /// The last of what it runs on is used like the rest: it runs dry on its way, not before, and not with something left.
    /// </summary>
    [Fact]
    public void OnItsWayItRunsUntilTheLastOfItsWaterIsGone()
    {
        using var sim = World();
        var (v, driver) = Manned(sim, Steam);
        Heat(sim, v);
        Fill(sim, v, FuelPool.Water, 0.5f);
        Order(sim, Ahead(v, 100000), driver);

        float least = float.MaxValue;
        for (int tick = 0; tick < 60 / sim.World.TickSeconds && !v.Dry; tick++)
        {
            least = MathF.Min(least, FuelTanks.Total(v, FuelPool.Water));
            sim.Run(1);
        }

        Assert.True(v.Dry);
        Assert.InRange(least, 1e-6f, 2 * VehicleFuel.Portion);
        Assert.Equal((0f, 0f), (FuelTanks.Total(v, FuelPool.Water), v.Feeds[0].Owed));
    }

    [Fact]
    public void WithFreeFuelItUsesNothingIsNeverDryAndStillHasToHeatUp()
    {
        using var sim = World();
        var (v, _) = Manned(sim, Steam);
        sim.Cheat(VehicleCheat.FreeFuel, true);
        Fill(sim, v, FuelPool.Water, 0);
        Fill(sim, v, FuelPool.Carbon, 0);
        Assert.False(v.Dry);
        sim.RunSeconds(1);
        Assert.False(v.EngineRuns);
        Assert.Equal((0f, 0f, 1f), (v.Feeds[0].Burn, v.Feeds[1].Burn, v.Boiler!.Fire));

        sim.RunSeconds(Plant.HeatSeconds);

        Assert.True(v.EngineRuns);
    }

    [Fact]
    public void ThePlayerIsToldOnceThatItGetsUpSteamAndHowLongThatTakes()
    {
        using var sim = World();
        var (v, driver) = Manned(sim, SlowSteam);
        int Told(float seconds)
        {
            sim.RunSeconds(seconds);
            return sim.World.TakeMessages().Count(m => m.Contains("gets up steam"));
        }

        Assert.Equal(0, Told(1));
        Order(sim, Ahead(v, 1000), driver);
        sim.RunClick();
        sim.Run(1);
        string told = Assert.Single(sim.World.TakeMessages());
        Assert.StartsWith(Text("{1} gets up steam and sets off in {2}.", v, "2:2")[..^1], told);
        Assert.NotNull(v.Route.Goal);

        // Sent elsewhere meanwhile it is no news, nor is an order once it is ready; cold again it is.
        Order(sim, Ahead(v, 500), driver);
        Assert.Equal(0, Told(2));
        Heat(sim, v);
        Order(sim, Ahead(v, 2000), driver);
        Assert.Equal(0, Told(2));
        Heat(sim, v, SteamPlant.Ambient);
        Order(sim, Ahead(v, 500), driver);
        Assert.Equal(1, Told(2));
    }

    /// <summary>
    /// Under way by itself for longer than any clock that gives an order up: it neither counts as stuck nor loses its way.
    /// </summary>
    [Fact]
    public void HeatingUpForMinutesIsNotStuck()
    {
        using var sim = World();
        var (v, driver) = Manned(sim, SlowSteam);
        var goal = Ahead(v, 600);
        Order(sim, goal, driver);
        sim.RunSeconds(SlowHeat - 5);
        Assert.True(v.Awaits);
        Assert.NotNull(v.Route.Goal);
        Assert.Equal(RouteFailure.None, v.Route.Failure);

        sim.RunSeconds(40);

        Assert.Null(v.Route.Goal);
        Assert.True(Vector3.Distance(v.Position, goal) < 50, $"ended {Vector3.Distance(v.Position, goal)} from its goal");
    }

    /// <summary>
    /// A boiler lit, kept and half hot is the same after a load and goes on as it would have: on to its temperature and out again, its stores used
    /// alike; and two worlds loaded from one save stay in step.
    /// </summary>
    [Fact]
    public void ABoilerItsFireAndItsSwitchComeBackFromASaveAndGoOnAlike()
    {
        using var sim = World();
        var (v, driver) = Manned(sim, SlowSteam);
        Keep(sim, v, true);
        sim.RunSeconds(2);
        Leave(sim, driver);
        sim.RunSeconds(8);
        Assert.InRange(v.Boiler!.Temperature, SteamPlant.Ambient + 5, SteamPlant.Ready - 5);
        Assert.NotEqual(0, v.Feeds[1].Owed);

        byte[] save = sim.Save();
        using var loaded = World(save);
        using var twin = World(save);
        SimWorld[] worlds = [sim, loaded, twin];
        static (float, bool, bool, double, double) State(Vehicle v) =>
            (v.Boiler!.Temperature, v.Boiler.Keep, v.EngineOn, Left(v, FuelPool.Water), Left(v, FuelPool.Carbon));

        Assert.Equal(State(v), State(loaded.Get(v.Id)));
        for (int tick = 0; tick < 20 / sim.World.TickSeconds; tick++)
        {
            foreach (var world in worlds)
                if (tick == 300) Keep(world, world.Get(v.Id), false);
                else world.Run(1);
            Assert.True(State(v) == State(loaded.Get(v.Id)), $"the loaded boiler parted at tick {tick}");
            Assert.True(loaded.Hash() == twin.Hash(), $"two loaded worlds parted at tick {tick}");
        }

        Assert.False(v.EngineOn);
    }

    [Fact]
    public void TheHashTellsABoilersTemperatureAndItsSwitch()
    {
        static ulong Hash(Action<SimWorld, Vehicle>? change)
        {
            using var sim = World();
            var v = sim.Get(sim.Spawn(Steam));
            sim.Run(1);
            change?.Invoke(sim, v);
            sim.InTick(_ => { });
            return sim.Hash();
        }

        ulong plain = Hash((sim, _) => sim.Run(1));
        Assert.Equal(plain, Hash((sim, _) => sim.Run(1)));
        Assert.NotEqual(plain, Hash((sim, v) => Heat(sim, v, 60)));
        Assert.NotEqual(plain, Hash((sim, v) => Keep(sim, v, true)));
    }
}
