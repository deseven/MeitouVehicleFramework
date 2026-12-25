using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Fuel a vehicle carries as cargo (<see cref="ComponentDefinition.FuelCargo"/>), the player's switches per tank (<see cref="Vehicle.Taps"/>,
/// <see cref="FuelTanks"/>) and tanks workers work at together (<see cref="ComponentDefinition.FuelShared"/>): the cargo is summed, empty on a
/// new vehicle, never burnt, load but no part of the design mass, saved and hashed, taken out with its tank; the switches start as their
/// component says, go through a save and are reset when their slot's component changes; where fuel may be poured, drawn and burnt per tank (as
/// properties); a takes-only tank is refuelled from cans and giving tanks, a both-on one only with spare fuel and never from another both-on one,
/// a gives-only or neither one never; the job fills takes-only room first and both-on room only once no vehicle it could fill lacks any; a Refuel
/// order covers both kinds and says why it can't; a tank is drawn from by whole litres, trip after trip, the fraction staying in it; shared tanks
/// take any number of workers, each twice as fast, and lose or make no litre, unshared ones take one; with only both-on and gives-only tanks about
/// the work comes to rest, no litre is made or lost, none lands in a tank that does not take and none leaves one that does not give.
/// </summary>
public class TransportTankTests
{
    const string Tanker = "test-tanker", Lorry = "test-cargo-lorry", Barge = "test-barge", Bowser = "test-bowser", Thirsty = "test-thirsty",
        Small = "test-small-lorry", Feeder = "test-feeder";
    const float Cargo = 800, SmallCargo = 200;

    /// <summary>
    /// A rack carrying fuel cargo with both switches on that workers work at together (a fuel truck's), one carrying it with the usual switches,
    /// a gives-only one taken from by one worker at a time, a small one, a regular tank with both switches on and a gives-only regular tank.
    /// </summary>
    static readonly ComponentDefinition TankerRack = TestVehicles.Rack with { Id = "test-tanker-rack", FuelCargo = Cargo, FuelGives = true, FuelShared = true };
    static readonly ComponentDefinition CargoRack = TestVehicles.Rack with { Id = "test-cargo-rack", FuelCargo = Cargo };
    static readonly ComponentDefinition BowserRack = TestVehicles.Rack with { Id = "test-bowser-rack", FuelCargo = Cargo, FuelGives = true, FuelTakes = false };
    static readonly ComponentDefinition SmallCargoRack = TestVehicles.Rack with { Id = "test-small-cargo-rack", FuelCargo = SmallCargo };
    static readonly ComponentDefinition DrawnTank = FuelTests.Tank with { Id = "test-drawn-tank", FuelGives = true };
    static readonly ComponentDefinition FeederTank = FuelTests.Tank with { Id = "test-feeder-tank", FuelGives = true, FuelTakes = false };

    static VehicleDefinition Racked(string id, ComponentDefinition rack) => FuelTests.FuelCarDefinition with
    {
        Id = id, Slots = [.. FuelTests.FuelCarDefinition.Slots.Select(s => s.Id == TestVehicles.RackSlot ? s with { Stock = rack } : s)],
    };

    static readonly VehicleDefinition[] Definitions =
    [
        Racked(Tanker, TankerRack), Racked(Lorry, CargoRack), Racked(Bowser, BowserRack), Racked(Barge, DrawnTank), Racked(Small, SmallCargoRack),
        Racked(Feeder, FeederTank), FuelTests.FuelCarDefinition with { Id = Thirsty, FuelCapacity = 2000 },
    ];

    static SimWorld World(byte[]? save = null) => new(
        definitions: TestVehicles.All.Values.Concat([FuelTests.FuelCarDefinition, .. Definitions]).ToDictionary(d => d.Id),
        save: save);

    static void Set(SimWorld sim, VehicleId id, float litres, bool cargo = false)
    {
        sim.Send(tick => new SetVehicleFuel(id, litres) { Slot = cargo ? TestVehicles.RackSlot : null, Tick = tick });
        sim.Run(1);
    }

    static void Tap(SimWorld sim, VehicleId id, FuelSwitch which, bool on, string slot = TestVehicles.RackSlot)
    {
        sim.Send(tick => new SetFuelTap(id, slot, which, on) { Tick = tick });
        sim.Run(1);
    }

    static void Refuel(SimWorld sim, Vehicle v, params CharacterId[] workers)
    {
        sim.Send(tick => new RefuelVehicleOrder(workers, v.Id) { Tick = tick });
        sim.Run(1);
    }

    static void Work(SimWorld sim, Action? check = null) => RefuelTests.Work(sim, check: check);

    static VehicleDefinition Defined(string id) => Definitions.First(d => d.Id == id).WithInstalled(
        Definitions.First(d => d.Id == id).Slots.Where(s => s.Stock is not null).ToDictionary(s => s.Id, s => s.Stock!));

