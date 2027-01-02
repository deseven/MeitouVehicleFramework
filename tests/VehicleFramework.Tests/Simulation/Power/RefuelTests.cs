using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.Carrying;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What workers carry to a vehicle's stores (<see cref="VehicleRefuels"/>), the same rules for fuel, water and carbon: whole items each in its time,
/// from every source and none made or lost, until what is lacking is less than an item; one worker a store and any number at a shared one; only into
/// stores that take and out of those that give, what is spare last. What is water's and carbon's own is in <see cref="RefillTests"/>. The game's job
/// chooser isn't in these worlds: of the job only its pick is covered.
/// </summary>
public class RefuelTests
{
    /// <summary>
    /// A store of each kind that only its own vehicle's worker fills, one shared by them, and one that only gives: the vehicle that has it.
    /// </summary>
    static string Plain(FuelPool pool) => pool switch { FuelPool.Tanks => FuelTests.FuelCar, FuelPool.Cargo => Lorry, _ => Hauler };
    static string Shared(FuelPool pool) => pool == FuelPool.Cargo ? Tanker : Common;
    static string Giving(FuelPool pool) => pool == FuelPool.Tanks ? Bowser : Tender;

    static string SlotOf(FuelPool pool) => pool switch { FuelPool.Water => WaterSlot, FuelPool.Carbon => CarbonSlot, _ => TestVehicles.RackSlot };

    /// <summary>
    /// A giver's store of what fills <paramref name="pool"/>: a bowser's fuel is its cargo.
    /// </summary>
    static FuelPool From(FuelPool pool) => pool == FuelPool.Tanks ? FuelPool.Cargo : pool;

    [Theory]
    [InlineData(FuelPool.Tanks, false)]
    [InlineData(FuelPool.Cargo, true)]
    [InlineData(FuelPool.Water, false)]
    [InlineData(FuelPool.Water, true)]
    [InlineData(FuelPool.Carbon, false)]
    public void AStoreTakesWholeItemsEachInItsTimeAndASharedOneInHalfOfIt(FuelPool pool, bool shared)
    {
        using var sim = Depot();
        var (unit, seconds) = Of(pool);
        var v = Short(sim, shared ? Shared(pool) : Plain(pool), pool, 4 * unit);
        int each = (int)MathF.Round(seconds / sim.World.TickSeconds / (shared ? 2 : 1));
        Give(sim, v.Inventory!, pool, 3);
        var worker = Worker(sim, v);
        float before = FuelTanks.Total(v, pool);

        Assert.Empty(Ask(sim, v, pool, worker));
        for (int item = 1; item <= 3; item++)
        {
            sim.Run(each - 3);
            Assert.Equal(before + (item - 1) * unit, FuelTanks.Total(v, pool), 0.01f);
            sim.Run(3);
            Assert.Equal(before + item * unit, FuelTanks.Total(v, pool), 0.01f);
        }

        sim.Run(1);
        Assert.Equal(0, Works(sim, pool).Count);
    }

    /// <summary>
    /// A mod's fuel items take their litres' time, big ones and ones of less than a tick, at any tick.
    /// </summary>
    [Theory]
    [InlineData(1f / 30, Drum, 2, DrumLitres)]
    [InlineData(1f / 10, Drop, 500, DropLitres)]
    public void ItemsOfAnySizeArePouredInTheirLitresTime(float tick, string record, int items, float litres)
    {
        using var sim = Depot(tick);
        var car = Short(sim, FuelTests.FuelCar, FuelPool.Tanks, 200);
        float before = car.Fuel;
        Give(sim, car.Inventory!, FuelPool.Tanks, items, record);

        long started = sim.Tick;
        Ask(sim, car, FuelPool.Tanks, Worker(sim, car));
        for (int k = 0; k < 120 / tick && sim.Vehicles.Refuels.Count > 0; k++)
        {
            sim.Run(1);
            Assert.Equal(items * litres, car.Fuel - before + Held(car.Inventory!, FuelPool.Tanks), 0.01f);
        }

        Assert.Equal(before + items * litres, car.Fuel, 0.01f);
        Assert.Equal(items * litres * VehicleRefuels.SecondsPerLitre, (sim.Tick - started) * tick, 3 * tick);
    }

