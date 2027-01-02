using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Audio;
using VehicleFramework.Display;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Audio;

/// <summary>
/// When a vehicle is heard that turns only with its wheels (<see cref="VehicleEngineAudio.Heard"/>), how loud one that charges is
/// (<see cref="VehicleChargeAudio.Level"/>), and when a vehicle's engine has become another.
/// </summary>
public class VehicleEngineAudioTests
{
    static VehicleSnapshot Shown(VehicleDefinition d, float? temperature = null, float fire = 0) =>
        new(new VehicleId(1), d, Vector3.Zero, Quaternion.Identity, [], new CharacterId[d.Seats.Count])
        {
            Boiler = temperature is { } t ? new BoilerView(t, t >= SteamPlant.Ready, 0, false, fire) : null,
        };

    static EngineRevs.Engine Engine(float rpm = 0, float load = 0) => new(new EngineSoundDefinition(0, 600) { Direct = 1 }) { Rpm = rpm, Load = load, Crank = new EngineCrank() };

    static bool Steams(float temperature, float fire, float rpm = 0) => VehicleEngineAudio.Heard(Shown(TestDrives.SteamCar, temperature, fire), Engine(rpm));

    [Fact]
    public void ItIsHeardWhileItTurnsOrPullsAndASteamEngineFromItsFirstFireUntilItIsCold()
    {
        Assert.True(Steams(SteamPlant.Ambient, 1));
        Assert.True(Steams(SteamPlant.Working, 0));
        Assert.False(Steams(SteamPlant.Ambient, 0));
        Assert.True(Steams(SteamPlant.Ambient, 0, rpm: 30));

        var electric = Shown(TestDrives.ElectricCar);
        Assert.True(VehicleEngineAudio.Heard(electric, Engine(rpm: 400)));
        Assert.True(VehicleEngineAudio.Heard(electric, Engine(load: 0.5f)));
        Assert.False(VehicleEngineAudio.Heard(electric, Engine()));
    }

    /// <summary>
    /// It is stopped then, so a voice that still made a sound would be cut off.
    /// </summary>
    [Fact]
    public void AVoiceNotHeardAnyMoreIsSilentByItself()
    {
        float warm = SteamPlant.Ambient;
        while (!Steams(warm + 1, 0)) warm++;
        Assert.True(warm > SteamPlant.Ambient);
        var steam = new SteamVoice(Sound.Rate, seed: 1) { Rpm = 0, Load = 0, Fire = 0, Heat = SteamExhaust.Heat(new BoilerView(warm, false, 0, false, 0)) };
        var motor = new MotorVoice(Sound.Rate, seed: 1) { Rpm = 0, Load = 0 };

        foreach (IEngineVoice voice in new IEngineVoice[] { steam, motor })
            Assert.InRange(Sound.Peak(Sound.Render(voice.Read, 3)[Sound.Rate..]), 0, 1e-4f);
    }

    /// <summary>
    /// A charger with little to spare is heard to give little.
    /// </summary>
    [Fact]
    public void AChargingOneHumsByWhatItGetsOfWhatItAsks()
    {
        static float Hum(float asked, float? got, bool plugged = true) =>
            VehicleChargeAudio.Level(Shown(TestDrives.ElectricCar) with { Charging = new ChargeView(plugged, null, null) { Asked = asked, Got = got } });

        Assert.Equal((1, 0.5f), (Hum(30, 30), Hum(30, 15)));
        Assert.Equal((0, 0, 0, 0), (Hum(30, 0), Hum(30, null), Hum(0, 0), Hum(30, null, plugged: false)));
        Assert.Equal(0, VehicleChargeAudio.Level(Shown(TestDrives.SteamCar)));
    }

    /// <summary>
    /// A refit with another engine has to be heard, and one that changes nothing of it must not start its sound anew.
    /// </summary>
    [Fact]
    public void AnEngineIsAnotherWhenItSoundsOtherwiseAndNotForItsLoudness()
    {
        var engine = new EngineSoundDefinition(900, 7000) { Kind = EngineKind.V8, Tone = EngineTone.For(EngineKind.V8) };

        Assert.True(EngineRevs.SameEngine(engine, engine with { VolumeDb = 6, Reach = 50 }));
        foreach (var other in (EngineSoundDefinition[])[engine with { Kind = EngineKind.Diesel }, engine with { Tone = EngineTone.For(EngineKind.V6) }, engine with { Turbo = true },
            engine with { IdleRpm = 800 }, engine with { Voice = rate => new SampledEngine(rate, [0, 1], rate, 1000) }])
            Assert.False(EngineRevs.SameEngine(engine, other));
    }
}
