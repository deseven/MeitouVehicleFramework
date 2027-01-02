using VehicleFramework.Audio;

namespace VehicleFramework.Tests.Audio;

/// <summary>
/// A mod's recording played as an engine (<see cref="SampledEngine"/>).
/// </summary>
public class SampledEngineTests
{
    const float RecordedRpm = 1000, RecordedHz = 200, Settle = 0.5f, Listen = 1;

    static float[] Sine(float hz, float seconds = 1) =>
        [.. Enumerable.Range(0, (int)(seconds * Sound.Rate)).Select(i => MathF.Sin(MathF.Tau * hz * i / Sound.Rate))];

    static float[] Play(SampledEngine engine, float rpm)
    {
        (engine.Rpm, engine.Load) = (rpm, 1);
        Sound.Render(engine.Read, Settle);
        return Sound.Render(engine.Read, Listen);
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
    [InlineData(1e9)]
    public void ExtremeRpmsStayInsideTheRecordingAndAreFinite(float rpm)
    {
        var engine = new SampledEngine(Sound.Rate, Sine(RecordedHz, 0.1f), Sound.Rate, RecordedRpm);

        Assert.True(Sound.AllFinite(Play(engine, rpm)));
    }
}
