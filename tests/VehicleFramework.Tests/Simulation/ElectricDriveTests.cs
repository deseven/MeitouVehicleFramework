using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// An electric drive: on for as long as somebody drives, at once and for nothing at rest; its batteries drained by the work done over its
/// efficiency and by what is used aboard, driver or not, all banks alike; and what is said of it with them empty or taken out.
/// </summary>
public class ElectricDriveTests
{
    static VehicleSnapshot View(SimWorld sim, Vehicle v) => sim.Vehicles.View(sim.World, v.Id)!;

    [Fact]
    public void ItGoesAtOnceStaysOnAndUsesNothingAtRest()
    {
        using var sim = World();
        var (v, driver) = Manned(sim, Electric);
        sim.Run(1);
        Assert.True(v.EngineRuns);
        sim.RunSeconds(VehicleEngines.IdleMost + 5);
        Assert.Equal((true, Charge, 0f, 0f), (v.EngineOn, FuelTanks.Total(v, FuelPool.Battery), v.FuelBurn, v.BatteryFlow));

        var from = v.Position;
        Order(sim, Ahead(v, 600), driver);
        sim.RunClick();
        sim.RunSeconds(1);
        Assert.True(Vector3.Distance(from, v.Position) > 2, $"moved {Vector3.Distance(from, v.Position)} in a second");

        Leave(sim, driver);
        sim.Run(1);
        Assert.Equal((false, false), (v.EngineOn, v.EngineRuns));
    }

    /// <summary>
    /// Going as fast as its power takes it, its battery loses what reaches the wheels over the drive's efficiency, by the hour and by the way.
    /// </summary>
    [Fact]
    public void AtWorkItTakesThePowerOverItsEfficiencyOutOfTheBattery()
    {
        using var sim = World();
        var (v, driver) = Manned(sim, Electric);
        Order(sim, Ahead(v, 200000), driver);
        sim.RunSeconds(90);
        float full = v.Definition.Power.Watts / 1000 / v.Definition.Power.Electric!.Efficiency;
        double before = Left(v, FuelPool.Battery);
        var from = v.Position;

        sim.RunSeconds(30);

        Assert.Equal(full, (before - Left(v, FuelPool.Battery)) * 3600 / 30, 0.03 * full);
        var feed = Assert.Single(View(sim, v).Feeds);
        float kmh = Vector3.Distance(from, v.Position) / 30 * 0.36f;
        Assert.Equal((FuelPool.Battery, Charge), (feed.Pool, feed.Capacity));
        Assert.Equal(full / kmh * 100, feed.Per100Km, 0.05f * feed.Per100Km);
        Assert.Equal(-feed.Burn, View(sim, v).BatteryFlow);
    }

    static (SimWorld Sim, Vehicle V) Armed()
    {
        var sim = World();
        var v = sim.Get(sim.Spawn(Electric));
        sim.Fit(v.Id, TestVehicles.RackSlot, TestVehicles.GunRack);
        sim.Fit(v.Id, TestVehicles.GunSlot1, TestVehicles.Harpoon);
        Assert.True(sim.Seat(v.Id, sim.AddCharacter(-60, 0, player: true), TestVehicles.Gunner1));
        sim.RunSeconds(1);
        return (sim, v);
    }

    [Fact]
    public void ATurretIsFedFromTheBatteryWithNobodyDrivingAKilowattAUnit()
    {
        var (sim, v) = Armed();
        using var _ = sim;
        Assert.False(v.EngineOn);
        Assert.False(v.Stations[TestVehicles.Mount1].Unpowered);
        Assert.True(v.Mans(TestVehicles.Gunner1));
        double before = Left(v, FuelPool.Battery);

        sim.RunSeconds(120);

        Assert.Equal(TestVehicles.HarpoonDraw * 120 / 3600, before - Left(v, FuelPool.Battery), 1e-3);
        Assert.Equal((-TestVehicles.HarpoonDraw, TestVehicles.HarpoonDraw), (v.BatteryFlow, v.EngineLoad));

        // Driven, both come out of it, and the drive has all its power.
        var driver = sim.AddCharacter(-30, -30, player: true);
        Assert.True(sim.Seat(v.Id, driver, 0));
        Order(sim, Ahead(v, 100000), driver);
        sim.RunSeconds(20);
        Assert.Equal(v.Definition.Power.Watts, v.Watts);
        Assert.True(v.FuelBurn > TestVehicles.HarpoonDraw + 5, $"uses {v.FuelBurn} kW");
    }

