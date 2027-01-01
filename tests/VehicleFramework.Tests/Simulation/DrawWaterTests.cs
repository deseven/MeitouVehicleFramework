using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A steam vehicle drawing water (<see cref="VehicleWater"/>) out of a pond made in the ground beside it: what water it may draw from and what of
/// the vehicle itself keeps it from it, as the menu shows it and the order is answered; at its rate into the stores that take until they are full;
/// what ends it and what doesn't; nothing brought to it meanwhile; over with a load and in the state hash only while it draws.
/// </summary>
public class DrawWaterTests
{
    /// <summary>
    /// How high the bank stands and the bed lies (the water's level is <see cref="WorldWater.Height"/>), and from the vehicle's front to the water.
    /// </summary>
    const float Bank = WorldWater.Height + 10, Bed = WorldWater.Height - 10, Gap = 6;
    const string Reservoirs = "test-steam-reservoirs", Boat = "test-steam-boat", Walker = "test-steam-walker";

    const string NoWater = "There is no open water at least 0.3 m deep within 1 m of the vehicle.", TooLow = "The water is more than 5 m below the vehicle.",
        Acid = "The water here is acid.", NoDriver = "Drawing water needs a driver.", Moves = "Water can only be drawn when the vehicle stands still.",
        Full = "The vehicle's water tanks are full.", NotTaken = "The vehicle's water tanks that lack water do not take any.";

    static IEnumerable<SlotDefinition> Stores(VehicleDefinition of) => [.. of.Slots, .. SteamCar.Slots.Where(s => s.Id is WaterSlot or CarbonSlot)];

    static readonly VehicleDefinition[] Definitions =
    [
        SteamCar with
        {
            Id = Reservoirs, Name = Reservoirs,
            Slots = [.. SteamCar.Slots, .. new[] { "water-2", "water-3" }.Select(id => new SlotDefinition(id) { Kind = "water", Width = 2, Height = 2, Stock = WaterTank })],
        },
        TestVehicles.BoatDefinition with { Id = Boat, Name = Boat, Power = TestVehicles.BoatDefinition.Power with { Steam = Plant }, Slots = [.. Stores(TestVehicles.BoatDefinition)] },
        TestVehicles.WalkerDefinition with { Id = Walker, Name = Walker, Power = TestVehicles.WalkerDefinition.Power with { Steam = Plant }, Slots = [.. Stores(TestVehicles.WalkerDefinition)] },
        SteamCar,
    ];

    /// <summary>
    /// Water from z = 0 on, the bank before it; with <paramref name="sea"/> a lake elsewhere too (<see cref="FlatGround.LakeCentre"/>).
    /// </summary>
    static SimWorld Pond(float bank = Bank, float bed = Bed, bool sea = false, byte[]? save = null) =>
        new(definitions: Definitions.ToDictionary(d => d.Id), components: Components, lakeBed: sea ? -100 : null, save: save,
            shape: (_, z) => (z > 0 ? bed : bank) - SimWorld.Ground);

    /// <summary>
    /// A vehicle turned by <paramref name="yaw"/> with a driver aboard and no water in its stores, <paramref name="gap"/> from the pond.
    /// </summary>
    static (Vehicle V, CharacterId Driver) At(SimWorld sim, float gap = Gap, string definition = Steam, float yaw = 0)
    {
        var half = Definitions.First(d => d.Id == definition).Size / 2;
        var v = sim.Get(sim.Spawn(definition, 0, -gap - MathF.Abs(MathF.Cos(yaw)) * half.Z - MathF.Abs(MathF.Sin(yaw)) * half.X, yaw));
        var driver = sim.AddCharacter(-60, v.Position.Z, player: true);
        Assert.True(sim.Seat(v.Id, driver, 0));
        Fill(sim, v, FuelPool.Water, 0);
        sim.RunSeconds(1);
        return (v, driver);
    }

    static (SimWorld Sim, Vehicle V, CharacterId Driver) Drawing()
    {
        var sim = Pond();
        var (v, driver) = At(sim);
        Assert.Empty(Draw(sim, v));
        Assert.True(v.DrawsWater);
        return (sim, v, driver);
    }

    /// <summary>
    /// The player has it begin, or stop: what they are told.
    /// </summary>
    static List<string> Draw(SimWorld sim, Vehicle v, bool on = true)
    {
        sim.World.TakeMessages();
        sim.Send(tick => new DrawWater(v.Id, on) { Tick = tick });
        sim.Run(1);
        return [.. sim.World.TakeMessages()];
    }

