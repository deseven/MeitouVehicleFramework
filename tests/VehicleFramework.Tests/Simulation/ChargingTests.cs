using System.Numerics;
using System.Text;
using Meitou.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Electric cars plugged in on the deck of a lorry with a generator (towns: <see cref="TownPowerTests"/>): what of its electricity they get and whose
/// comes first, how the batteries fill, that a plugged-in vehicle stays where it is, when it can't be plugged in and when it comes unplugged, and the
/// plug as state.
/// </summary>
public class ChargingTests
{
    const float PastIdle = VehicleEngines.IdleMost + 2, Makes = 10, Empty = Charge / 4;

    static readonly string Base = DeckPowerTests.Lorry.Id;

    static VehicleDefinition Lorry(float makes) => DeckPowerTests.Lorry with { Power = DeckPowerTests.Lorry.Power with { Generates = makes } };

    static Vector3 OnDeck(Vehicle v, float z) => v.Position + Vector3.Transform(new Vector3(0, v.Definition.Deck!.Height + 9, z), v.Rotation);

    /// <summary>
    /// A lorry whose engine makes <paramref name="makes"/> and electric cars on its deck, which is open or closed on them, with a quarter of their charge.
    /// </summary>
    static (SimWorld Sim, Vehicle Lorry, Vehicle[] Cars) Aboard(int cars = 1, float makes = Makes, bool closed = false)
    {
        var sim = World(more: Lorry(makes));
        var lorry = sim.Get(sim.Spawn(Base));
        Vehicle[] aboard = [.. Enumerable.Range(0, cars).Select(i => sim.Get(sim.Spawn(Electric, 300 + 60 * i)))];
        sim.Send(tick => new RampOrder(lorry.Id, true) { Tick = tick });
        sim.RunSeconds(2);
        for (int i = 0; i < cars; i++)
        {
            var (car, at) = (aboard[i].Id, OnDeck(lorry, 60 - 120 * i));
            sim.Send(tick => new PlaceVehicle(car, at, lorry.Rotation) { Tick = tick });
            Fill(sim, aboard[i], FuelPool.Battery, Empty);
        }

        sim.RunSeconds(3);
        if (closed) sim.Send(tick => new RampOrder(lorry.Id, false) { Tick = tick });
        sim.RunSeconds(3);
        Assert.All(aboard, v => Assert.Equal(closed, v.Carrier is not null));
        return (sim, lorry, aboard);
    }

    static void Plug(SimWorld sim, Vehicle v, bool on = true)
    {
        sim.Send(tick => new PlugVehicle(v.Id, on) { Tick = tick });
        sim.Run(1);
    }

    /// <summary>
    /// The player's driver at <paramref name="v"/>'s controls, who starts its engine.
    /// </summary>
    static CharacterId Drive(SimWorld sim, Vehicle v)
    {
        var driver = sim.AddCharacter(v.Position.X + 80, v.Position.Z, player: true);
        Assert.True(sim.Seat(v.Id, driver, 0));
        return driver;
    }

    static ChargeView View(SimWorld sim, Vehicle v) => sim.Vehicles.View(sim.World, v.Id)!.Charging!.Value;

    static string Nowhere(Vehicle v) => Text("{1} can only be plugged in where there is a generator: in a town, an outpost or on the deck of a vehicle.", v);

    #region What it gets

    /// <summary>
    /// What the engine makes goes into the car's battery, a kilowatt a unit, and the driver, who would have stopped it, leaves it on until the car is
    /// unplugged.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCarriersEngineStaysOnForItAndFillsIt(bool closed)
    {
        var (sim, lorry, cars) = Aboard(closed: closed);
        using var _ = sim;
        var car = cars[0];
        Plug(sim, car);
        sim.RunSeconds(1);
        Assert.Equal((0f, null), (car.Plug!.Got, View(sim, car).SecondsLeft));
        Drive(sim, lorry);
        sim.RunSeconds(5);
        double before = Left(car, FuelPool.Battery);

        sim.RunSeconds(PastIdle);

        Assert.True(lorry.EngineOn);
        Assert.Equal((Makes, Makes, Makes), (car.Plug!.Got, lorry.FedLoad, lorry.EngineLoad));
        Assert.Equal(lorry.Definition.Power.Watts - Makes * lorry.Definition.Power.UnitWatts, lorry.Watts, 1f);
        Assert.Equal(Makes * MathF.Ceiling(PastIdle * 30) / 30 / 3600, Left(car, FuelPool.Battery) - before, 1e-4);
        var view = View(sim, car);
        Assert.Equal((true, null, lorry.Definition.Name, Battery.ChargeRate), (view.Plugged, view.Refusal, view.Place, view.Asked));
        Assert.Equal((Charge - Left(car, FuelPool.Battery)) * 3600 / Makes, view.SecondsLeft!.Value, 0.01 * view.SecondsLeft.Value);

        Plug(sim, car, on: false);
        sim.RunSeconds(PastIdle);
        Assert.False(lorry.EngineOn);
        Assert.Equal((0f, false), (lorry.FedLoad, View(sim, car).Plugged));
    }

