using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestDrives;
using Cars = VehicleFramework.Tests.Simulation.TestVehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// What vehicles driven by steam and by electricity are made of: stores of water, carbon and charge, its components' only, each its item's charges;
/// what their engines work on; motors at the wheels; slots of which one is enough; what fills their stores; and what makes none of it a vehicle.
/// </summary>
public class DriveDefinitionTests
{
    static VehicleDefinition Fitted(VehicleDefinition d, params (string Slot, ComponentDefinition? Part)[] parts)
    {
        var installed = new Dictionary<string, ComponentDefinition>(d.Stocked.Installed);
        foreach (var (slot, part) in parts)
            if (part is null) installed.Remove(slot);
            else installed[slot] = part;
        return d.WithInstalled(installed);
    }

    [Fact]
    public void StoresAreItsComponentsSummedAndOnlyWhatWeighsIsInItsMass()
    {
        var steam = SteamCar.Stocked;
        Assert.Equal((Water, Carbon, 0f, 0f), (steam.WaterCapacity, steam.CarbonCapacity, steam.BatteryCapacity, steam.FuelCapacity));
        Assert.Equal(steam.Mass + steam.DesignLoad + Water * VehicleDefinition.WaterDensity + Carbon, steam.DesignMass, 0.01f);
        Assert.Equal([FuelPool.Water, FuelPool.Carbon], steam.FuelSlots.Select(FuelTanks.PoolOf));
        Assert.All(steam.FuelSlots, s => Assert.Equal(new FuelTap(Use: true, Gives: false, Takes: true), s.Default));

        var electric = Fitted(ElectricCar, (SecondSlot, SmallBattery));
        Assert.Equal((Charge + SecondCharge, Battery.ChargeRate + SmallBattery.ChargeRate), (electric.BatteryCapacity, electric.ChargeRate));
        Assert.Equal(electric.Mass + electric.DesignLoad, electric.DesignMass, 0.01f);
        Assert.Equal(SmallBattery.ChargeRate, electric.FuelSlots.Single(s => s.Slot == SecondSlot).ChargeRate);
    }

    [Fact]
    public void AStoresSwitchesStartAsItsComponentSaysABatterysNever()
    {
        static FuelTap Default(VehicleDefinition d, string slot, ComponentDefinition part) => Fitted(d, (slot, part)).FuelSlots.Single(s => s.Slot == slot).Default;

        Assert.Equal(new FuelTap(Use: false, Gives: true, Takes: false), Default(SteamCar, WaterSlot, WaterTank with { FuelUsed = false, FuelGives = true, FuelTakes = false }));
        Assert.Equal(new FuelTap(Use: true, Gives: true, Takes: true), Default(SteamCar, CarbonSlot, Bunker with { FuelGives = true }));
        Assert.Equal(FuelTanks.BatteryTap, Default(ElectricCar, BatterySlot, Battery with { FuelUsed = false, FuelGives = true }));
        Assert.True(Fitted(SteamCar, (WaterSlot, WaterTank with { FuelShared = true })) is { WaterShared: true, CarbonShared: false, FuelShared: false });
    }

    /// <summary>
    /// A new store comes full: its item's record has what it holds as its charges.
    /// </summary>
    [Fact]
    public void ANewStoresItemIsFull()
    {
        var factory = SimWorld.Records([WaterTank, Bunker, Battery, Motor]);

        Assert.Equal([Water, Carbon, Charge, 1f], new[] { WaterTank, Bunker, Battery, Motor }.Select(c => factory.Create(c.Id)!.Charges));
        Assert.Equal([Water, Carbon, Charge, 1f], new[] { WaterTank, Bunker, Battery, Motor }.Select(c => factory.Create(c.Id)!.MaxCharges));
    }

    static (FuelPool, float)[] Feeds(VehicleDefinition d) => [.. Enumerable.Range(0, d.Feeds).Select(d.Feed).Select(f => (f.Pool, f.Full))];

    /// <summary>
    /// What an engine works on by its kind, more of it the more power it has and by the chassis' own multiplier.
    /// </summary>
    [Fact]
    public void AnEngineWorksOnWhatItsKindUses()
    {
        var burning = FuelTests.FuelCarDefinition.Stocked;
        Assert.Equal([(FuelPool.Tanks, FuelTests.Burn)], Feeds(burning));
        Assert.Empty(Feeds(Cars.CarDefinition.Stocked));
        Assert.Empty(Feeds(Cars.CartDefinition));
        Assert.Equal([(FuelPool.Water, Plant.Water * Watts / 1000), (FuelPool.Carbon, Plant.Carbon * Watts / 1000)], Feeds(SteamCar.Stocked));

        var (one, both) = (Feeds(ElectricCar.Stocked), Feeds(Fitted(ElectricCar, (FrontSlot, Motor))));
        Assert.Equal(FuelPool.Battery, Assert.Single(one).Item1);
        Assert.True(one[0].Item2 > Watts / 1000, $"{one[0].Item2} kW for {Watts} W at the wheels");
        Assert.Equal(2 * one[0].Item2, Assert.Single(both).Item2, 1e-3f);

        foreach (var d in (VehicleDefinition[])[burning, SteamCar.Stocked, ElectricCar.Stocked])
            Assert.Equal(Feeds(d).Select(f => (f.Item1, 1.5f * f.Item2)), Feeds(d with { FuelUse = 1.5f }));
        Assert.Equal((true, false, false), (burning.Fuelled, SteamCar.Stocked.Fuelled, ElectricCar.Stocked.Fuelled));
    }