    static float Water(Vehicle v) => FuelTanks.Total(v, FuelPool.Water);

    static VehicleSnapshot View(SimWorld sim, Vehicle v) => sim.Vehicles.View(sim.World, v.Id)!;

    /// <summary>
    /// It may draw (<paramref name="why"/> null) and does, or the menu says why it may not, the order is answered with the same and nothing comes of it.
    /// </summary>
    static void AssertDraws(SimWorld sim, Vehicle v, string? why)
    {
        Assert.Equal(why, View(sim, v).DrawRefusal);
        float before = Water(v);
        Assert.Equal(why is null ? [] : [why], Draw(sim, v));
        sim.RunSeconds(1);
        Assert.Equal(why is null, View(sim, v).DrawsWater);
        Assert.Equal(before + (why is null ? Plant.DrawRate : 0), Water(v), 0.2f);
    }

    [Fact]
    public void ItDrawsAtItsRateWithoutSteamUntilItsTanksAreFull()
    {
        var (sim, v, _) = Drawing();
        using var _ = sim;
        Assert.False(v.Boiler!.Ready);

        int seconds = (int)(TestDrives.Water / Plant.DrawRate);
        for (int second = 1; second <= seconds; second++)
        {
            sim.RunSeconds(1);
            Assert.Equal(second * Plant.DrawRate, Water(v), 0.2f);
            Assert.True(View(sim, v) is { DrawsWater: true, DrawRefusal: null });
        }

        sim.RunSeconds(1);
        Assert.Equal(TestDrives.Water, Water(v), 0.1f);
        Assert.Equal((false, Full), (View(sim, v).DrawsWater, View(sim, v).DrawRefusal));
        Assert.Empty(sim.World.TakeMessages());
    }

    [Fact]
    public void ItIsToldInThePausedGameToo()
    {
        using var sim = Pond();
        var (v, _) = At(sim);
        long tick = sim.Tick;

        sim.Send(at => new DrawWater(v.Id, true) { Tick = at });
        sim.World.ApplyPausedInterfaceCommands();

        Assert.Equal((tick, true), (sim.Tick, View(sim, v).DrawsWater));
    }

    [Theory]
    [InlineData(Gap, Bed, Bank, null)]
    [InlineData(9, Bed, Bank, null)]
    [InlineData(12, Bed, Bank, NoWater)]
    [InlineData(Gap, WorldWater.Height - 3.5f, Bank, null)]
    [InlineData(Gap, WorldWater.Height - 2.5f, Bank, NoWater)]
    [InlineData(Gap, Bed, WorldWater.Height + 45, null)]
    [InlineData(Gap, Bed, WorldWater.Height + 50, TooLow)]
    public void TheWaterMustBeNearDeepEnoughAndNotTooFarBelow(float gap, float bed, float bank, string? why)
    {
        using var sim = Pond(bank, bed);
        AssertDraws(sim, At(sim, gap).V, why);
    }

    [Theory]
    [InlineData(MathF.PI / 2)]
    [InlineData(MathF.PI)]
    [InlineData(-MathF.PI / 2)]
    [InlineData(MathF.PI / 4)]
    public void AnySideOfItWillDo(float yaw)
    {
        using var sim = Pond();
        AssertDraws(sim, At(sim, yaw == MathF.PI / 4 ? 2 : Gap, yaw: yaw).V, null);
    }

    /// <summary>
    /// A walker stands high over its feet: it is its body that counts.
    /// </summary>
    [Theory]
    [InlineData(WorldWater.Height + 5, null)]
    [InlineData(WorldWater.Height + 20, TooLow)]
    public void AWalkerDrawsFromUnderItsBody(float bank, string? why)
    {
        using var sim = Pond(bank);
        var (v, _) = At(sim, definition: Walker);
        sim.RunSeconds(2);
        AssertDraws(sim, v, why);
    }

    [Fact]
    public void WaterUnderAFloorIsNotOpen()
    {
        using var sim = Pond();
        var (v, _) = At(sim);

        sim.Walk.Floor = (_, _) => Bank;
        sim.RunSeconds(1);
        AssertDraws(sim, v, NoWater);

        // Beyond the floor's edge, still in reach, it is.
        sim.Walk.Floor = (_, z) => z < 3 ? Bank : null;
        sim.RunSeconds(1);
        AssertDraws(sim, v, null);
    }