    /// <summary>
    /// The lorry's own come first, its battery too; what its deck's generator makes is taken before what its engine does.
    /// </summary>
    [Fact]
    public void ItGetsWhatTheCarriersOwnConsumersAndBatteriesLeave()
    {
        const float Draw = 4, Rate = 3, Wind = 5;
        var (sim, lorry, cars) = Aboard();
        using var _ = sim;
        var car = cars[0];
        var lamp = DeckPowerTests.Put(sim, lorry, 1, -Draw);
        var battery = DeckPowerTests.Put(sim, lorry, 2, Rate, 20, 10);
        Plug(sim, car);
        Drive(sim, lorry);
        sim.RunSeconds(2);
        Assert.Equal((Makes - Draw - Rate, Rate), (car.Plug!.Got, View(sim, car).OwnBatteries));

        sim.RunSeconds(12);
        Assert.Equal((20f, Makes - Draw, 0f), (battery.Charge, car.Plug!.Got, View(sim, car).OwnBatteries));

        var mill = DeckPowerTests.Put(sim, lorry, 3, Wind);
        sim.Run(1);
        Assert.Equal((Wind + Makes - Draw, Makes, 1f), (car.Plug!.Got, lorry.EngineLoad, mill.Usage));

        // All of it asked for aboard: the car has nothing, and neither lamp goes out for it.
        var more = DeckPowerTests.Put(sim, lorry, 4, -(Wind + Makes - Draw));
        sim.Run(1);
        Assert.Equal((0f, true, true), (car.Plug!.Got, lamp.HasPower, more.HasPower));
        Assert.Equal(20, battery.Charge);
    }

    /// <summary>
    /// None gets more than it asks for, all of it goes where it is asked for, and who gets less than it asks for has as much as anybody.
    /// </summary>
    [Theory]
    [InlineData(-5)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(70)]
    [InlineData(150)]
    [InlineData(1000)]
    public void WhatIsOverIsSharedByNeed(float over)
    {
        float[] asked = [60, 5, 0, 186, 15];
        float[] got = VehicleCharging.Share(asked, over);

        Assert.Equal(MathF.Min(MathF.Max(0, over), asked.Sum()), got.Sum(), 1e-3f);
        for (int i = 0; i < got.Length; i++)
        {
            Assert.InRange(got[i], 0, asked[i]);
            if (got[i] < asked[i] - 1e-3f) Assert.Equal(got.Max(), got[i], 1e-3f);
        }
    }

    [Fact]
    public void SeveralAboardShareIt()
    {
        var (sim, lorry, cars) = Aboard(cars: 2);
        using var _ = sim;
        foreach (var car in cars) Plug(sim, car);
        Drive(sim, lorry);
        sim.RunSeconds(1);
        Assert.Equal((Makes / 2, Makes / 2, Makes), (cars[0].Plug!.Got, cars[1].Plug!.Got, lorry.FedLoad));

        Plug(sim, cars[0], on: false);
        Assert.Equal((null, Makes), (cars[0].Plug?.Got, cars[1].Plug!.Got));
    }

