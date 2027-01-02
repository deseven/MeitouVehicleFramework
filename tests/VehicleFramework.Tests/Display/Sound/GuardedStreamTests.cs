using VehicleFramework.Audio;

namespace VehicleFramework.Tests.Audio;

/// <summary>
/// A mod's own voice runs on the audio thread: its faults must cost no more than its own sound.
/// </summary>
public class GuardedStreamTests
{
    public sealed class Voice : IEngineVoice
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

    public static TheoryData<string, Func<Voice>, Action<Voice>> Failures => new()
    {
        { "throws when read", () => new Voice { ThrowOnRead = true }, v => v.ThrowOnRead = false },
        { "throws when set", () => new Voice { ThrowOnSet = true }, v => v.ThrowOnSet = false },
        { "gives no number", () => new Voice { Level = float.NaN }, v => v.Level = 0.5f },
        { "gives an endless level", () => new Voice { Level = float.PositiveInfinity }, v => v.Level = 0.5f },
        { "throws when made", () => throw new InvalidOperationException("make"), _ => { } },
    };

    /// <summary>
    /// For good: one that fails now and then would crackle, and fill the log.
    /// </summary>
    [Theory]
    [MemberData(nameof(Failures))]
    public void AVoiceThatFailsGoesSilentAndStaysSo(string how, Func<Voice> make, Action<Voice> mend)
    {
        Voice? voice = null;
        var stream = new GuardedStream<Voice>(() => voice = make(), "test");

        stream.Set(v => v.Rpm = 1);
        Assert.True(Read(stream).All(s => s == 0), how);
        if (voice is not null) mend(voice);
        Assert.True(Read(stream).All(s => s == 0), how);
    }
}
