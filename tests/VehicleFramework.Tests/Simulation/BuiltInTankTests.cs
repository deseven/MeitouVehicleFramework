using System.Numerics;
using System.Text.Json.Nodes;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A chassis' own fuel in named built-in tanks (<see cref="VehicleDefinition.BuiltInTanks"/>), each a tank of its own: they add up to its own
/// capacity, come full with their switches on Use and Takes, the engine draws from the used ones together by what each holds (a pair stays
/// in trim, one switched off is left alone), workers fill the taking ones and draw from the giving ones, a worker each at once or any number
/// where the chassis' tanks are shared; their litres
/// and switches go through a save and into the hash, an older save's single figure is spread over them by size with the default switches, and
/// a vehicle without them saves as before.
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

    [Fact]
    public void ANewVehicleHasThemFullWithTheirSwitchesAndNoTankOfItsOwn()
    {
        using var sim = World(Twin);
        var car = sim.Get(sim.Spawn(Twin.Id));
        Assert.Equal([Half, Half], Litres(car));
        Assert.Equal(0, car.OwnFuel);
        Assert.All(car.BuiltInTaps, tap => Assert.Equal(new FuelTap(Use: true, Gives: false, Takes: true), tap));
        Assert.Equal(FuelTests.Full, car.Fuel, 0.01f);
        var own = FuelTanks.Of(car).Where(t => t.Own).ToList();
        Assert.Equal([FuelTank.BuiltInSlot(0), FuelTank.BuiltInSlot(1)], own.Select(t => t.Slot));
        Assert.All(own, t => Assert.True(t.BuiltIn));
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

    [Fact]
    public void ThePoolTakesAWorkerPerTank()
    {
        Assert.Equal(1, FuelTanks.Places(FuelTests.FuelCarDefinition, FuelPool.Tanks));
        Assert.Equal(2, FuelTanks.Places(Twin, FuelPool.Tanks));
        Assert.Equal(1, FuelTanks.Places(Twin, FuelPool.Cargo));

        using var sim = World(Twin);
        var car = sim.Get(sim.Spawn(Twin.Id));
        sim.Send(tick => new SetVehicleFuel(car.Id, 10) { Tick = tick });
        sim.RunSeconds(1);
        var workers = Enumerable.Range(0, 3).Select(i => sim.AddCharacter(car.Position.X - car.Definition.Size.X, car.Position.Z + 20 * i, player: true)).ToList();
        foreach (var w in workers) RefuelTests.Give(sim, RefuelTests.Carried(sim, w), 5);

        // Of three ordered together two take it, one a tank; the third is refused.
        sim.Send(tick => new RefuelVehicleOrder([.. workers], car.Id) { Tick = tick });
        sim.Run(1);
        Assert.Equal(2, sim.Vehicles.Refuels.Count);
        sim.RunSeconds(2.5f * VehicleRefuels.SecondsPerLitre);
        Assert.Equal([3f, 3f, 5f], workers.Select(w => RefuelTests.Litres(RefuelTests.Carried(sim, w))));
        Assert.Equal(14, FuelTests.InTanks(car), 0.01f);
    }

    /// <summary>
    /// A chassis whose four built-in tanks are shared takes any number of workers, each at a shared tank's pace: three fill it in a third of one's
    /// time, the tanks kept as full as each other for their size and never over, no litre made or lost.
    /// </summary>
    [Fact]
    public void SharedTheyTakeAnyNumberOfWorkersAtOnce()
    {
        const int litres = 60;
        var ship = Uneven with
        {
            Id = "test-shared-tanks", FuelShared = true,
            BuiltInTanks = [.. new float[] { 40, 20, 10, 10 }.Select((l, i) => new BuiltInTank($"Tank {i}", l, default))],
        };
        Assert.Equal(int.MaxValue, FuelTanks.Places(ship, FuelPool.Tanks));

        float Filled(int count)
        {
            using var sim = World(ship);
            var car = sim.Get(sim.Spawn(ship.Id));
            FuelTests.SetFuel(sim, car.Id, FuelTests.RackTank, TestVehicles.RackSlot);
            FuelTests.SetFuel(sim, car.Id, 0);
            FuelTests.SetFuel(sim, car.Id, FuelTests.RackTank, TestVehicles.RackSlot);
            RefuelTests.Give(sim, car.Inventory!, litres);
            var workers = Enumerable.Range(0, count).Select(i => sim.AddCharacter(-car.Definition.Size.X, 20 * i - 20, player: true)).ToArray();
            float before = FuelTests.InTanks(car) + litres;

            // The second and third are not refused, together with the first or after it, and the job would take them too.
            sim.Send(tick => new RefuelVehicleOrder([workers[0]], car.Id) { Tick = tick });
            sim.Run(1);
            long started = sim.Tick;
            foreach (var w in workers.Skip(1))
            {
                Assert.True(sim.World.Characters.TryResolveNext(w, out int slot));
                Assert.Equal(car, sim.Vehicles.Refuels.Pick(sim.World, slot, sim.World.Characters.Cold(slot)!)?.Target);
            }
            if (count > 1) sim.Send(tick => new RefuelVehicleOrder([.. workers.Skip(1)], car.Id) { Tick = tick });
            sim.Run(1);
            Assert.Equal(count, sim.Vehicles.Refuels.Count);
            Assert.Empty(sim.World.TakeMessages());

            while (sim.Vehicles.Refuels.Count > 0)
            {
                sim.Run(1);
                Assert.Equal(before, FuelTests.InTanks(car) + RefuelTests.Litres(car.Inventory!) + workers.Sum(w => RefuelTests.Litres(RefuelTests.Carried(sim, w))), 0.01f);
                for (int i = 0; i < car.BuiltIn.Length; i++) Assert.Equal(car.BuiltIn.Sum() / FuelTests.ChassisTank, car.BuiltIn[i] / ship.BuiltInTanks[i].Capacity, 0.001f);
            }

            Assert.Equal(litres, car.BuiltIn.Sum(), 0.01f);
            return (sim.Tick - started) * sim.World.TickSeconds;
        }

        float one = Filled(1), three = Filled(3);
        Assert.Equal(litres * VehicleRefuels.SharedSecondsPerLitre, one, 0.2f);
        Assert.Equal(one / 3, three, 0.2f);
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
        var workers = Enumerable.Range(0, 2).Select(i => sim.AddCharacter(-car.Definition.Size.X, 20 * i, player: true)).ToArray();
        foreach (var w in workers) RefuelTests.Give(sim, RefuelTests.Carried(sim, w), 3);
        Assert.Equal(units > 0, VehicleRefuels.Refuelable(car));

        sim.Send(tick => new RefuelVehicleOrder(workers, car.Id) { Tick = tick });
        sim.Run(1);
        RefuelTests.Work(sim, check: () => Assert.All(car.BuiltIn, l => Assert.InRange(l, 0, Half)));

        Assert.Equal(FuelTests.ChassisTank - lacking + units, car.BuiltIn.Sum(), 0.01f);
        Assert.Equal(6 - units, workers.Sum(w => RefuelTests.Litres(RefuelTests.Carried(sim, w))));
        Assert.False(VehicleRefuels.Refuelable(car));
    }

    [Fact]
    public void TheirLitresAndSwitchesGoThroughASaveAndIntoTheHash()
    {
        using var sim = World(Twin);
        var car = sim.Get(sim.Spawn(Twin.Id));
        FuelTests.SetFuel(sim, car.Id, 25, First);
        FuelTests.SetFuel(sim, car.Id, 5, Second);
        Tap(sim, car.Id, Second, FuelSwitch.Use, false);
        Tap(sim, car.Id, First, FuelSwitch.Gives, true);
        // Parked and settled, so that the world loaded keeps in step.
        sim.RunSeconds(5);

        using var loaded = World(Twin, sim.Save());
        var again = loaded.Get(car.Id);
        Assert.Equal([25f, 5f], Litres(again));
        Assert.Equal(car.BuiltInTaps, again.BuiltInTaps);
        sim.Run(1);
        loaded.Run(1);
        Assert.Equal(sim.Hash(), loaded.Hash());

        // Full and on the defaults, they are still written, with their switches.
        using var full = World(Twin);
        full.Spawn(Twin.Id);
        full.RunSeconds(1);
        var entry = JsonNode.Parse(full.Save())!["Vehicles"]!.AsArray().First(v => v!["Definition"]!.GetValue<string>() == Twin.Id)!;
        Assert.Equal([Half, Half], entry["BuiltIn"]!.AsArray().Select(x => x!.GetValue<float>()));
        Assert.Contains(First, entry["Uses"]!.AsArray().Select(x => x!.GetValue<string>()));

        using var other = World(Twin);
        var twin = other.Get(other.Spawn(Twin.Id));
        other.RunSeconds(1);
        Assert.Equal(full.Hash(), other.Hash());
        Tap(other, twin.Id, First, FuelSwitch.Gives, true);
        full.Run(1);
        Assert.NotEqual(full.Hash(), other.Hash());
        Tap(other, twin.Id, First, FuelSwitch.Gives, false);
        FuelTests.SetFuel(other, twin.Id, Half - 1, First);
        full.Run(2);
        Assert.NotEqual(full.Hash(), other.Hash());
    }

    /// <summary>
    /// A save from before built-in tanks has the chassis' own litres as one figure and switches for its slots only: the figure is spread over
    /// the tanks by their size and they keep their default switches.
    /// </summary>
    [Fact]
    public void AnOlderSavesSingleFigureIsSpreadOverThemBySize()
    {
        using var sim = World(Uneven);
        var id = sim.Spawn(Uneven.Id);
        sim.RunSeconds(1);
        var save = JsonNode.Parse(sim.Save())!;
        var entry = save["Vehicles"]!.AsArray().First(v => v!["Definition"]!.GetValue<string>() == Uneven.Id)!.AsObject();
        entry.Remove("BuiltIn");
        entry["OwnFuel"] = 40;
        entry["Uses"] = new JsonArray(TestVehicles.RackSlot);
        entry["Gives"] = new JsonArray();
        entry["Takes"] = new JsonArray(TestVehicles.RackSlot);

        using var loaded = World(Uneven, System.Text.Encoding.UTF8.GetBytes(save.ToJsonString()));
        var car = loaded.Get(id);
        Assert.Equal([30f, 10f], Litres(car));
        Assert.All(car.BuiltInTaps, tap => Assert.Equal(FuelTanks.BuiltInDefault, tap));
    }

    /// <summary>
    /// A vehicle with no built-in tanks writes nothing of them: its save is as before.
    /// </summary>
    [Fact]
    public void AVehicleWithoutThemSavesAsBefore()
    {
        using var sim = FuelTests.World();
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar));
        FuelTests.SetFuel(sim, car.Id, 30);
        sim.RunSeconds(1);
        Assert.Empty(car.BuiltIn);
        Assert.Empty(car.BuiltInTaps);
        var entry = JsonNode.Parse(sim.Save())!["Vehicles"]!.AsArray().First(v => v!["Definition"]!.GetValue<string>() == FuelTests.FuelCar)!.AsObject();
        Assert.False(entry.ContainsKey("BuiltIn"));
        Assert.Equal(30, entry["OwnFuel"]!.GetValue<float>());
        Assert.Equal([TestVehicles.RackSlot], entry["Uses"]!.AsArray().Select(x => x!.GetValue<string>()));
    }
}