    /// <summary>
    /// A motor drives its axle; an axle without one rolls free.
    /// </summary>
    [Fact]
    public void AnAxleIsDrivenByTheMotorInItsSlot()
    {
        static (bool, float)[] Axles(VehicleDefinition d) => [.. d.Wheels.DistinctBy(w => w.Mount.Z).OrderByDescending(w => w.Mount.Z).Select(w => (w.Driven, w.Watts))];

        Assert.Equal([(false, 0f), (true, Watts / 2)], Axles(ElectricCar.Stocked));
        Assert.Equal([(true, Watts / 8), (true, Watts / 2)], Axles(Fitted(ElectricCar, (FrontSlot, WeakMotor))));
        Assert.Equal([(true, Watts / 8), (false, 0f)], Axles(Fitted(ElectricCar, (FrontSlot, WeakMotor), (RearSlot, null))));
        Assert.Equal(Watts * 1.25f, Fitted(ElectricCar, (FrontSlot, WeakMotor)).Power.Watts);
    }

    [Fact]
    public void OfSlotsOfWhichOneIsEnoughItLacksAllOrNone()
    {
        Assert.True(Fitted(ElectricCar, (RearSlot, null), (FrontSlot, Motor)).Operable);
        Assert.True(Fitted(ElectricCar, (FrontSlot, Motor)).Operable);
        // A battery can be out: it goes nowhere, but for want of charge.
        Assert.True(Fitted(ElectricCar, (BatterySlot, null)).Operable);

        var none = Fitted(ElectricCar, (RearSlot, null), (Cars.WheelSlot, null));
        Assert.False(none.Operable);
        Assert.Equal([Cars.WheelSlot, RearSlot, FrontSlot], none.Missing.Select(s => s.Id));
        Assert.Equal(["Wheels", $"{RearSlot} or {FrontSlot}"], VehicleSystem.Lacks(none));
    }

    [Fact]
    public void WellMadeOnesHaveNoProblemNorHasOneThatComesWithoutAMotor()
    {
        Assert.Null(SteamCar.Problem());
        Assert.Null(ElectricCar.Problem());
        Assert.Null((ElectricCar with { Slots = [.. ElectricCar.Slots.Select(s => s with { Stock = s.Id == RearSlot ? null : s.Stock })] }).Problem());
    }

    static VehicleDefinition Steamed(SteamPlant plant) => SteamCar with { Power = SteamCar.Power with { Steam = plant } };

    static VehicleDefinition Geared(float front, bool driven, float power = 20000) => Cars.CarDefinition with
    {
        Slots = [], Power = VehiclePower.Engine(power), Wheels = [.. Cars.Wheels().Select(w => w.Mount.Z > 0 ? w with { Driven = driven, Watts = front } : w)],
    };

    static VehicleDefinition Slotted(string slot, Func<SlotDefinition, SlotDefinition> change) =>
        ElectricCar with { Slots = [.. ElectricCar.Slots.Select(s => s.Id == slot ? change(s) : s)] };

