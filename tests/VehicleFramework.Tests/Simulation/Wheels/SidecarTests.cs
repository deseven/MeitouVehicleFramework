using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The bike with its sidecar: three wheels, standing by itself as a car does, by a car's rules.
/// </summary>
public class SidecarTests
{
    const float Degree = MathF.PI / 180;

    static float Tilt(Vehicle v) => MathF.Acos(Math.Clamp(Vector3.Transform(Vector3.UnitY, v.Rotation).Y, -1, 1)) / Degree;

    static Vehicle Rig(SimWorld sim)
    {
        var id = sim.Spawn(TestVehicles.Bike);
        sim.Fit(id, TestVehicles.SidecarSlot, TestVehicles.Sidecar);
        return sim.Get(id);
    }

    [Fact]
    public void TheRigStandsLevelOnItsThreeWheelsAndTheBikeByItselfOnceItIsTakenOff()
    {
        using var sim = new SimWorld();
        var rig = Rig(sim);

        sim.RunSeconds(8);

        Assert.True(Tilt(rig) < 2, $"stands tilted {Tilt(rig):0.0} degrees");
        Assert.Equal(3, rig.Wheels.Count(w => w.Grounded));
        Assert.True(rig.Held);

        sim.Fit(rig.Id, TestVehicles.SidecarSlot, null);
        sim.RunSeconds(6);

        Assert.Equal(2, rig.Wheels.Length);
        Assert.False(rig.Down);
        Assert.True(Tilt(rig) < 2, $"stands tilted {Tilt(rig):0.0} degrees");
    }

    [Fact]
    public void TheRigDrivesRoundBothWaysWithoutRollingOver()
    {
        using var sim = new SimWorld();
        var rig = Rig(sim);
        var driver = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(rig.Id, driver));
        sim.RunSeconds(2);

        float most = 0;
        foreach (var goal in (Vector3[])[new(300, SimWorld.Ground, 300), new(0, SimWorld.Ground, 600), new(-300, SimWorld.Ground, 300), new(0, SimWorld.Ground, 0)])
        {
            sim.Vehicles.DriveTo(rig.Id, goal);
            for (int tick = 0; tick < 1500 && rig.Route.Goal is not null; tick++)
            {
                sim.Run(1);
                most = MathF.Max(most, Tilt(rig));
            }

            Assert.True(Vector2.Distance(new(rig.Position.X, rig.Position.Z), new(goal.X, goal.Z)) < 50, $"stopped at {rig.Position} on the way to {goal}");
        }

        Assert.True(most < 15, $"tilted {most:0.0} degrees");
        Assert.Equal(driver, rig.Driver);
    }

    [Fact]
    public void TheRigTurnsNoHarderThanItTakesAtTheSpeedItHas()
    {
        using var sim = new SimWorld();
        var rig = Rig(sim);
        Assert.True(sim.Seat(rig.Id, sim.AddCharacter(-20, 0)));
        sim.RunSeconds(2);

        // Sent off to one side and the other at speed, before it has slowed for the turn.
        float most = 0, tip = Stability.Tip(rig.Definition);
        for (int leg = 0; leg < 6; leg++)
        {
            var ahead = Vector3.Normalize(rig.Forward with { Y = 0 });
            var right = new Vector3(ahead.Z, 0, -ahead.X);
            sim.Vehicles.DriveTo(rig.Id, rig.Position + (leg % 2 == 0 ? right * 600 + ahead * 900 : right * -600 + ahead * 150));
            for (int tick = 0; tick < (leg % 2 == 0 ? 240 : 120); tick++)
            {
                sim.Run(1);
                float pull = rig.Speed * rig.Speed * MathF.Tan(MathF.Abs(rig.Wheels[0].Steer)) / Cornering.Wheelbase(rig.Definition);
                most = MathF.Max(most, pull / VehiclePhysics.Gravity);
            }
        }

        Assert.True(most < tip, $"turned at {most:0.00} g, tipping at {tip:0.00}");
    }

    [Theory]
    [InlineData(40)]
    [InlineData(-110)]
    public void TheRigSteeredByHandAtSpeedStaysOnItsWheels(float degrees)
    {
        using var sim = new SimWorld(definitions: SteeredByHand.Quick);
        var rig = Rig(sim);
        var driver = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(rig.Id, driver));
        sim.RunSeconds(2);
        SteeredByHand.UpTo(sim, rig, 200);

        float most = 0;
        for (int tick = 0; tick < 120; tick++)
        {
            SteeredByHand.Hold(sim, rig, tick < 60 ? degrees : 0);
            most = MathF.Max(most, Tilt(rig));
        }

        Assert.True(most < 15, $"tilted {most:0} degrees");
        Assert.Equal(driver, rig.Driver);
    }

    [Fact]
    public void AnOverturnedRigIsRecoveredAsACarNotByTakingItsSeat()
    {
        using var sim = new SimWorld();
        var rig = Rig(sim);
        sim.RunSeconds(1);
        sim.Send(tick => new PlaceVehicle(rig.Id, rig.Position + new Vector3(0, 10, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 150 * Degree)) { Tick = tick });
        sim.RunSeconds(5);
        Assert.True(Tilt(rig) > 60, $"lies at {Tilt(rig):0} degrees");

        Assert.False(rig.Down);
        Assert.False(sim.Seat(rig.Id, sim.AddCharacter(-20, 0)));
        Assert.True(VehicleSystem.Recoverable(sim.World, rig));

        sim.Send(tick => new RecoverVehicle(rig.Id) { Tick = tick });
        sim.RunSeconds(5);

        Assert.True(Tilt(rig) < 5, $"stands at {Tilt(rig):0} degrees");
    }
}