    /// <summary>
    /// Empty it is dry: no order, no light, no turret; charged a little it has them all again.
    /// </summary>
    [Fact]
    public void WithItsBatteryEmptyNothingAboardWorks()
    {
        var (sim, v) = Armed();
        using var _ = sim;
        var driver = sim.AddCharacter(-30, -30, player: true);
        Assert.True(sim.Seat(v.Id, driver, 0));
        sim.World.GameHours = 24;
        sim.Run(2);
        Assert.False(v.LampsDead);
        sim.World.TakeMessages();

        Fill(sim, v, FuelPool.Battery, 0);
        sim.Run(1);
        Assert.Equal((true, FuelPool.Battery, false, true), (v.Dry, v.Lacking, v.EngineOn, v.LampsDead));
        Assert.True(v.Stations[TestVehicles.Mount1].Unpowered);
        Order(sim, Ahead(v, 1000), driver);
        sim.RunSeconds(1);
        Assert.Null(v.Route.Goal);
        Assert.Contains(Text("{1} can't move: its battery is empty.", v), sim.World.TakeMessages());

        Fill(sim, v, FuelPool.Battery, 1);
        sim.Run(1);
        Assert.Equal((false, true, false), (v.Dry, v.EngineRuns, v.LampsDead));
        sim.Fit(v.Id, BatterySlot, null);
        Assert.Equal(Text("{1} can't move: it has no battery.", v), VehicleSystem.DryText(v));
    }

    /// <summary>
    /// Either motor is enough for it to go; without both it is told of both.
    /// </summary>
    [Fact]
    public void WithoutAMotorItIsRefusedAndOneOnEitherAxleWillDo()
    {
        using var sim = World();
        var (v, driver) = Manned(sim, Electric);
        sim.Fit(v.Id, RearSlot, null);
        Order(sim, Ahead(v, 1000), driver);
        sim.RunSeconds(1);
        Assert.Equal((false, null), (v.EngineOn, v.Route.Goal));
        Assert.Contains(Text("{1} can't move without: {2}.", v, $"{RearSlot} or {FrontSlot}"), sim.World.TakeMessages());

        sim.Fit(v.Id, FrontSlot, WeakMotor);
        var from = v.Position;
        Order(sim, Ahead(v, 1000), driver);
        sim.RunSeconds(5);
        Assert.True(Vector3.Distance(from, v.Position) > 20, $"moved {Vector3.Distance(from, v.Position)}");
    }

    [Fact]
    public void WithFreeFuelItNeedsNoCharge()
    {
        using var sim = World();
        var (v, driver) = Manned(sim, Electric);
        sim.Cheat(VehicleCheat.FreeFuel, true);
        Fill(sim, v, FuelPool.Battery, 0);
        Order(sim, Ahead(v, 2000), driver);
        sim.RunSeconds(5);

        Assert.Equal((false, 0f, 0f), (v.Dry, v.FuelBurn, v.BatteryFlow));
        Assert.True(v.Speed > 20, $"goes at {v.Speed}");
        Assert.Equal(0, FuelTanks.Total(v, FuelPool.Battery));
    }

    [Fact]
    public void OneThatRunsEmptyStopsItsConvoyAndSaysSo()
    {
        using var sim = World();
        var (v, driver) = Manned(sim, Electric);
        var (mate, mateDriver) = Manned(sim, TestVehicles.Car, 60);
        sim.RunSeconds(1);
        Order(sim, Ahead(v, 50000), driver, mateDriver);
        sim.RunSeconds(5);
        Assert.NotNull(mate.Route.Goal);

        Fill(sim, v, FuelPool.Battery, 0);
        sim.Run(3);

        Assert.Null(mate.Route.Goal);
        Assert.Contains(Text("The convoy stopped: the battery of {1} is empty.", v), sim.World.TakeMessages());
    }

