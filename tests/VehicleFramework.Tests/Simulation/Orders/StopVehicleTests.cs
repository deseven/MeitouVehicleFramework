using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle's move order as the display sees it (<see cref="VehicleSnapshot.Ordered"/>) from the moment it is given to its end, and the player's stop
/// (<see cref="StopVehicle"/>): of one, of one of a column, of one of a loose group, of one in the air.
/// </summary>
public class StopVehicleTests
{
    static bool Ordered(SimWorld sim, Vehicle v) => sim.Vehicles.View(sim.World, v.Id)!.Ordered;

    static void Stop(SimWorld sim, Vehicle v)
    {
        sim.Send(tick => new StopVehicle(v.Id) { Tick = tick });
        sim.Run(1);
    }

    static void Order(SimWorld sim, float far, params CharacterId[] drivers)
    {
        sim.Send(tick => new MoveOrder(drivers, new Vector3(0, SimWorld.Ground, far)) { Tick = tick });
        sim.RunClick();
    }

    static (Vehicle V, CharacterId Driver) Manned(SimWorld sim, string kind, float x = 0)
    {
        var v = sim.Get(sim.Spawn(kind, x));
        var driver = sim.AddCharacter(x - 30, 0, player: true);
        Assert.True(sim.Seat(v.Id, driver));
        return (v, driver);
    }

    [Theory]
    [InlineData(TestVehicles.Car)]
    [InlineData(TestVehicles.Walker)]
    [InlineData(TestVehicles.Heli)]
    public void AnOrderIsUnderWayUntilItIsThere(string kind)
    {
        using var sim = new SimWorld();
        var (v, driver) = Manned(sim, kind);
        sim.Send(tick => new FlightModeOrder(v.Id, FlightMode.Hover) { Tick = tick });
        sim.RunSeconds(1);
        Assert.False(Ordered(sim, v));

        Order(sim, 1200, driver);
        int going = 0;
        while (Ordered(sim, v) && going++ < 120)
        {
            sim.RunSeconds(1);
            Assert.Equal(v.Route.Goal is not null, Ordered(sim, v));
        }

        Assert.InRange(going, 3, 119);
        Assert.True(MathF.Abs(v.Position.Z - 1200) < 100, $"ended at {v.Position}");
        Assert.False(Ordered(sim, v));
    }

    /// <summary>
    /// The stop is the one its driver's own order gives.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Car)]
    [InlineData(TestVehicles.Walker)]
    public void AStoppedOneStandsAsAfterItsDriversOwnStop(string kind)
    {
        (ulong Hash, Vector3 At) Run(bool vehicles)
        {
            using var sim = new SimWorld();
            var (v, driver) = Manned(sim, kind);
            Order(sim, 6000, driver);
            sim.RunSeconds(10);
            Assert.True(Ordered(sim, v) && v.GroundSpeed > 20);

            if (vehicles) Stop(sim, v);
            else
            {
                sim.Send(tick => new StopCommand([driver]) { Tick = tick });
                sim.Run(1);
            }

            Assert.False(Ordered(sim, v));
            Assert.Null(v.Route.Goal);
            sim.RunSeconds(10);
            Assert.True(v.GroundSpeed < 1, $"still at {v.GroundSpeed}");
            Assert.False(v.Driver.IsNone);
            return (sim.Hash(), v.Position);
        }

        Assert.Equal(Run(false), Run(true));
    }

    [Fact]
    public void WithNoOrderUnderWayAStopIsNothing()
    {
        using var sim = new SimWorld();
        var (v, driver) = Manned(sim, TestVehicles.Heli);
        sim.Vehicles.DriveTo(v.Id, new Vector3(0, SimWorld.Ground, 300));
        sim.Send(tick => new FlightModeOrder(v.Id, FlightMode.Hover) { Tick = tick });
        sim.RunSeconds(40);
        Assert.Equal(FlightPhase.Hover, v.Flight!.Phase);
        Assert.False(Ordered(sim, v));

        Stop(sim, v);
        sim.RunSeconds(5);
        Assert.Equal(FlightPhase.Hover, v.Flight.Phase);

        // Under direct control there is no order to stop either: letting the button go is that.
        for (int k = 0; k < 20; k++)
        {
            sim.Send(tick => new MoveOrder([driver], new Vector3(0, SimWorld.Ground, 6000)) { Tick = tick });
            sim.RunSeconds(0.1f);
        }

        Assert.True(v.Route.Steering);
        Assert.False(Ordered(sim, v));
    }

    /// <summary>
    /// A column forming up, its members waiting for their turn, is under way as a whole; one of it stopped stops it.
    /// </summary>
    [Fact]
    public void AColumnIsOrderedFromTheStartAndOneOfItStoppedStopsItAll()
    {
        using var sim = new SimWorld();
        var cars = Enumerable.Range(0, 3).Select(i => Manned(sim, TestVehicles.Car, i * 20)).ToArray();
        sim.RunSeconds(1);
        Order(sim, 5000, [.. cars.Select(c => c.Driver)]);
        Assert.NotNull(sim.Vehicles.Columns.Of(cars[0].V));
        Assert.All(cars, c => Assert.True(Ordered(sim, c.V)));
        sim.RunSeconds(4);
        Assert.Contains(cars, c => c.V.GroundSpeed < 1);
        Assert.All(cars, c => Assert.True(Ordered(sim, c.V)));

        Stop(sim, cars[1].V);
        sim.Run(2);

        Assert.All(cars, c => Assert.False(Ordered(sim, c.V)));
        sim.RunSeconds(8);
        Assert.All(cars, c => Assert.True(c.V.GroundSpeed < 5));
    }

    [Fact]
    public void ALooseGroupGoesOnWithoutTheOneStopped()
    {
        using var sim = new SimWorld();
        var cars = Enumerable.Range(0, 3).Select(i => Manned(sim, TestVehicles.Car, i * 80)).ToArray();
        sim.RunSeconds(1);
        Order(sim, 1300, [.. cars.Select(c => c.Driver)]);
        sim.RunSeconds(3);

        Stop(sim, cars[1].V);
        sim.Run(2);

        Assert.Equal([true, false, true], cars.Select(c => Ordered(sim, c.V)));
    }

    /// <summary>
    /// Where it stops an air vehicle does what its mode says.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Heli, FlightMode.Hover, FlightPhase.Hover)]
    [InlineData(TestVehicles.Airship, FlightMode.Land, FlightPhase.Parked)]
    public void OneInTheAirStopsAndDoesWhatItsModeSays(string kind, FlightMode mode, FlightPhase phase)
    {
        using var sim = new SimWorld();
        var (v, driver) = Manned(sim, kind);
        sim.Send(tick => new FlightModeOrder(v.Id, mode) { Tick = tick });
        sim.RunSeconds(1);
        Order(sim, 30000, driver);
        sim.RunSeconds(40);
        Assert.True(Ordered(sim, v));

        Stop(sim, v);

        Assert.False(Ordered(sim, v));
        sim.RunSeconds(70);
        var at = v.Position;
        sim.RunSeconds(20);
        Assert.Equal(phase, v.Flight!.Phase);
        Assert.Equal(0, v.Damage);
        Assert.True(Vector3.Distance(v.Position, at) < 100, $"stopped at {at}, went on to {v.Position}");
    }
}
