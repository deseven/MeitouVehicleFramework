using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A helicopter sent off with its pilot.
/// </summary>
public class FlightTests
{
    /// <summary>
    /// A helicopter with its pilot seated, sent to a point 200 m ahead.
    /// </summary>
    static (SimWorld Sim, Vehicle Heli) SentOff(string definition)
    {
        var sim = new SimWorld();
        var id = sim.Spawn(definition);
        Assert.True(sim.Seat(id, sim.AddCharacter(-20, 0)));
        sim.RunSeconds(1);
        sim.Vehicles.DriveTo(id, new Vector3(0, SimWorld.Ground, 2000));
        return (sim, sim.Get(id));
    }

    [Fact]
    public void AHelicopterWithPowerToSpareTakesOff()
    {
        const float climbed = 50;
        var (sim, heli) = SentOff(TestVehicles.Heli);
        using var _ = sim;
        float start = heli.Position.Y;

        sim.RunSeconds(7);

        Assert.True(heli.Position.Y > start + climbed, $"only at {heli.Position.Y}");
        Assert.NotNull(heli.Route.Goal);
    }

    [Fact]
    public void AHelicopterTooHeavyForItsEngineStaysOnTheGroundAndItsOrderEnds()
    {
        var (sim, heli) = SentOff(TestVehicles.WeakHeli);
        using var _ = sim;
        float start = heli.Position.Y;

        sim.RunSeconds(7);

        Assert.Equal(start, heli.Position.Y, 0.1f);
        Assert.Null(heli.Route.Goal);
        Assert.Equal(FlightPhase.Parked, heli.Flight?.Phase);
    }
}
