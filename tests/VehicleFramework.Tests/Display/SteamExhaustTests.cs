using System.Numerics;
using VehicleFramework.Display;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Display.DrawnDrive;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// What leaves a steam vehicle's pipes (<see cref="ExhaustEffects"/>, <see cref="SteamExhaust"/>): the smoke of its fire from one, from the other a blow of
/// steam a beat while it pulls and a wisp while it has pressure.
/// </summary>
public class SteamExhaustTests
{
    const float Direct = 0.5f;
    static readonly ExhaustPipe Smoke = new(new Vector3(0, 10, 5), Vector3.UnitY) { Scale = 2 }, Steam = Smoke with { Steam = true };
    static readonly VehicleDefinition Car = TestDrives.SteamCar with
    {
        EngineSound = new EngineSoundDefinition(0, 200) { Direct = Direct }, Smoke = new ExhaustSmoke(), Exhausts = [Smoke, Steam],
    };
    /// <summary>
    /// Its fire at rest, and at its hardest.
    /// </summary>
    static readonly float Idles = TestDrives.Plant.CarbonIdle;
    const float Hard = 1;

    /// <summary>
    /// How fast it goes with its crank beating <paramref name="beats"/> times a second.
    /// </summary>
    static float Beating(float beats) => beats / TestDrives.Plant.Beats / Direct * MathF.Tau * TestVehicles.WheelRadius;

    static VehicleSnapshot At(float t, float speed, float pull, float temperature, float fire) =>
        Pulled(Shown(Car, speed, w => speed * t / Car.Wheels[w].Radius), pull) with
        {
            EngineOn = fire > 0, Boiler = new BoilerView(temperature, temperature >= SteamPlant.Ready, 0, false, fire),
        };

    /// <summary>
    /// A frame: what leaves each of the two pipes, and the crank's turns before and after it.
    /// </summary>
    readonly record struct Seen(ExhaustEffects.Outlet Smoke, ExhaustEffects.Outlet Steam, double From, double To);

    /// <summary>
    /// The frames of some seconds, once it has gone on like this for a while.
    /// </summary>
    static List<Seen> Drive(float speed, float pull,
        float temperature = SteamPlant.Working, float fire = Hard, float seconds = 4, float frame = 1 / 60f)
    {
        const float Settled = 2;
        var drive = new DrawnDrive(t => At(t, speed, pull, temperature, fire));
        var steam = new SteamExhaust();
        var seen = new List<Seen>();
        bool thick = false;
        while (drive.Time < Settled + seconds)
        {
            drive.Frame(frame);
            var (v, engine) = (drive.Vehicle, drive.Engine);
            var blown = steam.Step(v, engine, frame);
            var smoke = ExhaustEffects.Leaves(Smoke, v, engine, Car.Smoke!, thick, blown);
            thick = smoke.Thick > 0;
            var crank = engine.Crank!;
            if (drive.Time > Settled) seen.Add(new(smoke, ExhaustEffects.Leaves(Steam, v, engine, Car.Smoke!, thick, blown), crank.Turns - crank.Step, crank.Turns));
        }

        Assert.All(seen, s => Assert.Equal((0f, 0f), (s.Smoke.Blow, s.Smoke.Wisp)));
        Assert.All(seen, s => Assert.Equal((0f, 0f, 0f), (s.Steam.Thin, s.Steam.Thick, s.Steam.Puff)));
        return seen;
    }

    [Theory]
    [InlineData(1, 1 / 60f)]
    [InlineData(4, 1 / 60f)]
    [InlineData(4, 1 / 144f)]
    [InlineData(-3, 1 / 60f)]
    [InlineData(2, 5 / 60f)]
    public void ABlowComesWhereverTheCrankPassesAQuarterTurnEitherWayAndEndsBeforeTheNext(float beats, float frame)
    {
        const float Seconds = 5;
        var seen = Drive(Beating(beats), MathF.Sign(beats), seconds: Seconds, frame: frame);

        int blows = 0;
        for (int i = 1; i < seen.Count; i++)
        {
            if (seen[i].Steam.Blow == 0 || seen[i - 1].Steam.Blow > 0) continue;

            blows++;
            double from = seen[i].From * 4, to = seen[i].To * 4, place = Math.Round((from + to) / 2);
            Assert.InRange(place, Math.Min(from, to) - 0.01, Math.Max(from, to) + 0.01);
        }

        Assert.InRange(blows, Seconds * MathF.Abs(beats) - 1, Seconds * MathF.Abs(beats) + 1);
    }

