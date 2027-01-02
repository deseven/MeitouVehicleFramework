using System.Buffers.Binary;
using Meitou.Game.Audio;

namespace VehicleFramework.Audio;

/// <summary>
/// Recorded sounds for a mod's own voices: reading a WAV file into mono samples and playing them once. Nothing here touches the game
/// beyond <see cref="ISampleStream"/>, so a voice built on it can be tried from a tool as well.
/// </summary>
public static class Samples
{
    const ushort FormatPcm = 1, FormatFloat = 3, FormatExtensible = 0xFFFE;
    /// <summary>
    /// The size of a RIFF chunk's header, and where an extensible format's sub-format code sits in its fmt chunk.
    /// </summary>
    const int ChunkHeader = 8, SubFormatAt = 24;
    const float Int16Scale = 1f / 32768;

    /// <summary>
    /// Reads a WAV file: PCM 16-bit or 32-bit float, any rate, mono or more channels (mixed down to the mean of them).
    /// </summary>
    /// <exception cref="InvalidDataException">The file is not such a WAV.</exception>
    public static (float[] Pcm, int Rate) ReadWav(string path) => ParseWav(File.ReadAllBytes(path));

    /// <summary>
    /// Reads the bytes of a WAV file as <see cref="ReadWav"/> does.
    /// </summary>
    public static (float[] Pcm, int Rate) ParseWav(ReadOnlySpan<byte> file)
    {
        if (file.Length < 12 || !file[..4].SequenceEqual("RIFF"u8) || !file.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException("not a RIFF WAVE file");

        ushort format = 0, channels = 0, bits = 0;
        int rate = 0;
        int at = 12;
        while (at + ChunkHeader <= file.Length)
        {
            var id = file.Slice(at, 4);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(file.Slice(at + 4, 4));
            var body = file[(at + ChunkHeader)..];
            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16 || body.Length < 16) throw new InvalidDataException("the fmt chunk is cut short");

                format = BinaryPrimitives.ReadUInt16LittleEndian(body);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(body[14..]);
                if (format == FormatExtensible && body.Length >= SubFormatAt + 2) format = BinaryPrimitives.ReadUInt16LittleEndian(body[SubFormatAt..]);
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (channels == 0 || rate <= 0) throw new InvalidDataException("the data chunk comes before the fmt chunk");

                return (Decode(body[..(int)Math.Min(size, body.Length)], format, channels, bits), rate);
            }

            at += ChunkHeader + (int)Math.Min(size + (size & 1), int.MaxValue - ChunkHeader - at);
        }

        throw new InvalidDataException("no data chunk");
    }

    static float[] Decode(ReadOnlySpan<byte> data, ushort format, int channels, int bits)
    {
        if (!(format == FormatPcm && bits == 16) && !(format == FormatFloat && bits == 32))
            throw new InvalidDataException($"only 16-bit PCM and 32-bit float are read (format {format}, {bits} bits)");

        int width = bits / 8, frames = data.Length / (width * channels);
        var pcm = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            float sum = 0;
            for (int c = 0; c < channels; c++)
            {
                var sample = data[((i * channels + c) * width)..];
                sum += format == FormatFloat ? BinaryPrimitives.ReadSingleLittleEndian(sample) : BinaryPrimitives.ReadInt16LittleEndian(sample) * Int16Scale;
            }

            pcm[i] = sum / channels;
        }

        return pcm;
    }

    /// <summary>
    /// <paramref name="pcm"/> (mono, recorded at <paramref name="pcmRate"/>) as a voice that plays it once, resampled (linearly) to the rate
    /// it is made for, then silence: for <c>HornDefinition.Voice</c>, <c>BlastDefinition.Voice</c> and <c>VehicleDefinition.BreakVoice</c>.
    /// The array is not copied: leave it alone.
    /// </summary>
    public static Func<int, IOneShot> Once(float[] pcm, int pcmRate) => rate => new OneShotStream(Resample(pcm, pcmRate, rate), rate);

    /// <summary>
    /// <paramref name="pcm"/> at <paramref name="from"/> as it sounds at <paramref name="to"/> (same duration), by linear interpolation.
    /// </summary>
    public static float[] Resample(float[] pcm, int from, int to)
    {
        if (from == to || pcm.Length == 0) return pcm;

        var result = new float[(int)((long)pcm.Length * to / from)];
        double step = (double)from / to;
        for (int i = 0; i < result.Length; i++)
        {
            double at = i * step;
            int k = (int)at;
            float t = (float)(at - k), a = pcm[Math.Min(k, pcm.Length - 1)], b = pcm[Math.Min(k + 1, pcm.Length - 1)];
            result[i] = a + (b - a) * t;
        }

        return result;
    }

    sealed class OneShotStream(float[] samples, int rate) : IOneShot
    {
        int _read;

        public float Seconds => samples.Length / (float)rate;

        public void Read(Span<float> buffer)
        {
            int count = Math.Min(buffer.Length, samples.Length - _read);
            samples.AsSpan(_read, count).CopyTo(buffer);
            buffer[count..].Clear();
            _read += count;
        }
    }
}

