using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A refuel order (<see cref="VehicleRefuels"/>): fuel items poured whole, each in its litres' time at the pace of the tank worked at, whatever
/// the tick; none poured into tanks that lack less than it holds, which are full then for orders and the job alike; no litre ever made or lost;
/// what the worker carries and the vehicle's storage before another vehicle standing near, from which it fetches only what is missing, trip
/// after trip; one worker a vehicle; an older save's fuel items made ordinary ones. The Refuelling job is run by the game's job chooser, which
/// needs a mod context: only its pick is covered here.
/// </summary>
public class RefuelTests
{
    /// <summary>
    /// Fuel items of a mod's: twenty litres in one, and a small part of a litre, many to a cell.
    /// </summary>
    const string Drum = "test-drum", Drop = "test-drop";
    const float DrumLitres = 20, DropLitres = 0.02f;
    static readonly Dictionary<string, float> s_fuels = new()
    {
        [VehicleFrameworkMod.GameFuel] = VehicleFrameworkMod.GameFuelLitres, [Drum] = DrumLitres, [Drop] = DropLitres,
    };

    static ItemInstance Item(string record) => record switch
    {
        Drum => new ItemInstance { Record = Drum, Name = "Drum", Type = FcsRecordType.Item, Width = 4, Height = 6, StackLimit = 1, MaxCharges = 1 },
        Drop => new ItemInstance { Record = Drop, Name = "Drop", Type = FcsRecordType.Item, Width = 1, Height = 1, StackLimit = 1000, MaxCharges = 1 },
        _ => FuelItems.Make(null),
    };

    static SimWorld Fuels(float tick = 1f / 30) =>
        new(definitions: TestVehicles.All.Values.Append(FuelTests.FuelCarDefinition).ToDictionary(d => d.Id), fuels: s_fuels, tick: tick);

