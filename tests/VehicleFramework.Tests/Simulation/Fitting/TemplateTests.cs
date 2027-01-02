using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Templates: the names a vehicle has (the built-in bare and stock, then the mod's), what is wrong with a mod's, a vehicle spawned with one
/// and one refitted to one (the whole fit replaced, not under way).
/// </summary>
public class TemplateTests
{
    const string Templated = "test-templated";

    static readonly VehicleTemplate Tuned = new("tuned")
    {
        Components = new Dictionary<string, ComponentDefinition>
        {
            [TestVehicles.EngineSlot] = TestVehicles.TunedEngine, [TestVehicles.UpgradeSlot1] = TestVehicles.Boost,
            [TestVehicles.WheelSlot] = TestVehicles.SmallWheels, [TestVehicles.RackSlot] = TestVehicles.Rack,
        },
    };

    static VehicleDefinition Car(params VehicleTemplate[] templates) => TestVehicles.CarDefinition with { Id = Templated, Templates = templates };

    static Dictionary<string, VehicleDefinition> Definitions() => new(TestVehicles.All) { [Templated] = Car(Tuned) };

    static Dictionary<string, string> Ids(IReadOnlyDictionary<string, ComponentDefinition> components) => components.ToDictionary(c => c.Key, c => c.Value.Id);

    [Fact]
    public void AVehicleHasBareAndStockThenTheModsAndOneWithoutSlotsOnlyStock()
    {
        var car = Car(Tuned);

        Assert.Equal([VehicleTemplate.Bare, VehicleTemplate.Stock, "tuned"], car.TemplateNames);
        Assert.Equal([VehicleTemplate.Stock], (TestVehicles.CarDefinition with { Slots = [] }).TemplateNames);
        Assert.Empty(car.Template("BARE")!);
        Assert.Equal(Ids(car.Stocked.Installed), Ids(car.Template("stock")!));
        Assert.Equal(Ids(Tuned.Components), Ids(car.Template("Tuned")!));
        Assert.Null(car.Template("missing"));
        Assert.Null(car.Problem());
    }

    [Fact]
    public void AModsTemplateIsRefusedForItsNameOrForWhatItsSlotsDontTake()
    {
        Assert.NotNull(Car(Tuned with { Name = "stock" }).Problem());
        Assert.NotNull(Car(Tuned, Tuned with { Name = "TUNED" }).Problem());
        Assert.NotNull(Car(Tuned with { Name = "two words" }).Problem());
        Assert.NotNull(Car(Tuned with { Name = "a:b" }).Problem());
        Assert.NotNull(Car(new VehicleTemplate("wrong") { Components = new Dictionary<string, ComponentDefinition> { [TestVehicles.EngineSlot] = TestVehicles.Rack } }).Problem());
        Assert.NotNull(Car(new VehicleTemplate("nowhere") { Components = new Dictionary<string, ComponentDefinition> { ["no-such-slot"] = TestVehicles.Rack } }).Problem());
        // An upgrade with no engine to take it.
        Assert.NotNull(Car(new VehicleTemplate("loose") { Components = new Dictionary<string, ComponentDefinition> { [TestVehicles.UpgradeSlot1] = TestVehicles.Boost } }).Problem());
        Assert.NotNull((TestVehicles.CarDefinition with { Slots = [], Power = VehiclePower.Engine(1000), Templates = [new VehicleTemplate("empty")] }).Problem());
    }

    [Fact]
    public void AVehicleSpawnedWithATemplateHasItsComponentsAsItemsAndItsUpgradesTuneItsEngine()
    {
        using var sim = new SimWorld(definitions: Definitions());
        var spawned = sim.Vehicles.Spawn(sim.World, Templated, new Vector3(0, SimWorld.Ground, 0), 0, Ids(Tuned.Components));
        var car = sim.Get(spawned);
        sim.Run(2);

        Assert.Equal(Ids(Tuned.Components), Ids(car.Definition.Installed));
        Assert.Equal(Tuned.Components.Keys.Order(), car.Components.Items.Select(i => i.Section).Order());
        Assert.Equal(TestVehicles.TunedEngine.Watts * 1.5f, car.Definition.Power.Watts, 1);
    }

    [Fact]
    public void ARefitReplacesTheWholeFitAndAVehicleUnderWayIsRefused()
    {
        using var sim = new SimWorld(definitions: Definitions());
        var car = sim.Get(sim.Spawn(Templated));

        sim.Send(tick => new RefitVehicle(car.Id, Ids(Tuned.Components)) { Tick = tick });
        sim.Run(1);
        Assert.Equal(Ids(Tuned.Components), Ids(car.Definition.Installed));
        Assert.Equal(Tuned.Components.Count, car.Components.Items.Count);
        Assert.Equal(0, sim.World.GroundItems.Count);

        sim.Send(tick => new RefitVehicle(car.Id, new Dictionary<string, string>()) { Tick = tick });
        sim.Run(1);
        Assert.Empty(car.Definition.Installed);
        Assert.False(car.Definition.Operable);

        sim.Send(tick => new RefitVehicle(car.Id, Ids(car.Definition.Bare.Template(VehicleTemplate.Stock)!)) { Tick = tick });
        sim.Run(1);
        Assert.True(sim.Seat(car.Id, sim.AddCharacter(-20, 0)));
        sim.RunSeconds(2);
        sim.Vehicles.DriveTo(car.Id, car.Position + car.Forward * 3000);
        sim.RunSeconds(4);
        sim.World.TakeMessages();
        sim.Send(tick => new RefitVehicle(car.Id, Ids(Tuned.Components)) { Tick = tick });
        sim.Run(1);

        Assert.NotEmpty(sim.World.TakeMessages());
        Assert.Equal(TestVehicles.WeakEngine.Id, car.Definition.Installed[TestVehicles.EngineSlot].Id);
    }
}