    public static TheoryData<string, VehicleDefinition> Broken => new()
    {
        { "steam and electric", SteamCar with { Power = SteamCar.Power with { Generates = 0, Electric = new ElectricDrive() } } },
        { "steam by hand", Cars.CartDefinition with { Power = VehiclePower.Manual() with { Steam = Plant } } },
        { "electric by hand", Cars.CartDefinition with { Power = VehiclePower.Manual() with { Electric = new ElectricDrive() } } },
        { "an electric one with a generator", ElectricCar with { Power = ElectricCar.Power with { Generates = 4 } } },
        { "a steam engine that burns fuel", SteamCar with { Burn = 5 } },
        { "an electric drive that burns fuel", ElectricCar with { Burn = 5 } },
        { "a plant that uses no water", Steamed(Plant with { Water = 0 }) },
        { "a plant that idles at more than its full use", Steamed(Plant with { CarbonIdle = 1.1f }) },
        { "a plant that is never hot", Steamed(Plant with { HeatSeconds = 0 }) },
        { "a plant that never cools", Steamed(Plant with { CoolSeconds = float.PositiveInfinity }) },
        { "a plant without a beat", Steamed(Plant with { Beats = 0 }) },
        { "a drive that gives nothing", ElectricCar with { Power = ElectricCar.Power with { Electric = new ElectricDrive { Efficiency = 0 } } } },
        { "a drive that gives more than it takes", ElectricCar with { Power = ElectricCar.Power with { Electric = new ElectricDrive { Efficiency = 1.1f } } } },
        { "a chassis' own water", SteamCar with { WaterCapacity = 10 } },
        { "a chassis' own carbon", SteamCar with { CarbonCapacity = 10 } },
        { "a chassis' own battery", ElectricCar with { BatteryCapacity = 10 } },
        { "a chassis' own charge rate", ElectricCar with { ChargeRate = 10 } },
        { "a motor at a wheel that isn't driven", Geared(1000, driven: false) },
        { "a motor that takes power", Geared(-1000, driven: true) },
        { "motors of more than the vehicle's power", Geared(15000, driven: true) },
        { "one of several slots that is required", Slotted(RearSlot, s => s with { Required = true }) },
        { "one of several slots without their name", Slotted(RearSlot, s => s with { OneOf = " " }) },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public void AWronglyMadeOneIsRefusedWithAMessage(string wrong, VehicleDefinition d) => Assert.False(string.IsNullOrWhiteSpace(d.Problem()), wrong);

    public static TheoryData<string, ComponentDefinition> BrokenParts => new()
    {
        { "water and carbon", WaterTank with { Carbon = 1 } },
        { "water and fuel", WaterTank with { Fuel = 1 } },
        { "carbon and fuel cargo", Bunker with { FuelCargo = 1 } },
        { "charge and water", Battery with { Water = 1 } },
        { "less than no water", WaterTank with { Water = -1 } },
        { "endless carbon", Bunker with { Carbon = float.PositiveInfinity } },
        { "no number of charge", Battery with { Battery = float.NaN } },
        { "a charge rate without a battery", Motor with { ChargeRate = 10 } },
        { "a charge rate below none", Battery with { ChargeRate = -1 } },
        { "a slot of its own that is one of several", Motor with { Slots = [new SlotDefinition("a") { Kind = "upgrade", OneOf = "a" }] } },
    };

    [Theory]
    [MemberData(nameof(BrokenParts))]
    public void AWronglyMadePartIsRefusedWithAMessage(string wrong, ComponentDefinition part)
    {
        Assert.Null((part with { Water = 0, Carbon = 0, Battery = 0, ChargeRate = 0, Fuel = 0, FuelCargo = 0, Slots = [] }).Problem());
        Assert.False(string.IsNullOrWhiteSpace(part.Problem()), wrong);
    }

    [Fact]
    public void OnlyADirectEnginesSoundMayStandStill()
    {
        Assert.NotNull(new EngineSoundDefinition(0, 600).Problem());
        Assert.Null((new EngineSoundDefinition(0, 600) with { Direct = 3 }).Problem());
        Assert.NotNull((new EngineSoundDefinition(100, 600) with { Direct = -1 }).Problem());
    }

    /// <summary>
    /// The game's water and carbon fill stores from the start; a mod's items of each kind beside them, each once.
    /// </summary>
    [Fact]
    public void AModsItemsOfASupplyAreTakenOnceEach()
    {
        var mod = new VehicleFrameworkMod();
        Assert.Equal([VehicleFrameworkMod.GameWater], mod.Supplies(Supply.Water).Keys);
        Assert.Equal([VehicleFrameworkMod.GameCarbon], mod.Supplies(Supply.Carbon).Keys);
        mod.AddSupply(Supply.Water, "barrel", 50);
        // What holds one kind may hold another as well.
        mod.AddSupply(Supply.Carbon, "barrel", 20);
        mod.AddFuel("can", 20);

        Assert.Equal((50f, 20f, 20f), (mod.Supplies(Supply.Water)["barrel"], mod.Supplies(Supply.Carbon)["barrel"], mod.Supplies(Supply.Fuel)["can"]));
        Assert.Same(mod.Fuels, mod.Supplies(Supply.Fuel));
        Assert.Throws<InvalidOperationException>(() => mod.AddSupply(Supply.Water, "barrel", 10));
        Assert.Throws<InvalidOperationException>(() => mod.AddSupply(Supply.Fuel, "can", 10));
        Assert.Throws<ArgumentException>(() => mod.AddSupply(Supply.Carbon, " ", 10));
        foreach (float none in (float[])[0, -1, float.NaN, float.PositiveInfinity])
            Assert.Throws<ArgumentException>(() => mod.AddSupply(Supply.Carbon, "sack", none));
    }
}