    /// <summary>
    /// Every litre in the world: tanks, vehicles' storages and what the workers carry.
    /// </summary>
    static float Everything(SimWorld sim, params CharacterId[] workers) =>
        sim.Vehicles.All.Sum(v => FuelTests.InTanks(v) + v.Inventories.Sum(RefuelTests.Litres))
        + workers.Sum(w => RefuelTests.Litres(RefuelTests.Carried(sim, w)));

    static VehicleRefuels.Work? Pick(SimWorld sim, CharacterId worker)
    {
        Assert.True(sim.World.Characters.TryResolveNext(worker, out int slot));
        return sim.Vehicles.Refuels.Pick(sim.World, slot, sim.World.Characters.Cold(slot)!);
    }

    /// <summary>
    /// The posts the world made while <paramref name="act"/> ran.
    /// </summary>
    static List<string> Posted(SimWorld sim, Action act)
    {
        sim.World.TakeMessages();
        act();
        return [.. sim.World.TakeMessages()];
    }

    /// <summary>
    /// A regular tank's switches by class (used), and a transport tank's.
    /// </summary>
    static readonly FuelTap TakesOnly = new(true, false, true), Both = new(true, true, true), Neither = new(true, false, false), GivesOnly = new(true, true, false);

    static FuelTap Carried(FuelTap tap) => tap with { Use = false };

    [Fact]
    public void TheCargoIsSummedAndEachPoolsSlotsSharingAndSwitchesComeFromTheComponentsThatAddToIt()
    {
        var tanker = Defined(Tanker);
        Assert.Equal((FuelTests.ChassisTank, Cargo), (tanker.FuelCapacity, tanker.FuelCargoCapacity));
        Assert.Equal((false, true), (tanker.FuelShared, tanker.FuelCargoShared));
        Assert.Equal([new FuelSlot(TestVehicles.RackSlot, TankerRack.Id, 0, Cargo, Carried(Both))], tanker.FuelSlots);

        Assert.Equal(Carried(GivesOnly), Assert.Single(Defined(Bowser).FuelSlots).Default);
        Assert.Equal(Carried(TakesOnly), Assert.Single(Defined(Lorry).FuelSlots).Default);
        var barge = Defined(Barge);
        Assert.Equal((FuelTests.Full, 0f, false), (barge.FuelCapacity, barge.FuelCargoCapacity, barge.FuelShared));
        Assert.Equal([new FuelSlot(TestVehicles.RackSlot, DrawnTank.Id, FuelTests.RackTank, 0, Both)], barge.FuelSlots);

        // Flags on a component that adds no fuel give no fuel slot and share nothing.
        var flagged = Racked("test-flagged", TestVehicles.Rack with { Id = "test-flagged-rack", FuelGives = true, FuelShared = true });
        var made = flagged.WithInstalled(flagged.Slots.Where(s => s.Stock is not null).ToDictionary(s => s.Id, s => s.Stock!));
        Assert.Equal((false, false, 0), (made.FuelShared, made.FuelCargoShared, made.FuelSlots.Count));

        Assert.NotNull((TankerRack with { FuelCargo = -1 }).Problem());
        Assert.NotNull((FuelTests.FuelCarDefinition with { FuelCargoCapacity = float.NaN }).Problem());
    }

    /// <summary>
    /// A vehicle of random tanks: the chassis' own of each kind (maybe none) and up to five slots' (regular or transport) with random switches
    /// and litres, their items in its components inventory.
    /// </summary>
    static Vehicle Random(Random random)
    {
        var slots = new List<FuelSlot>();
        var components = new List<ComponentDefinition>();
        var taps = new[] { TakesOnly, Both, Neither, GivesOnly };
        for (int i = 0; i < random.Next(0, 6); i++)
        {
            bool cargo = random.Next(2) == 0;
            float holds = random.Next(1, cargo ? 300 : 80);
            var tap = taps[random.Next(4)] with { Use = !cargo && random.Next(3) > 0 };
            components.Add(TestVehicles.Rack with { Id = "c" + i, Fuel = cargo ? 0 : holds, FuelCargo = cargo ? holds : 0 });
            slots.Add(new FuelSlot("s" + i, "c" + i, cargo ? 0 : holds, cargo ? holds : 0, tap));
        }

        var d = FuelTests.FuelCarDefinition with
        {
            FuelCapacity = random.Next(3) * random.Next(1, 50) + slots.Sum(s => s.Fuel),
            FuelCargoCapacity = random.Next(3) * random.Next(1, 50) + slots.Sum(s => s.Cargo),
            FuelSlots = slots,
        };
        var v = new Vehicle(new VehicleId(1), d, default);
        for (int i = 0; i < slots.Count; i++) VehicleComponents.Put(v.Components, slots[i].Slot, VehicleComponents.Item(null, components[i]));
        foreach (var t in FuelTanks.Of(v))
            FuelTanks.Set(v, t, random.Next(4) == 0 ? random.Next(2) * t.Capacity : (float)random.NextDouble() * t.Capacity, 0);
        return v;
    }

