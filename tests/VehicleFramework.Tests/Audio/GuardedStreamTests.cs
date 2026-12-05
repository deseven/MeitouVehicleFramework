using VehicleFramework.Audio;

namespace VehicleFramework.Tests.Audio;

public class GuardedStreamTests
{
    sealed class Voice : IEngineVoice
    {
        public bool ThrowOnRead, ThrowOnSet;
        public float Level = 0.5f, Rpm_;

        public float Rpm
        {
            set
            {
                if (ThrowOnSet) throw new InvalidOperationException("set");

                Rpm_ = value;
            }
        }

        public float Load { set { } }

        public void Read(Span<float> buffer)
        {
            if (ThrowOnRead) throw new InvalidOperationException("read");

            buffer.Fill(Level);
        }
    }

    static float[] Read(GuardedStream<Voice> stream)
    {
        var buffer = new float[16];
        stream.Read(buffer);
        return buffer;
    }

    [Fact]
    public void AHealthyVoicePassesThroughUntouched()
    {
        var voice = new Voice();
        var stream = new GuardedStream<Voice>(() => voice, "test");

        stream.Set(v => v.Rpm = 3000);

        Assert.Same(voice, stream.Voice);
        Assert.Equal(3000, voice.Rpm_);
        Assert.All(Read(stream), s => Assert.Equal(0.5f, s));
        stream.Report(null!);
    }

    [Fact]
    public void AVoiceThatThrowsWhenMadeIsSilent()
    {
        var stream = new GuardedStream<Voice>(() => throw new InvalidOperationException("make"), "test");

        Assert.Null(stream.Voice);
        Assert.All(Read(stream), s => Assert.Equal(0, s));
        stream.Set(v => v.Rpm = 1);
    }

    [Fact]
    public void AVoiceThatThrowsWhenReadGoesSilentAndStaysSo()
    {
        var voice = new Voice();
        var stream = new GuardedStream<Voice>(() => voice, "test");
        voice.ThrowOnRead = true;

        Assert.All(Read(stream), s => Assert.Equal(0, s));
        voice.ThrowOnRead = false;
        Assert.All(Read(stream), s => Assert.Equal(0, s));
    }

    [Fact]
    public void AVoiceThatThrowsWhenSetGoesSilent()
    {
        var voice = new Voice { ThrowOnSet = true };
        var stream = new GuardedStream<Voice>(() => voice, "test");

        stream.Set(v => v.Rpm = 1);

        Assert.All(Read(stream), s => Assert.Equal(0, s));
    }
}
