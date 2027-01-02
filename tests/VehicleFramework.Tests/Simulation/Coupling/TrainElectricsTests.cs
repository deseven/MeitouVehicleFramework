using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestTrailers;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The electricity of a train: the vehicle that pulls it makes it for the lamps and turrets of all of them. Fuel isn't shared, nor is an electric
/// drive's charge.
/// </summary>
public class TrainElectricsTests
{
    const string Battery = "test-battery-towed", Guns = "test-gun-wagon";
    const int Gunner1 = 1, Gunner2 = 2;
    const float Generated = 7, Lamps = 2 * TestVehicles.LampDraw;

    /// <summary>
    /// Makes enough for the lamps of both and one of the wagon's two turrets.
    /// </summary>
    static readonly VehicleDefinition Maker = LorryDefinition with
    {
        Power = LorryDefinition.Power with { Generates = Generated }, Lights = TestVehicles.PoweredDefinition.Lights,
    };

    static readonly VehicleDefinition GunWagon = WagonDefinition with
    {
        Id = Guns, Name = "Gun wagon", Lights = TestVehicles.PoweredDefinition.Lights,
        Slots = [new SlotDefinition(TestVehicles.RackSlot) { Name = "Rack", Kind = "rack", Width = 4, Height = 2, Stock = TestVehicles.GunRack }],
    };

    static readonly VehicleDefinition Electric = TestDrives.ElectricCar with { Id = Battery, Name = "Towed electric car", Drawbar = TowableDefinition.Drawbar };

    static CharacterId Gunner(SimWorld sim, Vehicle v, int seat)
    {
        var who = sim.AddCharacter(v.Position.X - 30, v.Position.Z + seat, player: true);
        Assert.True(sim.Seat(v.Id, who, seat));
        return who;
    }

    static (SimWorld Sim, Vehicle Lorry, Vehicle Wagon) Armed()
    {
        var sim = World(more: [Maker, GunWagon]);
        var (lorry, _) = TestDrives.Manned(sim, Lorry);
        sim.RunSeconds(1);
        var wagon = SpawnBehind(sim, lorry, Guns);
        sim.Fit(wagon.Id, TestVehicles.GunSlot1, TestVehicles.Harpoon);
        sim.Fit(wagon.Id, TestVehicles.GunSlot2, TestVehicles.Harpoon);
        sim.RunSeconds(1);
        return (sim, lorry, wagon);
    }

    static bool[] Dead(Vehicle v) => [.. v.Stations.Select(s => s.Unpowered)];

    static bool Lit(SimWorld sim, Vehicle v) => sim.Vehicles.View(sim.World, v.Id)!.LightsShine;

    [Fact]
    public void ATowedOnesLampsAndTurretsWorkOnTheElectricityOfTheOneThatTowsIt()
    {
        var (sim, lorry, wagon) = Armed();
        using var _ = sim;
        Gunner(sim, wagon, Gunner1);
        Gunner(sim, wagon, Gunner2);
        sim.RunSeconds(1);
        Assert.Equal([true, true], Dead(wagon));

        Couple(sim, lorry, wagon);
        sim.RunSeconds(2);
        Assert.Equal([false, false], Dead(wagon));
        Assert.Equal((2 * TestVehicles.HarpoonDraw, 0f), (wagon.ElectricLoad, wagon.EngineLoad));
        Assert.Equal((2 * TestVehicles.HarpoonDraw, lorry.Definition.Power.Watts - 2 * TestVehicles.HarpoonDraw * lorry.Definition.Power.UnitWatts), (lorry.EngineLoad, lorry.Watts));

        // By night the lamps of both come first, which leaves enough for one turret.
        sim.World.GameHours = 24;
        sim.RunSeconds(1);
        Assert.Equal([false, true], Dead(wagon));
        Assert.True(Lit(sim, lorry) && Lit(sim, wagon));
        Assert.Equal((2 * Lamps + TestVehicles.HarpoonDraw, Lamps + TestVehicles.HarpoonDraw), (lorry.ElectricLoad, wagon.ElectricLoad));
        Assert.Equal(Dead(wagon), sim.Vehicles.View(sim.World, wagon.Id)!.Stations.Select(s => s.Unpowered));

        sim.Send(tick => new VehicleLightsOrder(lorry.Id, true) { Tick = tick });
        sim.RunSeconds(1);
        Assert.False(Lit(sim, lorry) || Lit(sim, wagon));
        Assert.Equal([false, false], Dead(wagon));

        sim.Send(tick => new VehicleLightsOrder(lorry.Id, false) { Tick = tick });
        sim.Send(tick => new UncoupleVehicle(wagon.Id) { Tick = tick });
        sim.RunSeconds(1);
        Assert.Equal([true, true], Dead(wagon));
        Assert.True(Lit(sim, lorry) && !Lit(sim, wagon));
        Assert.Equal(Lamps, lorry.EngineLoad);
    }

