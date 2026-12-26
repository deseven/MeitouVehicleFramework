using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carriers;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle's engine as only its driver starts and stops it, the electricity its generator makes for what is drawn aboard, and the
/// turrets installed in its mounts.
/// </summary>
public class ElectricsTests
{
    /// <summary>
    /// Longer than any engine idles before its driver stops it (seconds).
    /// </summary>
    const float PastIdle = VehicleEngines.IdleMost + 2;
    const int DriverSeat = 0, PassengerSeat = 1;

    static readonly IReadOnlyDictionary<string, VehicleDefinition> Definitions =
        new Dictionary<string, VehicleDefinition>(TestVehicles.All) { [TestVehicles.Powered] = TestVehicles.PoweredDefinition };

    /// <summary>
    /// A world with the powered car, its gun rack fitted with <paramref name="first"/> and <paramref name="second"/> in its mounts.
    /// </summary>
    static (SimWorld Sim, VehicleId Car) Armed(ComponentDefinition? first, ComponentDefinition? second = null, byte[]? save = null)
    {
        var sim = new SimWorld(definitions: Definitions, save: save);
        if (save is not null) return (sim, sim.Vehicles.All[0].Id);

        var car = sim.Spawn(TestVehicles.Powered);
        sim.Fit(car, TestVehicles.RackSlot, TestVehicles.GunRack);
        sim.Fit(car, TestVehicles.GunSlot1, first);
        sim.Fit(car, TestVehicles.GunSlot2, second);
        sim.RunSeconds(1);
        return (sim, car);
    }

    static CharacterId Seated(SimWorld sim, VehicleId car, int seat)
    {
        var who = sim.AddCharacter(-20, seat);
        Assert.True(sim.Seat(car, who, seat));
        return who;
    }

    static void Leave(SimWorld sim, CharacterId who) => sim.InTick(world => Assert.True(sim.Vehicles.Unseat(world, who)));

    [Fact]
    public void AMountHasTheTurretInstalledInItsSlotAndIsAnOrdinarySeatWithout()
    {
        var (sim, car) = Armed(TestVehicles.Harpoon);
        using var _ = sim;
        Seated(sim, car, TestVehicles.Gunner1);
        Seated(sim, car, TestVehicles.Gunner2);
        var v = sim.Get(car);
        var stations = v.Definition.Stations;

        Assert.Equal("harpoon", stations[TestVehicles.Mount1].Building);
        Assert.Equal(TestVehicles.HarpoonDraw, stations[TestVehicles.Mount1].Draw);
        Assert.Equal(TestVehicles.Gunner1, stations[TestVehicles.Mount1].Seat);
        Assert.Empty(stations[TestVehicles.Mount2].Weapons);
        Assert.False(v.Mans(TestVehicles.Gunner2));
        Assert.Null(v.Definition.Problem());

        sim.Fit(car, TestVehicles.GunSlot1, null);

        Assert.Empty(sim.Get(car).Definition.Stations[TestVehicles.Mount1].Weapons);
        Assert.False(sim.Get(car).Mans(TestVehicles.Gunner1));
    }

    [Fact]
    public void AMannedTurretKeepsTheEngineRunningAndItsElectricityComesOffTheDrive()
    {
        var (sim, car) = Armed(TestVehicles.Harpoon);
        using var _ = sim;
        Seated(sim, car, 0);
        var gunner = Seated(sim, car, TestVehicles.Gunner1);

        sim.RunSeconds(PastIdle);

        var v = sim.Get(car);
        Assert.True(v.EngineOn);
        Assert.True(v.Mans(TestVehicles.Gunner1));
        Assert.Equal(TestVehicles.Gunner1, Array.IndexOf(v.Riders, gunner));
        Assert.Equal(TestVehicles.HarpoonDraw, v.ElectricLoad);
        Assert.Equal(v.Definition.Power.Watts - TestVehicles.HarpoonDraw * v.Definition.Power.UnitWatts, v.Watts);
    }