    /// <summary>
    /// Each battery charges at no more than its own rate, the full one not at all.
    /// </summary>
    [Fact]
    public void EachBatteryFillsAtItsOwnRate()
    {
        var (sim, lorry, cars) = Aboard(makes: 500);
        using var _ = sim;
        var car = cars[0];
        sim.Fit(car.Id, SecondSlot, SmallBattery);
        var tanks = FuelTanks.Of(car).Where(t => t.Pool == FuelPool.Battery).ToArray();
        float Of(int i) => FuelTanks.Litres(car, tanks[i]);
        sim.InTick(world =>
        {
            FuelTanks.Set(car, tanks[0], 10, world.Tick);
            FuelTanks.Set(car, tanks[1], SecondCharge - 0.1f, world.Tick);
        });
        Plug(sim, car);
        Drive(sim, lorry);
        sim.RunSeconds(1);
        Assert.Equal(Battery.ChargeRate + SmallBattery.ChargeRate, car.Plug!.Got!.Value, 1e-3f);
        float big = Of(0), small = Of(1);
        sim.RunSeconds(12);
        Assert.Equal((Battery.ChargeRate * 12 / 3600, SmallBattery.ChargeRate * 12 / 3600), (Of(0) - big, Of(1) - small), new Near(2 * VehicleFuel.Portion));

        sim.RunSeconds(30);
        Assert.Equal(SecondCharge, Of(1), 1e-3f);
        Assert.Equal(Battery.ChargeRate, car.Plug!.Got!.Value, 0.1f);
        big = Of(0);
        sim.RunSeconds(60);
        Assert.Equal(Battery.ChargeRate * 60 / 3600, Of(0) - big, 2 * VehicleFuel.Portion);
        Assert.InRange(Of(1), SecondCharge - VehicleFuel.Portion, SecondCharge);
    }

    sealed class Near(float within) : IEqualityComparer<(float, float)>
    {
        public bool Equals((float, float) a, (float, float) b) => MathF.Abs(a.Item1 - b.Item1) <= within && MathF.Abs(a.Item2 - b.Item2) <= within;
        public int GetHashCode((float, float) a) => 0;
    }

    /// <summary>
    /// Full, with a turret on it at work, it takes what that uses, evenly, and stays full.
    /// </summary>
    [Fact]
    public void AFullOneTakesEvenlyWhatIsUsedAboard()
    {
        const float Draw = TestVehicles.HarpoonDraw;
        var (sim, lorry, cars) = Aboard(makes: 500);
        using var _ = sim;
        var car = cars[0];
        sim.Fit(car.Id, TestVehicles.RackSlot, TestVehicles.GunRack);
        sim.Fit(car.Id, TestVehicles.GunSlot1, TestVehicles.Harpoon);
        Assert.True(sim.Seat(car.Id, sim.AddCharacter(-60, 0, player: true), TestVehicles.Gunner1));
        Fill(sim, car, FuelPool.Battery, Charge - 0.01f);
        Plug(sim, car);
        Drive(sim, lorry);
        sim.RunSeconds(20);

        for (int tick = 0; tick < 300; tick++)
        {
            sim.Run(1);
            Assert.InRange(car.Plug!.Got!.Value, 0.8f * Draw, 1.2f * Draw);
            Assert.InRange(car.BatteryFlow, -0.2f * Draw, 0.2f * Draw);
            Assert.True(Left(car, FuelPool.Battery) > Charge - 0.02, $"{Left(car, FuelPool.Battery)} of {Charge}");
        }

        Assert.Equal(0, View(sim, car).SecondsLeft);
        Assert.True(car.Mans(TestVehicles.Gunner1));
    }

    #endregion

    #region Where it stays

    /// <summary>
    /// Its driver takes no order of any kind, its reason told, until it is unplugged.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ItTakesNoOrderUntilItIsUnplugged(bool held)
    {
        var (sim, lorry, cars) = Aboard();
        using var _ = sim;
        var car = cars[0];
        var driver = Drive(sim, car);
        var goal = new Vector3(0, SimWorld.Ground, -500);
        void Go()
        {
            for (int tick = 0; tick < (held ? 60 : 1); tick++)
            {
                Order(sim, goal, driver);
                sim.Run(1);
            }

            sim.RunSeconds(1);
        }

        Order(sim, goal, driver);
        sim.Run(1);
        Plug(sim, car);
        sim.RunSeconds(1);
        Assert.NotNull(car.Plug);
        var at = car.Position;
        sim.World.TakeMessages();
        Go();

        Assert.Null(car.Route.Goal);
        Assert.False(car.Able);
        Assert.True(Vector3.Distance(at, car.Position) < 0.5f, $"it moved {Vector3.Distance(at, car.Position)}");
        Assert.Contains(Text("{1} is plugged in: unplug it first.", car), sim.World.TakeMessages());

        Plug(sim, car, on: false);
        Go();
        sim.RunSeconds(4);
        Assert.True(Vector3.Distance(at, car.Position) > 20, $"it moved {Vector3.Distance(at, car.Position)}");
    }

