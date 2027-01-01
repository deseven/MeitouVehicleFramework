using System.Numerics;
using VehicleFramework.Display;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Display.DrawnDrive;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The crank of an engine that turns only with its wheels (<see cref="EngineCrank"/>): drawn with them either way at any pace of the game, and never in a
/// jump, though a wheel's angle starts again each turn.
/// </summary>
public class EngineCrankTests
{
    const float Direct = 0.5f, Frame = 1 / 60f;
    static readonly VehicleDefinition Car = TestVehicles.CarDefinition with { EngineSound = new EngineSoundDefinition(0, 600) { Direct = Direct } };
    static readonly VehicleDefinition Crawler = TestVehicles.CrawlerDefinition with { EngineSound = Car.EngineSound };

    /// <summary>
    /// How many turns the crank is off what the driven wheels are drawn to have rolled, <paramref name="rolled"/> being the radians at a time.
    /// </summary>
    static double Off(DrawnDrive drive, Func<double, double> rolled) =>
        drive.Engine.Crank!.Turns - (double.Lerp(rolled(drive.Before), rolled(drive.Now), drive.Alpha) - rolled(0)) / Math.Tau * Direct;

    /// <summary>
    /// Ahead, to a stop and back again, the wheels faster at times than half a turn a tick, in frames of any length.
    /// </summary>
    [Theory]
    [InlineData(1, 60, 1)]
    [InlineData(1, 340, 1)]
    [InlineData(2, 340, 1)]
    [InlineData(5, 340, 1)]
    [InlineData(5, 200, 3)]
    public void ItTurnsAsFarAsItsWheelsRollEitherWay(float pace, float fastest, int apart)
    {
        const double Period = 20;
        double Rolled(double t) => fastest / TestVehicles.WheelRadius * Period / Math.Tau * (1 - Math.Cos(Math.Tau * t / Period));
        var drive = new DrawnDrive(t => Shown(Car, fastest * (float)Math.Sin(Math.Tau * t / Period), _ => Rolled(t))) { Apart = apart };
        var random = new Random(5);
        double least = 0, most = 0;

        while (drive.Time < 1.4 * Period)
        {
            drive.Frame(pace * (random.Next(20) == 0 ? 0.05f : 1f / random.Next(30, 145)));
            Assert.InRange(Off(drive, Rolled), -0.01, 0.01);
            (least, most) = (Math.Min(least, drive.Engine.Crank!.Turns), Math.Max(most, drive.Engine.Crank.Turns));
        }

        Assert.True(most > 10 && least > -0.01, $"from {least} to {most}");
    }

    [Theory]
    [InlineData(6, 6)]
    [InlineData(6, 0)]
    [InlineData(-4, -1)]
    public void ASlippingWheelCountsAsItSpins(double left, double right)
    {
        // The rear two are driven; the vehicle stands.
        var drive = new DrawnDrive(t => Shown(Car, 0, w => w < 2 ? 0 : Math.Tau * t * (w == 2 ? left : right)));
        for (int i = 0; i < 300; i++) drive.Frame(Frame);

        Assert.Equal((left + right) / 2 * Direct, drive.Engine.Crank!.Speed, 2);
        Assert.Equal((left + right) / 2 * Direct * (drive.Time - Frame), drive.Engine.Crank.Turns, 2);
    }

    /// <summary>
    /// A vehicle steered by its sides turns on the spot with one against the other.
    /// </summary>
    [Fact]
    public void ASkidSteeredOneTurnsItOnTheSpotToo()
    {
        const double Spins = 2;
        var drive = new DrawnDrive(t => Shown(Crawler, 0, w => Math.Tau * t * (Crawler.Wheels[w].Mount.X > 0 ? Spins : -Spins)));
        for (int i = 0; i < 60; i++) drive.Frame(Frame);

        Assert.Equal(Spins * Direct * (drive.Time - Frame), Math.Abs(drive.Engine.Crank!.Turns), 2);
    }

