using VehicleFramework.Audio;

namespace VehicleFramework.Tests.Audio;

/// <summary>
/// An electric motor's sound (<see cref="MotorVoice"/>): bounded whatever it is told, silent at rest, humming as it pulls without turning, and with a whine
/// as high as it turns.
/// </summary>
public class MotorVoiceTests
{
    const float MaxPeak = 0.901f, Audible = 3e-3f, Settle = 0.7f;

    static float[] Play(float seconds, MotorTone? tone = null, float rpm = 0, float load = 0, int seed = 1)
    {
        var voice = new MotorVoice(Sound.Rate, tone, seed) { Rpm = rpm, Load = load };
        Sound.Render(voice.Read, Settle);
        return Sound.Render(voice.Read, seconds);
    }

    /// <summary>
    /// The strongest note between two pitches (Hz) of half a second's sound.
    /// </summary>
    static float Note(float[] samples, float from, float to)
    {
        float best = 0;
        double most = 0;
        for (float hz = from; hz < to; hz++)
            if (Sound.Power(samples, hz) is var power && power > most) (best, most) = (hz, power);

        return best;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(4000)]
    [InlineData(24000)]
    [InlineData(1e9f)]
    [InlineData(-4000)]
    [InlineData(float.NaN)]
    [InlineData(float.NegativeInfinity)]
    public void ItStaysFiniteAndBoundedWhateverItIsTold(float rpm)
    {
        foreach (float load in new[] { 0, 1, -3, 1e9f, float.NaN })
        {
            var voice = new MotorVoice(Sound.Rate, seed: 1);
            Sound.Render(voice.Read, 0.1f);
            (voice.Rpm, voice.Load) = (rpm, load);
            var samples = Sound.Render(voice.Read, 1, 997);
            voice.Read([]);

            Assert.True(Sound.AllFinite(samples), $"load {load}");
            Assert.InRange(Sound.Peak(samples), 0, MaxPeak);
        }
    }

    public static TheoryData<MotorTone> Makes() => new(
        new MotorTone { Size = 0 }, new MotorTone { Size = 0.3f }, new MotorTone { Size = 2.4f, Motors = 2 }, new MotorTone { Size = 30 },
        new MotorTone { Motors = 0 }, new MotorTone { Motors = 50, Apart = 0.5f }, new MotorTone { Teeth = 0 }, new MotorTone { Teeth = 2000 },
        new MotorTone { Whine = 50, Core = 50, Hum = 50, Brushes = 50, Fan = 50, Gain = 50 });

    [Theory]
    [MemberData(nameof(Makes))]
    public void EveryMakeOfItStaysFiniteAndBounded(MotorTone tone)
    {
        var samples = Play(1, tone, 4500, 1);
        Assert.True(Sound.AllFinite(samples));
        Assert.InRange(Sound.Peak(samples), Audible, MaxPeak);
    }

    [Fact]
    public void AtRestItIsSilentAndPullingWithoutTurningItHums()
    {
        Assert.Equal(0, Sound.Peak(Play(1)));
        Assert.InRange(Sound.Rms(Play(1, load: 1)), Audible, 0.1f);

        var stops = new MotorVoice(Sound.Rate, seed: 1) { Rpm = 4000, Load = 1 };
        Sound.Render(stops.Read, 1);
        (stops.Rpm, stops.Load) = (0, 0);
        Sound.Render(stops.Read, 2);
        Assert.Equal(0, Sound.Peak(Sound.Render(stops.Read, 1)));
    }

    /// <summary>
    /// The gear's teeth pass as many times a second as the motor turns, and a bigger motor's as many times more slowly.
    /// </summary>
    [Theory]
    [InlineData(1500, 1)]
    [InlineData(3000, 1)]
    [InlineData(4500, 1)]
    [InlineData(-3000, 1)]
    [InlineData(3000, 2.4f)]
    public void ItWhinesByItsTeethAsHighAsItTurns(float rpm, float size)
    {
        var tone = new MotorTone { Size = size };
        float hz = Math.Abs(rpm) / 60 * tone.Teeth / size;
        Assert.InRange(Note(Play(0.5f, tone, rpm, 1), 120, 2500), hz - 4, hz + 4);
    }

    [Fact]
    public void ItIsLouderTheHarderItPulls()
    {
        float light = Sound.Rms(Play(2, rpm: 4000, load: 0)), half = Sound.Rms(Play(2, rpm: 4000, load: 0.5f)), full = Sound.Rms(Play(2, rpm: 4000, load: 1));
        Assert.True(half > 1.2f * light && full > 1.2f * half);
    }

    [Fact]
    public void TwoOfThemAreAboutAsLoudAsOne()
    {
        float one = Sound.Rms(Play(6, rpm: 4000, load: 1)), two = Sound.Rms(Play(6, new MotorTone { Motors = 2 }, 4000, 1));
        Assert.InRange(two / one, 0.8f, 1.25f);
    }

    /// <summary>
    /// What is told may jump, the sound glides: within a few thousandths of a second it is hardly heard to start.
    /// </summary>
    [Fact]
    public void WhatItIsToldMayJump()
    {
        var voice = new MotorVoice(Sound.Rate, seed: 1);
        Sound.Render(voice.Read, 0.5f);
        (voice.Rpm, voice.Load) = (5000, 1);
        float at = Sound.Peak(Sound.Render(voice.Read, 0.005f)), later = Sound.Peak(Sound.Render(voice.Read, 1));

        Assert.True(at < 0.1f * later);
    }

    [Fact]
    public void TheSameSeedGivesTheSameSoundAndNoSeedAnotherEachTime()
    {
        Assert.Equal(Play(1, rpm: 3000, load: 1, seed: 5), Play(1, rpm: 3000, load: 1, seed: 5));
        Assert.NotEqual(Play(1, rpm: 3000, load: 1, seed: 5), Play(1, rpm: 3000, load: 1, seed: 6));
        Assert.NotEqual(Sound.Render(new MotorVoice(Sound.Rate) { Rpm = 3000 }.Read, 0.1f), Sound.Render(new MotorVoice(Sound.Rate) { Rpm = 3000 }.Read, 0.1f));
    }

    [Fact]
    public void ReadingAllocatesNothing()
    {
        var voice = new MotorVoice(Sound.Rate, new MotorTone { Motors = 2 }) { Rpm = 4000, Load = 1 };
        var buffer = new float[4095];
        voice.Read(buffer);

        Assert.Equal(0, Sound.Allocated(() =>
        {
            for (int i = 0; i < 20; i++) voice.Read(buffer);
        }));
    }
}
