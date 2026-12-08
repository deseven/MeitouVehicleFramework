using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle whose engine does not move what is fitted (<see cref="VehicleDefinition.Powerless"/>) takes no order to move, however it
/// comes, and one that has the power makes the top speed it is given.
/// </summary>
public class PowerlessTests
{
    const string Dragger = "test-dragger", Runner = "test-runner", LadenHeli = "test-laden-heli";

    /// <summary>
    /// Wheels whose running gear takes all the engine gives.
    /// </summary>
    static readonly ComponentDefinition DragWheels = TestVehicles.SmallWheels with
    {
        Id = "test-wheels-drag", Name = "Drag wheels", Apply = d => d with { Power = d.Power with { Watts = 1 } },
    };

    /// <summary>
    /// The car with its top speed worked out of its power, stock on <paramref name="wheels"/>. Its body's drag is under the
    /// figure its speed is worked out with, so its power would take it past that speed: what it settles at is its driver's doing.
    /// </summary>
    static VehicleDefinition Car(string id, ComponentDefinition wheels, float resistance = 0.18f) => TestVehicles.CarDefinition with
    {
        Id = id, Resistance = resistance, Drag = 0.8f * resistance, DesignLoad = 80,
        Slots = [.. TestVehicles.CarDefinition.Slots.Select(s => s.Id == TestVehicles.WheelSlot ? s with { Stock = wheels } : s)],
    };

    /// <summary>
    /// The helicopter fitted for more than its engine lifts: with its pilot alone it would leave the ground.
    /// </summary>
    static readonly VehicleDefinition Laden = TestVehicles.HeliDefinition with { Id = LadenHeli, Resistance = 0.2f, DesignLoad = 800 };

    static SimWorld World(params VehicleDefinition[] more) =>
        new(definitions: TestVehicles.All.Values.Concat(more).ToDictionary(d => d.Id));

    static Vector3 Ahead(Vehicle v, float far) => v.Position + v.Forward * far;

    [Fact]
    public void AMoveOrderToOneWhoseEngineMovesNothingIsRefusedAndItStaysParked()
    {
        using var sim = World(Car(Dragger, DragWheels));
        var car = sim.Get(sim.Spawn(Dragger));
        var driver = sim.AddCharacter(-20, 0);
        Assert.True(car.Definition.Operable && car.Definition.Powerless);
        Assert.True(sim.Seat(car.Id, driver));
        sim.RunSeconds(2);

        var start = car.Position;
        sim.Send(tick => new MoveOrder([driver], Ahead(car, 500)) { Tick = tick });
        sim.Run(2);
        Assert.Null(car.Route.Goal);
        Assert.Null(car.Route.Final);

        sim.RunSeconds(6);
        Assert.Equal(driver, car.Driver);
        Assert.True(car.Held, "not parked");
        Assert.True(Vector3.Distance(start, car.Position) < 1, $"moved {Vector3.Distance(start, car.Position)}");
    }

    [Fact]
    public void AGoalGivenItAnyOtherWayIsDropped()
    {
        using var sim = World(Car(Dragger, DragWheels));
        var car = sim.Get(sim.Spawn(Dragger));
        Assert.True(sim.Seat(car.Id, sim.AddCharacter(-20, 0)));
        sim.RunSeconds(2);

        sim.Vehicles.DriveTo(car.Id, Ahead(car, 500));
        sim.Run(2);

        Assert.Null(car.Route.Goal);
        Assert.Null(car.Route.Final);
    }

    [Fact]
    public void OnWheelsThatLeaveItsPowerItDrives()
    {
        using var sim = World(Car(Dragger, DragWheels));
        var car = sim.Get(sim.Spawn(Dragger));
        var driver = sim.AddCharacter(-20, 0);
        sim.Fit(car.Id, TestVehicles.WheelSlot, TestVehicles.SmallWheels);
        Assert.False(car.Definition.Powerless);
        Assert.True(sim.Seat(car.Id, driver));
        sim.RunSeconds(2);

        var start = car.Position;
        sim.Send(tick => new MoveOrder([driver], Ahead(car, 600)) { Tick = tick });
        sim.RunSeconds(6);

        Assert.True(Vector3.Distance(start, car.Position) > 200, $"went only {Vector3.Distance(start, car.Position)}");
    }

    [Fact]
    public void AHelicopterFittedForMoreThanItLiftsStaysDownWhateverItCarriesNow()
    {
        using var sim = World(Laden);
        var heli = sim.Get(sim.Spawn(LadenHeli));
        Assert.True(sim.Seat(heli.Id, sim.AddCharacter(-20, 0)));
        sim.RunSeconds(1);
        var flight = heli.Definition.Flight!;
        Assert.True(flight.TakesOff(heli.Definition.Power.Watts, heli.Mass), "the test's helicopter must lift what it carries now");
        Assert.True(heli.Definition.Powerless);

        float start = heli.Position.Y;
        sim.Vehicles.DriveTo(heli.Id, new Vector3(0, SimWorld.Ground, 2000));
        sim.RunSeconds(7);

        Assert.Equal(start, heli.Position.Y, 0.1f);
        Assert.Null(heli.Route.Goal);
        Assert.Equal(FlightPhase.Parked, heli.Flight?.Phase);
    }

    /// <summary>
    /// On a long flat run a driver reaches the top speed its vehicle is given, within a km/h, and never passes it.
    /// </summary>
    [Theory]
    [InlineData(false, 0.18f)]
    [InlineData(true, 0.18f)]
    [InlineData(false, 0.6f)]
    [InlineData(true, 0.05f)]
    public void OnALongFlatRunItReachesItsTopSpeed(bool strong, float resistance)
    {
        const float tolerance = 1 / 0.36f;
        using var sim = World(Car(Runner, TestVehicles.SmallWheels, resistance));
        var car = sim.Get(sim.Spawn(Runner));
        var driver = sim.AddCharacter(-20, 0);
        if (strong) sim.Fit(car.Id, TestVehicles.EngineSlot, TestVehicles.StrongEngine);
        Assert.True(sim.Seat(car.Id, driver));
        sim.RunSeconds(2);

        float top = car.Definition.TopSpeed, fastest = 0;
        sim.Send(tick => new MoveOrder([driver], Ahead(car, 100000)) { Tick = tick });
        for (int tick = 0; tick < 120 / sim.World.TickSeconds; tick++)
        {
            sim.Run(1);
            fastest = MathF.Max(fastest, car.Speed);
        }

        Assert.True(car.Speed > top - tolerance, $"settled at {car.Speed} of {top}");
        Assert.True(fastest < top + tolerance / 4, $"went {fastest}, over its {top}");
    }
}
