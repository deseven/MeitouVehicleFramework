/// <summary>
/// The sounds as files, and how loud they are.
/// </summary>
static class Wav
{
    public const int Rate = 48000;

    /// <summary>
    /// The root mean square of the samples between two times (seconds).
    /// </summary>
    public static float Rms(List<float> samples, float from, float to)
    {
        double sum = 0;
        int a = (int)(from * Rate), b = Math.Min(samples.Count, (int)(to * Rate));
        for (int i = a; i < b; i++) sum += samples[i] * samples[i];
        return (float)Math.Sqrt(sum / Math.Max(1, b - a));
    }

    /// <summary>
    /// The samples as a 16-bit mono WAV file.
    /// </summary>
    public static void WriteWav(string path, List<float> samples)
    {
        using var w = new BinaryWriter(File.Create(path));
        int bytes = samples.Count * 2;
        w.Write("RIFF"u8);
        w.Write(36 + bytes);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(Rate);
        w.Write(Rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(bytes);
        foreach (float s in samples) w.Write((short)MathF.Round(Math.Clamp(s, -1, 1) * 32767));
    }
}
