using Meitou.Simulation.Bodies;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.WeaponScenes;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What is told of a weapon: to the display the first thing that keeps it from firing (<see cref="WeaponView"/>), in the paused game and before a
/// loaded vehicle's first tick too; to a walker's combat AI whether anything of it is armed (<see cref="MechSight.Unarmed"/>) and where it bears.
/// </summary>
public class WeaponStatusTests
{
    internal static readonly ComponentDefinition Bolter = TestVehicles.Harpoon with
    {
        Id = "test-bolter", Weapon = TurretWeapon.Of("harpoon", TestVehicles.HarpoonDraw) with { Ammo = [TestVehicles.Ammo.Id] },
    };

    /// <summary>
    /// The powered car with the gun rack and a harpoon that draws and needs bolts: every reason not to fire can be taken away one by one.
    /// </summary>
    internal static (SimWorld Sim, VehicleId Car) Rack(ComponentDefinition first, ComponentDefinition? second = null, byte[]? save = null)
    {
        var definitions = new Dictionary<string, VehicleDefinition>(TestVehicles.All)
        {
            [TestVehicles.Powered] = TestVehicles.PoweredDefinition with { AmmoStore = new AmmoStoreDefinition(6, 6) },
        };
        var sim = new SimWorld(definitions: definitions, save: save, components: [Bolter]);
        if (save is not null) return (sim, sim.Vehicles.All[0].Id);

        var car = sim.Spawn(TestVehicles.Powered);
        sim.Fit(car, TestVehicles.RackSlot, TestVehicles.GunRack);
        sim.Fit(car, TestVehicles.GunSlot1, first);
        sim.Fit(car, TestVehicles.GunSlot2, second);
        return (sim, car);
    }

    [Fact]
    public void TheStatusIsTheFirstThingThatKeepsItFromFiring()
    {
        var (sim, car) = Rack(Bolter);
        using var _ = sim;
        WeaponStatus Status() => Shown(sim, car).Weapons[0].Status;
        void Switch(bool on) => sim.Send(tick => new SetWeaponSwitch(car, sim.Get(car).Stations[0].Id, 0, WeaponSwitch.Armed, on) { Tick = tick });
        Switch(false);
        sim.Run(1);
        Assert.Equal(WeaponStatus.Disarmed, Status());

        Switch(true);
        sim.Run(1);
        Assert.Equal(WeaponStatus.NoOperator, Status());

        var gunner = sim.AddCharacter(-20, 10, player: true);
        Cold(sim, gunner).Medical = new MedicalState([]);
        Assert.True(sim.Seat(car, gunner, TestVehicles.Gunner1));
        sim.InTick(_ => Cold(sim, gunner).Medical!.KnockOut(600));
        sim.Run(1);
        Assert.Equal(WeaponStatus.OperatorDown, Status());

        // It comes to.
        sim.InTick(_ => Cold(sim, gunner).Medical = new MedicalState([]));
        sim.Run(1);
        Assert.Equal(WeaponStatus.NoPower, Status());

        Assert.True(sim.Seat(car, sim.AddCharacter(-20, 0, player: true), 0));
        sim.RunSeconds(3);
        Assert.Equal(WeaponStatus.NoAmmo, Status());

        sim.InTick(_ => Assert.True(sim.Get(car).AmmoStore!.Add(Rounds(sim, 5))));
        Assert.Equal((WeaponStatus.Ready, 5, -1), (Status(), Shown(sim, car).Weapons[0].Stored, Shown(sim, car).Weapons[0].Carried));

        // The game's turret while its own reload runs.
        (sim.Get(car).Stations[0].Weapons[0].Memory[4], sim.Get(car).Stations[0].Weapons[0].Memory[2]) = (1, 1);
        Assert.Equal(WeaponStatus.Reloading, Status());
    }

    [Fact]
    public void ALauncherIsReloadingUntilItIsFullAndReadyWithWhatItHasOnceTheStoreIsEmpty()
    {
        using var range = new Scene([RocketStation], z: 3000);
        range.Load(Salvoes.Tubes + 2);
        range.Sim.RunSeconds(0.7f);
        Assert.Equal(WeaponStatus.Reloading, Shown(range).Status);

        range.Sim.RunSeconds(3);
        Assert.Equal((WeaponStatus.Ready, 2), (Shown(range).Status, Shown(range).Stored));

        using var few = new Scene([RocketStation], z: 3000);
        few.Load(1);
        few.Sim.RunSeconds(2);
        Assert.Equal((WeaponStatus.Ready, 0), (Shown(few).Status, Shown(few).Stored));
    }