    /// <summary>
    /// The game's walking mesh has polygons that lie across the bank and the water, a few units over the water there.
    /// </summary>
    [Fact]
    public void TheMeshOfTheWaterRisingToTheBankIsNoFloor()
    {
        using var sim = Pond();
        var (v, _) = At(sim);

        sim.Walk.Floor = (_, z) => z > 0 ? WorldWater.Height + 4 : null;
        sim.RunSeconds(1);
        AssertDraws(sim, v, null);
    }

    sealed class Weather(Func<float, float, float> acid) : IWeatherSource
    {
        public WeatherHere? At(float x, float z) => new WeatherHere(default, 0, 0, acid(x, z));

        public IReadOnlyList<WeatherAffectZone> Zones => [];
    }

    [Fact]
    public void AcidWaterIsNoneOfItsNorAHullsAndWeatherElsewhereNoMatter()
    {
        using var sim = Pond(sea: true);
        var (v, _) = At(sim);
        var boat = sim.Get(sim.Spawn(Boat, FlatGround.LakeCentre.X, FlatGround.LakeCentre.Y));
        Assert.True(sim.Seat(boat.Id, sim.AddCharacter(-60, -60, player: true), 0));
        Fill(sim, boat, FuelPool.Water, 0);

        sim.World.Weather = new Weather((_, _) => 1);
        sim.RunSeconds(1);
        AssertDraws(sim, v, Acid);
        AssertDraws(sim, boat, Acid);

        // The land's side of the shore only, and another sea's.
        sim.World.Weather = new Weather((x, z) => z < 0 || x > 1000 ? 1 : 0);
        sim.RunSeconds(1);
        AssertDraws(sim, v, null);
        Assert.Equal(Acid, View(sim, boat).DrawRefusal);

        // The air there turns: it stops.
        sim.World.Weather = new Weather((_, _) => 1);
        sim.RunSeconds(1);
        Assert.False(v.DrawsWater);
    }

    [Fact]
    public void AHullAfloatIsAlwaysAtTheWaterUntilItSetsOff()
    {
        using var sim = Pond(sea: true);
        var boat = sim.Get(sim.Spawn(Boat, FlatGround.LakeCentre.X, FlatGround.LakeCentre.Y));
        var captain = sim.AddCharacter(-60, -60, player: true);
        Assert.True(sim.Seat(boat.Id, captain, 0));
        Fill(sim, boat, FuelPool.Water, 0);
        sim.RunSeconds(2);

        AssertDraws(sim, boat, null);

        Heat(sim, boat);
        Order(sim, boat.Position + new Vector3(0, 0, 600), captain);
        sim.RunSeconds(1);
        Assert.Equal((false, Moves), (boat.DrawsWater, View(sim, boat).DrawRefusal));
    }

    public enum State
    {
        NoDriver, Broken, Destroyed, Moves, Full, AlmostFull, NotTaken, NoTank,
    }

    [Theory]
    [InlineData(State.NoDriver, NoDriver)]
    [InlineData(State.Broken, "The vehicle is broken and needs repair.")]
    [InlineData(State.Destroyed, "The vehicle is destroyed and can't be repaired.")]
    [InlineData(State.Moves, Moves)]
    [InlineData(State.Full, Full)]
    [InlineData(State.AlmostFull, Full)]
    [InlineData(State.NotTaken, NotTaken)]
    [InlineData(State.NoTank, "The vehicle has no water tank.")]
    public void WhatOfTheVehicleKeepsItFromIt(State state, string why)
    {
        using var sim = Pond();
        var (v, driver) = At(sim);
        switch (state)
        {
            case State.NoDriver:
                Leave(sim, driver);
                break;
            case State.Broken:
                sim.Hit(v.Id, v.Definition.BrokenAt * v.Definition.Health);
                break;
            case State.Destroyed:
                sim.Hit(v.Id, v.Definition.Health);
                break;
            case State.Moves:
                Heat(sim, v);
                Fill(sim, v, FuelPool.Water, TestDrives.Water / 2);
                Order(sim, Ahead(v, -2000), driver);
                sim.RunClick();
                break;
            case State.Full or State.AlmostFull:
                Fill(sim, v, FuelPool.Water, TestDrives.Water - (state == State.AlmostFull ? 0.5f : 0));
                break;
            case State.NotTaken:
                sim.Send(tick => new SetFuelTap(v.Id, WaterSlot, FuelSwitch.Takes, false) { Tick = tick });
                break;
            case State.NoTank:
                sim.Fit(v.Id, WaterSlot, null);
                break;
        }
        sim.Run(1);

        AssertDraws(sim, v, why);
    }

