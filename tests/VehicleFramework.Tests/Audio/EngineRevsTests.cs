using VehicleFramework.Audio;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Audio;

public class EngineRevsTests
{
    static EngineSoundDefinition Engine() => new(900, 7000) { Kind = EngineKind.V8, Tone = EngineTone.For(EngineKind.V8) };

    [Fact]
    public void AnEqualDefinitionIsTheSameEngineEvenWhenLouderOrFurther()
    {
        var a = Engine();

        Assert.True(EngineRevs.SameEngine(a, a with { }));
        Assert.True(EngineRevs.SameEngine(a, a with { VolumeDb = 6, Reach = 50 }));
    }

    [Fact]
    public void AChangedKindToneVoiceTurboOrRpmRangeIsAnotherEngine()
    {
        var a = Engine();
        Func<int, IEngineVoice> voice = rate => new SampledEngine(rate, [0, 1], rate, 1000);

        Assert.False(EngineRevs.SameEngine(a, a with { Kind = EngineKind.Diesel }));
        Assert.False(EngineRevs.SameEngine(a, a with { Tone = EngineTone.For(EngineKind.V6) }));
        Assert.False(EngineRevs.SameEngine(a, a with { Voice = voice }));
        Assert.False(EngineRevs.SameEngine(a with { Voice = voice }, a with { Voice = rate => new SampledEngine(rate, [0, 1], rate, 1000) }));
        Assert.False(EngineRevs.SameEngine(a, a with { Turbo = true }));
        Assert.False(EngineRevs.SameEngine(a, a with { IdleRpm = 800 }));
        Assert.False(EngineRevs.SameEngine(a, a with { MaxRpm = 6500 }));
    }
}