    /// <summary>
    /// From so many beats a second on that each blow lasts until the next there is steam all the time, however long the frames are: one plume.
    /// </summary>
    [Theory]
    [InlineData(1 / 144f)]
    [InlineData(1 / 60f)]
    [InlineData(1 / 25f)]
    [InlineData(5 / 60f)]
    public void FastBlowsRunTogetherWithoutAGap(float frame)
    {
        foreach (float faster in new[] { 1.02f, 1.2f, 1.9f })
            Assert.All(Drive(Beating(faster / SteamExhaust.BlowSeconds), 1, frame: frame), s => Assert.True(s.Steam.Blow > 0));

        Assert.Contains(Drive(Beating(0.5f / SteamExhaust.BlowSeconds), 1, frame: 1 / 60f), s => s.Steam.Blow == 0);
    }

    [Fact]
    public void TheHarderItPullsTheBiggerItBlowsAndShutOffNotAtAll()
    {
        float Blown(float pull) => Drive(Beating(3), pull).Max(s => s.Steam.Blow);

        Assert.True(Blown(0.1f) > 0 && Blown(0.1f) < Blown(0.5f) && Blown(0.5f) < Blown(1));
        Assert.Equal(Steam.Scale, Blown(1), 0.05f);
        // Rolling, and braked with its own engine.
        foreach (float pull in new[] { 0, -0.5f })
            Assert.All(Drive(Beating(3), pull, fire: Idles), s => Assert.True(s.Steam is { Blow: 0, Wisp: > 0 } && s.Smoke is { Thin: > 0, Thick: 0 }));
    }

    /// <summary>
    /// The thick smoke would stand before the blows or behind them by turns.
    /// </summary>
    [Fact]
    public void WhilePullingTheSmokeIsThin() => Assert.All(Drive(Beating(3), 1), s => Assert.True(s.Smoke is { Thin: > 0, Thick: 0 }));

    [Fact]
    public void AtRestItShowsHowFarItIsFromColdToReadyAndBack()
    {
        var cold = Drive(0, 0, 30)[^1];
        Assert.True(cold.Smoke is { Thin: > 0, Thick: > 0 });
        Assert.Equal(default, cold.Steam);

        var heating = Drive(0, 0, 150)[^1];
        var ready = Drive(0, 0, fire: Idles)[^1];
        Assert.Equal(cold.Smoke, heating.Smoke);
        Assert.True(ready.Smoke is { Thin: > 0, Thick: 0 } && ready.Smoke.Thin < cold.Smoke.Thin, $"{ready.Smoke} after {cold.Smoke}");
        Assert.True(ready.Steam is { Blow: 0 } && 0 < heating.Steam.Wisp && heating.Steam.Wisp < ready.Steam.Wisp);

        var gone = Drive(0, 0, fire: 0)[^1];
        Assert.Equal(default, gone.Smoke);
        Assert.Equal(ready.Steam, gone.Steam);
        Assert.Equal(default, Drive(0, 0, 60, 0)[^1].Steam);
    }

    [Fact]
    public void ItSmokesAsLongAsThereIsAFireOrPressureUnlessItBlewUp()
    {
        bool Smokes(float temperature, float fire, bool destroyed = false) => ExhaustEffects.Smokes(At(0, 0, 0, temperature, fire) with { Destroyed = destroyed }, false);

        Assert.True(Smokes(SteamPlant.Ambient, Hard));
        Assert.True(Smokes(SteamPlant.Working, 0));
        Assert.False(Smokes(SteamPlant.Working, 0, destroyed: true));
        Assert.False(Smokes(60, 0));
        Assert.False(ExhaustEffects.Smokes(Shown(TestVehicles.CarDefinition), false));
        Assert.True(ExhaustEffects.Smokes(Shown(TestVehicles.CarDefinition), true));
    }
}
