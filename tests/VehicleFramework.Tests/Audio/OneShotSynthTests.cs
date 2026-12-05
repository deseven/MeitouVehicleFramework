using VehicleFramework.Audio;

namespace VehicleFramework.Tests.Audio;

public class OneShotSynthTests
{
    const float Tail = 0.5f, Silent = 1e-3f, MaxPeak = 1;
    const int OddBlock = 1013;

    public static TheoryData<string, int, float> Sounds()
    {
        var data = new TheoryData<string, int, float>();
        foreach (string name in new[] { "break", "explosion" })
            foreach (var (seed, size) in new[] { (1, 1f), (7, 0.5f), (42, 3f), (-5, 8f) })
                data.Add(name, seed, size);

        return data;
    }

    static (Action<Span<float>> Read, float Seconds) Make(string name, int seed, float size)
    {
        if (name == "break") return (new BreakSynth(Sound.Rate, seed, size).Read, BreakSynth.Seconds);

        return (new ExplosionSynth(Sound.Rate, seed, size).Read, ExplosionSynth.Seconds);
    }

    static float[] Play(string name, int seed, float size, int block = Sound.Rate / 60)
    {
        var (read, seconds) = Make(name, seed, size);
        return Sound.Render(read, seconds + Tail, block);
    }

    [Theory]
    [MemberData(nameof(Sounds))]
    public void ASoundIsFiniteBoundedAudibleAndEndsInSilence(string name, int seed, float size)
    {
        var (read, seconds) = Make(name, seed, size);
        var whole = Sound.Render(read, seconds + Tail);
        int ends = (int)(seconds * Sound.Rate);

        Assert.True(Sound.AllFinite(whole));
        Assert.InRange(Sound.Peak(whole), Silent, MaxPeak);
        Assert.Equal(0, Sound.Peak(whole.AsSpan(ends)));
    }

    [Theory]
    [InlineData("break")]
    [InlineData("explosion")]
    public void TheSameSeedGivesTheSameSoundAndAnotherSeedAnotherOne(string name)
    {
        Assert.Equal(Play(name, 3, 1), Play(name, 3, 1));
        Assert.NotEqual(Play(name, 3, 1), Play(name, 4, 1));
    }

    [Theory]
    [InlineData("break")]
    [InlineData("explosion")]
    public void ReadingInOddBlocksGivesTheSameSamples(string name)
    {
        Assert.Equal(Play(name, 5, 1, block: 1 << 20), Play(name, 5, 1, block: OddBlock));
    }
}