    [Fact]
    public void TheDriverKeepsTheEngineOnForTheLampsAndSwitchesItOffWithThemOrOnGettingOut()
    {
        var (sim, car) = Armed(null);
        using var _ = sim;
        sim.World.GameHours = 24;
        var driver = Seated(sim, car, DriverSeat);
        Seated(sim, car, PassengerSeat);
        var v = sim.Get(car);
        void Lights(bool off) => sim.Send(tick => new VehicleLightsOrder(car, off) { Tick = tick });
        sim.RunSeconds(PastIdle);
        Assert.True(v.EngineOn);
        Assert.False(v.LampsDead);
        Assert.Equal(2 * TestVehicles.LampDraw, v.ElectricLoad);

        Lights(off: true);
        sim.RunSeconds(PastIdle);
        Assert.False(v.EngineOn);
        Assert.Equal((0f, v.Definition.Power.Watts), (v.ElectricLoad, v.Watts));

        Lights(off: false);
        sim.RunSeconds(3);
        Assert.True(v.EngineOn);
        Assert.False(v.LampsDead);

        Leave(sim, driver);
        Assert.False(v.EngineOn);
    }

    [Fact]
    public void WhenMoreIsAskedThanIsMadeTheTurretsGoWithoutBeforeTheLamps()
    {
        var (sim, car) = Armed(TestVehicles.Harpoon, TestVehicles.Harpoon);
        using var _ = sim;
        Seated(sim, car, 0);
        var first = Seated(sim, car, TestVehicles.Gunner1);
        var second = Seated(sim, car, TestVehicles.Gunner2);
        sim.RunSeconds(3);

        // By day the generator's four units take one turret of three, the first seat's.
        var v = sim.Get(car);
        Assert.Equal([false, true], [v.Stations[TestVehicles.Mount1].Unpowered, v.Stations[TestVehicles.Mount2].Unpowered]);
        Assert.True(v.Mans(TestVehicles.Gunner1));
        Assert.False(v.Mans(TestVehicles.Gunner2));
        Assert.Equal([TestVehicles.Gunner1, TestVehicles.Gunner2], [Array.IndexOf(v.Riders, first), Array.IndexOf(v.Riders, second)]);

        // At night the lamps take two, which leaves neither turret its three.
        sim.World.GameHours = 24;
        sim.RunSeconds(1);

        Assert.False(v.LampsDead);
        Assert.Equal([true, true], [v.Stations[TestVehicles.Mount1].Unpowered, v.Stations[TestVehicles.Mount2].Unpowered]);
        Assert.Equal(2 * TestVehicles.LampDraw, v.ElectricLoad);
        Assert.Equal(2 * TestVehicles.LampDraw + 2 * TestVehicles.HarpoonDraw, v.ElectricAsked);
        Assert.True(v.EngineOn);
    }

    [Fact]
    public void WithFreePowerEverythingIsSuppliedWithTheEngineOffAndNothingComesOffTheDrive()
    {
        var (sim, car) = Armed(TestVehicles.Harpoon, TestVehicles.Harpoon);
        using var _ = sim;
        sim.World.GameHours = 24;
        Seated(sim, car, 0);
        Seated(sim, car, TestVehicles.Gunner1);
        Seated(sim, car, TestVehicles.Gunner2);
        var v = sim.Get(car);
        bool[] Without() => [v.LampsDead, .. v.Stations.Select(s => s.Unpowered)];
        sim.Cheat(VehicleCheat.FreePower, true);
        sim.RunSeconds(1);
        Assert.True(v.EngineOn);
        Assert.DoesNotContain(true, Without());
        Assert.Equal((0f, v.Definition.Power.Watts), (v.ElectricLoad, v.Watts));

        sim.RunSeconds(PastIdle);
        Assert.False(v.EngineOn);
        Assert.DoesNotContain(true, Without());
        Assert.DoesNotContain(true, VehicleElectrics.Unpowered(sim.World, v, night: true));
        Assert.True(v.Mans(TestVehicles.Gunner1) && v.Mans(TestVehicles.Gunner2));

        sim.Cheat(VehicleCheat.FreePower, false);
        sim.RunSeconds(3);
        Assert.True(v.EngineOn);
        Assert.Contains(true, Without());
    }

