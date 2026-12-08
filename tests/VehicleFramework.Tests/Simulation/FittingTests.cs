using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Components with slots of their own (an engine's upgrades): the vehicle has those slots while the component is installed, what is
/// fitted there tunes it, and goes out with it.
/// </summary>
public class FittingTests
{
    static Vehicle TunedCar(SimWorld sim)
    {
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        sim.Fit(car.Id, TestVehicles.EngineSlot, TestVehicles.TunedEngine);
        return car;
    }

    [Fact]
    public void AnInstalledComponentsSlotsAreTheVehiclesUntilItIsTakenOut()
    {
        using var sim = new SimWorld();
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        Assert.DoesNotContain(car.Definition.AllSlots, s => s.Id == TestVehicles.UpgradeSlot1);

        sim.Fit(car.Id, TestVehicles.EngineSlot, TestVehicles.TunedEngine);
        Assert.Contains(car.Definition.AllSlots, s => s.Id == TestVehicles.UpgradeSlot1 && s.Host == TestVehicles.EngineSlot);
        Assert.Contains(VehicleComponents.Sections(car.Definition), s => s.Name == TestVehicles.UpgradeSlot2);

        sim.Fit(car.Id, TestVehicles.EngineSlot, null);
        Assert.DoesNotContain(car.Definition.AllSlots, s => s.Id == TestVehicles.UpgradeSlot1);
    }

    [Fact]
    public void AFittingTunesItsComponent()
    {
        using var sim = new SimWorld();
        var car = TunedCar(sim);
        float mass = car.Definition.Mass;

        sim.Fit(car.Id, TestVehicles.UpgradeSlot1, TestVehicles.Boost);

        Assert.Equal(TestVehicles.WeakWatts * 1.5f, car.Definition.Power.Watts, 1);
        Assert.Equal(mass + TestVehicles.Boost.Weight, car.Definition.Mass, 1);
        Assert.Same(TestVehicles.TunedEngine, car.Definition.Installed[TestVehicles.EngineSlot]);
    }

    [Fact]
    public void AComponentsOwnRuleRefusesASecondOfAKind()
    {
        using var sim = new SimWorld();
        var car = TunedCar(sim);
        sim.Fit(car.Id, TestVehicles.UpgradeSlot1, TestVehicles.Boost);

        Assert.NotNull(car.Definition.Refusal(TestVehicles.UpgradeSlot2, TestVehicles.Boost));
        Assert.Null(car.Definition.Refusal(TestVehicles.UpgradeSlot2, TestVehicles.Filter));
        Assert.Null(car.Definition.Refusal(TestVehicles.UpgradeSlot1, TestVehicles.Boost));

        sim.Fit(car.Id, TestVehicles.UpgradeSlot2, TestVehicles.Boost);
        Assert.False(car.Definition.Installed.ContainsKey(TestVehicles.UpgradeSlot2));
        Assert.Null(VehicleComponents.In(car.Components, TestVehicles.UpgradeSlot2));
        Assert.Equal(1, sim.World.GroundItems.Count);
    }

    [Fact]
    public void FittingsGoOutWithTheirComponentAndStayWhenAnotherThatTakesThemReplacesIt()
    {
        using var sim = new SimWorld();
        var car = TunedCar(sim);
        sim.Fit(car.Id, TestVehicles.UpgradeSlot1, TestVehicles.Boost);
        sim.Fit(car.Id, TestVehicles.UpgradeSlot2, TestVehicles.Filter);

        sim.Fit(car.Id, TestVehicles.EngineSlot, TestVehicles.OtherTunedEngine);
        Assert.Same(TestVehicles.Boost, car.Definition.Installed[TestVehicles.UpgradeSlot1]);
        Assert.Equal(TestVehicles.StrongWatts * 1.5f, car.Definition.Power.Watts, 1);
        Assert.Equal(0, sim.World.GroundItems.Count);

        sim.Fit(car.Id, TestVehicles.EngineSlot, TestVehicles.StrongEngine);
        Assert.Equal(2, sim.World.GroundItems.Count);
        Assert.Single(car.Components.Items, i => i.Section != TestVehicles.WheelSlot);
        Assert.DoesNotContain(car.Definition.Installed.Keys, k => k.Contains('/'));
    }

    [Fact]
    public void FittingsComeBackFromASave()
    {
        byte[] save;
        float watts;
        using (var sim = new SimWorld())
        {
            var car = TunedCar(sim);
            sim.Fit(car.Id, TestVehicles.UpgradeSlot2, TestVehicles.Boost);
            watts = car.Definition.Power.Watts;
            save = sim.Save();
        }

        using var loaded = new SimWorld(save: save);
        var back = loaded.Vehicles.All.Single();
        Assert.Same(TestVehicles.Boost, back.Definition.Installed[TestVehicles.UpgradeSlot2]);
        Assert.Equal(TestVehicles.Boost.Id, VehicleComponents.In(back.Components, TestVehicles.UpgradeSlot2)?.Record);
        Assert.Equal(watts, back.Definition.Power.Watts);
    }

    [Fact]
    public void AComponentsSlotIsNeverRequiredNorStocked()
    {
        var slot = new SlotDefinition("up") { Kind = "upgrade" };

        Assert.Null((TestVehicles.TunedEngine with { Slots = [slot] }).Problem());
        Assert.NotNull((TestVehicles.TunedEngine with { Slots = [slot with { Required = true }] }).Problem());
        Assert.NotNull((TestVehicles.TunedEngine with { Slots = [slot with { Stock = TestVehicles.Filter }] }).Problem());
        Assert.NotNull((TestVehicles.TunedEngine with { Slots = [slot, slot] }).Problem());
        Assert.NotNull((TestVehicles.TunedEngine with { Slots = [slot with { Id = "a/b" }] }).Problem());
    }
}