    /// <summary>
    /// A world with a town that has electricity to spare round the origin, and <paramref name="count"/> vehicles of <paramref name="definition"/> with
    /// the player's drivers in it, the first plugged in.
    /// </summary>
    static (SimWorld Sim, Vehicle[] Vehicles, CharacterId[] Drivers) InTown(VehicleDefinition definition, int count = 1)
    {
        var town = new TestTown();
        var sim = town.World(more: definition.Id == Electric ? [] : [definition]);
        town.Found(sim, "Town", new Vector3(0, SimWorld.Ground, 0), 1000, TestTown.Generator);
        var manned = Enumerable.Range(0, count).Select(i => Manned(sim, definition.Id, 80 * i)).ToArray();
        sim.RunSeconds(2);
        Plug(sim, manned[0].V);
        Assert.NotNull(manned[0].V.Plug);
        sim.World.TakeMessages();
        return (sim, [.. manned.Select(m => m.V)], [.. manned.Select(m => m.Driver)]);
    }

    [Fact]
    public void ThoseSentWithItStayWhereTheyAreWithIt()
    {
        var (sim, cars, drivers) = InTown(ElectricCar, 2);
        using var _ = sim;
        Order(sim, new Vector3(0, SimWorld.Ground, 3000), drivers);
        sim.RunClick();
        sim.RunSeconds(1);
        Assert.All(cars, v => Assert.Null(v.Route.Goal));
        Assert.Contains(Text("{1} is plugged in: unplug it first.", cars[0]), sim.World.TakeMessages());

        Plug(sim, cars[0], on: false);
        Order(sim, new Vector3(0, SimWorld.Ground, 3000), drivers);
        sim.RunClick();
        sim.RunSeconds(2);
        Assert.All(cars, v => Assert.True(v.Route.Goal is not null && v.GroundSpeed > 5, $"{v.Id.Value} goes at {v.GroundSpeed}"));
    }

    /// <summary>
    /// Plugged in on the way, as far as a mod may do that, it ends the order of all.
    /// </summary>
    [Fact]
    public void AConvoyWithOnePluggedInStopsAndSaysWhy()
    {
        var (sim, cars, drivers) = InTown(ElectricCar, 2);
        using var _ = sim;
        Plug(sim, cars[0], on: false);
        Order(sim, new Vector3(0, SimWorld.Ground, 3000), drivers);
        sim.RunClick();
        sim.RunSeconds(2);
        sim.InTick(_ => cars[0].Plug = new PlugState());
        sim.Run(2);

        Assert.All(cars, v => Assert.Null(v.Route.Goal));
        Assert.Contains(Text("The convoy stopped: {1} is plugged in.", cars[0]), sim.World.TakeMessages());
    }

    [Fact]
    public void AModIsNotGivenItAndLosesIt()
    {
        var (sim, cars, _) = InTown(ElectricCar);
        using var _ = sim;
        VehicleClaim? claim = null;
        void Claim(bool ordered) => sim.InTick(world => claim = sim.Vehicles.Claim(world, cars[0].Id, ordered));
        Claim(ordered: true);
        Assert.Null(claim);
        Assert.Contains(Text("{1} is plugged in: unplug it first.", cars[0]), sim.World.TakeMessages());

        Plug(sim, cars[0], on: false);
        Claim(ordered: true);
        Assert.Equal(ClaimEnd.None, claim!.Ended);
        Plug(sim, cars[0]);
        sim.Run(1);
        Assert.Equal(ClaimEnd.Unable, claim.Ended);
        Assert.NotNull(cars[0].Plug);
    }

