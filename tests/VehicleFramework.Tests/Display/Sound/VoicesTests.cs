using VehicleFramework.Audio;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Audio;

/// <summary>
/// What every sound of the framework's has to keep, whatever it sounds like (that is for the ear): a broken voice goes silent for good
/// (<see cref="GuardedStream{T}"/>), a loud one crackles, and one that still sounds as it is stopped clicks.
/// </summary>
public class VoicesTests
{
    const float Audible = 1e-3f, Settle = 0.5f, Listen = 1, Tail = 0.5f;
    const float Idle = 900, Top = 7000;

    static readonly Dictionary<string, (Action<Span<float>> Read, float Seconds)[]> OneShots = new()
    {
        ["breakdown"] = [.. Sizes(0.5f, 8).Select(s => ((Action<Span<float>>)new BreakSynth(Sound.Rate, 7, s).Read, BreakSynth.Seconds))],
        ["explosion"] = [.. Sizes(0.5f, 8).Select(s => ((Action<Span<float>>)new ExplosionSynth(Sound.Rate, 7, s).Read, ExplosionSynth.Seconds))],
        ["gunshot"] = [.. Sizes(0.5f, 8).Select(s => ((Action<Span<float>>)new GunShotSynth(Sound.Rate, 7, s).Read, GunShotSynth.Lasts(s)))],
        ["rocket"] = [.. Sizes(0.5f, 8).Select(s => ((Action<Span<float>>)new WhooshSynth(Sound.Rate, 7, s).Read, WhooshSynth.Lasts(s)))],
        ["loading"] = [.. Sizes(0.5f, 8).Select(s => ((Action<Span<float>>)new LoadSynth(Sound.Rate, 7, s).Read, LoadSynth.Lasts(s)))],
        ["horn"] = [(new HornSynth(Sound.Rate, 150, 1.5, 4).Read, HornSynth.Seconds), (new HornSynth(Sound.Rate, 900, 1.1, 30).Read, HornSynth.Seconds)],
    };

    static float[] Sizes(params float[] sizes) => sizes;

    public static TheoryData<string> OneShotNames => [.. OneShots.Keys];

    /// <summary>
    /// The game stops it when its time is up.
    /// </summary>
    [Theory]
    [MemberData(nameof(OneShotNames))]
    public void AOneShotIsHeardWithoutCracklingAndIsOverInItsTime(string name)
    {
        foreach (var (read, seconds) in OneShots[name])
        {
            var whole = Sound.Render(read, seconds + Tail, block: 1013);

            Assert.True(Sound.AllFinite(whole));
            Assert.InRange(Sound.Peak(whole), Audible, 1);
            Assert.Equal(0, Sound.Peak(whole.AsSpan((int)(seconds * Sound.Rate))));
        }
    }

    static EngineSynth Engine(EngineKind kind, bool turbo, float rpm, float load) => new(Sound.Rate, EngineTone.For(kind), Idle, Top, turbo) { Rpm = rpm, Load = load };

    static readonly Dictionary<string, Func<Action<Span<float>>>[]> Running = new()
    {
        ["rotor"] = [() => new RotorSynth(Sound.Rate, 3, 260) { Speed = 0.3f }.Read, () => new RotorSynth(Sound.Rate, 3, 260) { Speed = 1, Lift = 1 }.Read],
        ["rotary gun"] = [() => new SpinGunSynth(Sound.Rate, 220, 0.3f, 1) { Spin = 1, Rate = 20 }.Read, () => new SpinGunSynth(Sound.Rate, 220, 5, 1) { Spin = 1, Rate = 20 }.Read],
        ["charging"] = [() => new ChargeHum(Sound.Rate, seed: 1) { Level = 1 }.Read],
        ["steam"] = [() => new SteamVoice(Sound.Rate, null, 1) { Heat = 1, Fire = 1 }.Read, () => new SteamVoice(Sound.Rate, null, 1) { Rpm = 300, Load = 1, Heat = 1, Fire = 1 }.Read,
            () => new SteamVoice(Sound.Rate, new SteamTone { Chuff = 50, Body = 50, Edge = 50, Fire = 50, Boil = 50, Hiss = 50, Gear = 50, Gain = 50 }, 1) { Rpm = 90, Load = 1, Heat = 1 }.Read],
        ["electric"] = [() => new MotorVoice(Sound.Rate, null, 1) { Load = 1 }.Read, () => new MotorVoice(Sound.Rate, null, 1) { Rpm = 4500, Load = 1 }.Read,
            () => new MotorVoice(Sound.Rate, new MotorTone { Whine = 50, Core = 50, Hum = 50, Brushes = 50, Fan = 50, Gain = 50 }, 1) { Rpm = 4500, Load = 1 }.Read],
    };

