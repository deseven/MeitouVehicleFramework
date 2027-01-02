using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Tests.Definitions;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// When navigation lights shine (<see cref="VehicleSnapshot.NavigationShine"/>): at night with anybody aboard, in a seat or on the deck, whatever
/// the lights row, the power or a breakdown; never by day, empty or as a wreck.
/// </summary>
public class NavigationLightTests
{
    static readonly CharacterId Someone = new(1, 1);

    static VehicleSnapshot Boat(bool seated = true, bool deck = false)
    {
        var definition = TestVehicles.Boat() with
        {
            NavigationLights = [new NavigationLight(new Vector3(5, 2, 0), NavigationLight.Port), new NavigationLight(new Vector3(-5, 2, 0), NavigationLight.Starboard)],
        };
        var riders = Enumerable.Repeat(CharacterId.None, definition.Seats.Count).ToArray();
        if (seated) riders[^1] = Someone;
        return new VehicleSnapshot(new VehicleId(1), definition, Vector3.Zero, Quaternion.Identity, [], riders)
        {
            Night = true,
            Aboard = deck ? [Someone] : [],
        };
    }

    [Fact]
    public void TheyShineAtNightExactlyWhileAnybodyIsAboard()
    {
        Assert.True(Boat().NavigationShine);
        Assert.True(Boat(seated: false, deck: true).NavigationShine);
        Assert.True((Boat() with { LightsOff = true, Broken = true, LampsDead = true }).NavigationShine);

        Assert.False((Boat() with { Night = false }).NavigationShine);
        Assert.False(Boat(seated: false).NavigationShine);
        Assert.False((Boat() with { Destroyed = true }).NavigationShine);
    }

    /// <summary>
    /// The sky stays light a while past sunset, and the night goes on past midnight.
    /// </summary>
    [Fact]
    public void ItIsNightFromWellPastSunsetAcrossMidnight()
    {
        Assert.All((float[])[4.8f, 12, 23.2f], hour => Assert.Equal(1, VehicleSystem.SkyLight(hour, 5, 23)));
        Assert.All((float[])[1, 3.4f], hour => Assert.Equal(0, VehicleSystem.SkyLight(hour, 5, 23)));
        Assert.InRange(VehicleSystem.SkyLight(0.1f, 5, 23), 0.2f, VehicleSystem.SkyLight(23.9f, 5, 23));
    }

    static readonly NavigationLight PortLight = NavigationLight.PortSide(Vector3.Zero), StarboardLight = NavigationLight.StarboardSide(Vector3.Zero),
        MastLight = NavigationLight.Masthead(Vector3.Zero), SternLight = NavigationLight.Stern(Vector3.Zero);

    /// <summary>
    /// The way to an eye at <paramref name="degrees"/> off the bow toward +x (port), a little above the light.
    /// </summary>
    static Vector3 Bearing(float degrees) => new(MathF.Sin(degrees * MathF.PI / 180) * 100, 15, MathF.Cos(degrees * MathF.PI / 180) * 100);

    /// <summary>
    /// Their arcs are the law of the sea: which ones one sees tells which way a ship goes.
    /// </summary>
    [Theory]
    [InlineData(0, 1, 1, 1, 0)]
    [InlineData(90, 1, 0, 1, 0)]
    [InlineData(-90, 0, 1, 1, 0)]
    [InlineData(110, 1, 0, 1, 1)]
    [InlineData(135, 0, 0, 0, 1)]
    [InlineData(180, 0, 0, 0, 1)]
    [InlineData(-20, 0, 1, 1, 0)]
    public void EachLightIsSeenOnlyWithinItsArc(float degrees, float port, float starboard, float mast, float stern)
    {
        var eye = Bearing(degrees);
        Assert.Equal(port, PortLight.Seen(eye), 4);
        Assert.Equal(starboard, StarboardLight.Seen(eye), 4);
        Assert.Equal(mast, MastLight.Seen(eye), 4);
        Assert.Equal(stern, SternLight.Seen(eye), 4);
    }
}