    /// <summary>
    /// Banks of different sizes are drained alike, as ones wired together are: none is empty before the others.
    /// </summary>
    [Fact]
    public void AllItsBatteriesAreDrainedTogether()
    {
        using var sim = World();
        var (v, driver) = Manned(sim, Electric);
        sim.Fit(v.Id, SecondSlot, SmallBattery);
        float Share(string slot, float full) => FuelTanks.Litres(VehicleComponents.In(v.Components, slot)!, full) / full;
        Assert.Equal(Charge + SecondCharge, v.Definition.BatteryCapacity);
        Assert.Equal(Charge + SecondCharge, FuelTanks.Total(v, FuelPool.Battery));

        Order(sim, Ahead(v, 200000), driver);
        sim.RunSeconds(60);
        Assert.InRange(Share(BatterySlot, Charge), 0.5f, 0.99f);
        Assert.Equal(Share(BatterySlot, Charge), Share(SecondSlot, SecondCharge), 1e-3f);

        // One put in emptier than the other ends empty with it.
        sim.Send(tick => new SetVehicleFuel(v.Id, 0.02f) { Slot = BatterySlot, Tick = tick });
        sim.Send(tick => new SetVehicleFuel(v.Id, 0.1f) { Slot = SecondSlot, Tick = tick });
        sim.Run(2);
        for (int tick = 0; tick < 60 / sim.World.TickSeconds && !v.Dry; tick++) sim.Run(1);
        Assert.True(v.Dry);
        Assert.Equal((0f, 0f), (Share(BatterySlot, Charge), Share(SecondSlot, SecondCharge)));
    }

    /// <summary>
    /// A battery's charge is its item's, as a tank's fuel is, and weighs nothing; nobody sets its switches.
    /// </summary>
    [Fact]
    public void ABatteryTakenOutKeepsItsChargeAndHasNoWeightOfIt()
    {
        using var sim = World();
        var v = sim.Get(sim.Spawn(Electric));
        sim.RunSeconds(2);
        float full = v.Load;
        Fill(sim, v, FuelPool.Battery, 3);
        sim.RunSeconds(2);
        Assert.Equal(full, v.Load);
        foreach (var which in Enum.GetValues<FuelSwitch>())
            foreach (bool on in (bool[])[true, false])
                sim.Send(tick => new SetFuelTap(v.Id, BatterySlot, which, on) { Tick = tick });
        sim.Run(1);
        Assert.Equal(FuelTanks.BatteryTap, Assert.Single(FuelTanks.Of(v)).Tap);

        var battery = sim.Swap(v.Id, BatterySlot, null)!;
        Assert.Equal(0, FuelTanks.Total(v, FuelPool.Battery));
        sim.Swap(v.Id, SecondSlot, battery);
        Assert.Equal(3, FuelTanks.Total(v, FuelPool.Battery), 1e-3f);
    }

    /// <summary>
    /// An electric helicopter starts at once and still has to spin its rotor up; with its battery empty it comes down.
    /// </summary>
    [Fact]
    public void AnElectricHelicopterFliesOffItsBatteryAndComesDownWithoutIt()
    {
        var heli = TestVehicles.HeliDefinition with
        {
            Id = "test-electric-heli", Power = TestVehicles.HeliDefinition.Power with { Electric = new ElectricDrive() },
            Slots = [.. ElectricCar.Slots.Where(s => s.Id == BatterySlot)],
        };
        using var sim = World(more: heli);
        var (v, driver) = Manned(sim, heli.Id);
        sim.Run(1);
        Assert.True(v.EngineRuns);
        Order(sim, Ahead(v, 3000), driver);
        sim.RunClick();
        sim.RunSeconds(0.5f);
        Assert.False(v.Aloft);
        sim.RunSeconds(15);
        Assert.True(v.Aloft);
        // Hovering and flying take most of its power, over the drive's efficiency.
        float full = v.Definition.Power.Watts / 1000 / v.Definition.Power.Electric!.Efficiency;
        Assert.InRange(v.FuelBurn, 0.3f * full, full);

        Fill(sim, v, FuelPool.Battery, 0);
        sim.RunSeconds(20);

        Assert.False(v.Aloft);
    }

    [Fact]
    public void TheHashTellsWhatABatteryHoldsAndALoadBringsItBack()
    {
        using var sim = World();
        var v = sim.Get(sim.Spawn(Electric));
        sim.RunSeconds(4);
        ulong full = sim.Hash();
        Fill(sim, v, FuelPool.Battery, 7.5f);
        Assert.NotEqual(full, sim.Hash());

        using var loaded = World(sim.Save());

        Assert.Equal(7.5f, FuelTanks.Total(loaded.Get(v.Id), FuelPool.Battery), 1e-3f);
        for (int tick = 0; tick < 60; tick++)
        {
            sim.Run(1);
            loaded.Run(1);
            Assert.True(sim.Hash() == loaded.Hash(), $"the loaded world parted at tick {tick}");
        }
    }
}