    public static TheoryData<string> RunningNames => [.. Running.Keys, .. Enum.GetNames<EngineKind>()];

    [Theory]
    [MemberData(nameof(RunningNames))]
    public void ARunningOneIsHeardWithoutCrackling(string name)
    {
        var all = Running.GetValueOrDefault(name) ?? [.. new[] { (Idle, 0f), (Top, 1f) }
            .Select(at => (Func<Action<Span<float>>>)(() => Engine(Enum.Parse<EngineKind>(name), turbo: true, at.Item1, at.Item2).Read))];
        foreach (var make in all)
        {
            var read = make();
            Sound.Render(read, Settle);
            var samples = Sound.Render(read, Listen);

            Assert.True(Sound.AllFinite(samples));
            Assert.InRange(Sound.Peak(samples), Audible, 2);
        }
    }

    static readonly Dictionary<string, Func<(Action<Span<float>> Read, Action<float> Tell)>> Told = new()
    {
        ["steam"] = () => new SteamVoice(Sound.Rate, null, 1) is var v ? (v.Read, x => (v.Rpm, v.Load, v.Heat, v.Fire, v.Crank) = (x, x, x, x, x)) : default,
        ["electric"] = () => new MotorVoice(Sound.Rate, null, 1) is var v ? (v.Read, x => (v.Rpm, v.Load) = (x, x)) : default,
        ["charging"] = () => new ChargeHum(Sound.Rate, seed: 1) is var v ? (v.Read, x => v.Level = x) : default,
    };

    public static TheoryData<string> ToldNames => [.. Told.Keys];

    /// <summary>
    /// What a voice is told comes from the drawn frames: one wild figure must not silence it until the save is loaded again.
    /// </summary>
    [Theory]
    [MemberData(nameof(ToldNames))]
    public void AWildFigureDoesNotBreakAVoice(string name)
    {
        foreach (float wild in (float[])[float.NaN, float.PositiveInfinity, 1e9f, -200])
        {
            var (read, tell) = Told[name]();
            tell(0.5f);
            Sound.Render(read, 0.1f);
            tell(wild);
            var samples = Sound.Render(read, 0.5f, 997);
            tell(1);
            Assert.True(Sound.AllFinite(samples), $"told {wild}");
            Assert.InRange(Sound.Peak(samples), 0, 1);
            Assert.InRange(Sound.Peak(Sound.Render(read, 3)), Audible, 1);
        }
    }

    /// <summary>
    /// They come and go and change with every frame: what they are told may jump (a frame that took long, a charge plugged in), the sound glides.
    /// </summary>
    [Theory]
    [MemberData(nameof(ToldNames))]
    public void AJumpInWhatItIsToldIsNoClick(string name)
    {
        var (read, tell) = Told[name]();
        tell(0);
        float before = Sound.Peak(Sound.Render(read, 2));
        tell(1);
        float first = Sound.Peak(Sound.Render(read, 0.005f)), later = Sound.Peak(Sound.Render(read, 3));

        Assert.True(first < 2 * before + later / 4, $"{first} at once, {later} later");
        tell(0);
        Assert.True(Sound.Peak(Sound.Render(read, 0.02f)) > 0.1f * later, "cut off");
    }

    [Theory]
    [MemberData(nameof(ToldNames))]
    public void ReadingAllocatesNothing(string name)
    {
        var (read, tell) = Told[name]();
        var buffer = new float[4095];
        tell(1);
        read(buffer);

        Assert.Equal(0, Sound.Allocated(() =>
        {
            for (int i = 0; i < 20; i++) read(buffer);
        }));
    }
}