    /// <summary>
    /// Sent off with a cold boiler it stands until there is steam: so long it may draw, and then it goes.
    /// </summary>
    [Fact]
    public void WaitingForSteamUnderAnOrderItDraws()
    {
        using var sim = Pond();
        var (v, driver) = At(sim);
        Fill(sim, v, FuelPool.Water, TestDrives.Water / 4);
        Order(sim, Ahead(v, -2000), driver);
        sim.RunClick();
        sim.Run(1);
        Assert.True(v.Awaits);

        AssertDraws(sim, v, null);

        Heat(sim, v);
        sim.RunSeconds(2);
        Assert.True(v.GroundSpeed > 0 && v.Route.Goal is not null);
        Assert.Equal((false, Moves), (View(sim, v).DrawsWater, View(sim, v).DrawRefusal));
    }

    public enum End
    {
        Told, MoveOrder, GetOut, Breaks, Pushed, Fight,
    }

    [Theory]
    [InlineData(End.Told)]
    [InlineData(End.MoveOrder)]
    [InlineData(End.GetOut)]
    [InlineData(End.Breaks)]
    [InlineData(End.Pushed)]
    [InlineData(End.Fight)]
    public void ItEndsAndWhatItDrewIsKept(End how)
    {
        var (sim, v, driver) = Drawing();
        using var _ = sim;
        sim.RunSeconds(3);

        switch (how)
        {
            case End.Told:
                Draw(sim, v, on: false);
                break;
            case End.MoveOrder:
                Order(sim, Ahead(v, -2000), driver);
                break;
            case End.GetOut:
                sim.Send(tick => new LeaveVehicleOrder([driver]) { Tick = tick });
                break;
            case End.Breaks:
                sim.Hit(v.Id, v.Definition.BrokenAt * v.Definition.Health);
                break;
            case End.Pushed:
                sim.Send(tick => new PlaceVehicle(v.Id, v.Position, v.Rotation) { Tick = tick, Velocity = new Vector3(0, 0, -60) });
                break;
            case End.Fight:
                sim.InTick(world => world.Characters.Cold(Slot(sim, driver))!.InCombat = true);
                break;
        }
        sim.Run(2);

        Assert.False(View(sim, v).DrawsWater);
        float drew = Water(v);
        Assert.InRange(drew, 2.5f * Plant.DrawRate, 3.5f * Plant.DrawRate);
        sim.RunSeconds(5);
        Assert.False(v.DrawsWater);
        Assert.Equal(drew, Water(v), 0.1f);
    }

    static int Slot(SimWorld sim, CharacterId id) => sim.World.Characters.TryResolveNext(id, out int slot) ? slot : throw new InvalidOperationException();

    /// <summary>
    /// Out of water, as it comes to a lake, it can't be sent anywhere: an order it refuses leaves it drawing.
    /// </summary>
    [Fact]
    public void AnOrderItRefusesLeavesItDrawing()
    {
        var (sim, v, driver) = Drawing();
        using var _ = sim;
        Fill(sim, v, FuelPool.Carbon, 0);

        Order(sim, Ahead(v, -2000), driver);
        sim.RunSeconds(2);

        Assert.NotEmpty(sim.World.TakeMessages());
        Assert.Null(v.Route.Goal);
        Assert.True(v.DrawsWater);
    }

    /// <summary>
    /// A driver with a job elsewhere would leave a standing vehicle within seconds, and its tanks empty.
    /// </summary>
    [Fact]
    public void NoJobCallsItsDriverAwayButThePlayerDoes()
    {
        var (sim, v, _) = Drawing();
        using var _ = sim;
        sim.RunSeconds(VehicleExits.GraceSeconds + 1);
        (bool Job, bool Order) May()
        {
            (bool, bool) may = default;
            sim.InTick(world => may = (VehicleExits.MayLeave(world, v, 0, ordered: false), VehicleExits.MayLeave(world, v, 0, ordered: true)));
            return may;
        }

        Assert.True(v.DrawsWater);
        Assert.Equal((false, true), May());
        Draw(sim, v, on: false);
        Assert.Equal((true, true), May());
    }

