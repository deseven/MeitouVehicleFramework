using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Display;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Display.DrawnDrive;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// An engine that turns only with what it drives (<see cref="EngineSoundDefinition.Direct"/>): as fast as that, on or off, without an idle, gears or a lag,
/// and under the load of the power it gives.
/// </summary>
public class DirectEngineTests
{
    const float Direct = 8, Frame = 1 / 60f;
    static readonly EngineSoundDefinition Motor = new(0, 4000) { Direct = Direct };
    static readonly VehicleDefinition Car = TestVehicles.CarDefinition with { EngineSound = Motor, Power = VehiclePower.Engine(20000), TopSpeed = 250 };

    static EngineRevs.Engine After(float seconds, Func<float, VehicleSnapshot> script)
    {
        var drive = new DrawnDrive(script);
        while (drive.Time < seconds) drive.Frame(Frame);
        return drive.Engine;
    }

    static VehicleSnapshot Rolling(VehicleDefinition d, float speed, float t) => Shown(d, speed, w => speed * t / d.Wheels[w].Radius);

    [Theory]
    [InlineData(0)]
    [InlineData(120)]
    [InlineData(-60)]
    public void ItTurnsAsFastAsItsWheelsWhateverItsThrottleAndWhetherItRuns(float speed)
    {
        float turns = MathF.Abs(speed) / (MathF.Tau * TestVehicles.WheelRadius) * Direct * 60;
        foreach (float throttle in new[] { 0f, 0.5f, 1, -1 })
        foreach (bool on in new[] { true, false })
        {
            // From the very first frame: nothing to run up.
            var drive = new DrawnDrive(t => Rolling(Car, speed, t) with { Throttle = throttle, EngineOn = on });
            for (int i = 0; i < 3; i++)
            {
                drive.Frame(Frame);
                Assert.Equal(turns, drive.Engine.Rpm, 0.01f * turns + 0.01f);
            }

            Assert.Equal(on, drive.Revs.Of(drive.Vehicle.Id) is not null);
        }
    }

    /// <summary>
    /// Its power at speed, and where no power can be given yet how hard it pulls: the first beats of a steam engine are its hardest.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(-50)]
    public void ItsLoadIsTheShareOfItsPowerItGives(float speed)
    {
        foreach (float share in new[] { 1, 0.3f })
            Assert.Equal(share, After(1.5f, t => Pulled(Rolling(Car, speed, t), speed < 0 ? -share : share)).Load, 0.01f);
    }

    [Fact]
    public void ItHasNoLoadRollingOnBrakingWithItselfOrOff()
    {
        Assert.Equal(0, After(1, t => Rolling(Car, 100, t)).Load);
        Assert.Equal(0, After(1, t => Pulled(Rolling(Car, 100, t), -0.5f)).Load);
        Assert.Equal(0, After(1, t => Pulled(Rolling(Car, 100, t), 1) with { EngineOn = false }).Load);

        // And let go it is gone within the blink of an eye.
        Assert.Equal(0, After(2.8f, t => Pulled(Rolling(Car, 100, t), t < 2 ? 1 : 0)).Load);
    }

    /// <summary>
    /// Driven as fast as its gearing goes, its drive goes on and off from step to step to hold the speed: its load is the average of that, and gone as soon as
    /// elsewhere once the throttle is let go.
    /// </summary>
    [Fact]
    public void AtTheLimitOfItsDriveItsLoadIsSteady()
    {
        const float Limit = 250, Held = 20;
        var geared = Car with { Gearing = new Gearing { TopSpeed = Limit } };
        var chance = new Random(1);
        bool[] on = [.. Enumerable.Range(0, (int)(Held / Tick) + 1).Select(_ => chance.Next(2) == 0)];
        var drive = new DrawnDrive(t => t < Held ? Pulled(Rolling(geared, Limit, t), on[(int)MathF.Round(t / Tick)] ? 1 : 0) with { Throttle = 1 } : Rolling(geared, Limit, t));
        while (drive.Time < Held)
        {
            drive.Frame(Frame);
            if (drive.Time > Held / 2) Assert.InRange(drive.Engine.Load, 0.3f, 0.7f);
        }

        while (drive.Time < Held + 0.8f) drive.Frame(Frame);
        Assert.Equal(0, drive.Engine.Load);
    }

    [Fact]
    public void AHullsTurnsWithItsScrewBothWaysAndStandsWithoutIt()
    {
        var boat = TestVehicles.BoatDefinition with { EngineSound = Motor, TopSpeed = 100 };
        EngineRevs.Engine Screwing(float throttle, float way) => After(1.5f, _ => Shown(boat, way) with { Throttle = throttle, Immersion = 1 });

        Assert.Equal(0, Screwing(0, 50).Rpm);
        Assert.Equal(Motor.MaxRpm, Screwing(1, 100).Rpm, 1f);
        Assert.InRange(Screwing(0.5f, 50).Rpm, 0.2f * Motor.MaxRpm, 0.8f * Motor.MaxRpm);
        Assert.True(Screwing(0.5f, 50).Crank!.Turns > 1 && Screwing(-0.5f, -20).Crank!.Turns < -1);
        Assert.Equal(1, Screwing(1, 100).Load, 0.01f);
    }

    /// <summary>
    /// Driven by the simulation: a car on steam and one on its batteries pull away, roll out and stand.
    /// </summary>
    [Theory]
    [InlineData(TestDrives.Steam)]
    [InlineData(TestDrives.Electric)]
    public void ADrivenOnePullsAwayUnderFullLoadAndStandsSilentAtItsGoal(string id)
    {
        using var sim = TestDrives.World(more: [.. new[] { TestDrives.SteamCar, TestDrives.ElectricCar }.Select(d => d with { Id = d.Id + "-heard", EngineSound = Motor })]);
        var (v, driver) = TestDrives.Manned(sim, id + "-heard");
        if (v.Boiler is not null) TestDrives.Heat(sim, v);
        TestDrives.Order(sim, TestDrives.Ahead(v, 600), driver);

        var revs = new EngineRevs();
        var from = v.Position;
        WorldSnapshot before = Seen(sim, v);
        float hardest = 0;
        for (int tick = 0; tick < 40 * 30; tick++)
        {
            sim.Run(1);
            var now = Seen(sim, v);
            revs.Update(now, before, 1, sim.World.TickSeconds, 1);
            before = now;
            var engine = revs.Direct(v.Id)!;
            Assert.InRange(engine.Load, 0, 1);
            hardest = MathF.Max(hardest, engine.Load);
        }

        var at = revs.Direct(v.Id)!;
        Assert.True(hardest > 0.9f, $"pulled away under {hardest}");
        Assert.Equal((0f, 0f), (at.Load, MathF.Round(at.Rpm)));
        float way = Vector3.Distance(from, v.Position);
        Assert.Equal(way / (MathF.Tau * v.Definition.Wheels[0].Radius) * Direct, (float)at.Crank!.Turns, 0.02f * way);
    }

    static WorldSnapshot Seen(SimWorld sim, Vehicle v) => new(sim.Tick, []) { Extras = [new VehicleViews([sim.Vehicles.View(sim.World, v.Id)!])] };
}