    static float[] Litres(Vehicle v) => [.. FuelTanks.Of(v).Select(t => FuelTanks.Litres(v, t))];

    [Fact]
    public void FuelIsPouredOnlyIntoTanksThatTakeDrawnOnlyFromTanksThatGiveAndBurntOnlyFromUsedOnes()
    {
        var random = new Random(11);
        for (int n = 0; n < 2000; n++)
        {
            var v = Random(random);
            var tanks = FuelTanks.Of(v);
            foreach (var pool in (FuelPool[])[FuelPool.Tanks, FuelPool.Cargo])
                foreach (bool spare in (bool[])[false, true])
                {
                    // Pouring the room lands only in takes-only tanks, or for spare fuel only in both-on ones, and fills them.
                    var before = Litres(v);
                    float room = FuelTanks.Room(v, pool, spare);
                    Assert.Equal(room, FuelTanks.Pour(v, pool, spare, room + 5, 0), 0.01f);
                    var after = Litres(v);
                    for (int t = 0; t < tanks.Count; t++)
                    {
                        var c = tanks[t].Class;
                        if (after[t] > before[t] + 0.001f) Assert.True(tanks[t].Pool == pool && c == (spare ? FuelClass.Both : FuelClass.TakesOnly), $"poured into a {c} tank");
                        if (tanks[t].Pool == pool && c == (spare ? FuelClass.Both : FuelClass.TakesOnly)) Assert.Equal(tanks[t].Capacity, after[t], 0.01f);
                    }
                    Assert.Equal(0, FuelTanks.Room(v, pool, spare), 0.01f);

                    // Drawing what may be drawn takes only from giving tanks (for spare room only from gives-only ones) and empties them.
                    before = after;
                    float drawable = FuelTanks.Drawable(v, pool, spare);
                    Assert.Equal(drawable, FuelTanks.Draw(v, pool, spare, drawable + 5, 0), 0.01f);
                    after = Litres(v);
                    for (int t = 0; t < tanks.Count; t++)
                        if (after[t] < before[t] - 0.001f)
                            Assert.True(tanks[t].Pool == pool && (tanks[t].Class == FuelClass.GivesOnly || !spare && tanks[t].Class == FuelClass.Both),
                                $"drew from a {tanks[t].Class} tank");
                }

            // The engine burns only used regular tanks, giving ones first and the chassis' own last.
            var full = Litres(v);
            float used = v.Fuel, burn = (float)random.NextDouble() * (used + 10);
            Assert.Equal(MathF.Min(burn, used), FuelTanks.Burn(v, burn, 0), 0.01f);
            var left = Litres(v);
            int Rank(FuelTank t) => t.Own ? 4 : t.Class switch { FuelClass.GivesOnly => 0, FuelClass.Both => 1, FuelClass.Neither => 2, _ => 3 };
            for (int t = 0; t < tanks.Count; t++)
            {
                if (left[t] >= full[t] - 0.001f) continue;
                Assert.True(tanks[t].Pool == FuelPool.Tanks && tanks[t].Tap.Use, "burnt a tank its engine does not use");
                // A tank burnt from means every used tank before it in the order is empty.
                for (int u = 0; u < tanks.Count; u++)
                    if (u != t && tanks[u].Pool == FuelPool.Tanks && tanks[u].Tap.Use && (Rank(tanks[u]) < Rank(tanks[t]) || Rank(tanks[u]) == Rank(tanks[t]) && u < t))
                        Assert.Equal(0, left[u], 0.01f);
            }
        }
    }