    [Fact]
    public void OnlyADriverStartsAndStopsTheEngineWhoeverElseGetsOut()
    {
        var (sim, car) = Armed(TestVehicles.Harpoon, TestVehicles.Crossbow);
        using var _ = sim;
        var gunner = Seated(sim, car, TestVehicles.Gunner1);
        var other = Seated(sim, car, TestVehicles.Gunner2);
        sim.RunSeconds(PastIdle);

        // Off, and no gunner starts it: the turret that draws is dead, the one that draws nothing is manned.
        var v = sim.Get(car);
        Assert.False(v.EngineOn);
        Assert.False(v.Mans(TestVehicles.Gunner1));
        Assert.True(v.Mans(TestVehicles.Gunner2));

        var driver = Seated(sim, car, DriverSeat);
        sim.RunSeconds(3);
        Leave(sim, driver);
        sim.RunSeconds(PastIdle);
        Assert.True(v.Driver.IsNone);
        Assert.True(v.EngineOn);
        Assert.True(v.Mans(TestVehicles.Gunner1));

        // Nothing needs it any more, and nobody is aboard, but only a driver stops it.
        Leave(sim, gunner);
        Leave(sim, other);
        sim.RunSeconds(PastIdle);
        Assert.True(v.EngineOn);
        Leave(sim, Seated(sim, car, DriverSeat));
        Assert.False(v.EngineOn);
    }

    /// <summary>
    /// A driver and a gunner whose turret needs the engine, told to get out together (standing, or once the car has stopped for it) while a
    /// passenger stays.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void OfThoseWhoGetOutTogetherTheDriverIsTheLastAndStopsTheEngine(bool driverFirst, bool underWay)
    {
        var (sim, car) = Armed(TestVehicles.Harpoon);
        using var _ = sim;
        var driver = Seated(sim, car, DriverSeat);
        var gunner = Seated(sim, car, TestVehicles.Gunner1);
        Seated(sim, car, PassengerSeat);
        var v = sim.Get(car);
        if (underWay) sim.Vehicles.DriveTo(car, new Vector3(0, SimWorld.Ground, 3000));
        sim.RunSeconds(5);
        Assert.Equal(underWay, VehicleExits.Moving(v));
        Assert.True(v.EngineOn);

        sim.Send(tick => new LeaveVehicleOrder(driverFirst ? [driver, gunner] : [gunner, driver]) { Tick = tick });
        for (int tick = 0; tick < 600 && !v.Driver.IsNone; tick++) sim.Run(1);

        Assert.Equal([true, false, true], [v.Riders[DriverSeat].IsNone, v.Riders[PassengerSeat].IsNone, v.Riders[TestVehicles.Gunner1].IsNone]);
        Assert.False(v.EngineOn);
    }

    [Theory]
    [InlineData(PassengerSeat, false)]
    [InlineData(TestVehicles.Gunner1, true)]
    public void ADriverWhoMovesToAnotherSeatLeavesTheEngineOnOnlyForTheTurretThere(int seat, bool on)
    {
        var (sim, car) = Armed(TestVehicles.Harpoon);
        using var _ = sim;
        var driver = Seated(sim, car, DriverSeat);
        sim.RunSeconds(3);

        sim.Send(tick => new BoardOrder([driver], car) { SeatIndex = seat, Tick = tick });
        sim.RunSeconds(1);

        var v = sim.Get(car);
        Assert.Equal(driver, v.Riders[seat]);
        Assert.Equal(on, v.EngineOn);
    }

    /// <summary>
    /// A driver who goes down at the wheel, or is lost from it, switches nothing off, and neither does the last one out.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADriverWhoIsLostLeavesTheEngineRunning(bool gone)
    {
        var (sim, car) = Armed(null);
        using var _ = sim;
        var driver = Seated(sim, car, DriverSeat);
        var passenger = Seated(sim, car, PassengerSeat);
        sim.RunSeconds(3);
        sim.InTick(world =>
        {
            if (gone) Assert.True(sim.Vehicles.Unseat(world, driver, LeaveReason.Gone));
            else if (world.Characters.TryResolveNext(driver, out int slot)) (world.Characters.Cold(slot)!.Medical = new MedicalState([])).KnockOut(600);
        });
        sim.RunSeconds(PastIdle);
        var v = sim.Get(car);
        Assert.Equal(gone, v.Riders[DriverSeat].IsNone);
        Assert.True(v.Driver.IsNone);
        Assert.True(v.EngineOn);

        Leave(sim, passenger);
        sim.RunSeconds(1);
        Assert.True(v.EngineOn);
    }

