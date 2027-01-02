using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A chassis' own fuel in named built-in tanks (<see cref="VehicleDefinition.BuiltInTanks"/>), each a tank of its own with its own switches: they add up
/// to its own capacity, the engine draws from the used ones together by what each holds (a pair stays in trim, one switched off is left alone) and workers
/// fill them alike.
/// </summary>
public class BuiltInTankTests
{
    const float Half = FuelTests.ChassisTank / 2;

    static readonly VehicleDefinition Twin = FuelTests.FuelCarDefinition with
    {
        BuiltInTanks = [new BuiltInTank("Port tank", Half, new Vector3(5, 0, 0)), new BuiltInTank("Starboard tank", Half, new Vector3(-5, 0, 0))],
    };

    /// <summary>
    /// A main tank three times its reserve's size.
    /// </summary>
    static readonly VehicleDefinition Uneven = FuelTests.FuelCarDefinition with
    {
        BuiltInTanks =
        [
            new BuiltInTank("Main tank", FuelTests.ChassisTank * 3 / 4, new Vector3(0, 0, 5)),
            new BuiltInTank("Reserve tank", FuelTests.ChassisTank / 4, new Vector3(0, 0, -5)),
        ],
    };

    static readonly string First = FuelTanks.BuiltInKey(0), Second = FuelTanks.BuiltInKey(1);

    static SimWorld World(VehicleDefinition d, byte[]? save = null) =>
        new(definitions: TestVehicles.All.Values.Append(d).ToDictionary(x => x.Id), save: save);

    static void Tap(SimWorld sim, VehicleId id, string tank, FuelSwitch which, bool on)
    {
        sim.Send(tick => new SetFuelTap(id, tank, which, on) { Tick = tick });
        sim.Run(1);
    }

    static float[] Litres(Vehicle v) => [.. v.BuiltIn];

    static void Drive(SimWorld sim, Vehicle car, CharacterId driver, float seconds)
    {
        sim.Send(tick => new MoveOrder([driver], car.Position + car.Forward * 600) { Tick = tick });
        sim.RunSeconds(seconds);
    }

    [Fact]
    public void TheirLitresMustAddUpToTheChassisOwn()
    {
        Assert.Null(Twin.Problem());
        Assert.Null(Uneven.Problem());
        Assert.NotNull((Twin with { FuelCapacity = FuelTests.ChassisTank + 10 }).Problem());
        Assert.NotNull((Twin with { BuiltInTanks = [Twin.BuiltInTanks[0] with { Name = "" }, Twin.BuiltInTanks[1]] }).Problem());
        Assert.NotNull((Twin with { BuiltInTanks = [Twin.BuiltInTanks[0] with { Capacity = 0 }, Twin.BuiltInTanks[1] with { Capacity = FuelTests.ChassisTank }] }).Problem());
    }

    /// <summary>
    /// Filled by litres, the tanks are as full as each other; the engine takes from the used ones by what each holds, so they stay so, and one
    /// switched off keeps its litres while the other burns on.
    /// </summary>
    [Fact]
    public void TheEngineDrawsFromTheUsedOnesTogether()
    {
        using var sim = World(Uneven);
        var car = sim.Get(sim.Spawn(Uneven.Id));
        FuelTests.SetFuel(sim, car.Id, Half);
        Assert.Equal([Half * 3 / 4, Half / 4], Litres(car));
        var driver = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(car.Id, driver));
        sim.RunSeconds(2);

        Drive(sim, car, driver, 20);
        var burnt = Litres(car);
        Assert.True(burnt.Sum() < Half - 0.1f);
        Assert.Equal(burnt[0] / Uneven.BuiltInTanks[0].Capacity, burnt[1] / Uneven.BuiltInTanks[1].Capacity, 0.0001f);