    [Fact]
    public void TheStoresThatTakeFillInTheOrderWorkersFillThemAndNoOthers()
    {
        using var sim = Pond();
        var (v, _) = At(sim, definition: Reservoirs);
        foreach (var (slot, which, on) in ((string, FuelSwitch, bool)[])[(WaterSlot, FuelSwitch.Gives, true), ("water-3", FuelSwitch.Takes, false)])
            sim.Send(tick => new SetFuelTap(v.Id, slot, which, on) { Tick = tick });
        sim.Run(1);
        float[] Tanks() => [.. FuelTanks.Of(v).Where(t => t.Pool == FuelPool.Water).Select(t => FuelTanks.Litres(v, t))];

        Draw(sim, v);
        float half = TestDrives.Water / Plant.DrawRate;
        sim.RunSeconds(half - 1);
        Assert.Equal(0, Tanks()[0]);
        Assert.True(Tanks()[1] > TestDrives.Water / 2);
        sim.RunSeconds(half + 2);

        Assert.False(v.DrawsWater);
        Assert.Equal([TestDrives.Water, TestDrives.Water, 0], Tanks().Select(litres => MathF.Round(litres)));
    }

    [Fact]
    public void WorkersBringItCarbonButNoWater()
    {
        var (sim, v, _) = Drawing();
        using var _ = sim;
        Fill(sim, v, FuelPool.Carbon, 10);
        var worker = sim.AddCharacter(v.Position.X - v.Definition.Size.X, v.Position.Z, player: true);
        var own = RefuelTests.Carried(sim, worker);
        sim.InTick(_ => Assert.True(own.Add(FuelItems.Make(null, Supply.Water)) && own.Add(FuelItems.Make(null, Supply.Carbon))));

        sim.Send(tick => new RefillVehicleOrder([worker], v.Id) { Tick = tick });
        sim.RunSeconds(2);
        Assert.Equal(VehicleFrameworkMod.GameWater, Assert.Single(own.Items).Record);
        Assert.Equal(0, sim.Vehicles.Refills.Count);

        Draw(sim, v, on: false);
        sim.Send(tick => new RefillVehicleOrder([worker], v.Id) { Tick = tick });
        sim.RunSeconds(4);
        Assert.Empty(own.Items);
    }

    [Fact]
    public void ALoadEndsIt()
    {
        var (sim, v, _) = Drawing();
        using var _ = sim;
        sim.RunSeconds(2);

        using var loaded = Pond(save: sim.Save());
        loaded.RunSeconds(1);

        Assert.False(loaded.Get(v.Id).DrawsWater);
        Assert.Equal(Water(v), Water(loaded.Get(v.Id)), 0.2f);
    }

    /// <summary>
    /// Three worlds in step, one drawing for a while, one refused it and one never asked.
    /// </summary>
    [Fact]
    public void ItIsInTheStateHashOnlyWhileItDraws()
    {
        using SimWorld draws = Pond(), refused = Pond(), never = Pond();
        SimWorld[] worlds = [draws, refused, never];
        foreach (var world in worlds) Fill(world, At(world).V, FuelPool.Water, TestDrives.Water);
        Assert.Equal([Full], Draw(refused, refused.Vehicles.All.Single()));
        foreach (var world in (SimWorld[])[draws, never]) world.Run(1);
        Assert.Equal(never.Hash(), refused.Hash());

        foreach (var world in worlds) Fill(world, world.Vehicles.All.Single(), FuelPool.Water, TestDrives.Water / 2);
        var v = draws.Vehicles.All.Single();
        Assert.Empty(Draw(draws, v));
        ulong drawing = draws.Hash();
        v.Boiler!.Draws = false;
        Assert.NotEqual(draws.Hash(), drawing);

        foreach (var world in (SimWorld[])[refused, never]) world.Run(1);
        foreach (var world in worlds) Fill(world, world.Vehicles.All.Single(), FuelPool.Water, TestDrives.Water / 2);
        Assert.Equal([never.Hash(), never.Hash()], [draws.Hash(), refused.Hash()]);
    }
}