    /// <summary>
    /// Neither sent nor flown by hand does an aircraft take off before it is unplugged.
    /// </summary>
    [Fact]
    public void AnAircraftDoesNotTakeOffWithIt()
    {
        var heli = TestVehicles.HeliDefinition with
        {
            Id = "test-electric-heli", Power = TestVehicles.HeliDefinition.Power with { Electric = new ElectricDrive() },
            Slots = [new SlotDefinition(BatterySlot) { Name = "Battery", Kind = "battery", Width = 2, Height = 2, Stock = Battery }],
        };
        var (sim, aircraft, drivers) = InTown(heli);
        using var _ = sim;
        var v = aircraft[0];
        float stood = v.Position.Y;
        void Fly(float seconds)
        {
            for (float t = 0; t < seconds; t += 0.1f)
            {
                sim.Send(tick => new FlightSteerOrder(v.Id, Vector3.UnitY) { Tick = tick });
                sim.RunSeconds(0.1f);
            }
        }

        Order(sim, new Vector3(0, SimWorld.Ground, 3000), drivers);
        sim.RunSeconds(3);
        Fly(3);
        Assert.InRange(v.Position.Y, stood - 1, stood + 1);
        Assert.Equal(FlightPhase.Parked, v.Flight!.Phase);
        Assert.Contains(Text("{1} is plugged in: unplug it first.", v), sim.World.TakeMessages());

        Plug(sim, v, on: false);
        Fly(6);
        Assert.True(v.Position.Y > stood + 20, $"{v.Position.Y - stood} up");
        sim.World.TakeMessages();
        Plug(sim, v);
        Assert.Null(v.Plug);
        Assert.Contains(Text("{1} can only be plugged in when it stands still.", v), sim.World.TakeMessages());
    }

    #endregion

    #region When it can't be, and when it comes unplugged

    [Fact]
    public void ItIsRefusedWithTheReasonTheMenuShows()
    {
        var (sim, lorry, cars) = Aboard();
        using var _ = sim;
        var car = cars[0];
        void Refused(string why)
        {
            sim.Run(1);
            Assert.Equal((false, why), (View(sim, car).Plugged, View(sim, car).Refusal));
            sim.World.TakeMessages();
            Plug(sim, car);
            Assert.Null(car.Plug);
            Assert.Contains(why, sim.World.TakeMessages());
        }

        Assert.Equal((null, lorry.Definition.Name), (View(sim, car).Refusal, View(sim, car).Place));
        sim.Fit(car.Id, BatterySlot, null);
        Refused(Text("{1} has no battery to charge.", car));
        sim.Fit(car.Id, BatterySlot, Battery);

        PutOnTheGround(sim, car);
        Refused(Nowhere(car));
        Order(sim, Ahead(car, 2000), Drive(sim, car));
        sim.RunSeconds(5);
        Refused(Text("{1} can only be plugged in when it stands still.", car));
        Assert.NotNull(car.Route.Goal);
        Assert.Null(sim.Vehicles.View(sim.World, lorry.Id)!.Charging);
    }

    static void PutOnTheGround(SimWorld sim, Vehicle car)
    {
        sim.Send(tick => new PlaceVehicle(car.Id, new Vector3(300, SimWorld.Ground + 8, 0), car.Rotation) { Tick = tick });
        sim.RunSeconds(3);
    }

    /// <summary>
    /// A carrier with no generator of its engine's has one once it is built on the deck, whether it makes anything now or not.
    /// </summary>
    [Fact]
    public void AGeneratorOnTheDeckWillDo()
    {
        var (sim, lorry, cars) = Aboard(makes: 0);
        using var _ = sim;
        Assert.Equal(Nowhere(cars[0]), View(sim, cars[0]).Refusal);

        var mill = DeckPowerTests.Put(sim, lorry, 1, Makes);
        Plug(sim, cars[0]);
        sim.Run(1);
        Assert.Equal((Makes, 0f), (cars[0].Plug!.Got, lorry.EngineLoad));

        mill.OutputNow = 0;
        sim.Run(1);
        Assert.Equal(0, cars[0].Plug!.Got);
        sim.InTick(world => world.Buildings.Remove(world.Buildings.Find(mill.Site)!));
        sim.Run(2);
        Assert.Null(cars[0].Plug);
    }

    public enum End
    {
        Moved, CarrierGone, CarrierWrecked, BatteryOut, Wrecked,
    }

