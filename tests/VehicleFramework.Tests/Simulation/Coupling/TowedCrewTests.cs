using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestTrailers;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Whoever rides on a towed vehicle rides with the one who drives the train: sent together they stay seated, sent alone they get out once it stands.
/// </summary>
public class TowedCrewTests
{
    static readonly Vector3 Far = new(0, SimWorld.Ground, 2500);

    static (SimWorld Sim, Vehicle Lorry, Vehicle Towed, CharacterId Driver, CharacterId Rider) Crewed(string towed)
    {
        var sim = World();
        var (lorry, all, driver) = Train(sim, Lorry, towed);
        var rider = sim.AddCharacter(-60, -60, player: true);
        Assert.True(sim.Seat(all[0].Id, rider, 0));
        sim.RunSeconds(1);
        sim.World.TakeMessages();
        return (sim, lorry, all[0], driver, rider);
    }

    static Vehicle? Rides(SimWorld sim, CharacterId who) => sim.Vehicles.All.FirstOrDefault(v => v.Riders.Contains(who));

    /// <summary>
    /// A passenger of the wagon, and somebody at the wheel of a towed car.
    /// </summary>
    [Theory]
    [InlineData(Wagon)]
    [InlineData(Towable)]
    public void SentWithTheirDriverTheyStaySeatedAndNothingIsSaid(string kind)
    {
        var (sim, lorry, towed, driver, rider) = Crewed(kind);
        using var _ = sim;
        TestDrives.Order(sim, Far, driver, rider);
        sim.RunSeconds(6);
        Assert.Equal(Far, lorry.Route.Goal);
        Assert.Same(towed, Rides(sim, rider));
        Assert.Empty(sim.World.TakeMessages());
        Assert.True(lorry.Speed > 20 && towed.Route.Goal is null && towed.Input.Throttle == 0);
    }

    [Fact]
    public void SentAloneThePassengerOfAStandingTrainGetsOut()
    {
        var (sim, lorry, _, driver, rider) = Crewed(Wagon);
        using var _ = sim;
        TestDrives.Order(sim, new Vector3(200, SimWorld.Ground, -80), rider);
        sim.RunSeconds(3);
        Assert.Null(Rides(sim, rider));
        Assert.Equal(driver, lorry.Driver);
    }

    [Fact]
    public void SentAloneThePassengerOfAMovingTrainGetsOutWhenItStands()
    {
        var (sim, lorry, wagon, driver, rider) = Crewed(Wagon);
        using var _ = sim;
        TestDrives.Order(sim, Far, driver);
        sim.RunSeconds(5);
        Assert.True(wagon.GroundSpeed > 20);
        TestDrives.Order(sim, new Vector3(300, SimWorld.Ground, 0), rider);
        for (int t = 0; t < 30; t++)
        {
            sim.Run(1);
            Assert.Same(wagon, Rides(sim, rider));
        }

        sim.Send(tick => new StopVehicle(lorry.Id) { Tick = tick });
        sim.RunSeconds(6);
        Assert.Null(Rides(sim, rider));
    }

    /// <summary>
    /// The same for getting in: nobody climbs onto a trailer that is pulled along, though nobody drives it.
    /// </summary>
    [Fact]
    public void ATrailerUnderWayIsNotStanding()
    {
        var (sim, _, wagon, driver, _) = Crewed(Wagon);
        using var _ = sim;
        Assert.True(VehicleWorkers.Standing(wagon));
        TestDrives.Order(sim, Far, driver);
        sim.RunClick();
        sim.Run(2);
        Assert.False(VehicleWorkers.Standing(wagon));
    }
}
