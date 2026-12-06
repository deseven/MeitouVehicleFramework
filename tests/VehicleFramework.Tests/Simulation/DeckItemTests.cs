using System.Numerics;
using Meitou.Simulation.Items;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What lies on a closed deck rides with it (<see cref="VehicleCargo"/>), and a ramp that hangs short of the ground leaves the deck closed
/// (<see cref="VehicleRamps.DeckOpen(Vehicle)"/>), with the warning a definition whose ramp cannot reach level ground gets.
/// </summary>
public class DeckItemTests
{
    static Vector3 Local(Vehicle v, Vector3 world) => Vector3.Transform(world - v.Position, Quaternion.Conjugate(v.Rotation));

    static GroundItem Lying(SimWorld sim, string record) => sim.World.GroundItems.All.Single(i => i.Item.Record == record);

    /// <summary>
    /// The hold truck with its ramp lowered only a little: at its longest stretch the plate ends far over level ground.
    /// </summary>
    static readonly VehicleDefinition ShortRampTruck = TestVehicles.HoldTruckDefinition with
    {
        Id = "test-short-ramp-truck",
        Ramp = TestVehicles.HoldTruckDefinition.Ramp! with { Lowered = 0.1f },
    };

    [Fact]
    public void AnItemInTheHoldRidesWithTheDrivingTruckAndOneOnTheGroundStaysWhereItLies()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldTruck);
        sim.RunSeconds(2);
        var truck = sim.Get(id);
        sim.World.GroundItems.Drop(new ItemInstance { Record = "hold-item" }, DeckLevelTests.World(truck, DeckLevelTests.InHold), 0);
        var ground = truck.Position with { Y = SimWorld.Ground } + new Vector3(-60, 0, 0);
        sim.World.GroundItems.Drop(new ItemInstance { Record = "ground-item" }, ground, 0);

        var driver = sim.AddCharacter(-40, 0);
        Assert.True(sim.Seat(id, driver));
        sim.Vehicles.DriveTo(id, new Vector3(0, SimWorld.Ground, 3000));
        sim.RunSeconds(4);
        Assert.True(truck.GroundSpeed > 20, $"the truck is not under way ({truck.GroundSpeed:0.0})");

        var held = Local(truck, Lying(sim, "hold-item").Position);
        Assert.True(Vector3.Distance(held, DeckLevelTests.InHold) < 0.5f, $"the item in the hold lies at {held}, not {DeckLevelTests.InHold}");
        Assert.Equal(ground, Lying(sim, "ground-item").Position);
    }

    [Fact]
    public void ARampHangingShortOfTheGroundLeavesTheDeckClosedAndItsPassengerAboard()
    {
        using var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [ShortRampTruck.Id] = ShortRampTruck });
        var id = sim.Spawn(ShortRampTruck.Id);
        sim.RunSeconds(2);
        var who = DeckLevelTests.Aboard(sim, id, DeckLevelTests.OnDeck);
        var driver = sim.AddCharacter(-40, 0);
        Assert.True(sim.Seat(id, driver));

        sim.Send(tick => new RampOrder(id, true) { Tick = tick });
        sim.RunSeconds(ShortRampTruck.Ramp!.Seconds + 1);

        var truck = sim.Get(id);
        Assert.True(truck.RampDown && truck.RampLowered >= 1, $"the ramp is not down (down {truck.RampDown}, lowered {truck.RampLowered:0.00}, speed {truck.Speed:0.00})");
        Assert.True(truck.RampShort, "the ramp was not found short");
        Assert.False(VehicleRamps.DeckOpen(truck));
        Assert.NotNull(DeckLevelTests.Cold(sim, who).Deck);
    }

    [Fact]
    public void ADefinitionWhoseRampCannotReachLevelGroundIsWarnedAndTheTestVehiclesAreNot()
    {
        Assert.NotNull(ShortRampTruck.RampWarning());
        Assert.Null(TestVehicles.HoldTruckDefinition.RampWarning());
        Assert.Null(TestVehicles.HoldAirshipDefinition.RampWarning());
        Assert.Null(TestVehicles.DeckTruckDefinition.RampWarning());
    }
}
