using VehicleFramework.Audio;

namespace VehicleFramework.Tests.Audio;

/// <summary>
/// A steam engine's sound (<see cref="SteamVoice"/>): bounded whatever it is told, quiet at rest, and with beats one can count, in step with the crank and
/// as loud as it pulls.
/// </summary>
public class SteamVoiceTests
{
    const int Beats = 4;
    const float MaxPeak = 0.901f, Silent = 1e-3f;
    /// <summary>
    /// An engine heard by its beats alone.
    /// </summary>
    static readonly SteamTone _onlyBeats = new() { Fire = 0, Boil = 0, Hiss = 0, Gear = 0 };

    static SteamVoice Engine(SteamTone? tone = null, float turns = 0, float load = 0, float heat = 1, int seed = 1, float fire = 1) =>
        new(Sound.Rate, tone, seed) { Rpm = turns * 60, Load = load, Heat = heat, Fire = fire };

    static float[] Play(float seconds, SteamTone? tone = null, float turns = 0, float load = 0, float heat = 1, int seed = 1, float fire = 1) =>
        Sound.Render(Engine(tone, turns, load, heat, seed, fire).Read, seconds);

    /// <summary>
    /// The energy of the sound of an engine that pulls with its crank drawn at <paramref name="speed"/> (turns a second), by how far the drawn crank is from
    /// one beat to the next as each sample is heard, in ten parts.
    /// </summary>
    static double[] ByPlace(double speed, double first = 0.13)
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

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(300)]
    [InlineData(2400)]
    [InlineData(1e9f)]
    [InlineData(-200)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void ItStaysFiniteAndBoundedWhateverItIsTold(float rpm)
    {
        foreach (float load in new[] { 0, 1, -3, 1e9f, float.NaN })
        {
            foreach (float heat in new[] { 0, 1, float.NaN, float.NegativeInfinity })
            {
                var voice = new SteamVoice(Sound.Rate, seed: 1);
                Sound.Render(voice.Read, 0.1f);
                (voice.Rpm, voice.Load, voice.Heat, voice.Fire) = (rpm, load, heat, heat);
                int told = 0;
                var samples = Sound.Render(buffer =>
                {
                    voice.Crank = told++ % 7 == 0 ? float.NaN : told * 0.4f - 3;
                    voice.Read(buffer);
                }, 1, 997);
                voice.Read([]);

                Assert.True(Sound.AllFinite(samples), $"load {load}, heat {heat}");
                Assert.InRange(Sound.Peak(samples), 0, MaxPeak);
            }
        }
    }

    public static TheoryData<SteamTone> Makes() => new(
        new SteamTone { Size = 0 }, new SteamTone { Size = 0.3f, Unevenness = 4 }, new SteamTone { Size = 2.6f }, new SteamTone { Size = 30 },
        new SteamTone { Beats = 0 }, new SteamTone { Beats = 1 }, new SteamTone { Beats = 12 }, new SteamTone { Attack = 0, Decay = 0 },
        new SteamTone { Chimney = 40000 }, new SteamTone { Chuff = 50, Body = 50, Edge = 50, Fire = 50, Boil = 50, Hiss = 50, Gear = 50, Gain = 50 });

    [Theory]
    [MemberData(nameof(Makes))]
    public void EveryMakeOfItStaysFiniteAndBounded(SteamTone tone)
    {
        foreach (float turns in new[] { 0.3f, 5 })
        {
            var samples = Play(2, tone, turns, 1);
            Assert.True(Sound.AllFinite(samples));
            Assert.InRange(Sound.Peak(samples), Silent, MaxPeak);
        }
    }

    [Theory]
    [InlineData(0.5f)]
    [InlineData(-1f)]
    [InlineData(1.3f)]
    public void ItBeatsFourTimesATurn(float turns)
    {
        const float Seconds = 10;
        const int Window = Sound.Rate / 100;
        var samples = Play(Seconds, _onlyBeats, turns, 1);
        float top = Sound.Peak(samples) / 3;
        int beats = 0;
        bool sounding = false;
        for (int at = 0; at + Window <= samples.Length; at += Window)
        {
            float level = Sound.Rms(samples.AsSpan(at, Window));
            if (!sounding && level > top * 0.4f) beats++;
            sounding = level > top * (sounding ? 0.15f : 0.4f);
        }

        Assert.InRange(beats, Seconds * Math.Abs(turns) * Beats - 1, Seconds * Math.Abs(turns) * Beats + 1);
    }

    /// <summary>
    /// A beat comes as the drawn crank passes its place and has died away before the next, wherever the crank stood at first and whichever way it turns.
    /// </summary>
    [Theory]
    [InlineData(1, 0.13)]
    [InlineData(1, 0.23)]
    [InlineData(-1, 0.13)]
    [InlineData(0.6, 0.05)]
    public void ItsBeatsAreInStepWithTheCrank(double speed, double first)
    {
        var parts = ByPlace(speed, first);

        Assert.True(parts[..5].Sum() > 0.85 * parts.Sum());
        Assert.True(parts[9] < 0.03 * parts.Sum());
    }

    [Fact]
    public void FastBeatsRunTogetherAndStillPulse()
    {
        var (slow, fast) = (ByPlace(1), ByPlace(5));

        Assert.True(slow.Min() < 0.02 * slow.Max());
        Assert.InRange(fast.Min() / fast.Max(), 0.05, 0.6);
    }

    [Fact]
    public void ItIsLoudAsItPullsSoftAsItRollsLightAndNearlyOnlyItsGearAsItCoasts()
    {
        float pulling = Sound.Rms(Play(4, turns: 1.5f, load: 1)), light = Sound.Rms(Play(4, turns: 1.5f, load: 0.3f));
        float coasting = Sound.Rms(Play(4, turns: 1.5f)), beats = Sound.Rms(Play(4, _onlyBeats, turns: 1.5f));

        Assert.True(pulling > 2 * light);
        Assert.True(light > 1.2f * coasting);
        Assert.True(beats < 0.4f * coasting);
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

    [Fact]
    public void ABiggerOneIsDeeper()
    {
        // The share of the energy under some 200 Hz.
        static float Low(float[] samples)
        {
            float low = 0;
            return Sound.Rms([.. samples.Select(s => low += (s - low) * 0.026f)]) / Sound.Rms(samples);
        }

        float[] sizes = [.. new[] { 1, 1.6f, 2.6f }.Select(size => Low(Play(4, _onlyBeats with { Size = size }, 1.5f, 1)))];
        Assert.True(sizes[1] > 1.1f * sizes[0] && sizes[2] > 1.1f * sizes[1]);
    }

    /// <summary>
    /// What is told may jump (a game that runs faster, a frame that took long), the sound may not: nothing is louder in the first hundredth of a second than
    /// it was before, give or take its own unrest.
    /// </summary>
    [Fact]
    public void WhatItIsToldMayJump()
    {
        var voice = Engine();
        float before = Sound.Peak(Sound.Render(voice.Read, 2));
        (voice.Rpm, voice.Load, voice.Crank) = (300, 1, 0.9f);

        Assert.True(Sound.Peak(Sound.Render(voice.Read, 0.01f)) < 2 * before);
    }

    [Fact]
    public void TheSameSeedGivesTheSameSoundAndNoSeedAnotherEachTime()
    {
        Assert.Equal(Play(1, turns: 3, load: 1, seed: 5), Play(1, turns: 3, load: 1, seed: 5));
        Assert.NotEqual(Play(1, turns: 3, load: 1, seed: 5), Play(1, turns: 3, load: 1, seed: 6));
        Assert.NotEqual(Sound.Render(new SteamVoice(Sound.Rate).Read, 0.1f), Sound.Render(new SteamVoice(Sound.Rate).Read, 0.1f));
    }

    [Fact]
    public void ReadingAllocatesNothing()
    {
        var voice = Engine(turns: 4, load: 1);
        var buffer = new float[4095];
        voice.Read(buffer);

        Assert.Equal(0, Sound.Allocated(() =>
        {
            for (int i = 0; i < 20; i++)
            {
                voice.Crank = i * 0.3f;
                voice.Read(buffer);
            }
        }));
    }
}