    internal static (SimWorld Sim, Vehicle Car, CharacterId Worker) Beside(float fuel, SimWorld? world = null)
    {
        var sim = world ?? FuelTests.World();
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar));
        sim.Send(tick => new SetVehicleFuel(car.Id, fuel) { Tick = tick });
        sim.RunSeconds(1);
        var worker = sim.AddCharacter(car.Position.X - car.Definition.Size.X, car.Position.Z, player: true);
        return (sim, car, worker);
    }

    internal static Inventory Carried(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Cold(slot)!.Inventory!;
    }

    /// <summary>
    /// The litres in the fuel items of <paramref name="inventory"/>.
    /// </summary>
    internal static float Litres(Inventory inventory) => inventory.Items.Sum(i => i.Quantity * s_fuels.GetValueOrDefault(i.Record));

    /// <summary>
    /// Puts <paramref name="units"/> units of the game's Fuel (or <paramref name="record"/>'s) into <paramref name="into"/>.
    /// </summary>
    internal static void Give(SimWorld sim, Inventory into, int units, string record = VehicleFrameworkMod.GameFuel) => sim.InTick(_ =>
    {
        for (int i = 0; i < units; i++) Assert.True(into.Add(Item(record)));
    });

    static void Order(SimWorld sim, CharacterId worker, Vehicle car)
    {
        sim.Send(tick => new RefuelVehicleOrder([worker], car.Id) { Tick = tick });
        sim.Run(1);
    }

    static VehicleRefuels.Work? Pick(SimWorld sim, CharacterId worker)
    {
        Assert.True(sim.World.Characters.TryResolveNext(worker, out int slot));
        return sim.Vehicles.Refuels.Pick(sim.World, slot, sim.World.Characters.Cold(slot)!);
    }

    /// <summary>
    /// Runs until nobody refuels any more, for <paramref name="most"/> game seconds at most, <paramref name="check"/>ing every quarter; the
    /// seconds it took.
    /// </summary>
    internal static float Work(SimWorld sim, float most = 600, Action? check = null)
    {
        float seconds = 0;
        for (; seconds < most && sim.Vehicles.Refuels.Count > 0; seconds += 0.25f)
        {
            sim.RunSeconds(0.25f);
            check?.Invoke();
        }

        Assert.Equal(0, sim.Vehicles.Refuels.Count);
        return seconds;
    }

    /// <summary>
    /// As an older version saved them: ten charges a unit, a part-used one with less and the framework's mark; and one with its share of a
    /// single charge.
    /// </summary>
    static ItemInstance[] OldUnits()
    {
        ItemInstance full = FuelItems.Make(null), part = FuelItems.Make(null), share = FuelItems.Make(null);
        (full.Charges, part.Charges, share.Charges) = (10, 3.7f, 0.4f);
        part.SetTag(VehicleFrameworkMod.Id, "0.37");
        return [full, part, share];
    }

    static void AssertNew(IEnumerable<ItemInstance> units)
    {
        var made = FuelItems.Make(null);
        Assert.Equal(3, units.Count());
        Assert.All(units, u => Assert.Equal((1, made.Charges, made.MaxCharges, ""), (u.Quantity, u.Charges, u.MaxCharges, u.Tags)));
    }

    [Fact]
    public void AnOlderSavesUnitsAreOrdinaryOnesAlsoInASquadThatComesLater()
    {
        var (sim, car, worker) = Beside(FuelTests.Full);
        using var _ = sim;
        sim.InTick(_ =>
        {
            foreach (var unit in OldUnits()) Assert.True(Carried(sim, worker).Add(unit));
            foreach (var unit in OldUnits()) Assert.True(car.Inventory!.Add(unit));
        });
        sim.InTick(sim.Vehicles.Settle);
        AssertNew(Carried(sim, worker).Items);
        AssertNew(car.Inventory!.Items);
        Assert.Equal((3f, 3f), (Litres(Carried(sim, worker)), Litres(car.Inventory!)));

        var bag = new Inventory();
        foreach (var unit in OldUnits()) Assert.True(bag.Add(unit));
        var late = sim.AddCharacter(500, 0, carrying: bag);
        sim.Run(2);
        AssertNew(Carried(sim, late).Items);
    }

    /// <summary>
    /// A regular tank takes a second a litre, by whole items and at any tick, the bar running evenly from item to item.
    /// </summary>
    [Theory]
    [InlineData(1f / 30, VehicleFrameworkMod.GameFuel, 20)]
    [InlineData(1f / 10, VehicleFrameworkMod.GameFuel, 20)]
    [InlineData(1f / 30, Drum, 2)]
    [InlineData(1f / 30, Drop, 500)]
    [InlineData(1f / 10, Drop, 500)]
    public void ItPoursWholeItemsEachInItsLitresTime(float tick, string record, int units)
    {
        var (sim, car, worker) = Beside(fuel: 30, Fuels(tick));
        using var _ = sim;
        Give(sim, car.Inventory!, units, record);
        float unit = s_fuels[record], litres = units * unit, bar = 0;
        Assert.True(sim.World.Characters.TryResolveNext(worker, out int slot));

        long started = sim.Tick;
        Order(sim, worker, car);
        while (sim.Vehicles.Refuels.Count > 0)
        {
            sim.Run(1);
            float poured = car.Fuel - 30, due = (sim.Tick - started) * tick / VehicleRefuels.SecondsPerLitre;
            Assert.Equal(litres, poured + Litres(car.Inventory!), 0.01f);
            Assert.InRange(poured, MathF.Min(due, litres) - unit - tick, due + 2 * tick);
            if (sim.World.Characters.Cold(slot)!.ModTaskBar is not { } shown) continue;

            Assert.InRange(shown.Progress - bar, 0, bar == 0 ? 1 : 2 * tick / FuelTests.Full);
            bar = shown.Progress;
        }

        Assert.Equal(30 + litres, car.Fuel, 0.01f);
        Assert.InRange((sim.Tick - started) * tick, litres - 0.01f, litres + 3 * tick);
    }

    /// <summary>
    /// Tanks that lack 2.5 l take two units and lack half a litre then: full for an order, for the menu and for the job, with fuel at hand or not.
    /// </summary>
    [Fact]
    public void AUnitGoesInOnlyWholeAndTanksShortOfOneAreFull()
    {
        var (sim, car, worker) = Beside(fuel: FuelTests.Full - 2.5f);
        using var _ = sim;
        var own = Carried(sim, worker);
        Give(sim, own, 3);
        Assert.True(VehicleRefuels.Refuelable(car));

        Order(sim, worker, car);
        Work(sim);

        Assert.Equal(FuelTests.Full - 0.5f, car.Fuel, 0.01f);
        Assert.Equal(1, Litres(own));
        Assert.False(VehicleRefuels.Refuelable(car));
        Assert.Null(Pick(sim, worker));
        sim.World.TakeMessages();
        Order(sim, worker, car);
        Assert.Equal(0, sim.Vehicles.Refuels.Count);
        Assert.Empty(sim.World.TakeMessages());

        // Another half a litre burnt, a unit goes in again.
        sim.Send(tick => new SetVehicleFuel(car.Id, FuelTests.Full - 1) { Tick = tick });
        sim.Run(1);
        Assert.NotNull(Pick(sim, worker));
        Order(sim, worker, car);
        Work(sim);
        Assert.Equal(FuelTests.Full, car.Fuel, 0.01f);
        Assert.Empty(own.Items);
    }

    [Fact]
    public void AnItemBiggerThanTheRoomIsNoFuelForTheTanks()
    {
        var (sim, car, worker) = Beside(fuel: FuelTests.Full - 1.75f * DrumLitres, Fuels());
        using var _ = sim;
        var own = Carried(sim, worker);
        Give(sim, own, 1, Drum);
        Give(sim, car.Inventory!, 1, Drum);
        var store = sim.Get(sim.Spawn(FuelTests.FuelCar, car.Position.X + 300, car.Position.Z));
        Give(sim, store.Inventory!, 1, Drum);

        // The one it carries goes in; for what is left neither its vehicle's nor the other vehicle's is taken up.
        Order(sim, worker, car);
        Work(sim);
        Assert.Equal(FuelTests.Full - 0.75f * DrumLitres, car.Fuel, 0.01f);
        Assert.Equal((0f, DrumLitres, DrumLitres), (Litres(own), Litres(car.Inventory!), Litres(store.Inventory!)));
        Assert.Null(Pick(sim, worker));

        sim.World.TakeMessages();
        Order(sim, worker, car);
        Assert.Equal(0, sim.Vehicles.Refuels.Count);
        Assert.Contains(VehicleRefuels.NoFuelText(car.Definition), sim.World.TakeMessages());

        // Units that fit are used past it, and only as many fetched as the tanks lack, whatever else is carried.
        Give(sim, own, 1, Drum);
        Give(sim, store.Inventory!, 20);
        Order(sim, worker, car);
        Work(sim);
        Assert.Equal(FuelTests.Full, car.Fuel, 0.01f);
        Assert.Equal((DrumLitres, DrumLitres + 5), (Litres(own), Litres(store.Inventory!)));
    }

    [Fact]
    public void AnotherOrderStopsItAndBothSidesKeepWhatTheyHave()
    {
        var (sim, car, worker) = Beside(fuel: 30);
        using var _ = sim;
        var own = Carried(sim, worker);
        Give(sim, own, 5);

        Order(sim, worker, car);
        sim.RunSeconds(2.5f);
        sim.Send(tick => new MoveOrder([worker], car.Position + new System.Numerics.Vector3(-200, 0, 0)) { Tick = tick });
        sim.RunSeconds(5);

        Assert.Equal((32f, 3f), (car.Fuel, Litres(own)));
        Assert.Equal(0, sim.Vehicles.Refuels.Count);
    }

    [Fact]
    public void WhatTheWorkerCarriesIsPouredBeforeTheVehiclesOwnStorage()
    {
        var (sim, car, worker) = Beside(fuel: 30);
        using var _ = sim;
        var own = Carried(sim, worker);
        Give(sim, own, 2);
        Give(sim, car.Inventory!, 2);

        Order(sim, worker, car);
        sim.RunSeconds(2.5f);
        Assert.Equal((0f, 2f), (Litres(own), Litres(car.Inventory!)));
        Work(sim);
        Assert.Equal((34f, 0f), (car.Fuel, Litres(car.Inventory!)));
    }

    [Theory]
    [InlineData(0f, 6, 9)]
    [InlineData(FuelTests.Full - 11.3f, 5, 9)]
    [InlineData(FuelTests.Full - 3.9f, 0, 4)]
    [InlineData(FuelTests.ChassisTank - 2.6f, 6, 3)]
    public void NoFuelIsEverLost(float fuel, int carried, int stored)
    {
        var (sim, car, worker) = Beside(fuel);
        using var _ = sim;
        var own = Carried(sim, worker);
        Give(sim, own, carried);
        Give(sim, car.Inventory!, stored);
        float before = car.Fuel + carried + stored;

        Order(sim, worker, car);
        Work(sim, check: () => Assert.Equal(before, car.Fuel + Litres(own) + Litres(car.Inventory!), 0.01f));

        Assert.True(car.Fuel > FuelTests.Full - VehicleRefuels.LeastMissing || Litres(own) + Litres(car.Inventory!) == 0, $"{car.Fuel} l in the tanks");
    }

    /// <summary>
    /// With none at hand it is fetched from another vehicle standing near, as much a trip as the worker carries, trip after trip on the one order,
    /// and no more than the tanks lack.
    /// </summary>
    [Theory]
    [InlineData(20.4f, 30, 20)]
    [InlineData(100f, 14, 14)]
    public void ItIsFetchedInTripsUntilTheTanksAreFullOrThereIsNoMore(float lacking, int stored, int poured)
    {
        var (sim, car, worker) = Beside(fuel: FuelTests.Full - lacking);
        using var _ = sim;
        var store = sim.Get(sim.Spawn(FuelTests.FuelCar, car.Position.X + 300, car.Position.Z));
        Give(sim, store.Inventory!, stored);
        var own = Carried(sim, worker);
        float most = 0;

        Order(sim, worker, car);
        Work(sim, check: () =>
        {
            most = MathF.Max(most, Litres(own));
            Assert.Equal(stored, car.Fuel - (FuelTests.Full - lacking) + Litres(own) + Litres(store.Inventory!), 0.01f);
        });

        Assert.Equal(6, most);
        Assert.Equal(FuelTests.Full - lacking + poured, car.Fuel, 0.01f);
        Assert.Equal((0f, (float)(stored - poured)), (Litres(own), Litres(store.Inventory!)));
    }

    [Fact]
    public void AWorkerWithNoRoomToCarryFuelIsNotSentForAny()
    {
        var (sim, car, worker) = Beside(fuel: 30);
        using var _ = sim;
        var store = sim.Get(sim.Spawn(FuelTests.FuelCar, car.Position.X + 300, car.Position.Z));
        Give(sim, store.Inventory!, 5);
        Assert.NotNull(Pick(sim, worker));
        sim.InTick(_ => Assert.True(Carried(sim, worker).Add(new ItemInstance { Record = "test-crate", Name = "Crate", Type = FcsRecordType.Item, Width = 8, Height = 8 })));
        sim.World.TakeMessages();

        Assert.Null(Pick(sim, worker));
        Order(sim, worker, car);
        Assert.Equal(0, sim.Vehicles.Refuels.Count);
        Assert.Contains(sim.Vehicles.Refuels.NoRoomText, sim.World.TakeMessages());

        // What lies in the vehicle's own storage needs no carrying.
        Give(sim, car.Inventory!, 2);
        Order(sim, worker, car);
        Work(sim);
        Assert.Equal(32, car.Fuel, 0.01f);
    }

    [Fact]
    public void WithNoFuelToBeHadTheOrderIsNotTakenUp()
    {
        var (sim, car, worker) = Beside(fuel: 30);
        using var _ = sim;

        Order(sim, worker, car);
        sim.RunSeconds(2);

        Assert.Equal(0, sim.Vehicles.Refuels.Count);
        Assert.Equal(30, car.Fuel);
    }

    [Fact]
    public void OneWorkerAVehicle()
    {
        var (sim, car, first) = Beside(fuel: 10);
        using var _ = sim;
        var second = sim.AddCharacter(car.Position.X - car.Definition.Size.X, car.Position.Z + 20, player: true);
        Give(sim, Carried(sim, first), 6);
        Give(sim, Carried(sim, second), 6);

        // Of the two ordered together only the first takes it.
        sim.Send(tick => new RefuelVehicleOrder([first, second], car.Id) { Tick = tick });
        sim.Run(1);
        Assert.Equal(1, sim.Vehicles.Refuels.Count);
        sim.RunSeconds(2);
        Assert.True(Litres(Carried(sim, first)) < 6);
        Assert.Equal(6, Litres(Carried(sim, second)));

        // The other ordered alone while the first works is refused.
        Order(sim, second, car);
        Assert.Equal(1, sim.Vehicles.Refuels.Count);
        Assert.Equal(6, Litres(Carried(sim, second)));

        // Once the first stops, it is the other's.
        sim.Send(tick => new MoveOrder([first], car.Position + new System.Numerics.Vector3(-200, 0, 0)) { Tick = tick });
        sim.Run(1);
        Assert.Equal(0, sim.Vehicles.Refuels.Count);
        Order(sim, second, car);
        Assert.Equal(1, sim.Vehicles.Refuels.Count);
        sim.RunSeconds(2);
        Assert.True(Litres(Carried(sim, second)) < 6);
    }

    /// <summary>
    /// A worker's distance from <paramref name="v"/>'s footprint (units).
    /// </summary>
    static float FromBody(SimWorld sim, CharacterId worker, Vehicle v)
    {
        Assert.True(sim.World.Characters.TryResolveNext(worker, out int slot));
        var local = System.Numerics.Vector3.Transform(sim.World.Characters.Next[slot].Position - v.Position, System.Numerics.Quaternion.Conjugate(v.Rotation));
        float dx = MathF.Max(0, MathF.Abs(local.X) - v.Definition.Size.X / 2), dz = MathF.Max(0, MathF.Abs(local.Z) - v.Definition.Size.Z / 2);
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>
    /// A player's move order ends some way short of its point (the engine's own arrival test), and the worker it leaves standing 1.6 to 2.5 m
    /// from the body works there, as one that stood nearer or walked from further; one from far off walks up first.
    /// </summary>
    [Theory]
    [InlineData(10f)]
    [InlineData(16.5f)]
    [InlineData(17f)]
    [InlineData(20f)]
    [InlineData(24f)]
    [InlineData(25f)]
    [InlineData(200f)]
    public void AWorkerTheEngineTakesForArrivedIsInReach(float gap)
    {
        using var sim = FuelTests.World();
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar));
        sim.Send(tick => new SetVehicleFuel(car.Id, 30) { Tick = tick });
        sim.RunSeconds(1);
        var worker = sim.AddCharacter(car.Position.X - car.Definition.Size.X / 2 - gap, car.Position.Z, player: true);
        Give(sim, Carried(sim, worker), 1);

        Order(sim, worker, car);
        float at = -1;
        for (int i = 0; i < 400 && car.Fuel < 30.99f; i++)
        {
            sim.RunSeconds(0.1f);
            if (at < 0 && car.Fuel > 30) at = FromBody(sim, worker, car);
        }

        Assert.Equal(31, car.Fuel, 0.01f);
        Assert.InRange(at, 0, MathF.Max(gap, 25));
    }

    [Theory]
    [InlineData(17f)]
    [InlineData(20f)]
    [InlineData(200f)]
    public void ARepairerTheEngineTakesForArrivedIsInReach(float gap)
    {
        using var sim = FuelTests.World();
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar));
        sim.RunSeconds(1);
        sim.Hit(car.Id, car.Definition.Health / 2);
        float damage = car.Damage;
        var worker = sim.AddCharacter(car.Position.X - car.Definition.Size.X / 2 - gap, car.Position.Z, player: true);

        sim.Send(tick => new RepairVehicleOrder([worker], car.Id) { Tick = tick });
        sim.Run(1);
        for (int i = 0; i < 300 && car.Damage >= damage; i++) sim.RunSeconds(0.1f);

        Assert.True(car.Damage < damage);
        Assert.InRange(FromBody(sim, worker, car), 0, MathF.Max(gap, 25));
    }

    [Fact]
    public void ARepairOrderReplacesARefuellingAndTheOtherWayRound()
    {
        var (sim, car, worker) = Beside(fuel: 30);
        using var _ = sim;
        Give(sim, Carried(sim, worker), 1);
        sim.Hit(car.Id, car.Definition.Health / 2);

        Order(sim, worker, car);
        Assert.Equal(1, sim.Vehicles.Refuels.Count);
        sim.Send(tick => new RepairVehicleOrder([worker], car.Id) { Tick = tick });
        sim.Run(1);
        Assert.Equal((0, 1), (sim.Vehicles.Refuels.Count, sim.Vehicles.Repairs.Count));

        Order(sim, worker, car);
        Assert.Equal((1, 0), (sim.Vehicles.Refuels.Count, sim.Vehicles.Repairs.Count));
    }

    [Fact]
    public void AFullVehicleIsNotRefuelled()
    {
        var (sim, car, worker) = Beside(fuel: FuelTests.Full);
        using var _ = sim;
        Give(sim, Carried(sim, worker), 1);

        Order(sim, worker, car);

        Assert.Equal(0, sim.Vehicles.Refuels.Count);
        Assert.False(VehicleRefuels.Refuelable(car));
    }
}
