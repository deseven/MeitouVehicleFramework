using VehicleFramework.Audio;

namespace VehicleFramework.Tests.Audio;

/// <summary>
/// A steam engine's sound (<see cref="SteamVoice"/>): its beats in step with the crank one sees, and what of it is heard as it heats up and cools.
/// </summary>
public class SteamVoiceTests
{
    const int Beats = 4;
    const float Silent = 1e-3f;
    /// <summary>
    /// An engine heard by its beats alone.
    /// </summary>
    static readonly SteamTone _onlyBeats = new() { Fire = 0, Boil = 0, Hiss = 0, Gear = 0 };

    static SteamVoice Engine(SteamTone? tone = null, float load = 0, float heat = 1, float fire = 1) => new(Sound.Rate, tone, seed: 1) { Load = load, Heat = heat, Fire = fire };

    static float[] Play(float seconds, SteamTone? tone = null, float heat = 1, float fire = 1) => Sound.Render(Engine(tone, 0, heat, fire).Read, seconds);

    /// <summary>
    /// The energy of the sound of an engine that pulls with its crank drawn at <paramref name="speed"/> (turns a second), by how far the drawn crank is from
    /// one beat to the next as each sample is heard, in ten parts.
    /// </summary>
    static double[] ByPlace(double speed, double first)
    {
        const double Settled = 3, Ends = 13;
        var voice = Engine(_onlyBeats, load: 1);
        var heard = new List<(double At, float[] Samples)>();
        var drawn = DrawnCrank.Play(Ends + 0.5, _ => speed, (rpm, crank) => (voice.Rpm, voice.Crank) = (rpm, crank), (samples, at) =>
        {
            var block = new float[samples];
            voice.Read(block);
            heard.Add((at, block));
        }, first: first);

        var parts = new double[10];
        foreach (var (at, samples) in heard.Where(b => b.At is > Settled and < Ends))
            for (int i = 0; i < samples.Length; i++)
            {
                double beats = drawn.Turns(at + i / (double)Sound.Rate) * Beats * Math.Sign(speed);
                parts[Math.Min(9, (int)((beats - Math.Floor(beats)) * 10))] += samples[i] * samples[i];
            }

        return parts;
    }

    /// <summary>
    /// A beat comes as the drawn crank passes its place and has died away before the next, wherever the crank stood at first and whichever way it turns.
    /// </summary>
    [Theory]
    [InlineData(1, 0.13)]
    [InlineData(-1, 0.23)]
    public void ItsBeatsAreInStepWithTheCrank(double speed, double first)
    {
        var parts = ByPlace(speed, first);

        Assert.True(parts[..5].Sum() > 0.85 * parts.Sum());
        Assert.True(parts[9] < 0.03 * parts.Sum());
    }

    /// <summary>
    /// One thing after the other (user), so that one hears how far it is.
    /// </summary>
    [Fact]
    public void AsItHeatsUpTheFireIsHeardFirstThenItsWaterThenItsPressure()
    {
        var (fire, water, pressure) = (Only(fire: 1), Only(boil: 1), Only(hiss: 1));

        Assert.True(Heard(fire, 0) && Heard(fire, 0.4f) && Heard(fire, 1));
        Assert.True(!Heard(water, 0.2f) && Heard(water, 0.4f) && Heard(water, 1));
        Assert.True(!Heard(pressure, 0.4f) && !Heard(pressure, 0.5f) && Heard(pressure, 1));

        static SteamTone Only(float fire = 0, float boil = 0, float hiss = 0) => new() { Fire = fire, Boil = boil, Hiss = hiss };
        static bool Heard(SteamTone tone, float heat) => Sound.Peak(Play(20, tone, heat: heat)) > Silent;
    }

    [Fact]
    public void WithItsFireOutItIsSilentOnceItIsCold()
    {
        Assert.Equal(0, Sound.Peak(Play(20, heat: 0, fire: 0)));
        Assert.True(Sound.Peak(Play(20, heat: 0, fire: 0.15f)) > Silent);
        Assert.True(Sound.Rms(Play(4, fire: 0)) > Silent);
    }
}