        Tap(sim, car.Id, Second, FuelSwitch.Use, false);
        Drive(sim, car, driver, 20);
        Assert.Equal(burnt[1], car.BuiltIn[1]);
        Assert.True(car.BuiltIn[0] < burnt[0] - 0.1f);
    }

    /// <summary>
    /// Workers pour into the taking tanks only, a pair evenly, and draw only from the giving ones.
    /// </summary>
    [Fact]
    public void WorkersFillTheTakingOnesAndDrawFromTheGivingOnes()
    {
        using var sim = World(Twin);
        var car = sim.Get(sim.Spawn(Twin.Id));
        FuelTests.SetFuel(sim, car.Id, 0);
        Assert.Equal(20, FuelTanks.Pour(car, FuelPool.Tanks, spare: false, 20, sim.Tick));
        Assert.Equal([10f, 10f], Litres(car));

        Tap(sim, car.Id, Second, FuelSwitch.Takes, false);
        FuelTanks.Pour(car, FuelPool.Tanks, spare: false, Half, sim.Tick);
        Assert.Equal([Half, 10f], Litres(car));
        Assert.Equal(Half - 30, FuelTests.Rack(car), 0.01f);

        Assert.Equal(0, FuelTanks.Drawable(car, FuelPool.Tanks, spare: false));
        Tap(sim, car.Id, First, FuelSwitch.Gives, true);
        Assert.Equal(Half, FuelTanks.Drawable(car, FuelPool.Tanks, spare: false));
        Assert.Equal(5, FuelTanks.Draw(car, FuelPool.Tanks, spare: false, 5, sim.Tick));
        Assert.Equal([Half - 5, 10f], Litres(car));
    }

    /// <summary>
    /// Room for a unit in all the tanks together is enough, though none has it alone; less than a unit in all is none.
    /// </summary>
    [Theory]
    [InlineData(false, 1.2f, 1)]
    [InlineData(true, 1.2f, 1)]
    [InlineData(true, 2.9f, 2)]
    [InlineData(true, 0.9f, 0)]
    public void AUnitsRoomMayBeSpreadOverTheTanks(bool shared, float lacking, int units)
    {
        var d = Twin with { FuelShared = shared };
        using var sim = World(d);
        var car = sim.Get(sim.Spawn(d.Id));
        FuelTests.SetFuel(sim, car.Id, Half - lacking / 2, First);
        FuelTests.SetFuel(sim, car.Id, Half - lacking / 2, Second);
        CharacterId[] workers = [Carrying.Worker(sim, car), Carrying.Worker(sim, car, 20)];
        foreach (var w in workers) Carrying.Give(sim, Carrying.Own(sim, w), FuelPool.Tanks, 3);
        Assert.Equal(units > 0, VehicleRefuels.Refuelable(car));

        Carrying.Ask(sim, car, FuelPool.Tanks, workers);
        Carrying.Work(sim, FuelPool.Tanks, () => Assert.All(car.BuiltIn, l => Assert.InRange(l, 0, Half)));

        Assert.Equal(FuelTests.ChassisTank - lacking + units, car.BuiltIn.Sum(), 0.01f);
        Assert.Equal(6 - units, workers.Sum(w => Carrying.Held(Carrying.Own(sim, w), FuelPool.Tanks)));
        Assert.False(VehicleRefuels.Refuelable(car));
    }

    /// <summary>
    /// A chassis whose tanks are shared is filled by any number of workers, its tanks kept as full as each other for their size and never over.
    /// </summary>
    [Fact]
    public void SharedTheyAreFilledEvenlyByAnyNumberOfWorkers()
    {
        const int litres = 30;
        var ship = Uneven with { Id = "test-shared-tanks", FuelShared = true };
        using var sim = World(ship);
        var car = sim.Get(sim.Spawn(ship.Id));
        foreach (var tank in (string[])[First, Second]) FuelTests.SetFuel(sim, car.Id, 0, tank);
        Carrying.Give(sim, car.Inventory!, FuelPool.Tanks, litres);
        CharacterId[] workers = [.. Enumerable.Range(0, 3).Select(i => Carrying.Worker(sim, car, 20 * i - 20))];
        float all = Carrying.Everything(sim, FuelPool.Tanks, workers);

        Assert.Empty(Carrying.Ask(sim, car, FuelPool.Tanks, workers));
        Assert.Equal(3, sim.Vehicles.Refuels.Count);
        Carrying.Work(sim, FuelPool.Tanks, () =>
        {
            Assert.Equal(all, Carrying.Everything(sim, FuelPool.Tanks, workers), 0.01f);
            Assert.Equal(car.BuiltIn[0] / ship.BuiltInTanks[0].Capacity, car.BuiltIn[1] / ship.BuiltInTanks[1].Capacity, 0.001f);
        });

        Assert.Equal(litres, car.BuiltIn.Sum(), 0.01f);
    }

    [Fact]
    public void TheirSwitchesGoThroughASaveAndIntoTheHash()
    {
        using SimWorld sim = World(Twin), same = World(Twin);
        var car = sim.Get(sim.Spawn(Twin.Id));
        same.Spawn(Twin.Id);
        Tap(sim, car.Id, Second, FuelSwitch.Use, false);
        same.Run(1);
        Assert.NotEqual(same.Hash(), sim.Hash());
        Tap(sim, car.Id, First, FuelSwitch.Gives, true);
        sim.RunSeconds(5);

        using var loaded = World(Twin, sim.Save());
        Assert.Equal(car.BuiltInTaps, loaded.Get(car.Id).BuiltInTaps);
        sim.Run(1);
        loaded.Run(1);
        Assert.Equal(sim.Hash(), loaded.Hash());
    }
}
