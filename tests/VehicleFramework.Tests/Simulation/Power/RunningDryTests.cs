using System.Numerics;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle out of anything it runs on, whatever that is: fuel, a steam engine's water or carbon, an electric drive's charge.
/// </summary>
public class RunningDryTests
{
    const string FuelHeli = "test-fuel-heli", ElectricHeli = "test-electric-heli";

    static readonly VehicleDefinition[] s_helis =
    [
        TestVehicles.HeliDefinition with { Id = FuelHeli, Burn = 40, FuelCapacity = 100 },
        TestVehicles.HeliDefinition with
        {
            Id = ElectricHeli, Power = TestVehicles.HeliDefinition.Power with { Electric = new ElectricDrive() },
            Slots = [.. ElectricCar.Slots.Where(s => s.Id == BatterySlot)],
        },
    ];

    /// <summary>
    /// It uses the last of it on its way, then stops with its order dropped; it is told what it lacks, then and at every order until it has some again.
    /// </summary>
    [Theory]
    [InlineData(FuelTests.FuelCar, FuelPool.Tanks, "{1} can't move: it is out of fuel.")]
    [InlineData(Steam, FuelPool.Water, "{1} can't move: it is out of water.")]
    [InlineData(Steam, FuelPool.Carbon, "{1} can't move: it is out of carbon.")]
    [InlineData(Electric, FuelPool.Battery, "{1} can't move: its battery is empty.")]
    public void ItStopsIsRefusedOrdersAndSaysWhatItLacks(string definition, FuelPool pool, string text)
    {
        using var sim = World();
        var (v, driver) = Manned(sim, definition);
        if (v.Boiler is not null) Heat(sim, v);
        var feed = Enumerable.Range(0, v.Definition.Feeds).Select(v.Definition.Feed).Single(f => f.Pool == pool);
        Fill(sim, v, pool, feed.Full * 5 / 3600);
        Order(sim, Ahead(v, 100000), driver);
        sim.RunClick();
        sim.Run(1);
        Assert.NotNull(v.Route.Goal);
        sim.World.TakeMessages();

        for (int tick = 0; tick < 1800 && !v.Dry; tick++) sim.Run(1);
        sim.Run(1);

        Assert.Equal((true, pool, false), (v.Dry, v.Lacking, v.EngineOn));
        Assert.Equal(0, FuelTanks.Total(v, pool));
        Assert.Null(v.Route.Goal);
        Assert.Contains(Text(text, v), sim.World.TakeMessages());
        sim.RunSeconds(5);
        var at = v.Position;
        Order(sim, Ahead(v, 1000), driver);
        sim.RunSeconds(1);
        Assert.Null(v.Route.Goal);
        Assert.Contains(Text(text, v), sim.World.TakeMessages());
        Assert.True(Vector3.Distance(at, v.Position) < 1);

        Fill(sim, v, pool, FuelTanks.Capacity(v.Definition, pool) / 2);
        if (v.Boiler is not null) Heat(sim, v);
        Order(sim, Ahead(v, 1000), driver);
        sim.RunSeconds(3);
        Assert.True(v.GroundSpeed > 5, $"goes at {v.GroundSpeed}");
    }

    /// <summary>
    /// A cheat: it uses nothing and needs nothing, but a boiler still has to heat up.
    /// </summary>
    [Theory]
    [InlineData(FuelTests.FuelCar)]
    [InlineData(Steam)]
    [InlineData(Electric)]
    public void WithFreeFuelItGoesOnEmptyStores(string definition)
    {
        using var sim = World();
        var (v, driver) = Manned(sim, definition);
        sim.Cheat(VehicleCheat.FreeFuel, true);
        foreach (var feed in v.Feeds) Fill(sim, v, feed.Pool, 0);
        Order(sim, Ahead(v, 2000), driver);
        sim.RunSeconds(2);
        Assert.Equal(v.Boiler is null, v.EngineRuns);
        sim.RunSeconds(v.Boiler is null ? 3 : Plant.HeatSeconds + 3);

        Assert.True(v.GroundSpeed > 10, $"goes at {v.GroundSpeed}");
        Assert.All(v.Feeds, f => Assert.Equal((0f, 0f), (f.Burn, FuelTanks.Total(v, f.Pool))));

        sim.Cheat(VehicleCheat.FreeFuel, false);
        sim.Run(2);
        Assert.Equal((true, false), (v.Dry, v.EngineOn));
    }

    [Theory]
    [InlineData(FuelHeli, FuelPool.Tanks)]
    [InlineData(ElectricHeli, FuelPool.Battery)]
    public void AHelicopterInTheAirComesDown(string definition, FuelPool pool)
    {
        using var sim = World(more: s_helis);
        var (heli, driver) = Manned(sim, definition);
        sim.RunSeconds(1);
        float ground = heli.Position.Y;
        Order(sim, Ahead(heli, 3000), driver);
        sim.RunSeconds(15);
        Assert.True(heli.Airborne && heli.Position.Y > ground + 30, $"at {heli.Position.Y}");

        Fill(sim, heli, pool, 0);
        sim.RunSeconds(40);

        Assert.False(heli.Airborne);
        Assert.True(heli.Position.Y < ground + 10, $"at {heli.Position.Y}");
        Assert.False(heli.EngineOn);
    }
}