    /// <summary>
    /// With nothing left to be plugged in to it comes unplugged by itself and the player is told; a wreck does without a word.
    /// </summary>
    [Theory]
    [InlineData(End.Moved)]
    [InlineData(End.CarrierGone)]
    [InlineData(End.CarrierWrecked)]
    [InlineData(End.BatteryOut)]
    [InlineData(End.Wrecked)]
    public void ItComesUnpluggedWithNothingLeftToChargeItOrToBeCharged(End end)
    {
        var (sim, lorry, cars) = Aboard();
        using var _ = sim;
        var car = cars[0];
        Plug(sim, car);
        sim.RunSeconds(1);
        Assert.NotNull(car.Plug);
        sim.World.TakeMessages();

        switch (end)
        {
            case End.Moved: PutOnTheGround(sim, car); break;
            case End.CarrierGone: sim.InTick(world => sim.Vehicles.Remove(world, lorry.Id)); break;
            case End.CarrierWrecked: sim.Hit(lorry.Id, 2 * lorry.Definition.Health); break;
            case End.BatteryOut: sim.Fit(car.Id, BatterySlot, null); break;
            default: sim.Hit(car.Id, 2 * car.Definition.Health); break;
        }

        sim.Run(2);
        Assert.Null(car.Plug);
        string gone = Text("{1} came unplugged: there is no electricity here any more.", car), empty = Text("{1} has no battery to charge.", car);
        var told = sim.World.TakeMessages();
        Assert.Equal((end is End.Moved or End.CarrierGone or End.CarrierWrecked, end == End.BatteryOut), (told.Contains(gone), told.Contains(empty)));
    }

    #endregion

    #region As state

    /// <summary>
    /// The plug works in the paused game and shows at once; in, it is hashed and saved, and out again the world is as one that never had it in.
    /// </summary>
    [Fact]
    public void ItIsHashedAndSavedOnlyWhileItIsIn()
    {
        var (sim, _, cars) = Aboard();
        var (never, _, _) = Aboard();
        using (sim)
        using (never)
        {
            void Paused(bool on)
            {
                long tick = sim.Tick;
                sim.Send(t => new PlugVehicle(cars[0].Id, on) { Tick = t });
                sim.World.ApplyPausedInterfaceCommands();
                Assert.Equal((tick, on), (sim.Tick, View(sim, cars[0]).Plugged));
            }

            Assert.Equal(never.Hash(), sim.Hash());
            Paused(true);
            Assert.NotEqual(never.Hash(), sim.Hash());
            Assert.NotEqual(never.Save(), sim.Save());

            sim.RunSeconds(1);
            never.RunSeconds(1);
            Paused(false);
            Assert.Equal(never.Hash(), sim.Hash());
            Assert.Equal(Encoding.UTF8.GetString(never.Save()), Encoding.UTF8.GetString(sim.Save()));
        }
    }

    /// <summary>
    /// A world loaded in the middle of charging goes on with it in step, what is on its way to the batteries included.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChargingGoesThroughASaveInStep(bool closed)
    {
        var (sim, lorry, cars) = Aboard(closed: closed);
        using var _ = sim;
        Plug(sim, cars[0]);
        sim.Cheat(VehicleCheat.FreePower, true);
        while (Array.Find(cars[0].Feeds, f => f.Pool == FuelPool.Battery)!.Owed is > -VehicleFuel.Portion / 2 or 0) sim.Run(1);

        using var after = World(save: sim.Save(), more: Lorry(Makes));
        after.Send(tick => new SetVehicleCheat(VehicleCheat.FreePower, true) { Tick = tick });
        var loaded = after.Get(cars[0].Id);
        Assert.NotNull(loaded.Plug);
        for (int tick = 0; tick < 90; tick++)
        {
            sim.Run(1);
            after.Run(1);
            Assert.Equal((cars[0].Plug!.Got, Left(cars[0], FuelPool.Battery)), (loaded.Plug!.Got, Left(loaded, FuelPool.Battery)));
            // One on a closed deck is fixed there again in its first tick.
            Assert.True(sim.Hash() == after.Hash() || tick == 0, $"the loaded world parted at tick {tick}");
        }

        Assert.Equal(Battery.ChargeRate, loaded.Plug!.Got);
    }

    #endregion
}