    public enum Source
    {
        Carried, Stored, AnothersStorage, AnothersStore, ItsOwnStore,
    }

    /// <summary>
    /// From each source trip after trip until no whole item has room or there is no more, and never more than there was.
    /// </summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public void FromEverySourceItIsFilledAndNothingIsMadeOrLost(FuelPool pool, Source from)
    {
        using var sim = Depot();
        var (unit, _) = Of(pool);
        string own = pool == FuelPool.Tanks ? Bowser : Twin;
        var v = Short(sim, from == Source.ItsOwnStore ? own : Plain(pool), pool, pool == FuelPool.Water ? 3.5f * unit : 9.5f * unit);
        var worker = Worker(sim, v);
        float room = FuelTanks.Room(v, pool, spare: false), had = room + unit;
        switch (from)
        {
            case Source.Carried:
                Give(sim, Own(sim, worker), pool, 2);
                had = 2 * unit;
                break;
            case Source.Stored:
                Give(sim, v.Inventory!, pool, (int)(had / unit));
                break;
            case Source.AnothersStorage:
                Give(sim, Short(sim, Plain(pool), pool, 0, x: 300).Inventory!, pool, (int)(had / unit));
                break;
            case Source.AnothersStore:
                Fill(sim, sim.Get(sim.Spawn(Giving(pool), 300)), From(pool), had);
                break;
            case Source.ItsOwnStore when pool == FuelPool.Tanks:
                Fill(sim, v, FuelPool.Cargo, had);
                break;
            case Source.ItsOwnStore:
                sim.Send(tick => new SetVehicleFuel(v.Id, had) { Slot = SlotOf(pool) + "-2", Pool = pool, Tick = tick });
                sim.Run(1);
                break;
        }
        float all = Everything(sim, pool, worker), filled = MathF.Floor(MathF.Min(room, had) / unit) * unit;

        Ask(sim, v, pool, worker);
        Work(sim, pool, () => Assert.Equal(all, Everything(sim, pool, worker), 0.01f));

        Assert.Equal(room - filled, FuelTanks.Room(v, pool, spare: false), 0.01f);
        Assert.Equal(0, Held(Own(sim, worker), pool));
    }

    public static TheoryData<FuelPool, Source> Sources()
    {
        var data = new TheoryData<FuelPool, Source>();
        foreach (var pool in (FuelPool[])[FuelPool.Tanks, FuelPool.Water, FuelPool.Carbon])
            foreach (var from in Enum.GetValues<Source>()) data.Add(pool, from);
        return data;
    }

    /// <summary>
    /// For the order, the menu and the job alike, with more at hand or not.
    /// </summary>
    [Theory]
    [InlineData(FuelPool.Tanks)]
    [InlineData(FuelPool.Water)]
    [InlineData(FuelPool.Carbon)]
    public void AStoreShortOfLessThanAnItemIsFull(FuelPool pool)
    {
        using var sim = Depot();
        float unit = Of(pool).Unit;
        var v = Short(sim, Plain(pool), pool, 0.95f * unit);
        float full = FuelTanks.Total(v, pool) + 0.95f * unit;
        var worker = Worker(sim, v);
        Give(sim, Own(sim, worker), pool, 1);
        bool Offered() => pool == FuelPool.Tanks ? VehicleRefuels.Refuelable(v) : sim.Vehicles.View(sim.World, v.Id)!.Refillable;

        Assert.False(Offered());
        Assert.Null(Pick(sim, worker, pool));
        Assert.Empty(Ask(sim, v, pool, worker));
        Assert.Equal(0, Works(sim, pool).Count);

        Fill(sim, v, pool, full - unit);
        Assert.True(Offered());
        Ask(sim, v, pool, worker);
        Work(sim, pool);
        Assert.Equal(full, FuelTanks.Total(v, pool), 0.01f);
    }

