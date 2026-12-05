using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Characters in seats: boarding, getting out, facing the seat's way, the clip held while moving and a driver taking the car to its goal.
/// </summary>
public class RiderTests
{
    const int DriverSeat = 0, PassengerSeat = 1;

    /// <summary>
    /// The character's state as the last tick left it.
    /// </summary>
    static CharacterHot Hot(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Previous[slot];
    }

    static CharacterCold Cold(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Cold(slot)!;
    }

    /// <summary>
    /// The angle from <paramref name="from"/> to <paramref name="to"/>, within half a turn either way (radians).
    /// </summary>
    static float Turn(float from, float to) => MathF.IEEERemainder(to - from, MathF.Tau);

    [Fact]
    public void RidersSitAtTheirSeatsFacingTheSeatsWayAndBoardingIsTold()
    {
        const float yaw = 2.5f, near = 0.5f, angle = 0.01f;
        var listener = new RecordingListener();
        using var sim = new SimWorld([listener]);
        var id = sim.Spawn(TestVehicles.Car, yaw: yaw);
        var driver = sim.AddCharacter(-20, 0);
        var passenger = sim.AddCharacter(20, 0);
        listener.Events.Clear();

        Assert.True(sim.Seat(id, driver));
        Assert.True(sim.Seat(id, passenger));
        sim.RunSeconds(1);

        var v = sim.Get(id);
        var seats = v.Definition.Seats;
        Assert.Equal([$"Boarded {id.Value} seat {DriverSeat}", $"Boarded {id.Value} seat {PassengerSeat}"], listener.Events);
        Assert.Equal(driver, v.Driver);
        Assert.True(Vector3.Distance(Hot(sim, driver).Position, v.Position + Vector3.Transform(seats[DriverSeat].Position, v.Rotation)) < near);
        Assert.True(Vector3.Distance(Hot(sim, passenger).Position, v.Position + Vector3.Transform(seats[PassengerSeat].Position, v.Rotation)) < near);
        Assert.Equal(0, Turn(v.Yaw, Hot(sim, driver).Yaw), angle);
        Assert.Equal(seats[PassengerSeat].Yaw, Turn(v.Yaw, Hot(sim, passenger).Yaw), angle);
    }

    [Fact]
    public void ARiderWhoGetsOutStandsOnTheGroundBesideTheCarAndLeavingIsTold()
    {
        var listener = new RecordingListener();
        using var sim = new SimWorld([listener]);
        var id = sim.Spawn(TestVehicles.Car);
        var passenger = sim.AddCharacter(20, 0);
        Assert.True(sim.Seat(id, passenger, PassengerSeat));
        sim.RunSeconds(1);
        listener.Events.Clear();

        bool left = false;
        sim.InTick(world => left = sim.Vehicles.Unseat(world, passenger));
        sim.RunSeconds(1);

        Assert.True(left);

        var v = sim.Get(id);
        var at = Hot(sim, passenger).Position;
        Assert.Equal([$"Left {id.Value} seat {PassengerSeat}"], listener.Events);
        Assert.Null(Cold(sim, passenger).Riding);
        Assert.True(v.Riders[PassengerSeat].IsNone);
        Assert.Equal(SimWorld.Ground, at.Y, 0.5f);
        Assert.True(MathF.Abs(at.X - v.Position.X) > v.Definition.Size.X / 2, $"got out inside the body at {at}");
    }

    [Fact]
    public void ADriverWithAGoalDrivesThereHoldingTheMovingClipOnlyOnTheWay()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        var driver = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(id, driver));
        sim.Run(1);
        var seat = TestVehicles.CarDefinition.Seats[DriverSeat];
        Assert.Equal(seat.Clip, Cold(sim, driver).ModClip?.Name);

        var goal = new Vector3(0, SimWorld.Ground, 250);
        sim.Vehicles.DriveTo(id, goal);
        var v = sim.Get(id);
        bool drivingClip = false;
        int tick = 0;
        for (; tick < 600 && v.Route.Goal is not null; tick++)
        {
            sim.Run(1);
            drivingClip |= Cold(sim, driver).ModClip?.Name == seat.MovingClip;
        }
        sim.RunSeconds(2);

        Assert.True(drivingClip, "the driver never held the moving clip");
        Assert.True(Vector2.Distance(new(v.Position.X, v.Position.Z), new(goal.X, goal.Z)) < 30, $"stopped at {v.Position}");
        Assert.Equal(seat.Clip, Cold(sim, driver).ModClip?.Name);
    }

    [Fact]
    public void TheMovingClipChangesOnlyOnceTheOtherStateHasLastedHalfASecond()
    {
        const float MovingFast = 12, Between = 7, Crawl = 2;
        using var sim = new SimWorld();
        var v = new Vehicle(new VehicleId(1), TestVehicles.CarDefinition, default);
        int half = (int)MathF.Ceiling(0.5f / sim.World.TickSeconds);
        void Run(float speed, int ticks)
        {
            v.GroundSpeed = speed;
            for (int i = 0; i < ticks; i++) VehicleRiders.Track(sim.World, v);
        }

        Run(0, 1);
        Assert.False(v.Moving);
        Run(MovingFast, half / 2);
        Assert.False(v.Moving);   // not for long enough yet
        Run(MovingFast, 2 * half);
        Assert.True(v.Moving);
        Run(Between, 3 * half);
        Assert.True(v.Moving);    // between the stop and the start speeds it goes on moving
        Run(Crawl, half / 2);
        Run(Between, 1);
        Run(Crawl, half / 2 + 1);
        Assert.True(v.Moving);    // a dip that was broken off counts from the start again
        Run(Crawl, 2 * half);
        Assert.False(v.Moving);
    }
}
