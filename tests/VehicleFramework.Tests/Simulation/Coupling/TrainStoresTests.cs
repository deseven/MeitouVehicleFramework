using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.Carrying;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What each vehicle of a train carries stays its own (user): a boiler doesn't draw from the tender behind it, whose water and carbon characters carry over by
/// hand.
/// </summary>
public class TrainStoresTests
{
    const string Engine = "test-steam-puller", Behind = "test-towed-tender";

    static readonly VehicleDefinition Puller = SteamCar with { Id = Engine, Name = Engine, Hitch = TestTrailers.TowableDefinition.Hitch };
    static readonly VehicleDefinition Towed = TestTrailers.TowableDefinition with
    {
        Id = Behind, Name = Behind, Slots = [.. TestTrailers.TowableDefinition.Slots, Holding(WaterSlot, GivingTank), Holding(CarbonSlot, GivingBunker)],
    };

    [Theory]
    [InlineData(FuelPool.Water)]
    [InlineData(FuelPool.Carbon)]
    public void AnEngineRunsDryBeforeAFullTenderUntilSomebodyCarriesItOver(FuelPool pool)
    {
        using var sim = Depot(more: [Puller, Towed]);
        var (engine, all, _) = TestTrailers.Train(sim, Engine, Behind);
        Fill(sim, engine, pool, 0);
        Heat(sim, engine);
        sim.RunSeconds(5);
        Assert.Equal((0, Given), (FuelTanks.Total(engine, pool), FuelTanks.Total(all[0], pool)));
        Assert.NotNull(engine.Lacking);

        var worker = Worker(sim, engine);
        Ask(sim, engine, pool, worker);
        Work(sim, pool);
        Assert.True(FuelTanks.Total(engine, pool) > 0 && FuelTanks.Total(all[0], pool) < Given);
        Assert.True(all[0].Towed && engine.Lacking is null);
    }
}
