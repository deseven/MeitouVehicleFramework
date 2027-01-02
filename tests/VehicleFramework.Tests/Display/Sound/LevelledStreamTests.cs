using Meitou.Game.Audio;
using VehicleFramework.Audio;

namespace VehicleFramework.Tests.Audio;

public class LevelledStreamTests
{
    sealed class Tone : ISampleStream
    {
        public void Read(Span<float> buffer) => buffer.Fill(0.5f);
    }

    static float[] Read(LevelledStream stream)
    {
        var buffer = new float[64];
        stream.Read(buffer);
        return buffer;
    }

    [Fact]
    public void AChangeReachesASoundThatPlaysWithoutAJump()
    {
        float level = 1.5f;
        var stream = new LevelledStream(new Tone(), () => level);
        Assert.All(Read(stream), s => Assert.Equal(0.75f, s, 1e-5f));

        level = 0;
        var change = Read(stream);

        float last = 0.75f;
        foreach (float sample in change)
        {
            Assert.InRange(last - sample, 0, 0.75f / change.Length + 1e-5f);
            last = sample;
        }

        Assert.All(Read(stream), s => Assert.Equal(0, s, 1e-5f));
    }
}