    [Fact]
    public void ASwitchShowsAtOnceInThePausedGameWithThePowerItLeavesToTheNextStation()
    {
        var (sim, car) = Rack(TestVehicles.Harpoon, TestVehicles.Harpoon);
        using var _ = sim;
        foreach (int seat in new[] { 0, TestVehicles.Gunner1, TestVehicles.Gunner2 }) Assert.True(sim.Seat(car, sim.AddCharacter(-20, seat, player: true), seat));
        sim.RunSeconds(3);
        Assert.Equal((WeaponStatus.Ready, WeaponStatus.NoPower), (Shown(sim, car).Weapons[0].Status, Shown(sim, car, 1).Weapons[0].Status));
        long now = sim.Tick;

        void Switch(bool on)
        {
            sim.World.Commands.Enqueue(new SetWeaponSwitch(car, sim.Get(car).Stations[0].Id, 0, WeaponSwitch.Armed, on) { Tick = sim.Tick });
            sim.World.ApplyPausedInterfaceCommands();
        }

        Switch(false);
        var (first, second) = (Shown(sim, car), Shown(sim, car, 1));
        Assert.Equal(new WeaponView(false, true, WeaponStatus.Disarmed, -1, -1), first.Weapons[0]);
        Assert.True(first is { Worked: false, Operator.IsNone: true });
        Assert.Equal((WeaponStatus.Ready, false, true), (second.Weapons[0].Status, second.Unpowered, second.Worked));

        Switch(true);
        Assert.Equal((WeaponStatus.Ready, WeaponStatus.NoPower), (Shown(sim, car).Weapons[0].Status, Shown(sim, car, 1).Weapons[0].Status));
        Assert.Equal(now, sim.Tick);
    }

    [Fact]
    public void ALoadedVehicleShowsItsWeaponsBeforeItsFirstTickAsAfterIt()
    {
        byte[] save;
        WeaponView[] saved;
        using (var before = new Scene([BeltedGun, Pair], loads: Passenger))
        {
            before.Load(20);
            before.Switch("arm", 0, WeaponSwitch.Armed, on: false);
            before.Sim.RunSeconds(1);
            saved = Views(before);
            save = before.Sim.Save();
        }

        using var after = new Scene([BeltedGun, Pair], save: save, loads: Passenger);
        Assert.Equal([WeaponStatus.Ready, WeaponStatus.Disarmed, WeaponStatus.NoPower], saved.Select(w => w.Status));
        Assert.Equal(saved, Views(after));

        static WeaponView[] Views(Scene range) => [.. range.Sim.Vehicles.View(range.Sim.World, range.Car)!.Stations.SelectMany(s => s.Weapons)];
    }

    [Fact]
    public void AWorkedFedStationArmsTheVehicleAndTheStoreSaysSoBeforeItIsWorked()
    {
        using var range = new Scene([PassengerGun]);
        range.Load(20);
        range.Sim.RunSeconds(1);
        Assert.Null(range.Unarmed);

        // As a save loads: the station's tick state is not saved.
        (range.Station("gun").Worked, range.Station("gun").Ready) = (false, false);
        Assert.Null(range.Unarmed);
    }

    [Fact]
    public void AnEmptyStoreADisarmedWeaponNoPowerOrNoOperatorLeavesItUnarmed()
    {
        using (var dry = new Scene([PassengerGun]))
        {
            dry.Arm(dry.Gunner, 20);
            dry.Stock(20);
            dry.Sim.RunSeconds(1);
            Assert.Equal("no ammunition", dry.Unarmed);
        }

        using (var held = new Scene([PassengerGun]))
        {
            held.Switch("gun", 0, WeaponSwitch.Armed, on: false);
            held.Load(20);
            held.Sim.RunSeconds(1);
            Assert.Equal("disarmed", held.Unarmed);
        }

        using (var unpowered = new Scene([Mount("gun", Pintled(Gun, draw: 1), WeaponOperator.Seat(Passenger))]))
        {
            unpowered.Load(20);
            unpowered.Sim.RunSeconds(1);
            Assert.Equal("no power", unpowered.Unarmed);
        }

        using var down = new Scene([PassengerGun]);
        down.Load(20);
        down.Sim.RunSeconds(1);
        down.Sim.InTick(_ => Cold(down.Sim, down.Gunner).Medical!.KnockOut(600));
        down.Sim.RunSeconds(1);
        Assert.Equal("no operator", down.Unarmed);
    }

    [Fact]
    public void AnArmsArcIsItsCarriagesTurnEitherSideOfTheWayItFaces()
    {
        using var range = new Scene([PassengerGun]);
        range.Load(20);
        range.Sim.RunSeconds(1);

        Span<FireArc> arcs = stackalloc FireArc[4];
        int n = MechSight.Arcs(range.Sim.World, range.V, arcs);

        Assert.Equal(1, n);
        Assert.Equal(-Pintle.Left, arcs[0].From, 3);
        Assert.Equal(Pintle.Right, arcs[0].To, 3);
        Assert.Equal(Gun.Range, arcs[0].Range, 3);
    }
}