    [Fact]
    public void TheDriverKeepsTheEngineOnForATowedOnesTurret()
    {
        var (sim, lorry, wagon) = Armed();
        using var _ = sim;
        Couple(sim, lorry, wagon);
        var gunner = Gunner(sim, wagon, Gunner1);
        sim.RunSeconds(VehicleEngines.IdleMost + 2);
        Assert.True(lorry.EngineOn && !wagon.Stations[0].Unpowered);
        sim.InTick(world => Assert.True(sim.Vehicles.Unseat(world, gunner)));
        sim.RunSeconds(VehicleEngines.IdleMost + 2);
        Assert.False(lorry.EngineOn);
    }

    [Fact]
    public void ATowedElectricOneLivesOnItsOwnChargeWhileThereIsSome()
    {
        using var sim = World(more: [Maker, Electric]);
        sim.World.GameHours = 24;
        var (lorry, all, _) = Train(sim, Lorry, Battery);
        var car = all[0];
        TestDrives.Fill(sim, car, FuelPool.Battery, 10);
        double before = TestDrives.Left(car, FuelPool.Battery);
        sim.RunSeconds(5);
        Assert.Equal((Lamps, Lamps), (lorry.EngineLoad, car.EngineLoad));
        Assert.True(Lit(sim, car) && TestDrives.Left(car, FuelPool.Battery) < before);

        TestDrives.Fill(sim, car, FuelPool.Battery, 0);
        sim.RunSeconds(1);
        Assert.Equal((2 * Lamps, 0f), (lorry.EngineLoad, car.EngineLoad));
        Assert.True(Lit(sim, car));
    }

    [Fact]
    public void NoneOfATrainGoesAnywhereWhileOneOfItIsPluggedIn()
    {
        var town = new TestTown();
        using var sim = town.World(more: [LorryDefinition, Electric]);
        town.Found(sim, "Town", new Vector3(0, SimWorld.Ground, 0), 300, TestTown.Generator);
        var (lorry, all, driver) = Train(sim, Lorry, Battery);
        TestDrives.Fill(sim, all[0], FuelPool.Battery, 5);
        sim.Send(tick => new PlugVehicle(all[0].Id, true) { Tick = tick });
        sim.RunSeconds(1);
        Assert.Equal(TestDrives.Battery.ChargeRate, all[0].Plug!.Got);

        var stood = lorry.Position;
        sim.World.TakeMessages();
        TestDrives.Order(sim, stood + new Vector3(0, 0, 400), driver);
        sim.RunSeconds(3);
        Assert.Contains(TestDrives.Text("{1} is plugged in: unplug it first.", all[0]), sim.World.TakeMessages());
        Assert.True(Vector3.Distance(stood, lorry.Position) < 1);

        sim.Send(tick => new PlugVehicle(all[0].Id, false) { Tick = tick });
        sim.Run(1);
        TestDrives.Order(sim, stood + new Vector3(0, 0, 400), driver);
        sim.RunSeconds(5);
        Assert.True(Vector3.Distance(stood, lorry.Position) > 20);
    }
}
