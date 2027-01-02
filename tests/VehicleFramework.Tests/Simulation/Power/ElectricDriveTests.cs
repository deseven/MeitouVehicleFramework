using System.Numerics;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// An electric drive: on for as long as somebody drives, at once and for nothing at rest; its batteries drained by the work done over its
/// efficiency and by what is used aboard, driver or not, all banks alike.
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
    /// No light and no turret; charged a little it has them again.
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

        Fill(sim, v, FuelPool.Battery, 0);
        sim.Run(1);
        Assert.Equal((false, true, true), (v.EngineOn, v.LampsDead, v.Stations[TestVehicles.Mount1].Unpowered));

        Fill(sim, v, FuelPool.Battery, 1);
        sim.Run(1);
        Assert.Equal((true, false, false), (v.EngineRuns, v.LampsDead, v.Stations[TestVehicles.Mount1].Unpowered));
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
}
