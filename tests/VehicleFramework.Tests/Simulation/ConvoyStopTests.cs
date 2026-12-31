using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Player;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The vehicles one order sent stop as a whole when one of them can't go on, whatever took it (<see cref="VehicleConvoys.Check"/>), in a
/// column (a long way) and in a loose group (their drivers' own speeds, <see cref="SetSpeedControl"/>) alike.
/// </summary>
public class ConvoyStopTests
{
    public enum Loss
    {
        Fuel, Broken, Destroyed, Driver, Part, Stuck, NoWay,
    }

    public static TheoryData<Loss, bool> Losses
    {
        get
        {
            var data = new TheoryData<Loss, bool>();
            foreach (var loss in Enum.GetValues<Loss>())
                foreach (bool column in new[] { true, false }) data.Add(loss, column);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Losses))]
    public void AllStopWhenOneCantGoOn(Loss loss, bool column)
    {
        using var sim = FuelTests.World();
        var (cars, _) = Sent(sim, column);
        sim.RunSeconds(12);
        Assert.All(cars, v => Assert.NotNull(v.Route.Goal));
        Assert.Contains(cars, v => v.GroundSpeed > 20);

        // The last to leave: the others are well on their way.
        var lost = cars.MinBy(v => v.Position.Z)!;
        Lose(sim, lost, loss);
        sim.Run(3);

        Assert.All(cars, v => Assert.Null(v.Route.Goal));
        sim.RunSeconds(8);
        Assert.All(cars, v => Assert.True(v.GroundSpeed < 5, $"{v.Id.Value} still goes at {v.GroundSpeed}"));
    }

    /// <summary>
    /// One that was told to stop can still move, and one that is there has nowhere left to go: neither stops a loose group.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneToldToStopOrThereAlreadyStopsNobody(bool there)
    {
        using var sim = FuelTests.World();
        var (cars, drivers) = Sent(sim, column: false);
        sim.RunSeconds(12);
        if (there) sim.InTick(_ => cars[1].Route.Arrive(cars[1]));
        else sim.Send(tick => new StopCommand([drivers[1]]) { Tick = tick });
        sim.Run(3);
        FuelTests.SetFuel(sim, cars[1].Id, 0);
        sim.Run(3);

        Assert.Null(cars[1].Route.Goal);
        Assert.NotNull(cars[0].Route.Goal);
        Assert.NotNull(cars[2].Route.Goal);
    }

    /// <summary>
    /// Stopped for one that can't go on, the others go when they are sent again: the one left is not theirs any more. A broken one takes no order.
    /// </summary>
    [Theory]
    [InlineData(Loss.Fuel)]
    [InlineData(Loss.Broken)]
    public void SentAgainTheOthersGoWithoutIt(Loss loss)
    {
        using var sim = FuelTests.World();
        var (cars, drivers) = Sent(sim, column: false);
        sim.RunSeconds(12);
        Lose(sim, cars[1], loss);
        sim.Run(3);
        Assert.All(cars, v => Assert.Null(v.Route.Goal));

        Order(sim, drivers);
        sim.Run(5);

        Assert.Null(cars[1].Route.Goal);
        Assert.NotNull(cars[0].Route.Goal);
        Assert.NotNull(cars[2].Route.Goal);
    }

    /// <summary>
    /// Another order's vehicles are another convoy.
    /// </summary>
    [Fact]
    public void AnotherOrdersVehiclesGoOn()
    {
        using var sim = FuelTests.World();
        var (cars, drivers) = Sent(sim, column: false);
        sim.RunSeconds(6);
        sim.Send(tick => new MoveOrder([drivers[0]], new Vector3(-600, SimWorld.Ground, 5000)) { Tick = tick });
        sim.RunSeconds(2);
        FuelTests.SetFuel(sim, cars[1].Id, 0);
        sim.Run(3);

        Assert.NotNull(cars[0].Route.Goal);
        Assert.Null(cars[2].Route.Goal);
    }

    static void Lose(SimWorld sim, Vehicle v, Loss loss)
    {
        switch (loss)
        {
            case Loss.Fuel: FuelTests.SetFuel(sim, v.Id, 0); break;
            case Loss.Broken: sim.Hit(v.Id, v.Definition.Health * v.Definition.BrokenAt + 1); Assert.True(v is { Broken: true, Destroyed: false }); break;
            case Loss.Destroyed: sim.Hit(v.Id, v.Definition.Health * 2); Assert.True(v.Destroyed); break;
            case Loss.Driver: sim.InTick(world => sim.Vehicles.Unseat(world, v.Driver, LeaveReason.Down)); Assert.True(v.Driver.IsNone); break;
            case Loss.Part: sim.Fit(v.Id, TestVehicles.EngineSlot, null); Assert.False(v.Definition.Operable); break;
            default:
                sim.InTick(_ =>
                {
                    v.Route.Set(null);
                    v.Route.Failure = loss == Loss.Stuck ? RouteFailure.Stuck : RouteFailure.NoWay;
                });
                break;
        }
    }

    /// <summary>
    /// Three cars side by side sent 500 m on by one order of the player's, as a column or, by their drivers' own speeds, as a loose group.
    /// </summary>
    static (List<Vehicle> Cars, CharacterId[] Drivers) Sent(SimWorld sim, bool column)
    {
        if (!column) sim.Send(tick => new SetSpeedControl(Characters: true) { Tick = tick });
        var cars = new List<Vehicle>();
        var drivers = new List<CharacterId>();
        for (int i = 0; i < 3; i++)
        {
            var v = sim.Get(sim.Spawn(FuelTests.FuelCar, i * 80, 0, 0));
            var driver = sim.AddCharacter(i * 80 - 30, -30, player: true);
            Assert.True(sim.Seat(v.Id, driver));
            cars.Add(v);
            drivers.Add(driver);
        }

        sim.RunSeconds(1);
        Order(sim, [.. drivers]);
        sim.RunClick();
        Assert.Equal(column, sim.Vehicles.Columns.Of(cars[0]) is { Scatter: false });
        return (cars, [.. drivers]);
    }

    static void Order(SimWorld sim, CharacterId[] drivers) =>
        sim.Send(tick => new MoveOrder(drivers, new Vector3(80, SimWorld.Ground, 5000)) { Tick = tick });
}
