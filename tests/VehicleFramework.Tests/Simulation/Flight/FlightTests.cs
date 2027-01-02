using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// An air vehicle sent off with its pilot.
/// </summary>
public class FlightTests
{
    /// <summary>
    /// One with its pilot seated, sent to a point 200 m ahead.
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
    public void APilotToldToAttackFliesOn()
    {
        var (sim, heli) = SentOff(TestVehicles.Heli);
        using var _ = sim;
        var (pilot, foe) = (heli.Driver, sim.AddCharacter(100, 0));
        sim.RunSeconds(7);
        float up = heli.Position.Y;

        sim.Send(tick => new Meitou.Simulation.Combat.AttackOrder([pilot], foe) { Tick = tick, Picked = true });
        sim.RunSeconds(5);

        Assert.Equal(pilot, heli.Driver);
        Assert.NotNull(heli.Route.Goal);
        Assert.False(heli.Flight!.LandAsked || heli.Flight.Landing);
        Assert.True(heli.Position.Y >= up, $"it came down from {up} to {heli.Position.Y}");
    }

    [Theory]
    [InlineData(TestVehicles.WeakHeli)]
    [InlineData(TestVehicles.HeavyAirship)]
    public void OneTooHeavyForWhatLiftsItStaysOnTheGroundAndItsOrderEnds(string kind)
    {
        var (sim, heli) = SentOff(kind);
        using var _ = sim;
        float start = heli.Position.Y;

        sim.RunSeconds(7);

        Assert.Equal(start, heli.Position.Y, 0.1f);
        Assert.Null(heli.Route.Goal);
        Assert.Equal(FlightPhase.Parked, heli.Flight?.Phase);
    }

    /// <summary>
    /// How far <paramref name="heli"/>'s body leans back against the way it flies (radians; negative: forward).
    /// </summary>
    static float PitchedBack(Vehicle heli)
    {
        var flat = heli.Velocity with { Y = 0 };
        if (flat.LengthSquared() < 1) return 0;

        return -MathF.Asin(Math.Clamp(Vector3.Dot(Vector3.Transform(Vector3.UnitY, heli.Rotation), Vector3.Normalize(flat)), -1, 1));
    }

    /// <summary>
    /// Its full lean's pull over the ground (units per second squared): what pitching back to its tilt brakes it with.
    /// </summary>
    static float FullLean(Vehicle heli) => VehiclePhysics.Gravity * MathF.Tan(heli.Definition.Flight!.MaxTilt);

    [Fact]
    public void AHelicopterFliesStraightToItsGoalAndBrakesForItPitchedBackNearItsTilt()
    {
        var (sim, heli) = SentOff(TestVehicles.Heli);
        using var _ = sim;
        var goal = new Vector3(0, SimWorld.Ground, 2000);
        float fastest = 0, off = 0, past = float.MinValue, from = float.NaN, to = float.NaN;
        for (int tick = 0; tick < 40 / sim.World.TickSeconds && heli.Flight!.Phase != FlightPhase.Hover; tick++)
        {
            sim.Run(1);
            fastest = MathF.Max(fastest, heli.GroundSpeed);
            off = MathF.Max(off, MathF.Abs(heli.Position.X));
            past = MathF.Max(past, heli.Position.Z - goal.Z);
            if (float.IsNaN(from) && fastest > 0.9f * heli.Definition.TopSpeed && heli.GroundSpeed < 0.9f * fastest) from = heli.Position.Z;
            if (!float.IsNaN(from) && float.IsNaN(to) && heli.GroundSpeed < 40) to = heli.Position.Z;
        }

        Assert.Equal(FlightPhase.Hover, heli.Flight!.Phase);
        Assert.False(float.IsNaN(to), $"never braked from {fastest}");
        // Braked harder than at 70% of its lean on average: at half its lean it bled its speed off over half as far again.
        float most = (MathF.Pow(0.9f * fastest, 2) - 40 * 40) / (2 * 0.7f * FullLean(heli));
        Assert.True(to - from < most, $"braked from {0.9f * fastest} over {to - from}, more than {most}");
        Assert.True(past < 30, $"went {past} past its goal");
        Assert.True(off < 30, $"{off} off the straight line to its goal");
    }

    [Fact]
    public void AHelicopterAtSpeedSentBackPitchesBackToItsTiltAtOnceAndFliesBack()
    {
        var (sim, heli) = SentOff(TestVehicles.Heli);
        using var _ = sim;
        for (int second = 0; second < 30 && heli.GroundSpeed < 0.9f * heli.Definition.TopSpeed; second++) sim.RunSeconds(1);
        Assert.True(heli.GroundSpeed >= 0.9f * heli.Definition.TopSpeed, $"only at {heli.GroundSpeed}");

        sim.Vehicles.DriveTo(heli.Id, heli.Position with { Y = SimWorld.Ground } - Vector3.UnitZ * 2000);
        float back = 0;
        for (int tick = 0; tick < 1 / sim.World.TickSeconds; tick++)
        {
            sim.Run(1);
            back = MathF.Max(back, PitchedBack(heli));
        }

        Assert.True(back > 0.85f * heli.Definition.Flight!.MaxTilt, $"pitched back only {back}");
        sim.RunSeconds(8);
        Assert.True(heli.Velocity.Z < -0.5f * heli.Definition.TopSpeed, $"flies at {heli.Velocity}");
    }

    [Fact]
    public void TwoHelicoptersSentToOnePlaceKeepApart()
    {
        using var sim = new SimWorld();
        var a = sim.Spawn(TestVehicles.Heli, -100, 0);
        var b = sim.Spawn(TestVehicles.Heli, 100, 0);
        Assert.True(sim.Seat(a, sim.AddCharacter(-130, 0)));
        Assert.True(sim.Seat(b, sim.AddCharacter(130, 0)));
        sim.RunSeconds(1);
        var goal = new Vector3(0, SimWorld.Ground, 2000);
        sim.Vehicles.DriveTo(a, goal);
        sim.Vehicles.DriveTo(b, goal);
        var (ha, hb) = (sim.Get(a), sim.Get(b));

        float nearest = float.MaxValue;
        for (int tick = 0; tick < 80 / sim.World.TickSeconds; tick++)
        {
            sim.Run(1);
            if (ha.Position.Y > SimWorld.Ground + 50 && hb.Position.Y > SimWorld.Ground + 50)
                nearest = MathF.Min(nearest, Vector2.Distance(new(ha.Position.X, ha.Position.Z), new(hb.Position.X, hb.Position.Z)));
        }

        float rotors = ha.Definition.Flight!.Sweep + hb.Definition.Flight!.Sweep;
        Assert.True(nearest > rotors, $"came within {nearest} of each other, rotors {rotors}");
        Assert.True(Vector2.Distance(new(ha.Position.X, ha.Position.Z), new(hb.Position.X, hb.Position.Z)) > rotors);
    }
}
