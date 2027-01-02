using Meitou.Simulation;
using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// An air vehicle lifted by gas (<see cref="GasLift"/>), with a deck and a ramp.
/// </summary>
public class AirshipTests
{
    const float Far = 3000;

    /// <summary>
    /// An airship with its pilot at the helm and its ramp up.
    /// </summary>
    static (SimWorld Sim, Vehicle Ship, CharacterId Pilot) Manned()
    {
        var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Airship);
        var pilot = sim.AddCharacter(-40, 0);
        Assert.True(sim.Seat(id, pilot));
        sim.Send(tick => new RampOrder(id, false) { Tick = tick });
        sim.RunSeconds(2);
        Assert.True(VehicleRamps.Up(sim.Get(id)));
        return (sim, sim.Get(id), pilot);
    }

    /// <summary>
    /// The same, sent to a point <see cref="Far"/> ahead and <paramref name="seconds"/> on its way.
    /// </summary>
    static (SimWorld Sim, Vehicle Ship, CharacterId Pilot) UnderWay(float seconds)
    {
        var (sim, ship, pilot) = Manned();
        sim.Vehicles.DriveTo(ship.Id, new Vector3(0, SimWorld.Ground, Far));
        sim.RunSeconds(seconds);
        Assert.True(ship.Flight!.Flown, $"not in the air: {ship.Flight.Phase}");
        return (sim, ship, pilot);
    }

    static float Lean(Vehicle v) => MathF.Acos(Math.Clamp(Vector3.Transform(Vector3.UnitY, v.Rotation).Y, -1, 1));

    [Fact]
    public void AnAirshipFliesToItsGoalLevelAndNoFasterThanItClimbs()
    {
        var (sim, ship, _) = Manned();
        using var _1 = sim;
        var flight = ship.Definition.Flight!;
        float start = ship.Position.Y, leaned = 0, rose = 0;
        sim.Vehicles.DriveTo(ship.Id, new Vector3(0, SimWorld.Ground, Far));

        for (int second = 0; second < 60; second++)
        {
            sim.RunSeconds(1);
            (leaned, rose) = (MathF.Max(leaned, Lean(ship)), MathF.Max(rose, ship.Velocity.Y));
        }

        Assert.True(ship.Position.Y > start + 100, $"only at {ship.Position.Y}");
        Assert.True(ship.Position.Z > 1000, $"only as far as {ship.Position.Z}");
        Assert.True(leaned < 0.1f, $"leaned {leaned}");
        Assert.True(rose < flight.MaxClimb * 1.3f, $"rose at {rose}");
    }

    [Fact]
    public void AnAirshipsRampStaysUpInTheAirAndItDoesNotTakeOffWithItDown()
    {
        var (sim, ship, _) = Manned();
        using var _1 = sim;
        sim.Send(tick => new RampOrder(ship.Id, true) { Tick = tick });
        sim.RunSeconds(2);

        sim.Vehicles.DriveTo(ship.Id, new Vector3(0, SimWorld.Ground, Far));
        sim.RunSeconds(7);

        Assert.Equal(FlightPhase.Parked, ship.Flight!.Phase);

        sim.Send(tick => new RampOrder(ship.Id, false) { Tick = tick });
        sim.RunSeconds(2);
        sim.Vehicles.DriveTo(ship.Id, new Vector3(0, SimWorld.Ground, Far));
        sim.RunSeconds(20);
        Assert.True(ship.Flight.Flown, $"not in the air: {ship.Flight.Phase}");
        sim.Send(tick => new RampOrder(ship.Id, true) { Tick = tick });
        sim.RunSeconds(2);

        Assert.True(VehicleRamps.Up(ship));
    }

    [Fact]
    public void AnAirshipWithNobodyAtItsControlsHangsWhereItIs()
    {
        var (sim, ship, pilot) = UnderWay(30);
        using var _1 = sim;

        float speed = ship.GroundSpeed;
        sim.InTick(world => sim.Vehicles.Unseat(world, pilot));
        sim.RunSeconds(15);
        float height = ship.Position.Y;
        sim.RunSeconds(10);

        // Only the air slows it: it coasts on for a while.
        Assert.Equal(FlightPhase.Adrift, ship.Flight!.Phase);
        Assert.Equal(height, ship.Position.Y, 5f);
        Assert.True(ship.GroundSpeed < speed / 2, $"still at {ship.GroundSpeed} of {speed}");
        Assert.Equal(0, ship.Flight.Thrust);
        Assert.True(Lean(ship) < 0.1f);
    }

    [Fact]
    public void ABrokenAirshipSinksToTheGroundAndIsNotDestroyedByIt()
    {
        var (sim, ship, _) = UnderWay(30);
        using var _1 = sim;
        var gas = ship.Definition.Flight!.Gas!;

        sim.Hit(ship.Id, ship.Definition.Health * 0.6f);
        Assert.True(ship.Broken);
        float fastest = 0;
        for (int second = 0; second < 90 && ship.Flight!.Airborne; second++)
        {
            sim.RunSeconds(1);
            fastest = MathF.Max(fastest, -ship.Velocity.Y);
        }

        Assert.Equal(FlightPhase.Parked, ship.Flight!.Phase);
        Assert.False(ship.Destroyed);
        Assert.True(fastest < gas.LeakSink * 1.3f, $"sank at {fastest}");
    }

    [Fact]
    public void ADestroyedAirshipFalls()
    {
        var (sim, ship, _) = UnderWay(30);
        using var _1 = sim;

        sim.Hit(ship.Id, ship.Definition.Health);
        sim.RunSeconds(3);

        Assert.Equal(FlightPhase.Falling, ship.Flight!.Phase);
        Assert.True(ship.Velocity.Y < -ship.Definition.Flight!.Gas!.LeakSink, $"only sinks at {-ship.Velocity.Y}");
    }

    [Fact]
    public void AnAirshipUnderWaySentBackTurnsItsPropellerAsternAtOnce()
    {
        var (sim, ship, _) = UnderWay(35);
        using var _1 = sim;
        var d = ship.Definition;
        var nose = Vector3.Transform(Vector3.UnitZ, ship.Rotation) with { Y = 0 };
        float fast = Vector3.Dot(ship.Velocity, Vector3.Normalize(nose));
        Assert.True(fast > 0.4f * d.TopSpeed, $"only {fast} of {d.TopSpeed}");

        sim.Vehicles.DriveTo(ship.Id, ship.Position with { Y = SimWorld.Ground } - Vector3.UnitZ * Far);
        sim.Run(2);
        float now = Vector3.Dot(ship.Velocity, Vector3.Normalize(nose));

        Assert.True(ship.Flight!.Thrust < -0.99f * d.Flight!.Gas!.Astern, $"its propeller at {ship.Flight.Thrust}");
        Assert.True(now < fast, $"still at {now} of {fast}");
    }
}