    [Fact]
    public void TheSwitchesStartAsTheirComponentSaysGoThroughASaveAndAreResetWhenTheirSlotChanges()
    {
        using var sim = World();
        var barge = sim.Get(sim.Spawn(Barge));
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar, 600, 0));
        var lorry = sim.Get(sim.Spawn(Lorry, 0, 600));
        Assert.Equal([Both], barge.Taps);
        Assert.Equal([TakesOnly], car.Taps);
        Assert.Equal([Carried(TakesOnly)], lorry.Taps);

        Tap(sim, car.Id, FuelSwitch.Gives, true);
        Tap(sim, car.Id, FuelSwitch.Takes, false);
        Tap(sim, car.Id, FuelSwitch.Use, false);
        Tap(sim, barge.Id, FuelSwitch.Gives, false);
        // A slot with no tank has no switches, and a transport tank no Use.
        Tap(sim, car.Id, FuelSwitch.Takes, true, slot: "no-such-slot");
        Tap(sim, lorry.Id, FuelSwitch.Use, true);
        Assert.Equal([GivesOnly with { Use = false }], car.Taps);
        Assert.Equal([TakesOnly], barge.Taps);
        Assert.Equal([Carried(TakesOnly)], lorry.Taps);

        sim.RunSeconds(3);
        using (var loaded = World(sim.Save()))
        {
            Assert.Equal([GivesOnly with { Use = false }], loaded.Get(car.Id).Taps);
            Assert.Equal([TakesOnly], loaded.Get(barge.Id).Taps);
            sim.Run(1);
            loaded.Run(1);
            Assert.Equal(sim.Hash(), loaded.Hash());
            Tap(loaded, car.Id, FuelSwitch.Use, true);
            sim.Run(1);
            Assert.NotEqual(sim.Hash(), loaded.Hash());
        }

        // Another tank in its slot starts as its own component says; taken out, its switches go with it.
        sim.Fit(car.Id, TestVehicles.RackSlot, DrawnTank);
        Assert.Equal([Both], car.Taps);
        sim.Fit(barge.Id, TestVehicles.RackSlot, FuelTests.Tank);
        Assert.Equal([TakesOnly], barge.Taps);
        sim.Fit(car.Id, TestVehicles.RackSlot, null);
        Assert.Empty(car.Taps);
    }

    [Fact]
    public void ANewVehiclesCargoIsEmptyAndItsEngineNeverBurnsIt()
    {
        using var sim = World();
        var tanker = sim.Get(sim.Spawn(Tanker));
        Assert.Equal(0, tanker.FuelCargo);

        Set(sim, tanker.Id, 150, cargo: true);
        var driver = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(tanker.Id, driver));
        sim.RunSeconds(5);

        Assert.True(tanker.EngineOn);
        Assert.True(tanker.Fuel < FuelTests.ChassisTank);
        Assert.Equal(150, tanker.FuelCargo);
    }

    [Fact]
    public void ItsCargoIsLoadButNoPartOfTheDesignMass()
    {
        using var sim = World();
        var tanker = sim.Get(sim.Spawn(Tanker));
        sim.RunSeconds(2);
        float empty = tanker.Load, design = tanker.Definition.DesignMass;

        Set(sim, tanker.Id, 150, cargo: true);
        sim.RunSeconds(2);

        Assert.Equal(empty + 150 * VehicleDefinition.FuelDensity, tanker.Load, 0.6f);
        Assert.Equal(design, tanker.Definition.DesignMass);
        Assert.Equal(tanker.Definition.Mass + tanker.Definition.DesignLoad + tanker.Definition.FuelMass, design);
    }

    [Fact]
    public void ItsCargoGoesThroughASaveAndIsHashed()
    {
        using var sim = World();
        var id = sim.Spawn(Tanker);
        Set(sim, id, 120, cargo: true);
        sim.RunSeconds(2);

        using var loaded = World(sim.Save());
        Assert.Equal(120, loaded.Get(id).FuelCargo);
        sim.Run(1);
        loaded.Run(1);
        Assert.Equal(sim.Hash(), loaded.Hash());
        Set(loaded, id, 100, cargo: true);
        sim.Run(1);
        Assert.NotEqual(sim.Hash(), loaded.Hash());
    }

    [Fact]
    public void ATransportTankTakesItsFuelOutWithItAndAWreckLosesIt()
    {
        using var sim = World();
        var tanker = sim.Get(sim.Spawn(Lorry));
        var small = sim.Get(sim.Spawn(Small, 0, 600));
        Set(sim, tanker.Id, 150, cargo: true);

        // Taken out it keeps its litres; a new tank put in is as the game makes it (full), and the old one in another vehicle brings them.
        var rack = sim.Swap(tanker.Id, TestVehicles.RackSlot, null)!;
        Assert.Equal(0, tanker.FuelCargo);
        Assert.Equal(150, FuelTanks.Litres(rack, Cargo), 0.01f);
        sim.Fit(tanker.Id, TestVehicles.RackSlot, SmallCargoRack);
        Assert.Equal(SmallCargo, tanker.FuelCargo);
        Set(sim, small.Id, 10, cargo: true);
        var smallRack = sim.Swap(small.Id, TestVehicles.RackSlot, rack)!;
        Assert.Equal(150, small.FuelCargo, 0.01f);
        Assert.Equal(10, FuelTanks.Litres(smallRack, SmallCargo), 0.01f);

        var other = sim.Get(sim.Spawn(Lorry, 600, 0));
        Set(sim, other.Id, 150, cargo: true);
        sim.Hit(other.Id, other.Definition.Health * 2);
        Assert.True(other.Destroyed);
        Assert.Equal(0, other.FuelCargo);
        Assert.Equal(0, other.Fuel);
        Assert.Equal(0, FuelTanks.Share(VehicleComponents.In(other.Components, TestVehicles.RackSlot)!));
    }

    /// <summary>
    /// The tanker's cargo is drawn in whole units, as many a trip as the worker carries and no more in all than the car lacks or the cargo holds,
    /// trip after trip on the one order; the fraction of a litre stays in it.
    /// </summary>
    [Theory]
    [InlineData(30f, 14.6f, 14, 6)]
    [InlineData(FuelTests.Full - 15.4f, 100f, 15, 6)]
    [InlineData(FuelTests.Full - 4.2f, 100f, 4, 4)]
    public void ATankIsDrawnFromByWholeLitresTripAfterTrip(float fuel, float cargo, int moved, int trip)
    {
        using var sim = World();
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar));
        Set(sim, car.Id, fuel);
        var tanker = sim.Get(sim.Spawn(Tanker, 300, 0));
        Set(sim, tanker.Id, cargo, cargo: true);
        var worker = sim.AddCharacter(-car.Definition.Size.X, 0, player: true);
        float before = Everything(sim, worker), most = 0;

        Refuel(sim, car, worker);
        Work(sim, () =>
        {
            float carried = RefuelTests.Litres(RefuelTests.Carried(sim, worker));
            most = MathF.Max(most, carried);
            Assert.Equal(MathF.Round(carried), carried);
            Assert.Equal(before, Everything(sim, worker), 0.01f);
        });

        Assert.Equal(trip, most);
        Assert.Equal(fuel + moved, car.Fuel, 0.01f);
        Assert.Equal(cargo - moved, tanker.FuelCargo, 0.01f);
        Assert.Empty(RefuelTests.Carried(sim, worker).Items);
        Assert.Null(Pick(sim, worker));
    }

    /// <summary>
    /// A shared tank is worked at at half a second a litre, by each worker: two take half one's time, into it and out of it.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ASharedTankIsWorkedAtTwiceAsFastByEachWorker(int count)
    {
        using var sim = World();
        var tanker = sim.Get(sim.Spawn(Tanker));
        RefuelTests.Give(sim, tanker.Inventory!, 40);
        var workers = Enumerable.Range(0, count).Select(i => sim.AddCharacter(-tanker.Definition.Size.X, 20 * i, player: true)).ToArray();

        Refuel(sim, tanker, workers);
        long started = sim.Tick;
        while (sim.Vehicles.Refuels.Count > 0) sim.Run(1);
        Assert.Equal(40, tanker.FuelCargo, 0.01f);
        Assert.Equal(40 * VehicleRefuels.SharedSecondsPerLitre / count, (sim.Tick - started) * sim.World.TickSeconds, 0.2f);

        // Out of it, into the vehicle's own regular tank: the first units drawn are there after half a second each.
        Set(sim, tanker.Id, FuelTests.ChassisTank - 5);
        Refuel(sim, tanker, workers[0]);
        sim.RunSeconds(4 * VehicleRefuels.SharedSecondsPerLitre);
        Assert.Equal(36, tanker.FuelCargo, 0.01f);
        Work(sim);
        Assert.Equal((FuelTests.ChassisTank, 35f), (tanker.Fuel, tanker.FuelCargo));
    }

    [Fact]
    public void AVehicleIsRefuelledFromItsOwnCargo()
    {
        using var sim = World();
        var tanker = sim.Get(sim.Spawn(Tanker));
        Set(sim, tanker.Id, 65);
        Set(sim, tanker.Id, 100, cargo: true);
        var worker = sim.AddCharacter(-tanker.Definition.Size.X, 0, player: true);

        Refuel(sim, tanker, worker);
        Work(sim);

        Assert.Equal(FuelTests.ChassisTank, tanker.Fuel, 0.01f);
        Assert.Equal(100 - (FuelTests.ChassisTank - 65), tanker.FuelCargo, 0.01f);
    }

    [Fact]
    public void SeveralWorkersDrawFromASharedCargoAtOnceAndNoLitreIsLost()
    {
        using var sim = World();
        var first = sim.Get(sim.Spawn(FuelTests.FuelCar));
        var second = sim.Get(sim.Spawn(FuelTests.FuelCar, 0, 400));
        Set(sim, first.Id, 0);
        Set(sim, second.Id, 0);
        var tanker = sim.Get(sim.Spawn(Tanker, 300, 200));
        // Less than both lack: the pool runs dry under them.
        Set(sim, tanker.Id, 30, cargo: true);
        var a = sim.AddCharacter(300 - tanker.Definition.Size.X, 200, player: true);
        var b = sim.AddCharacter(300 - tanker.Definition.Size.X, 290, player: true);
        float before = Everything(sim, a, b);

        Refuel(sim, first, a);
        Refuel(sim, second, b);
        Assert.Equal(2, sim.Vehicles.Refuels.Count);
        bool together = false;
        Work(sim, () =>
        {
            together |= sim.Vehicles.Refuels.Count == 2 && tanker.FuelCargo < 30;
            Assert.InRange(tanker.FuelCargo, 0, Cargo);
            Assert.Equal(before, Everything(sim, a, b), 0.01f);
        });

        Assert.True(together);
        Assert.Equal(0, tanker.FuelCargo, 0.01f);
        Assert.Equal(30, first.Fuel + second.Fuel, 0.01f);
    }

    [Fact]
    public void AnUnsharedPoolTakesOneWorkerAtATime()
    {
        using var sim = World();
        var first = sim.Get(sim.Spawn(FuelTests.FuelCar));
        var second = sim.Get(sim.Spawn(FuelTests.FuelCar, 0, 400));
        Set(sim, first.Id, 0);
        Set(sim, second.Id, 0);
        var bowser = sim.Get(sim.Spawn(Bowser, 300, 200));
        Set(sim, bowser.Id, Cargo, cargo: true);
        var a = sim.AddCharacter(300 - bowser.Definition.Size.X, 200, player: true);
        var b = sim.AddCharacter(300 - bowser.Definition.Size.X, 230, player: true);

        Refuel(sim, first, a);
        Refuel(sim, second, b);

        Assert.Equal(1, sim.Vehicles.Refuels.Count);
    }

    [Fact]
    public void SpareCarriedFuelIsPouredIntoABothOnCargoAndWhatDoesNotFitIsKept()
    {
        using var sim = World();
        var tanker = sim.Get(sim.Spawn(Tanker));
        Set(sim, tanker.Id, Cargo - 3, cargo: true);
        var worker = sim.AddCharacter(-tanker.Definition.Size.X, 0, player: true);
        var own = RefuelTests.Carried(sim, worker);
        RefuelTests.Give(sim, own, 5);

        Refuel(sim, tanker, worker);
        Work(sim);

        Assert.Equal(Cargo, tanker.FuelCargo, 0.01f);
        Assert.Equal(2, RefuelTests.Litres(own));
    }

    [Fact]
    public void SeveralWorkersPourIntoASharedCargoAtOnceAndItNeverOverflows()
    {
        using var sim = World();
        var tanker = sim.Get(sim.Spawn(Tanker));
        Set(sim, tanker.Id, Cargo - 7.5f, cargo: true);
        var a = sim.AddCharacter(-tanker.Definition.Size.X, 0, player: true);
        var b = sim.AddCharacter(-tanker.Definition.Size.X, 90, player: true);
        RefuelTests.Give(sim, RefuelTests.Carried(sim, a), 6);
        RefuelTests.Give(sim, RefuelTests.Carried(sim, b), 6);
        float before = Everything(sim, a, b);

        Refuel(sim, tanker, a, b);
        Assert.Equal(2, sim.Vehicles.Refuels.Count);
        Work(sim, () =>
        {
            Assert.InRange(tanker.FuelCargo, 0, Cargo);
            Assert.Equal(before, Everything(sim, a, b), 0.01f);
        });

        Assert.Equal(Cargo - 0.5f, tanker.FuelCargo, 0.01f);
    }

    [Fact]
    public void ATakesOnlyCargoIsFilledFromAGivingTankAndABothOnOneNot()
    {
        using var sim = World();
        var lorry = sim.Get(sim.Spawn(Lorry));
        var tanker = sim.Get(sim.Spawn(Tanker, 300, 0));
        var other = sim.Get(sim.Spawn(Tanker, 0, 600));
        float own = other.Fuel;
        Set(sim, lorry.Id, Cargo - 10, cargo: true);
        Set(sim, tanker.Id, 100, cargo: true);
        var worker = sim.AddCharacter(-lorry.Definition.Size.X, 0, player: true);

        // While the lorry's takes-only cargo lacks fuel, the both-on one's order is refused for it.
        Assert.Equal([VehicleRefuels.SpareText(other.Definition)], Posted(sim, () => Refuel(sim, other, worker)));
        Refuel(sim, lorry, worker);
        Work(sim);
        Assert.Equal(Cargo, lorry.FuelCargo, 0.01f);
        Assert.Equal(90, tanker.FuelCargo, 0.01f);

        // The empty both-on cargo is not filled out of the other both-on one, nor out of the takes-only one.
        Assert.Equal(0, RefuelTests.Litres(RefuelTests.Carried(sim, worker)));
        Assert.Equal([VehicleRefuels.NoFuelText(other.Definition)], Posted(sim, () => Refuel(sim, other, worker)));
        Assert.Equal(0, sim.Vehicles.Refuels.Count);
        Assert.Equal(0, other.FuelCargo);
        Assert.Equal(own, other.Fuel);
        Assert.Equal(0, FuelTanks.Share(VehicleComponents.In(other.Components, TestVehicles.RackSlot)!));
    }

    [Fact]
    public void ATankIsDrawnFromOnlyWhileItGivesAndItsTakesOnlyTanksNeverAre()
    {
        using var sim = World();
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar));
        Set(sim, car.Id, 10);
        var plain = sim.Get(sim.Spawn(FuelTests.FuelCar, 300, 0));
        var worker = sim.AddCharacter(-car.Definition.Size.X, 0, player: true);

        // A full takes-only tank is no source.
        Refuel(sim, car, worker);
        Assert.Equal(0, sim.Vehicles.Refuels.Count);

        // Giving, what it holds is taken; the chassis' own tank keeps its fuel.
        Tap(sim, plain.Id, FuelSwitch.Gives, true);
        Set(sim, plain.Id, FuelTests.ChassisTank + 15);
        float before = Everything(sim, worker);
        Refuel(sim, car, worker);
        Work(sim);

        Assert.Equal(25, car.Fuel, 0.01f);
        Assert.Equal(FuelTests.ChassisTank, plain.Fuel, 0.01f);
        Assert.Equal(before, Everything(sim, worker), 0.01f);
    }

    [Fact]
    public void ABothOnTankIsFilledFromATankOnlyUpToItsTakesOnlyTanksAndAboveThatOnlyWithSpareFuel()
    {
        using var sim = World();
        var barge = sim.Get(sim.Spawn(Barge));
        Set(sim, barge.Id, FuelTests.ChassisTank - 8);
        var tanker = sim.Get(sim.Spawn(Tanker, 300, 0));
        Set(sim, tanker.Id, Cargo, cargo: true);
        var worker = sim.AddCharacter(-barge.Definition.Size.X, 0, player: true);

        Refuel(sim, barge, worker);
        Work(sim);
        Assert.Equal(FuelTests.ChassisTank, barge.Fuel, 0.01f);
        Assert.Equal(Cargo - 8, tanker.FuelCargo, 0.01f);

        // Nothing more is drawn for it from the both-on cargo, and with no fuel items about the order is refused.
        Assert.Equal([VehicleRefuels.NoFuelText(barge.Definition)], Posted(sim, () => Refuel(sim, barge, worker)));
        Assert.Equal(0, sim.Vehicles.Refuels.Count);

        RefuelTests.Give(sim, RefuelTests.Carried(sim, worker), 5);
        Refuel(sim, barge, worker);
        Work(sim);
        Assert.Equal(FuelTests.ChassisTank + 5, barge.Fuel, 0.01f);
        Assert.Equal(Cargo - 8, tanker.FuelCargo, 0.01f);
    }

    [Fact]
    public void AGivesOnlyTankFillsABothOnOneAtTheLowestPriority()
    {
        using var sim = World();
        var barge = sim.Get(sim.Spawn(Barge));
        Set(sim, barge.Id, FuelTests.ChassisTank);
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar, 0, 600));
        Set(sim, car.Id, FuelTests.Full - 10);
        var bowser = sim.Get(sim.Spawn(Bowser, 300, 0));
        Set(sim, bowser.Id, 18, cargo: true);
        var worker = sim.AddCharacter(-barge.Definition.Size.X, 0, player: true);

        // The car's takes-only room comes first, though the barge is nearer; the barge's order is refused till then.
        Assert.Equal((car, FuelPool.Tanks, false, bowser.Id), Picked());
        Assert.Equal([VehicleRefuels.SpareText(barge.Definition)], Posted(sim, () => Refuel(sim, barge, worker)));
        Refuel(sim, car, worker);
        Work(sim);
        Assert.Equal(FuelTests.Full, car.Fuel, 0.01f);

        Assert.Equal((barge, FuelPool.Tanks, true, bowser.Id), Picked());
        Refuel(sim, barge, worker);
        Work(sim);
        Assert.Equal((FuelTests.ChassisTank + 8, 0f), (barge.Fuel, bowser.FuelCargo));
        Assert.Null(Pick(sim, worker));

        (Vehicle, FuelPool, bool, VehicleId) Picked() => Pick(sim, worker) is { } w ? (w.Target, w.Pool, w.Spare, w.Source) : throw new InvalidOperationException("nothing picked");
    }

    [Fact]
    public void AGivesOnlyOrNeitherTankIsNeverRefuelledAndTheOrderSaysSo()
    {
        using var sim = World();
        var feeder = sim.Get(sim.Spawn(Feeder));
        Set(sim, feeder.Id, FuelTests.ChassisTank);
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar, 0, 600));
        Tap(sim, car.Id, FuelSwitch.Takes, false);
        Set(sim, car.Id, FuelTests.ChassisTank);
        var worker = sim.AddCharacter(-feeder.Definition.Size.X, 0, player: true);
        RefuelTests.Give(sim, RefuelTests.Carried(sim, worker), 5);

        foreach (var v in (Vehicle[])[feeder, car])
        {
            Assert.False(VehicleRefuels.Refuelable(v));
            Assert.Equal([VehicleRefuels.NoTakeText(v.Definition)], Posted(sim, () => Refuel(sim, v, worker)));
        }

        Assert.Null(Pick(sim, worker));
        Assert.Equal(5, RefuelTests.Litres(RefuelTests.Carried(sim, worker)));

        // The chassis' own tank, under them, still takes fuel.
        Set(sim, car.Id, FuelTests.ChassisTank - 4);
        Refuel(sim, car, worker);
        Work(sim);
        Assert.Equal(FuelTests.ChassisTank, car.Fuel, 0.01f);
    }

    [Fact]
    public void AWorkerUnderTheJobWithFuelFillsATransportTankThatTakesFuelAndGivesNone()
    {
        using var sim = World();
        var car = sim.Get(sim.Spawn(FuelTests.FuelCar));
        var lorry = sim.Get(sim.Spawn(Lorry, 0, 300));
        var worker = sim.AddCharacter(-car.Definition.Size.X, 0, player: true);
        RefuelTests.Give(sim, RefuelTests.Carried(sim, worker), 2);

        var work = Pick(sim, worker);
        Assert.Equal((lorry, FuelPool.Cargo, false, VehicleId.None), (work?.Target, work?.Pool, work?.Spare, work?.Source));

        Refuel(sim, lorry, worker);
        Work(sim);
        Assert.Equal(2, lorry.FuelCargo, 0.01f);
    }

    [Fact]
    public void OneOrderRefuelsTheTanksAndThenTheTransportTank()
    {
        using var sim = World();
        var lorry = sim.Get(sim.Spawn(Lorry));
        Set(sim, lorry.Id, FuelTests.ChassisTank - 2);
        var worker = sim.AddCharacter(-lorry.Definition.Size.X, 0, player: true);
        RefuelTests.Give(sim, RefuelTests.Carried(sim, worker), 5);

        Refuel(sim, lorry, worker);
        Work(sim);

        Assert.Equal(FuelTests.ChassisTank, lorry.Fuel, 0.01f);
        Assert.Equal(3, lorry.FuelCargo, 0.01f);
    }

    [Fact]
    public void WithOnlyBothOnAndGivesOnlyTanksAboutTheWorkComesToRestAndNoLitreIsMadeOrLost()
    {
        var kinds = new[] { Tanker, Barge, Bowser, Feeder, Lorry, FuelTests.FuelCar };
        for (int seed = 0; seed < 12; seed++)
        {
            var random = new Random(seed);
            using var sim = World();
            // All near full or all near empty, for few trips.
            bool full = random.Next(2) == 0;
            float Near(float capacity) => MathF.Abs((full ? capacity : 0) - 12 * (float)random.NextDouble());
            var fleet = Enumerable.Range(0, 4).Select(i => sim.Get(sim.Spawn(kinds[random.Next(kinds.Length)], 400 * i, 0))).ToList();
            foreach (var v in fleet)
            {
                Set(sim, v.Id, Near(v.Definition.FuelCapacity));
                if (v.Definition.FuelCargoCapacity > 0) Set(sim, v.Id, Near(v.Definition.FuelCargoCapacity), cargo: true);
                if (random.Next(3) == 0) Tap(sim, v.Id, FuelSwitch.Gives, random.Next(2) == 0);
                if (random.Next(3) == 0) Tap(sim, v.Id, FuelSwitch.Takes, random.Next(2) == 0);
            }
            var worker = sim.AddCharacter(-fleet[0].Definition.Size.X, 0, player: true);
            if (random.Next(2) == 0) RefuelTests.Give(sim, RefuelTests.Carried(sim, worker), random.Next(1, 4));
            float total = Everything(sim, worker);

            int steps = 0;
            while (Pick(sim, worker) is { } work)
            {
                Assert.True(++steps < 40, $"seed {seed}: no rest");
                var source = work.Source.IsNone ? null : sim.Get(work.Source);
                // Spare room is filled from fuel items or a gives-only tank, never another both-on one.
                if (work.Spare && work.From is { } from) Assert.True(FuelTanks.Drawable(source!, from, spare: true) >= VehicleRefuels.LeastMissing, $"seed {seed}");
                var before = fleet.Select(Shares).ToList();

                Refuel(sim, work.Target, worker);
                Work(sim);

                Assert.Equal(total, Everything(sim, worker), 0.05f);
                for (int i = 0; i < fleet.Count; i++)
                {
                    var after = Shares(fleet[i]);
                    for (int t = 0; t < after.Length; t++)
                    {
                        // Fuel leaves only a tank that gives it.
                        if (after[t].Litres < before[i][t].Litres - 0.01f) Assert.True(after[t].Tap.Gives, $"seed {seed}: drew from a tank that gives no fuel");
                        if (after[t].Litres <= before[i][t].Litres + 0.01f) continue;
                        // Fuel lands only in the order's vehicle, in a tank that takes it.
                        Assert.Equal(work.Target, fleet[i]);
                        Assert.True(after[t].Tap.Takes, $"seed {seed}: filled a tank that takes no fuel");
                    }
                }
            }
        }

        static (float Litres, FuelTap Tap)[] Shares(Vehicle v) => [.. FuelTanks.Of(v).Select(t => (FuelTanks.Litres(v, t), t.Tap))];
    }
}
