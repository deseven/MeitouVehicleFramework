using VehicleFramework.Audio;

namespace VehicleFramework.Tests.Audio;

/// <summary>
/// A charging vehicle's hum (<see cref="ChargeHum"/>): silent without a charge, soft as it comes and goes, and bounded.
/// </summary>
public class ChargeHumTests
{
    const float Settle = 2, MaxPeak = 0.5f;

    static ChargeHum Charging(float level)
    {
        var hum = new ChargeHum(Sound.Rate, seed: 1) { Level = level };
        Sound.Render(hum.Read, Settle);
        return hum;
    }

    [Fact]
    public void WithoutAChargeItIsSilentAndMoreOfOneIsLouder()
    {
        Assert.Equal(0, Sound.Peak(Sound.Render(Charging(0).Read, 1)));
        float some = Sound.Rms(Sound.Render(Charging(0.3f).Read, 1)), full = Sound.Rms(Sound.Render(Charging(1).Read, 1));
        Assert.InRange(some, 1e-3f, full / 2);
    }

    [Fact]
    public void ItComesAndGoesSoftly()
    {
        var hum = new ChargeHum(Sound.Rate, seed: 1) { Level = 1 };
        float first = Sound.Peak(Sound.Render(hum.Read, 0.02f)), full = Sound.Peak(Sound.Render(hum.Read, 3));
        hum.Level = 0;
        float still = Sound.Peak(Sound.Render(hum.Read, 0.05f));
        Sound.Render(hum.Read, 4);

        Assert.True(first < 0.15f * full);
        Assert.True(still > 0.5f * full);
        Assert.Equal(0, Sound.Peak(Sound.Render(hum.Read, 1)));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(-5)]
    [InlineData(40)]
    public void ItStaysFiniteAndBoundedWhateverItIsTold(float level)
    {
        var hum = Charging(0.5f);
        hum.Level = level;
        var samples = Sound.Render(hum.Read, 2, 997);

        Assert.True(Sound.AllFinite(samples));
        Assert.InRange(Sound.Peak(samples), 0, MaxPeak);
    }

    [Fact]
    public void ReadingAllocatesNothing()
    {
        var hum = Charging(1);
        var buffer = new float[4095];

        Assert.Equal(0, Sound.Allocated(() =>
        {
            for (int i = 0; i < 20; i++) hum.Read(buffer);
        }));
    }
}
