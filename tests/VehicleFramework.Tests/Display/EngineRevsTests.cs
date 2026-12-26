using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Display;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// A hull's engine heard unloaded with its screw out of the water, and steady at idle however the waves move the hull; a car's through its gears.
/// </summary>
public class EngineRevsTests
{
    [Fact]
    public void AnEngineWithItsScrewInTheWaterRunsAsLoadedAndOutOfItRunsUpFree()
    {
        foreach (float share in new[] { 0f, 0.3f, 0.9f, 1 })
        foreach (float throttle in new[] { 0f, 0.5f, 1, -1 })
            Assert.Equal(share, EngineRevs.Unloaded(share, throttle, 1));

        Assert.True(EngineRevs.Unloaded(1, 1, 0) > 1, "a free engine at full throttle runs at its loaded top speed");
        Assert.Equal(0, EngineRevs.Unloaded(0.8f, 0, 0));
        float half = EngineRevs.Unloaded(0.5f, 1, 0.5f);
        Assert.True(half > 0.5f && half < EngineRevs.Unloaded(0.5f, 1, 0));
    }

    static readonly VehicleDefinition Hull = TestVehicles.BoatDefinition with { TopSpeed = 100, EngineSound = new EngineSoundDefinition(800, 4000) };

    /// <summary>
    /// The engine's speed, load and surge over 20 s of a hull heaving and surging on waves (its way and its screw's depth swinging) at
    /// <paramref name="throttle"/>, by the frame.
    /// </summary>
    static List<(float Rpm, float Load, float Surge)> Ride(float throttle, float way)
    {
        var revs = new EngineRevs();
        var engine = new EngineRevs.Engine(Hull.EngineSound!);
        var list = new List<(float, float, float)>();
        const float frame = 1 / 60f;
        for (int i = 0; i < 20 / frame; i++)
        {
            float t = i * frame;
            var v = new VehicleSnapshot(new VehicleId(1), Hull, Vector3.Zero, Quaternion.Identity, [], new CharacterId[Hull.Seats.Count])
            {
                EngineOn = true,
                EngineAge = 100,
                Throttle = throttle,
                Speed = way + 30 * MathF.Sin(2 * MathF.PI * t / 6),
                Immersion = Math.Clamp(0.5f + MathF.Sin(2 * MathF.PI * t / 3), 0, 1),
            };
            revs.Follow(engine, v, frame, v.Immersion);
            if (t > 5) list.Add((engine.Rpm, engine.Load, engine.Surge));
        }

        return list;
    }

    /// <summary>
    /// Run up to its top speed ahead a car's engine drops at every gear it shifts up; backwards there is one gear, and it only ever rises.
    /// </summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(0.4f, true)]
    [InlineData(-1, false)]
    [InlineData(-0.4f, false)]
    public void ItShiftsUpAheadAndNeverBackwards(float throttle, bool shifts)
    {
        var car = TestVehicles.CarDefinition with { TopSpeed = 280, EngineSound = new EngineSoundDefinition(800, 4000) };
        var revs = new EngineRevs();
        var engine = new EngineRevs.Engine(car.EngineSound!);
        const float frame = 1 / 60f, seconds = 20;
        float most = throttle > 0 ? car.TopSpeed : -TopSpeeds.Astern(car), before = 0;
        bool shifted = false;
        for (float t = 0; t < seconds; t += frame)
        {
            var v = new VehicleSnapshot(new VehicleId(1), car, Vector3.Zero, Quaternion.Identity, [], new CharacterId[car.Seats.Count])
            {
                EngineOn = true, EngineAge = 100, Throttle = throttle, Speed = most * t / seconds,
            };
            revs.Follow(engine, v, frame, 1);
            shifted |= engine.Rpm < before - 1;
            before = engine.Rpm;
        }

        Assert.Equal(shifts, shifted);
        Assert.True(engine.Rpm > 0.9f * car.EngineSound!.MaxRpm, $"at its fastest it runs at {engine.Rpm}");
    }

    static float Swing(IEnumerable<float> values) => values.Max() - values.Min();

    [Fact]
    public void AnIdlingHullsEngineStaysAtIdleOnTheWavesAndReactsMoreTheHarderItsScrewWorks()
    {
        foreach (float way in new[] { 0f, 40 })
        {
            var idle = Ride(0, way);
            Assert.All(idle, r => Assert.Equal(Hull.EngineSound!.IdleRpm, r.Rpm));
            Assert.All(idle, r => Assert.Equal(0, r.Load));
            Assert.All(idle, r => Assert.Equal(0, r.Surge));
        }

        float span = Hull.EngineSound!.MaxRpm - Hull.EngineSound.IdleRpm;
        float low = Swing(Ride(0.1f, 40).Select(r => r.Rpm)), half = Swing(Ride(0.5f, 40).Select(r => r.Rpm)), full = Swing(Ride(1, 40).Select(r => r.Rpm));
        Assert.True(low > 0 && low < half && half < full, $"swings {low}, {half}, {full}");
        Assert.True(full > 0.2f * span, $"a hull at full throttle hardly reacts to its screw leaving the water ({full})");
    }
}