    /// <summary>
    /// A vehicle that comes into being at speed, one refitted with other wheels, another engine in it, a game that is paused: its crank goes on from where it
    /// stands.
    /// </summary>
    [Fact]
    public void NothingMakesItJump()
    {
        const float Speed = 90, Refits = 2, Replaces = 3;
        var big = Car with { Wheels = [.. Car.Wheels.Select(w => w with { Radius = 1.7f * w.Radius })] };
        var other = big with { EngineSound = Car.EngineSound! with { MaxRpm = 900 } };
        var drive = new DrawnDrive(t =>
        {
            var d = t < Refits ? Car : t < Replaces ? big : other;
            return Shown(d, Speed, w => 2 + w + t * Speed / d.Wheels[w].Radius);
        });
        double most = Speed / Math.Tau / TestVehicles.WheelRadius * Direct * Frame;

        drive.Frame(Frame);
        Assert.Equal(0, drive.Engine.Crank!.Turns);
        for (double before = 0; drive.Time < 4; before = drive.Engine.Crank!.Turns)
        {
            drive.Frame(Frame);
            Assert.InRange(drive.Engine.Crank!.Turns - before, 0, most * 1.01);
            Assert.Equal(drive.Engine.Crank.Turns - before, drive.Engine.Crank.Step, 6);
        }

        double stood = drive.Engine.Crank.Turns;
        // The tick it was drawn to is drawn whole while the game is paused.
        drive.Pause();
        Assert.InRange(drive.Engine.Crank.Turns - stood, 0, Speed / Math.Tau / TestVehicles.WheelRadius * Direct * Tick);
        stood = drive.Engine.Crank.Turns;
        drive.Pause();
        Assert.Equal(stood, drive.Engine.Crank.Turns);

        drive.World++;
        drive.Frame(Frame);
        Assert.Equal(0, drive.Engine.Crank!.Turns);
    }

    /// <summary>
    /// The place of a beat is a quarter of a turn, whichever way it goes past it, so the puffs come where the voice beats.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void FourBeatsATurnLieAtItsQuartersEitherWay(int way)
    {
        const float Step = 0.01f;
        var crank = new EngineCrank();
        int beats = 0;
        for (int i = 0; i < 1000; i++)
        {
            double before = crank.Turns;
            crank.Run(way * 0.37f, Step);
            bool passed = Enumerable.Range(-50, 101).Any(k => (before - k / 4.0) * (crank.Turns - k / 4.0) < 0);
            if (i > 0) Assert.Equal(passed, crank.Beat(4));
            if (crank.Beat(4)) beats++;
        }

        Assert.InRange(beats, 4 * 3.7 - 1, 4 * 3.7 + 1);
        Assert.InRange(crank.Place, 0, 1);
        Assert.Equal(0, (crank.Turns - crank.Place) % 1, 4);
    }

    /// <summary>
    /// The parts of one engine are turned by motions of their own: each keeps its sum small in its own way, and all stand as the same angle has them.
    /// </summary>
    [Theory]
    [InlineData(1234.56)]
    [InlineData(-987.65)]
    public void APartGearedToItStandsAsItsWholeAngleHasItWhateverIsKeptOfThat(double turns)
    {
        var part = new VehiclePart("mesh") { Offset = new Vector3(1, 4, 2) };
        foreach (float turn in new[] { MathF.Tau, -MathF.Tau, 2 * MathF.Tau })
        {
            var motion = new PartMotion(PartInput.Engine) { Pivot = new Vector3(0, 3, 2), Axis = Vector3.UnitX, Turn = turn };
            double kept = VehicleDrawing.Kept(turns, motion);
            Assert.InRange(Math.Abs(kept), 0, 1);

            var (_, at) = VehicleDrawing.Moved(part, motion, (float)kept);
            var (_, whole) = VehicleDrawing.Moved(part, motion, (float)(turns - Math.Round(turns)));
            Assert.True(Vector3.Distance(whole, at) < 0.001f, $"{at} is not {whole}");
        }
    }
}