    [Fact]
    public void AnItemBiggerThanTheRoomIsNoFuelForTheTanks()
    {
        using var sim = Depot();
        var car = Short(sim, FuelTests.FuelCar, FuelPool.Tanks, 0.75f * DrumLitres);
        var store = sim.Get(sim.Spawn(FuelTests.FuelCar, 300));
        var worker = Worker(sim, car);
        foreach (var inventory in (Inventory[])[Own(sim, worker), car.Inventory!, store.Inventory!]) Give(sim, inventory, FuelPool.Tanks, 1, Drum);

        Assert.Null(Pick(sim, worker, FuelPool.Tanks));
        Assert.Equal([VehicleRefuels.NoFuelText(car.Definition)], Ask(sim, car, FuelPool.Tanks, worker));

        // Ones that fit are used past it.
        Give(sim, store.Inventory!, FuelPool.Tanks, 20);
        Ask(sim, car, FuelPool.Tanks, worker);
        Work(sim, FuelPool.Tanks);
        Assert.Equal(FuelTests.Full, car.Fuel, 0.01f);
        Assert.Equal((DrumLitres, DrumLitres + 5), (Held(Own(sim, worker), FuelPool.Tanks), Held(store.Inventory!, FuelPool.Tanks)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnotherOrderOrABlowStopsItAndBothSidesKeepWhatTheyHave(bool down)
    {
        using var sim = Depot();
        var car = Short(sim, FuelTests.FuelCar, FuelPool.Tanks, 50);
        var worker = Worker(sim, car);
        Give(sim, Own(sim, worker), FuelPool.Tanks, 5);

        Ask(sim, car, FuelPool.Tanks, worker);
        sim.RunSeconds(2.5f);
        if (down)
            sim.InTick(world =>
            {
                Assert.True(world.Characters.TryResolveNext(worker, out int slot));
                (world.Characters.Cold(slot)!.Medical = new Meitou.Simulation.Bodies.MedicalState([])).KnockOut(600);
            });
        else Order(sim, car.Position + new Vector3(-200, 0, 0), worker);
        sim.RunSeconds(5);

        Assert.Equal((FuelTests.Full - 48, 3f), (car.Fuel, Held(Own(sim, worker), FuelPool.Tanks)));
        Assert.Equal(0, sim.Vehicles.Refuels.Count);
    }

    /// <summary>
    /// A chassis with named tanks has room for a worker at each; of those ordered together the others are refused, and have it once one stops.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AStoreTakesOneWorker(int tanks)
    {
        const float half = FuelTests.ChassisTank / 2;
        var twin = FuelTests.FuelCarDefinition with { Id = "test-twin", BuiltInTanks = [new BuiltInTank("Port tank", half, default), new BuiltInTank("Starboard tank", half, default)] };
        using var sim = Depot(more: twin);
        var car = Short(sim, tanks == 1 ? FuelTests.FuelCar : twin.Id, FuelPool.Tanks, 50);
        CharacterId[] who = [.. Enumerable.Range(0, tanks + 1).Select(i => Worker(sim, car, 20 * i))];
        foreach (var id in who) Give(sim, Own(sim, id), FuelPool.Tanks, 6);

        Ask(sim, car, FuelPool.Tanks, who);
        Assert.Equal(tanks, sim.Vehicles.Refuels.Count);
        sim.RunSeconds(2.5f);
        Assert.Equal([.. Enumerable.Repeat(4f, tanks), 6f], who.Select(id => Held(Own(sim, id), FuelPool.Tanks)));
        Assert.Equal([VehicleRefuels.TakenText(car.Definition)], Ask(sim, car, FuelPool.Tanks, who[^1]));

        Order(sim, car.Position + new Vector3(-200, 0, 0), who[0]);
        sim.Run(1);
        Ask(sim, car, FuelPool.Tanks, who[^1]);
        sim.RunSeconds(2);
        Assert.True(Held(Own(sim, who[^1]), FuelPool.Tanks) < 6);
    }

    /// <summary>
    /// A giving store too has one worker at a time, whichever vehicle they draw for; its water and its carbon are two stores.
    /// </summary>
    [Fact]
    public void AGivingStoreIsDrawnFromByOneAtATime()
    {
        using var sim = Depot();
        var tender = sim.Get(sim.Spawn(Tender, 300));
        Vehicle[] dry = [.. Enumerable.Range(0, 3).Select(i => sim.Get(sim.Spawn(Hauler, 0, 300 * i)))];
        foreach (var v in dry) foreach (var pool in (FuelPool[])[FuelPool.Water, FuelPool.Carbon]) Fill(sim, v, pool, 0);
        foreach (var v in dry) Ask(sim, v, FuelPool.Water, Worker(sim, v));

        Assert.Equal(2, sim.Vehicles.Refills.Count);
        sim.RunSeconds(30);
        Assert.True(FuelTanks.Total(tender, FuelPool.Water) < Given && FuelTanks.Total(tender, FuelPool.Carbon) < Given);
        Assert.Equal((0f, 0f), (FuelTanks.Total(dry[2], FuelPool.Water), FuelTanks.Total(dry[2], FuelPool.Carbon)));
    }

    [Theory]
    [InlineData(FuelPool.Cargo)]
    [InlineData(FuelPool.Water)]
    [InlineData(FuelPool.Carbon)]
    public void ASharedStoreTakesAllWhoComeAndNeverMoreThanItHolds(FuelPool pool)
    {
        using var sim = Depot();
        float unit = Of(pool).Unit;
        var v = Short(sim, Shared(pool), pool, 3.5f * unit);
        float full = FuelTanks.Total(v, pool) + 3.5f * unit;
        CharacterId[] who = [Worker(sim, v), Worker(sim, v, 20), Worker(sim, v, -20)];
        foreach (var id in who) Give(sim, Own(sim, id), pool, 2);
        float all = Everything(sim, pool, who);

        Ask(sim, v, pool, who);
        Assert.Equal(3, Works(sim, pool).Count);
        Work(sim, pool, () =>
        {
            Assert.True(FuelTanks.Total(v, pool) <= full);
            Assert.Equal(all, Everything(sim, pool, who), 0.01f);
        });

        Assert.Equal(full - 0.5f * unit, FuelTanks.Total(v, pool), 0.01f);
    }

    [Fact]
    public void ASharedStoreIsDrawnFromByAllWhoComeUntilItIsEmpty()
    {
        using var sim = Depot();
        Vehicle[] dry = [Short(sim, FuelTests.FuelCar, FuelPool.Tanks, FuelTests.Full), Short(sim, FuelTests.FuelCar, FuelPool.Tanks, FuelTests.Full, z: 400)];
        var tanker = Short(sim, Tanker, FuelPool.Cargo, Cargo - 30.5f, x: 300, z: 200);
        CharacterId[] who = [Worker(sim, tanker), Worker(sim, tanker, 90)];
        float all = Everything(sim, FuelPool.Cargo, who);

        for (int i = 0; i < 2; i++) Ask(sim, dry[i], FuelPool.Tanks, who[i]);
        Assert.Equal(2, sim.Vehicles.Refuels.Count);
        Work(sim, FuelPool.Tanks, () => Assert.Equal(all, Everything(sim, FuelPool.Cargo, who), 0.01f));

        Assert.Equal((0.5f, 30f), (tanker.FuelCargo, dry.Sum(v => v.Fuel)), new Near());
        Assert.All(dry, v => Assert.True(v.Fuel > 5));
    }

    sealed class Near : IEqualityComparer<(float, float)>
    {
        public bool Equals((float, float) a, (float, float) b) => MathF.Abs(a.Item1 - b.Item1) < 0.01f && MathF.Abs(a.Item2 - b.Item2) < 0.01f;
        public int GetHashCode((float, float) a) => 0;
    }

    [Theory]
    [InlineData(FuelPool.Cargo)]
    [InlineData(FuelPool.Water)]
    [InlineData(FuelPool.Carbon)]
    public void AStoresSwitchesSayWhatIsBroughtAndTaken(FuelPool pool)
    {
        using var sim = Depot();
        float unit = Of(pool).Unit;
        var v = Short(sim, Plain(pool), pool, 3 * unit);
        string slot = SlotOf(pool);
        var worker = Worker(sim, v);
        Give(sim, v.Inventory!, pool, 1);
        var (noTake, spare, none) = pool == FuelPool.Cargo
            ? (VehicleRefuels.NoTakeText(v.Definition), VehicleRefuels.SpareText(v.Definition), VehicleRefuels.NoFuelText(v.Definition))
            : (Text("{1}'s stores that lack water or carbon do not take any.", v), Text("{1}'s stores that lack water or carbon take only what is spare, and other vehicles still need it.", v), null);

        // Takes none: nothing is brought.
        Tap(sim, v, slot, FuelSwitch.Takes, false);
        Assert.Equal([noTake], Ask(sim, v, pool, worker));
        Assert.Null(Pick(sim, worker, pool));

        // Takes and gives: only what is spare, so not while another lacks it.
        Tap(sim, v, slot, FuelSwitch.Takes, true);
        Tap(sim, v, slot, FuelSwitch.Gives, true);
        var other = Short(sim, Plain(pool), pool, 3 * unit, x: 300);
        Assert.Equal([spare], Ask(sim, v, pool, worker));
        Assert.Equal((other, false), (Pick(sim, worker, pool)?.Target, Pick(sim, worker, pool)?.Spare));
        Fill(sim, other, pool, FuelTanks.Capacity(other.Definition, pool));
        Ask(sim, v, pool, worker);
        Work(sim, pool);
        Assert.Equal(2 * unit, FuelTanks.Room(v, pool, spare: true), 0.01f);

        // Never out of another that takes as well, and out of one that only gives.
        Tap(sim, other, slot, FuelSwitch.Gives, true);
        string told = Assert.Single(Ask(sim, v, pool, worker));
        if (none is not null) Assert.Equal(none, told);
        Tap(sim, other, slot, FuelSwitch.Takes, false);
        Assert.Empty(Ask(sim, v, pool, worker));
        Work(sim, pool);
        Assert.Equal(0, FuelTanks.Room(v, pool, spare: true), 0.01f);
    }

    /// <summary>
    /// Whatever vehicles stand about with whatever switches, the job ends, no litre made or lost: fuel only leaves tanks that give and only comes into
    /// ones that take, so it never goes round.
    /// </summary>
    [Fact]
    public void TheJobComesToRestHoweverTheSwitchesAreSet()
    {
        string[] kinds = [Tanker, Bowser, Lorry, FuelTests.FuelCar];
        for (int seed = 0; seed < 12; seed++)
        {
            var random = new Random(seed);
            using var sim = Depot();
            // All near full or all near empty, for few trips.
            bool full = random.Next(2) == 0;
            float Near(float capacity) => MathF.Abs((full ? capacity : 0) - 12 * (float)random.NextDouble());
            var fleet = Enumerable.Range(0, 4).Select(i => sim.Get(sim.Spawn(kinds[random.Next(kinds.Length)], 400 * i, 0))).ToList();
            foreach (var v in fleet)
            {
                Fill(sim, v, FuelPool.Tanks, Near(v.Definition.FuelCapacity));
                if (v.Definition.FuelCargoCapacity > 0) Fill(sim, v, FuelPool.Cargo, Near(v.Definition.FuelCargoCapacity));
                foreach (var which in (FuelSwitch[])[FuelSwitch.Gives, FuelSwitch.Takes])
                    if (random.Next(3) == 0) Tap(sim, v, TestVehicles.RackSlot, which, random.Next(2) == 0);
            }
            var worker = Worker(sim, fleet[0]);
            Give(sim, Own(sim, worker), FuelPool.Tanks, random.Next(0, 4));
            float total = Everything(sim, FuelPool.Tanks, worker);

            int steps = 0;
            while (Pick(sim, worker, FuelPool.Tanks) is { } work)
            {
                Assert.True(++steps < 40, $"seed {seed}: no rest");
                var before = fleet.Select(Tanks).ToList();

                Ask(sim, work.Target, FuelPool.Tanks, worker);
                Work(sim, FuelPool.Tanks);

                Assert.Equal(total, Everything(sim, FuelPool.Tanks, worker), 0.05f);
                foreach (var (was, now) in before.Zip(fleet).SelectMany(p => p.First.Zip(Tanks(p.Second))))
                {
                    if (now.Litres < was.Litres - 0.01f) Assert.True(now.Tap.Gives, $"seed {seed}: drew from a tank that gives none");
                    if (now.Litres > was.Litres + 0.01f) Assert.True(now.Tap.Takes, $"seed {seed}: filled a tank that takes none");
                }
            }
        }

        static (float Litres, FuelTap Tap)[] Tanks(Vehicle v) => [.. FuelTanks.Of(v).Select(t => (FuelTanks.Litres(v, t), t.Tap))];
    }

    [Fact]
    public void AWorkerWithNoRoomToCarryFuelIsNotSentForAny()
    {
        using var sim = Depot();
        var car = Short(sim, FuelTests.FuelCar, FuelPool.Tanks, 50);
        var store = sim.Get(sim.Spawn(FuelTests.FuelCar, 300));
        Give(sim, store.Inventory!, FuelPool.Tanks, 5);
        var worker = Worker(sim, car);
        Assert.NotNull(Pick(sim, worker, FuelPool.Tanks));
        sim.InTick(_ => FillUp(Own(sim, worker)));

        Assert.Null(Pick(sim, worker, FuelPool.Tanks));
        Assert.Equal([sim.Vehicles.Refuels.NoRoomText], Ask(sim, car, FuelPool.Tanks, worker));

        // What lies in the vehicle's own storage needs no carrying.
        Give(sim, car.Inventory!, FuelPool.Tanks, 2);
        Ask(sim, car, FuelPool.Tanks, worker);
        Work(sim, FuelPool.Tanks);
        Assert.Equal(FuelTests.Full - 48, car.Fuel, 0.01f);
    }

    /// <summary>
    /// A move order ends some way short of its point (the engine's own arrival test), and the worker it leaves standing 1.6 to 2.5 m from the body
    /// works there, as one that stood nearer does; one from far off walks up first. A repairer walks as a refueller does.
    /// </summary>
    [Theory]
    [InlineData(10f, false)]
    [InlineData(17f, false)]
    [InlineData(24f, false)]
    [InlineData(200f, false)]
    [InlineData(17f, true)]
    [InlineData(200f, true)]
    public void AWorkerTheEngineTakesForArrivedIsInReach(float gap, bool repairs)
    {
        using var sim = Depot();
        var car = Short(sim, FuelTests.FuelCar, FuelPool.Tanks, 50);
        sim.Hit(car.Id, car.Definition.Health / 2);
        var (fuel, damage) = (car.Fuel, car.Damage);
        var worker = sim.AddCharacter(car.Position.X - car.Definition.Size.X / 2 - gap, car.Position.Z, player: true);
        Give(sim, Own(sim, worker), FuelPool.Tanks, 1);
        bool Done() => repairs ? car.Damage < damage : car.Fuel > fuel;

        sim.Send(tick => repairs ? new RepairVehicleOrder([worker], car.Id) { Tick = tick } : new RefuelVehicleOrder([worker], car.Id) { Tick = tick });
        for (int i = 0; i < 300 && !Done(); i++) sim.RunSeconds(0.1f);

        Assert.True(Done());
        float from = MathF.Abs(sim.World.Characters.Next[Slot(sim, worker)].Position.X - car.Position.X) - car.Definition.Size.X / 2;
        Assert.InRange(from, 0, MathF.Max(gap, 25));
    }

    /// <summary>
    /// As an older version saved them: ten charges a unit, a part-used one with less and the framework's mark; and one with its share of a single charge.
    /// </summary>
    static ItemInstance[] OldUnits()
    {
        ItemInstance full = FuelItems.Make(null), part = FuelItems.Make(null), share = FuelItems.Make(null);
        (full.Charges, part.Charges, share.Charges) = (10, 3.7f, 0.4f);
        part.SetTag(VehicleFrameworkMod.Id, "0.37");
        return [full, part, share];
    }

    [Fact]
    public void AnOlderSavesUnitsAreOrdinaryOnesAlsoInASquadThatComesLater()
    {
        static void AssertNew(IEnumerable<ItemInstance> units)
        {
            var made = FuelItems.Make(null);
            Assert.Equal(3, units.Count());
            Assert.All(units, u => Assert.Equal((1, made.Charges, made.MaxCharges, ""), (u.Quantity, u.Charges, u.MaxCharges, u.Tags)));
        }

        using var sim = Depot();
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar));
        var worker = Worker(sim, car);
        sim.InTick(_ =>
        {
            foreach (var unit in OldUnits()) Assert.True(Own(sim, worker).Add(unit));
            foreach (var unit in OldUnits()) Assert.True(car.Inventory!.Add(unit));
        });
        sim.InTick(sim.Vehicles.Settle);
        AssertNew(Own(sim, worker).Items);
        AssertNew(car.Inventory!.Items);

        var bag = new Inventory();
        foreach (var unit in OldUnits()) Assert.True(bag.Add(unit));
        var late = sim.AddCharacter(500, 0, carrying: bag);
        sim.Run(2);
        AssertNew(Own(sim, late).Items);
    }
}
