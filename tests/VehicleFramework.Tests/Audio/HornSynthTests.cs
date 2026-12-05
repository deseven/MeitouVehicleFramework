using VehicleFramework.Audio;

namespace VehicleFramework.Tests.Audio;

public class HornSynthTests
{
    const float After = 0.5f, Silent = 1e-3f, MaxPeak = 1;

    [Theory]
    [InlineData(420, 1.25, 8)]
    [InlineData(150, 1.5, 4)]
    [InlineData(900, 1.1, 30)]
    [InlineData(300, 1, 1)]
    public void TheHornBeepsWithinBoundsAndThenIsSilent(double pitch, double interval, int harmonics)
    {
        var horn = new HornSynth(Sound.Rate, pitch, interval, harmonics);
        var beep = Sound.Render(horn.Read, HornSynth.Seconds);
        var after = Sound.Render(horn.Read, After);

        Assert.True(Sound.AllFinite(beep));
        Assert.InRange(Sound.Peak(beep), Silent, MaxPeak);
        Assert.Equal(0, Sound.Peak(after));
    }

    [Fact]
    public void ReadingInOddBlocksGivesTheSameSamples()
    {
        float Seconds = HornSynth.Seconds + 0.1f;
        var whole = Sound.Render(new HornSynth(Sound.Rate).Read, Seconds, block: (int)(Seconds * Sound.Rate));
        var odd = Sound.Render(new HornSynth(Sound.Rate).Read, Seconds, block: 997);
        Assert.Equal(whole, odd);
    }
}
