using System.Buffers.Binary;
using VehicleFramework.Audio;

namespace VehicleFramework.Tests.Audio;

public class SamplesTests
{
    const int WavRate = 22050;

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
    public void AWavOfEitherKindParsesToItsSamplesAndRateAndStereoIsMixedDown()
    {
        var (pcm, rate) = Samples.ParseWav(Wav(1, 1, 16, WavRate, Pcm16(0, 16384, -16384, short.MinValue)));
        Assert.Equal(WavRate, rate);
        Assert.Equal([0f, 0.5f, -0.5f, -1f], pcm);

        (pcm, rate) = Samples.ParseWav(Wav(3, 1, 32, 44100, Float32(0.25f, -0.75f, 1f)));
        Assert.Equal(44100, rate);
        Assert.Equal([0.25f, -0.75f, 1f], pcm);

        Assert.Equal([0.25f, 0f], Samples.ParseWav(Wav(1, 2, 16, WavRate, Pcm16(16384, 0, 16384, -16384))).Pcm);
    }

    [Fact]
    public void WhatIsNoWavIsRefusedAndACutOffOneNeverReadAsNoise()
    {
        var whole = Wav(1, 1, 16, WavRate, Pcm16(1000, 2000, 3000, 4000));
        foreach (byte[] broken in (byte[][])["this is not a wav file at all"u8.ToArray(), [], Wav(1, 1, 8, WavRate, [1, 2, 3]), whole[..20], whole[..40]])
            Assert.Throws<InvalidDataException>(() => Samples.ParseWav(broken));

        Assert.Equal(2, Samples.ParseWav(whole.AsSpan(0, whole.Length - 3)).Pcm.Length);
    }

    /// <summary>
    /// A mod's recording of any rate is played at the game's, as long as it was.
    /// </summary>
    [Fact]
    public void ASoundPlayedOnceLastsAsLongAsItsRecordingAndThenIsSilent()
    {
        var shot = Samples.Once([.. Enumerable.Repeat(0.5f, WavRate / 2)], WavRate)(Sound.Rate);

        Assert.Equal(0.5f, shot.Seconds, 1e-3f);
        var played = Sound.Render(shot.Read, 1, block: 777);
        Assert.Equal(0.5f, played[100]);
        Assert.Equal(0.5f, played[(int)(0.49f * Sound.Rate)]);
        Assert.Equal(0, Sound.Peak(played.AsSpan((int)(0.5f * Sound.Rate) + 2)));
    }
}
