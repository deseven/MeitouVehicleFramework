using VehicleFramework.Audio;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Audio;

public class EngineSynthTests
{
    const float Idle = 900, Top = 7000;
    const float WarmUp = 0.5f, Listen = 1;
    const float MaxPeak = 2;
    const float Silent = 1e-3f;

    public static TheoryData<EngineKind, bool> Engines()
    {
        var data = new TheoryData<EngineKind, bool>();
        foreach (var kind in Enum.GetValues<EngineKind>())
        {
            data.Add(kind, false);
            data.Add(kind, true);
        }

        return data;
    }

    static float[] Play(EngineKind kind, bool turbo, float rpm, float load, float seconds = Listen)
    {
        var synth = new EngineSynth(Sound.Rate, EngineTone.For(kind), Idle, Top, turbo) { Rpm = rpm, Load = load };
        Sound.Render(synth.Read, WarmUp);
        return Sound.Render(synth.Read, seconds);
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public void EveryEngineIsFiniteBoundedAndAudibleAtEverySpeedAndLoad(EngineKind kind, bool turbo)
    {
        foreach (float rpm in new[] { Idle, (Idle + Top) / 2, Top })
            foreach (float load in new[] { 0f, 1f })
            {
                var samples = Play(kind, turbo, rpm, load);
                string at = $"{kind} turbo {turbo} at {rpm} rpm, load {load}";
                Assert.True(Sound.AllFinite(samples), at);
                Assert.InRange(Sound.Peak(samples), Silent, MaxPeak);
                Assert.True(Sound.Rms(samples) > Silent, at);
            }
    }

    [Fact]
    public void TheCrankToneFollowsTheRpm()
    {
        const float SlowRpm = 1500, FastRpm = 4500;
        float slowHz = SlowRpm / 60, fastHz = FastRpm / 60;
        var slow = Play(EngineKind.Inline4, false, SlowRpm, 1, 1.5f);
        var fast = Play(EngineKind.Inline4, false, FastRpm, 1, 1.5f);

        Assert.True(Sound.Power(slow, slowHz) > 2 * Sound.Power(slow, fastHz));
        Assert.True(Sound.Power(fast, fastHz) > 2 * Sound.Power(fast, slowHz));
    }

    [Theory]
    [InlineData(EngineKind.Inline4)]
    [InlineData(EngineKind.V8)]
    [InlineData(EngineKind.Diesel)]
    [InlineData(EngineKind.DieselV8)]
    public void TheEngineIsLouderAtFullLoadThanAtNone(EngineKind kind)
    {
        float none = Sound.Rms(Play(kind, false, 3000, 0)), full = Sound.Rms(Play(kind, false, 3000, 1));
        Assert.True(full > none * 1.1f, $"{full} against {none}");
    }

    [Fact]
    public void TheSameSettingsGiveTheSameSamples()
    {
        Assert.Equal(Play(EngineKind.V6, true, 3000, 0.7f), Play(EngineKind.V6, true, 3000, 0.7f));
    }
}
