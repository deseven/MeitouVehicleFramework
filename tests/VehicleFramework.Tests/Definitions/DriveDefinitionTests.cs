using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestDrives;
using Cars = VehicleFramework.Tests.Simulation.TestVehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// What vehicles driven by fuel, steam and electricity are made of: their stores, each its item's charges; what their engines work on; slots of
/// which one is enough; and what fills their stores.
/// </summary>
public class DriveDefinitionTests
{
    static readonly ComponentDefinition Tank = Cars.Rack with { Id = "fuel-tank", Fuel = 40 };
    static readonly ComponentDefinition TransportTank = Tank with { Id = "fuel-cargo-tank", Fuel = 0, FuelCargo = 150 };
    static readonly VehicleDefinition BurningCar = FuelTests.FuelCarDefinition;

    static VehicleDefinition Fitted(VehicleDefinition d, params (string Slot, ComponentDefinition? Part)[] parts)
    {
        var installed = new Dictionary<string, ComponentDefinition>(d.Stocked.Installed);
        foreach (var (slot, part) in parts)
            if (part is null) installed.Remove(slot);
            else installed[slot] = part;
        return d.WithInstalled(installed);
    }

    /// <summary>
    /// What is worked out of a vehicle's mass as a design takes its stores full.
    /// </summary>
    [Fact]
    public void StoresAreItsComponentsSummedAndTheirFullWeightIsInTheDesignMass()
    {
        var steam = SteamCar.Stocked;
        Assert.Equal((Water, Carbon, 0f, 0f), (steam.WaterCapacity, steam.CarbonCapacity, steam.BatteryCapacity, steam.FuelCapacity));
        Assert.Equal(steam.Mass + steam.DesignLoad + Water * VehicleDefinition.WaterDensity + Carbon, steam.DesignMass, 0.01f);

        var electric = Fitted(ElectricCar, (SecondSlot, SmallBattery));
        Assert.Equal((Charge + SecondCharge, Battery.ChargeRate + SmallBattery.ChargeRate), (electric.BatteryCapacity, electric.ChargeRate));
        Assert.Equal(electric.Mass + electric.DesignLoad, electric.DesignMass, 0.01f);

        var (plain, tanked) = (Fitted(BurningCar, (Cars.RackSlot, null)), Fitted(BurningCar, (Cars.RackSlot, Tank)));
        Assert.Equal(plain.FuelCapacity + Tank.Fuel, tanked.FuelCapacity);
        Assert.Equal(plain.DesignMass + Tank.Weight + Tank.Fuel * VehicleDefinition.FuelDensity, tanked.DesignMass, 0.01f);
    }

    /// <summary>
    /// A tank for transport is never used, and a battery has no switches, whatever its component says.
    /// </summary>
    [Fact]
    public void AStoresSwitchesStartAsItsComponentSays()
    {
        static FuelTap Default(VehicleDefinition d, string slot, ComponentDefinition part) => Fitted(d, (slot, part)).FuelSlots.Single(s => s.Slot == slot).Default;

        Assert.Equal(new FuelTap(Use: true, Gives: false, Takes: true), Default(BurningCar, Cars.RackSlot, Tank));
        Assert.Equal(new FuelTap(Use: false, Gives: true, Takes: false), Default(SteamCar, WaterSlot, WaterTank with { FuelUsed = false, FuelGives = true, FuelTakes = false }));
        Assert.Equal(new FuelTap(Use: false, Gives: true, Takes: true), Default(BurningCar, Cars.RackSlot, TransportTank with { FuelGives = true }));
        Assert.Equal(FuelTanks.BatteryTap, Default(ElectricCar, BatterySlot, Battery with { FuelUsed = false, FuelGives = true }));
    }

    [Fact]
    public void ANewStoresItemIsFull()
    {
        ComponentDefinition[] parts = [Tank, TransportTank, WaterTank, Bunker, Battery, Motor];
        var items = parts.Select(c => SimWorld.Records(parts).Create(c.Id)!).ToList();

        // What holds nothing keeps one charge, as any item.
        Assert.Equal([40, 150, Water, Carbon, Charge, 1], items.Select(i => i.Charges));
        Assert.Equal(items.Select(i => i.Charges), items.Select(i => i.MaxCharges));
    }

    static (FuelPool, float)[] Feeds(VehicleDefinition d) => [.. Enumerable.Range(0, d.Feeds).Select(d.Feed).Select(f => (f.Pool, f.Full))];

    /// <summary>
    /// Water and carbon go by the kilowatt, charge by what the motors take, more than they give; each by the chassis' own multiplier.
    /// </summary>
    [Fact]
    public void AnEngineWorksOnWhatItsKindUses()
    {
        Assert.Empty(Feeds(Cars.CarDefinition.Stocked));
        Assert.Empty(Feeds(Cars.CartDefinition with { Burn = 5 }));
        Assert.Equal([(FuelPool.Tanks, FuelTests.Burn)], Feeds(BurningCar.Stocked));
        Assert.Equal([(FuelPool.Water, Plant.Water * Watts / 1000), (FuelPool.Carbon, Plant.Carbon * Watts / 1000)], Feeds(SteamCar.Stocked));

        var (one, both) = (Assert.Single(Feeds(ElectricCar.Stocked)), Assert.Single(Feeds(Fitted(ElectricCar, (FrontSlot, Motor)))));
        Assert.Equal(FuelPool.Battery, one.Item1);
        Assert.True(one.Item2 > Watts / 1000, $"{one.Item2} kW for {Watts} W at the wheels");
        Assert.Equal(2 * one.Item2, both.Item2, 1e-3f);

        foreach (var d in (VehicleDefinition[])[BurningCar.Stocked, SteamCar.Stocked, ElectricCar.Stocked])
            Assert.Equal(Feeds(d).Select(f => (f.Item1, 1.5f * f.Item2)), Feeds(d with { FuelUse = 1.5f }));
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
        Assert.Equal(["Wheels", $"{RearSlot} or {FrontSlot}"], VehicleSystem.Lacks(none));
    }

    /// <summary>
    /// The game's water and carbon fill stores from the start; a mod's items of each kind beside them, each once, and one item may be of two kinds.
    /// </summary>
    [Fact]
    public void AModsItemsOfASupplyAreTakenOnceEach()
    {
        var mod = new VehicleFrameworkMod();
        Assert.Equal([VehicleFrameworkMod.GameWater], mod.Supplies(Supply.Water).Keys);
        Assert.Equal([VehicleFrameworkMod.GameCarbon], mod.Supplies(Supply.Carbon).Keys);
        mod.AddSupply(Supply.Water, "barrel", 50);
        mod.AddSupply(Supply.Carbon, "barrel", 20);
        mod.AddFuel("can", 20);

        Assert.Equal((50f, 20f, 20f), (mod.Supplies(Supply.Water)["barrel"], mod.Supplies(Supply.Carbon)["barrel"], mod.Supplies(Supply.Fuel)["can"]));
        Assert.Throws<InvalidOperationException>(() => mod.AddSupply(Supply.Water, "barrel", 10));
        Assert.Throws<InvalidOperationException>(() => mod.AddSupply(Supply.Fuel, "can", 10));
        Assert.Throws<ArgumentException>(() => mod.AddSupply(Supply.Carbon, "sack", float.NaN));
    }
}
