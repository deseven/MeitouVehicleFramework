using VehicleFramework.Audio;

namespace VehicleFramework.Tests.Audio;

public class RotorSynthTests
{
    const int Blades = 3;
    const float Rpm = 260, Settle = 2, Listen = 1;
    const float MaxPeak = 2, Silent = 1e-3f;

    static float[] Play(float speed, float lift, RotorTone? tone = null)
    {
        var synth = new RotorSynth(Sound.Rate, Blades, Rpm, tone) { Speed = speed, Lift = lift };
        Sound.Render(synth.Read, Settle);
        return Sound.Render(synth.Read, Listen);
    }

    [Theory]
    [InlineData(0.3f, 0f)]
    [InlineData(1f, 0f)]
    [InlineData(1f, 1f)]
    public void TheRotorIsFiniteBoundedAndAudibleWhileSpinning(float speed, float lift)
    {
        var samples = Play(speed, lift);
        Assert.True(Sound.AllFinite(samples));
        Assert.InRange(Sound.Peak(samples), Silent, MaxPeak);
    }

    [Fact]
    public void AStandingRotorIsSilentAndAFasterOneIsLouder()
    {
        Assert.True(Sound.Peak(Play(0, 0)) < Silent);
        Assert.True(Sound.Rms(Play(1, 0.5f)) > Sound.Rms(Play(0.4f, 0.5f)));
    }

    [Fact]
    public void ARotorWithOnlyTheDefaultToneIsDeterministic()
    {
        Assert.Equal(Play(1, 0.8f), Play(1, 0.8f));
    }
}