/// <summary>
/// A recording of an engine running steadily at one speed: <paramref name="Pcm"/> (mono, at <paramref name="PcmRate"/>) is looped, so it
/// should be a whole number of the engine's turns and start and end alike.
/// </summary>
public readonly record struct EngineRecording(float[] Pcm, int PcmRate, float Rpm);

/// <summary>
/// An engine voice (<c>EngineSoundDefinition.Voice</c>) that loops recordings of the engine: each at the speed it was made at, played
/// faster or slower to follow the engine's speed, and louder with its load. Simplifications: the pitch follows the speed exactly, so the
/// recording's timbre shifts with it as a tape's would (a formant does not stay put); a loop is not smoothed at its seam, so the recording
/// must loop cleanly; with several recordings the two nearest the speed are crossfaded linearly in rpm, beyond the lowest and the highest
/// the nearest one alone is stretched; the load changes only the level, from <see cref="IdleLevel"/> at no load to full; the speed and
/// load glide a little to hide the host's steps. Resampling is linear.
/// </summary>
public sealed class SampledEngine : IEngineVoice
{
    /// <summary>
    /// The level at no load, as a share of full load's.
    /// </summary>
    public const float IdleLevel = 0.55f;
    /// <summary>
    /// How fast the speed and the load follow what the host sets (share of the way per sample).
    /// </summary>
    const float RpmGlide = 0.0008f, LoadGlide = 0.0005f;

    readonly (float[] Pcm, double Step, float Rpm)[] _loops;
    readonly double[] _at;
    float _rpm, _load;
    float _rpmNow, _loadNow;

    /// <summary>
    /// A voice made for <paramref name="rate"/> from <paramref name="recordings"/>, in any order (at least one, none empty, speeds above 0),
    /// <paramref name="level"/> times as loud as they were recorded.
    /// </summary>
    public SampledEngine(int rate, IEnumerable<EngineRecording> recordings, float level = 1)
    {
        _loops = [.. recordings.OrderBy(r => r.Rpm).Select(r => (Scaled(r.Pcm, level), (double)r.PcmRate / rate, r.Rpm))];
        if (_loops.Length == 0 || _loops.Any(l => l.Pcm.Length == 0 || l.Rpm <= 0)) throw new ArgumentException("recordings are needed, each with samples and a speed above 0");

        _at = new double[_loops.Length];
        _rpm = _rpmNow = _loops[0].Rpm;
    }

    /// <summary>
    /// A voice of one recording.
    /// </summary>
    public SampledEngine(int rate, float[] pcm, int pcmRate, float rpm, float level = 1) : this(rate, [new EngineRecording(pcm, pcmRate, rpm)], level)
    {
    }

    /// <summary>
    /// The voice of recordings, for a definition: <c>Voice = SampledEngine.Of(recordings)</c>.
    /// </summary>
    public static Func<int, IEngineVoice> Of(params EngineRecording[] recordings) => rate => new SampledEngine(rate, recordings);

    static float[] Scaled(float[] pcm, float level) => level == 1 ? pcm : [.. pcm.Select(s => s * level)];

    public float Rpm
    {
        set => Volatile.Write(ref _rpm, value);
    }

    public float Load
    {
        set => Volatile.Write(ref _load, Math.Clamp(value, 0, 1));
    }

    public void Read(Span<float> buffer)
    {
        float rpmTarget = Volatile.Read(ref _rpm), loadTarget = Volatile.Read(ref _load);
        for (int i = 0; i < buffer.Length; i++)
        {
            _rpmNow += (rpmTarget - _rpmNow) * RpmGlide;
            _loadNow += (loadTarget - _loadNow) * LoadGlide;
            // The two recordings that sound and the second's share.
            int a = 0;
            while (a + 1 < _loops.Length && _loops[a + 1].Rpm <= _rpmNow) a++;
            int b = Math.Min(a + 1, _loops.Length - 1);
            float mix = a == b ? 0 : Math.Clamp((_rpmNow - _loops[a].Rpm) / (_loops[b].Rpm - _loops[a].Rpm), 0, 1);

            float sample = (1 - mix) * Next(a, _rpmNow);
            if (mix > 0) sample += mix * Next(b, _rpmNow);
            buffer[i] = sample * (IdleLevel + (1 - IdleLevel) * _loadNow);
        }
    }

    /// <summary>
    /// The next sample of recording <paramref name="k"/> played at <paramref name="rpm"/>.
    /// </summary>
    float Next(int k, float rpm)
    {
        var (pcm, step, recorded) = _loops[k];
        double at = _at[k];
        int i = (int)at;
        float t = (float)(at - i), x = pcm[i], y = pcm[i + 1 == pcm.Length ? 0 : i + 1];
        at += step * rpm / recorded;
        if (at >= pcm.Length) at %= pcm.Length;
        _at[k] = at;
        return x + (y - x) * t;
    }
}
