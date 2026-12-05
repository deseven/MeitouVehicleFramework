using System.Buffers.Binary;
using VehicleFramework.Audio;

namespace VehicleFramework.Tests.Audio;

public class SamplesTests
{
    const int WavRate = 22050;
    const float Tolerance = 1e-4f;

    static byte[] Wav(ushort format, ushort channels, ushort bits, int rate, byte[] data)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8);
        w.Write(36 + data.Length);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);
        w.Write(format);
        w.Write(channels);
        w.Write(rate);
        w.Write(rate * channels * bits / 8);
        w.Write((ushort)(channels * bits / 8));
        w.Write(bits);
        w.Write("data"u8);
        w.Write(data.Length);
        w.Write(data);
        return stream.ToArray();
    }

    static byte[] Pcm16(params short[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), samples[i]);
        return bytes;
    }

    static byte[] Float32(params float[] samples)
    {
        var bytes = new byte[samples.Length * 4];
        for (int i = 0; i < samples.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), samples[i]);
        return bytes;
    }

    [Fact]
    public void A16BitWavParsesToItsSamplesAndRate()
    {
        var (pcm, rate) = Samples.ParseWav(Wav(1, 1, 16, WavRate, Pcm16(0, 16384, -16384, short.MinValue)));

        Assert.Equal(WavRate, rate);
        Assert.Equal([0f, 0.5f, -0.5f, -1f], pcm);
    }

    [Fact]
    public void A32BitFloatWavParsesToItsSamplesAndRate()
    {
        var (pcm, rate) = Samples.ParseWav(Wav(3, 1, 32, 44100, Float32(0.25f, -0.75f, 1f)));

        Assert.Equal(44100, rate);
        Assert.Equal([0.25f, -0.75f, 1f], pcm);
    }

    [Fact]
    public void StereoIsMixedDownToTheMeanOfItsChannels()
    {
        var (pcm, _) = Samples.ParseWav(Wav(1, 2, 16, WavRate, Pcm16(16384, 0, 16384, -16384)));

        Assert.Equal(2, pcm.Length);
        Assert.Equal(0.25f, pcm[0], Tolerance);
        Assert.Equal(0f, pcm[1], Tolerance);
    }

    [Fact]
    public void ABufferThatIsNotAWavIsRefused()
    {
        Assert.Throws<InvalidDataException>(() => Samples.ParseWav("this is not a wav file at all"u8));
        Assert.Throws<InvalidDataException>(() => Samples.ParseWav([]));
        Assert.Throws<InvalidDataException>(() => Samples.ParseWav(Wav(1, 1, 8, WavRate, [1, 2, 3])));
    }

    [Fact]
    public void ATruncatedWavIsRefusedOrReadShortNeverAsGarbage()
    {
        var whole = Wav(1, 1, 16, WavRate, Pcm16(1000, 2000, 3000, 4000));

        Assert.Throws<InvalidDataException>(() => Samples.ParseWav(whole.AsSpan(0, 20)));
        Assert.Throws<InvalidDataException>(() => Samples.ParseWav(whole.AsSpan(0, 40)));
        var (pcm, _) = Samples.ParseWav(whole.AsSpan(0, whole.Length - 3));
        Assert.Equal(2, pcm.Length);
    }

    [Fact]
    public void ResamplingKeepsTheDurationAndAtTheSameRateChangesNothing()
    {
        var pcm = Enumerable.Range(0, 4800).Select(i => MathF.Sin(i * 0.05f)).ToArray();

        Assert.Same(pcm, Samples.Resample(pcm, 48000, 48000));
        Assert.Equal(2400, Samples.Resample(pcm, 48000, 24000).Length);
        Assert.Equal(9600, Samples.Resample(pcm, 48000, 96000).Length);
    }

    [Fact]
    public void OnceReportsItsLengthAtTheRateItIsMadeForAndIsSilentAfterwards()
    {
        float[] pcm = [.. Enumerable.Repeat(0.5f, 11025)];
        var shot = Samples.Once(pcm, WavRate)(Sound.Rate);

        Assert.Equal(0.5f, shot.Seconds, 1e-3f);
        var played = Sound.Render(shot.Read, 1, block: 777);
        Assert.Equal(0.5f, played[100]);
        Assert.Equal(0, Sound.Peak(played.AsSpan((int)(0.5f * Sound.Rate) + 2)));
    }
}
