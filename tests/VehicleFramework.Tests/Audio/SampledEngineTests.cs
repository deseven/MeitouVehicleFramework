using VehicleFramework.Audio;

namespace VehicleFramework.Tests.Audio;

public class SampledEngineTests
{
    const float RecordedRpm = 1000, RecordedHz = 200, Settle = 0.5f, Listen = 1;

    static float[] Sine(float hz, float seconds = 1, float level = 1) =>
        [.. Enumerable.Range(0, (int)(seconds * Sound.Rate)).Select(i => level * MathF.Sin(MathF.Tau * hz * i / Sound.Rate))];

    static float[] Play(SampledEngine engine, float rpm, float load = 1, float seconds = Listen)
    {
        engine.Rpm = rpm;
        engine.Load = load;
        Sound.Render(engine.Read, Settle);
        return Sound.Render(engine.Read, seconds);
    }

    [Fact]
    public void ALoopPlayedAtTwiceItsRecordedRpmSoundsAnOctaveUp()
    {
        var engine = new SampledEngine(Sound.Rate, Sine(RecordedHz), Sound.Rate, RecordedRpm);

        Assert.Equal(RecordedHz, Sound.ToneHz(Play(engine, RecordedRpm)), 1f);
        Assert.Equal(2 * RecordedHz, Sound.ToneHz(Play(engine, 2 * RecordedRpm)), 1f);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100000)]
    [InlineData(1e9)]
    public void ExtremeRpmsStayInsideTheRecordingAndAreFinite(float rpm)
    {
        var engine = new SampledEngine(Sound.Rate, Sine(RecordedHz, 0.1f), Sound.Rate, RecordedRpm);

        Assert.True(Sound.AllFinite(Play(engine, rpm)));
    }

    [Fact]
    public void WithTwoRecordingsTheNearerOneDominates()
    {
        const float LoudRpm = 1000, QuietRpm = 3000;
        SampledEngine Make() => new(Sound.Rate, [new EngineRecording(Sine(200, 1, 1), Sound.Rate, LoudRpm), new EngineRecording(Sine(600, 1, 0.1f), Sound.Rate, QuietRpm)]);

        float nearLoud = Sound.Rms(Play(Make(), LoudRpm + 200)), nearQuiet = Sound.Rms(Play(Make(), QuietRpm - 200));
        Assert.True(nearLoud > 3 * nearQuiet, $"{nearLoud} against {nearQuiet}");
    }

    [Fact]
    public void ALoadedEngineIsLouderThanACoastingOne()
    {
        var engine = new SampledEngine(Sound.Rate, Sine(RecordedHz), Sound.Rate, RecordedRpm);
        float coasting = Sound.Rms(Play(engine, RecordedRpm, 0)), full = Sound.Rms(Play(engine, RecordedRpm, 1));
        Assert.True(full > coasting * 1.2f);
    }

    [Fact]
    public void NoRecordingsOrAnEmptyOneIsRefused()
    {
        Assert.Throws<ArgumentException>(() => new SampledEngine(Sound.Rate, []));
        Assert.Throws<ArgumentException>(() => new SampledEngine(Sound.Rate, [], Sound.Rate, RecordedRpm));
    }
}
