using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Audio;
using VehicleFramework.Display;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Audio;

/// <summary>
/// When a vehicle is heard that turns only with its wheels (<see cref="VehicleEngineAudio.Heard"/>), and how loud one that charges is
/// (<see cref="VehicleChargeAudio.Level"/>).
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
    public void ASteamEngineIsHeardFromItsFirstFireUntilItIsColdAndWheneverItRolls()
    {
        Assert.True(Steams(SteamPlant.Ambient, 1));
        Assert.True(Steams(SteamPlant.Working, 0.15f));
        Assert.True(Steams(SteamPlant.Working, 0));
        Assert.False(Steams(SteamPlant.Ambient, 0));
        Assert.True(Steams(SteamPlant.Ambient, 0, rpm: 30));
    }

    [Fact]
    public void AnElectricOneIsHeardWhileItTurnsOrPulls()
    {
        var v = Shown(TestDrives.ElectricCar);
        Assert.True(VehicleEngineAudio.Heard(v, Engine(rpm: 400)));
        Assert.True(VehicleEngineAudio.Heard(v, Engine(load: 0.5f)));
        Assert.False(VehicleEngineAudio.Heard(v, Engine()));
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

    [Theory]
    [InlineData(true, 30, 15f, 0.5f)]
    [InlineData(true, 30, 30f, 1)]
    [InlineData(true, 30, 31f, 1)]
    [InlineData(true, 30, 0f, 0)]
    [InlineData(true, 30, null, 0)]
    [InlineData(true, 0, 0f, 0)]
    [InlineData(false, 30, null, 0)]
    public void AChargingOneHumsByWhatItGetsOfWhatItAsks(bool plugged, float asked, float? got, float level) =>
        Assert.Equal(level, VehicleChargeAudio.Level(Shown(TestDrives.ElectricCar) with { Charging = new ChargeView(plugged, null, null) { Asked = asked, Got = got } }));

    [Fact]
    public void OneWithoutAPlugDoesNotHum() => Assert.Equal(0, VehicleChargeAudio.Level(Shown(TestDrives.SteamCar)));
}