    /// <summary>
    /// Each is lost before the shortest time an engine idles is over, and all of them together sit longer than the longest.
    /// </summary>
    [Fact]
    public void WhoeverTakesOverARunningEngineIdlesItForAFullTime()
    {
        var (sim, car) = Armed(null);
        using var _ = sim;
        for (float idled = 0; idled < PastIdle; idled += VehicleEngines.IdleLeast - 1)
        {
            var driver = Seated(sim, car, DriverSeat);
            sim.RunSeconds(VehicleEngines.IdleLeast - 1);
            Assert.True(sim.Get(car).EngineOn, $"off after {idled} s and this driver's {VehicleEngines.IdleLeast - 1}");
            sim.InTick(world => Assert.True(sim.Vehicles.Unseat(world, driver, LeaveReason.Gone)));
        }
    }

    /// <summary>
    /// Waves move a boat that goes nowhere faster than a vehicle that stands: no reason to keep its engine on.
    /// </summary>
    [Fact]
    public void ACaptainWithNowhereToGoStopsTheEngineOnTheWaves()
    {
        using var sim = HullRide.Sea(TestVehicles.BoatDefinition, new HullRide.Waves((9, 500, 0), (4, 200, 1)));
        var id = sim.Spawn(TestVehicles.Boat);
        Assert.True(sim.Seat(id, sim.AddCharacter(0, 0)));
        var boat = sim.Get(id);
        sim.RunSeconds(3);
        Assert.True(boat.EngineOn);

        float fastest = 0;
        for (int tick = 0; tick < PastIdle / sim.World.TickSeconds; tick++)
        {
            sim.Run(1);
            fastest = MathF.Max(fastest, boat.GroundSpeed);
        }

        Assert.True(fastest > VehicleExits.ExitSpeed, $"the waves hardly move it ({fastest})");
        Assert.False(boat.EngineOn);
    }

    [Fact]
    public void ARunningEngineWithNoDriverIsStillRunningAfterALoad()
    {
        var (before, car) = Armed(TestVehicles.Harpoon);
        using var _ = before;
        Seated(before, car, TestVehicles.Gunner1);
        var driver = Seated(before, car, DriverSeat);
        before.RunSeconds(3);
        Leave(before, driver);
        before.RunSeconds(3);
        Assert.True(before.Get(car).EngineOn);

        var (after, loaded) = Armed(null, save: before.Save());
        using var __ = after;
        after.RunSeconds(PastIdle);

        Assert.True(after.Get(loaded).EngineOn);
        Assert.True(after.Get(loaded).EngineRuns);
    }

    [Fact]
    public void AParkedHelicoptersPilotStopsItsEngineAndStartsItForTheNextFlight()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Heli);
        Assert.True(sim.Seat(id, sim.AddCharacter(-20, 0)));
        sim.RunSeconds(PastIdle);
        var heli = sim.Get(id);
        Assert.False(heli.EngineOn);
        float start = heli.Position.Y;

        sim.Vehicles.DriveTo(id, new Vector3(0, SimWorld.Ground, 2000));
        sim.RunSeconds(8);

        Assert.True(heli.EngineOn);
        Assert.True(heli.Position.Y > start + 50, $"only at {heli.Position.Y}");
    }

    [Fact]
    public void AHelicoptersCrewGettingOutAsItHasLandedLeavesItsEngineOff()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Heli);
        var pilot = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(id, pilot));
        var heli = sim.Get(id);
        sim.Vehicles.DriveTo(id, new Vector3(0, SimWorld.Ground, 1000));
        sim.RunSeconds(8);
        Assert.True(heli.Airborne);
        for (int second = 0; second < 120 && heli.Airborne; second++) sim.RunSeconds(1);
        Assert.False(heli.Airborne);
        Assert.True(heli.EngineOn);

        sim.Send(tick => new LeaveVehicleOrder([pilot]) { Tick = tick });
        sim.Run(1);

        Assert.True(heli.Driver.IsNone);
        Assert.False(heli.EngineOn);
    }
}
